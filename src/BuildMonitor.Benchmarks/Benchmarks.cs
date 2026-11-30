using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.Emit;

/// <summary>
/// The entry point. Not named Program, which the Windows head this references has already.
/// </summary>
static class Benchmarks
{
    /// <summary>
    /// In process, so a run needs no project generated and built beside this one. MTA, though some
    /// draw Windows Forms controls: each benchmark gets a thread of its own, which is MTA whatever
    /// this one is, while this one waits for it without pumping. STA, it owned the COM objects
    /// BenchmarkDotNet makes between classes, the finalizer could not release them, and the next
    /// benchmark to wait for the finalizer waited until the run was abandoned.
    /// </summary>
    [MTAThread]
    static void Main(string[] args)
    {
        // As the head sets itself up, or the native scroll bar timed is the unthemed one
        TrayApp.ConfigureUnscaled();
        BenchmarkSwitcher
            .FromAssembly(typeof(Benchmarks).Assembly)
            .Run(args, DefaultConfig.Instance.AddJob(Job.Default.WithToolchain(InProcessEmitToolchain.Instance).AsDefault()));
    }
}
