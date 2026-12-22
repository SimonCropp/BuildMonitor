/// <summary>
/// The tray could not be asked, or did not answer as this user's tray. One type for all of them, so
/// every caller that falls back when there is no tray does so here too; <see cref="Fault"/> says
/// which, for a caller that answers each differently, and the message says it for a reader.
/// </summary>
sealed class TrayUnreachableException(TrayFault fault, string message, Exception? inner) :
    Exception(message, inner)
{
    public TrayUnreachableException(int port, Exception inner) :
        this(TrayFault.NotListening, $"No BuildMonitor tray is listening on port {port}", inner)
    {
    }

    public TrayFault Fault { get; } = fault;
}
