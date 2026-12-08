using System.Diagnostics;
using System.Runtime.Loader;
using ScriptBeam.Internal;

namespace ScriptBeam.Tests.Fixtures;

// Measures loaded script code. A load context leaves AssemblyLoadContext.All as soon as Unload() is called,
// while the process keeps listing its assemblies until they are really collected: count assemblies, not contexts.
internal static class Memory
{
    public static void Collect()
    {
        for (var i = 0; i < 10; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    public static int LoadedScripts()
    {
        Collect();
        return AppDomain.CurrentDomain.GetAssemblies()
            .Count(assembly => assembly.GetName().Name?.StartsWith(ScriptCompiler.AssemblyNamePrefix, StringComparison.Ordinal) == true);
    }

    public static async Task<bool> WaitForNoScriptsAsync(TimeSpan? timeout = null)
    {
        var limit = timeout ?? TimeSpan.FromSeconds(5);
        var started = Stopwatch.StartNew();
        while (true)
        {
            if (LoadedScripts() == 0)
            {
                return true;
            }

            if (started.Elapsed >= limit)
            {
                return false;
            }

            await Task.Delay(50);
        }
    }

    public static int TotalContexts()
    {
        Collect();
        return AssemblyLoadContext.All.Count();
    }
}
