using System.Diagnostics;
using System.Runtime.CompilerServices;
using ScriptBeam.Internal;
using ScriptBeam.Tests.Fixtures;

namespace ScriptBeam.Tests.Execution;

[Collection(MemoryCollection.Name)]
public class ScriptExecutorTests
{
    private static readonly TimeSpan SignalTimeout = TimeSpan.FromSeconds(30);

    private static readonly string InvalidScript = typeof(InvalidCompiledScriptException).FullName!;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Runs_the_script_with_the_context(bool cancellable)
    {
        var script = TestScripts.Compile<OrderContext, decimal>("Order.Total * 2");
        using var cancellation = new CancellationTokenSource();
        var context = new OrderContext { Order = new Order { Total = 10m } };

        Assert.Equal(20m, await ScriptExecutor.RunAsync<decimal>(script, context, Token(cancellation, cancellable)));

        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_exception_thrown_on_the_first_line_reaches_the_caller_unchanged(bool cancellable)
    {
        var script = TestScripts.Compile<OrderContext, int>("throw new InvalidOperationException(\"boom\");");
        using var cancellation = new CancellationTokenSource();

        var info = await Thrown.CaptureAsync(() => ScriptExecutor.RunAsync<int>(script, new OrderContext(), Token(cancellation, cancellable)));

        Assert.Equal("System.InvalidOperationException", info.TypeName);
        Assert.Equal("boom", info.Message);
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_exception_thrown_after_an_await_reaches_the_caller_unchanged(bool cancellable)
    {
        var script = TestScripts.Compile<OrderContext, int>("await Task.Delay(1);\nthrow new InvalidOperationException(\"boom\");");
        using var cancellation = new CancellationTokenSource();

        var info = await Thrown.CaptureAsync(() => ScriptExecutor.RunAsync<int>(script, new OrderContext(), Token(cancellation, cancellable)));

        Assert.Equal("System.InvalidOperationException", info.TypeName);
        Assert.Equal("boom", info.Message);
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    public async Task A_bad_image_exception_thrown_by_the_script_is_not_taken_for_an_invalid_script()
    {
        var script = TestScripts.Compile<OrderContext, int>("throw new BadImageFormatException(\"mine\");");

        var info = await Thrown.CaptureAsync(() => ScriptExecutor.RunAsync<int>(script, new OrderContext(), CancellationToken.None));

        Assert.Equal("System.BadImageFormatException", info.TypeName);
        Assert.Equal("mine", info.Message);
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    public async Task Bytes_that_are_not_an_assembly_are_an_invalid_script()
    {
        var script = TestScripts.Compile<OrderContext, int>("1") with { Assembly = [1, 2, 3] };

        var info = await Thrown.CaptureAsync(() => ScriptExecutor.RunAsync<int>(script, new OrderContext(), CancellationToken.None));

        Assert.Equal(InvalidScript, info.TypeName);
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    public async Task A_missing_entry_type_is_an_invalid_script()
    {
        var script = TestScripts.Compile<OrderContext, int>("1") with { EntryTypeName = "Nope" };

        var info = await Thrown.CaptureAsync(() => ScriptExecutor.RunAsync<int>(script, new OrderContext(), CancellationToken.None));

        Assert.Equal(InvalidScript, info.TypeName);
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    public async Task A_missing_entry_method_is_an_invalid_script()
    {
        var script = TestScripts.Compile<OrderContext, int>("1") with { EntryMethodName = "Nope" };

        var info = await Thrown.CaptureAsync(() => ScriptExecutor.RunAsync<int>(script, new OrderContext(), CancellationToken.None));

        Assert.Equal(InvalidScript, info.TypeName);
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    public async Task An_entry_method_for_another_result_type_is_an_invalid_script()
    {
        var script = TestScripts.Compile<OrderContext, decimal>("1m");

        var info = await Thrown.CaptureAsync(() => ScriptExecutor.RunAsync<string>(script, new OrderContext(), CancellationToken.None));

        Assert.Equal(InvalidScript, info.TypeName);
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    public async Task Stack_traces_show_script_lines_when_debug_information_was_emitted()
    {
        var script = TestScripts.Compile<OrderContext, int>("var a = 1;\nvar b = 2;\nthrow new InvalidOperationException(\"boom\");", debug: true);

        var info = await Thrown.CaptureAsync(() => ScriptExecutor.RunAsync<int>(script, new OrderContext(), CancellationToken.None));

        Assert.Contains("script.csx:line 3", info.StackTrace, StringComparison.Ordinal);
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    public async Task Stack_traces_do_not_name_the_script_without_debug_information()
    {
        var script = TestScripts.Compile<OrderContext, int>("var a = 1;\nvar b = 2;\nthrow new InvalidOperationException(\"boom\");");

        var info = await Thrown.CaptureAsync(() => ScriptExecutor.RunAsync<int>(script, new OrderContext(), CancellationToken.None));

        Assert.DoesNotContain("script.csx", info.StackTrace, StringComparison.Ordinal);
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    public async Task A_token_that_is_already_cancelled_stops_the_call_before_the_script_runs()
    {
        var ran = false;
        var script = TestScripts.Compile<OrderContext, int>("Log(\"x\");\nreturn 1;");
        var context = new OrderContext { Log = _ => ran = true };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ScriptExecutor.RunAsync<int>(script, context, new CancellationToken(canceled: true)));

        Assert.False(ran);
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    public async Task Cancelling_during_the_run_stops_the_wait_and_unloads_once_the_script_ends()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource();
        var context = new OrderContext
        {
            Gate = () =>
            {
                entered.TrySetResult();
                return release.Task;
            },
        };
        var script = TestScripts.Compile<OrderContext, int>("await Gate();\nreturn 1;");
        using var cancellation = new CancellationTokenSource();

        var call = ScriptExecutor.RunAsync<int>(script, context, cancellation.Token);
        await entered.Task.WaitAsync(SignalTimeout);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        Assert.Equal(1, Memory.LoadedScripts());

        release.SetResult();
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    public async Task Cancelling_stops_the_wait_while_the_script_blocks_synchronously()
    {
        using var gate = new ManualResetEventSlim();
        var script = TestScripts.Compile<OrderContext, int>("Log(\"x\");\nreturn 1;");
        var context = new OrderContext { Log = _ => gate.Wait() };

        // Releases the script if the call never returns, so that a failure cannot hang the test run.
        using var safety = new Timer(_ => gate.Set(), null, SignalTimeout, Timeout.InfiniteTimeSpan);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ScriptExecutor.RunAsync<int>(script, context, cancellation.Token));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"The call returned after {watch.Elapsed}.");
        gate.Set();
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    public async Task Without_a_token_the_script_starts_on_the_callers_thread()
    {
        var scriptThread = 0;
        var script = TestScripts.Compile<OrderContext, int>("Log(\"x\");\nreturn 1;");
        var context = new OrderContext { Log = _ => scriptThread = Environment.CurrentManagedThreadId };

        var callerThread = Environment.CurrentManagedThreadId;
        var result = await ScriptExecutor.RunAsync<int>(script, context, CancellationToken.None);

        Assert.Equal(1, result);
        Assert.Equal(callerThread, scriptThread);
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    public async Task An_abandoned_script_that_faults_later_has_its_exception_observed()
    {
        var fault = new WeakReference?[1];
        var carried = new int[1];
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) =>
        {
            var target = fault[0]?.Target;
            if (target is not null && e.Exception.Flatten().InnerExceptions.Any(inner => ReferenceEquals(inner, target)))
            {
                Interlocked.Increment(ref carried[0]);
            }
        };

        TaskScheduler.UnobservedTaskException += handler;
        try
        {
            await AbandonScriptThatFaultsLaterAsync(fault);

            Assert.True(await Memory.WaitForNoScriptsAsync());
            Memory.Collect();
            Assert.Equal(0, Volatile.Read(ref carried[0]));
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= handler;
        }
    }

    [Fact]
    public async Task A_result_that_holds_script_code_keeps_it_loaded_until_dropped()
    {
        var holder = new object[1];
        await HoldResultAsync(holder);

        Assert.Equal(1, Memory.LoadedScripts());
        Assert.Equal(2, CallHeld(holder, 1));

        holder[0] = null!;
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    public async Task A_held_exception_keeps_the_script_code_loaded_until_dropped()
    {
        var holder = new object[1];
        await HoldExceptionAsync(holder);

        Assert.Equal(1, Memory.LoadedScripts());

        holder[0] = null!;
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_completed_call_does_not_keep_the_script_code_loaded(bool cancellable)
    {
        var holder = new Task[1];
        await HoldCallAsync(holder, cancellable);

        Assert.True(await Memory.WaitForNoScriptsAsync());
        Assert.True(holder[0].IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Runs_one_compiled_script_many_times_in_parallel()
    {
        var script = TestScripts.Compile<OrderContext, decimal>("Order.Total * 2");
        var results = new decimal[200];

        await Parallel.ForEachAsync(
            Enumerable.Range(0, results.Length),
            new ParallelOptions { MaxDegreeOfParallelism = 16 },
            async (i, token) =>
            {
                var context = new OrderContext { Order = new Order { Total = i } };
                results[i] = await ScriptExecutor.RunAsync<decimal>(script, context, i % 2 == 0 ? token : CancellationToken.None);
            });

        Assert.Equal(Enumerable.Range(0, results.Length).Select(i => i * 2m), results);
        Assert.True(await Memory.WaitForNoScriptsAsync(SignalTimeout));
    }

    private static CancellationToken Token(CancellationTokenSource source, bool cancellable) =>
        cancellable ? source.Token : CancellationToken.None;

    // Leaves a script waiting on its gate after the call was cancelled, then faults the gate. Only a weak reference
    // to the exception escapes, so that the test can recognise it without keeping the script code loaded.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task AbandonScriptThatFaultsLaterAsync(WeakReference?[] fault)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource();
        var context = new OrderContext
        {
            Gate = () =>
            {
                entered.TrySetResult();
                return release.Task;
            },
        };
        var script = TestScripts.Compile<OrderContext, int>("await Gate();\nreturn 1;");
        using var cancellation = new CancellationTokenSource();

        var call = ScriptExecutor.RunAsync<int>(script, context, cancellation.Token);
        await entered.Task.WaitAsync(SignalTimeout);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);

        var exception = new InvalidOperationException("abandoned");
        fault[0] = new WeakReference(exception, trackResurrection: true);
        release.SetException(exception);
    }

    // Keeps the script-defined lambda only in holder[0], so the caller decides when the code can go.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task HoldResultAsync(object[] holder)
    {
        var script = TestScripts.Compile<OrderContext, Func<int, int>>("return x => x + 1;");
        holder[0] = await ScriptExecutor.RunAsync<Func<int, int>>(script, new OrderContext(), CancellationToken.None);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CallHeld(object[] holder, int argument) => ((Func<int, int>)holder[0])(argument);

    // Keeps the exception thrown by the script only in holder[0].
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task HoldExceptionAsync(object[] holder)
    {
        var script = TestScripts.Compile<OrderContext, int>("throw new InvalidOperationException(\"boom\");");
        try
        {
            await ScriptExecutor.RunAsync<int>(script, new OrderContext(), CancellationToken.None);
        }
        catch (InvalidOperationException exception)
        {
            holder[0] = exception;
        }
    }

    // Keeps the completed task of a call in holder[0]. The script yields, so the call completes asynchronously.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task HoldCallAsync(Task[] holder, bool cancellable)
    {
        var script = TestScripts.Compile<OrderContext, int>("await Task.Delay(1);\nreturn 1;");
        using var cancellation = new CancellationTokenSource();
        var call = ScriptExecutor.RunAsync<int>(script, new OrderContext(), Token(cancellation, cancellable));
        holder[0] = call;
        Assert.Equal(1, await call);
    }
}
