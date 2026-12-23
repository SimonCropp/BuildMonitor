/// <summary>
/// Asks logind for this session's LockedHint over the system bus. GNOME and KDE set it from their
/// lock screens; a locker that does not leaves it false, and polling carries on as though nobody
/// had locked anything. A process outside any login session, as one a user service started, has no
/// "auto" session to ask about, and <see cref="LockWatcher"/> logs that once and asks less often.
/// </summary>
sealed class LoginSessionLock : ISessionLock
{
    DBusConnection? connection;

    public async ValueTask<bool?> IsLocked(Cancel cancel)
    {
        if (DBusAddress.System is not { } address)
        {
            return null;
        }

        try
        {
            if (connection is null)
            {
                connection = new(address);
                // Neither call takes a token, so a bus that never answers is waited on only until
                // the tray stops, rather than holding its exit.
                await connection.ConnectAsync().AsTask().WaitAsync(cancel);
            }

            var writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader("org.freedesktop.login1", "/org/freedesktop/login1/session/auto", "org.freedesktop.DBus.Properties", "Get", "ss");
            writer.WriteString("org.freedesktop.login1.Session");
            writer.WriteString("LockedHint");
            var message = writer.CreateMessage();
            writer.Dispose();
            return await connection.CallMethodAsync(message, ReadLocked).WaitAsync(cancel);
        }
        // Made afresh on the next look, in case the bus restarted, unless an answer came back: an
        // error reply, such as there being no session for this process, or a reply that did not
        // read as expected, came over a connection that works. When it was dropped for those too, a
        // desktop with no session to ask about paid a connect, an authentication and a Hello on
        // every look, and sent two NameOwnerChanged broadcasts to everything on the bus.
        catch (Exception exception) when (exception is not DBusMessageException)
        {
            connection?.Dispose();
            connection = null;
            throw;
        }
    }

    static bool? ReadLocked(Tmds.DBus.Protocol.Message message, object? state) =>
        message.GetBodyReader().ReadVariantValue().GetBool();
}
