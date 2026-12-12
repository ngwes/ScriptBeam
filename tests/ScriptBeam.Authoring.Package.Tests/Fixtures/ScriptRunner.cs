using System.Reflection;
using System.Runtime.Loader;

namespace ScriptBeam.Authoring.Package.Tests.Fixtures;

/// <summary>
/// Runs a generated script in the real engine, against a sample context of the shop built by a test solution.
/// </summary>
/// <remarks>
/// The shop and what it depends on are loaded from the output folder of the project of the scripts, into a load
/// context of their own. The engine runs every script in a load context of its own too, which finds the shop through
/// the resolving event of the application domain; runs are taken one at a time, so that the event answers for one
/// shop only. The runtime does not resolve to a collectible assembly that way, so the shop stays loaded, and its
/// files locked on Windows, until the test process ends.
/// </remarks>
public static class ScriptRunner
{
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    /// <summary>Runs a script against <c>Shop.SampleContexts.&lt;sample&gt;()</c>, and returns its result.</summary>
    public static async Task<TResult> RunAsync<TResult>(string binFolder, string script, string sample, ScriptEngineOptions? options = null)
    {
        await OneAtATime.WaitAsync();
        var shop = new ShopLoadContext(binFolder);
        ResolveEventHandler resolve = (_, args) => shop.Find(new AssemblyName(args.Name));
        AppDomain.CurrentDomain.AssemblyResolve += resolve;
        try
        {
            var samples = shop.LoadFromAssemblyName(new AssemblyName("Shop")).GetType("Shop.SampleContexts", throwOnError: true)!;
            var context = samples.GetMethod(sample)!.Invoke(null, null)!;
            var run = typeof(ScriptEngine).GetMethod(nameof(ScriptEngine.RunAsync))!.MakeGenericMethod(context.GetType(), typeof(TResult));
            return await (Task<TResult>)run.Invoke(new ScriptEngine(options), [script, context, null, CancellationToken.None])!;
        }
        finally
        {
            AppDomain.CurrentDomain.AssemblyResolve -= resolve;
            OneAtATime.Release();
        }
    }

    private sealed class ShopLoadContext(string folder) : AssemblyLoadContext("Shop", isCollectible: false)
    {
        public Assembly? Find(AssemblyName name) => Load(name);

        protected override Assembly? Load(AssemblyName name)
        {
            if (Assemblies.FirstOrDefault(loaded => loaded.GetName().Name == name.Name) is { } existing)
            {
                return existing;
            }

            var path = Path.Combine(folder, name.Name + ".dll");
            return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
        }
    }
}
