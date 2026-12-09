/// <summary>
/// Logs an exception nothing caught before the runtime ends the process. The heads' Main catches
/// only what escapes the loop's own thread, so one thrown on a thread pool or timer thread ended
/// the tray with nothing in the log: its last line was an ordinary poll and the next a fresh
/// start, and nothing said why it had gone. Flushed here, since the runtime runs no finally blocks
/// on its way out and the exit path's <see cref="Log.CloseAndFlush"/> is never reached.
/// </summary>
static class CrashLog
{
    public static void Register()
    {
        AppDomain.CurrentDomain.UnhandledException += OnUnhandled;
        TaskScheduler.UnobservedTaskException += OnUnobserved;
    }

    static void OnUnhandled(object? sender, UnhandledExceptionEventArgs args)
    {
        if (args.ExceptionObject is Exception exception)
        {
            Log.Fatal(exception, "Unhandled exception. Terminating: {Terminating}", args.IsTerminating);
        }
        else
        {
            Log.Fatal("Unhandled non-exception object {Object}. Terminating: {Terminating}", args.ExceptionObject, args.IsTerminating);
        }

        if (args.IsTerminating)
        {
            Log.CloseAndFlush();
        }
    }

    /// <summary>
    /// Not fatal: the runtime ignores these. Logged since a task faulting with nobody awaiting it
    /// is otherwise lost without a trace, and is the likeliest place for a poll to stop quietly.
    /// </summary>
    static void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs args) =>
        Log.Error(args.Exception, "Unobserved task exception");
}
