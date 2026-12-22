using Microsoft.Win32.SafeHandles;

/// <summary>
/// Starts the tray head detached from this process, and waits until it answers on its port.
/// </summary>
static class HeadLauncher
{
    static readonly TimeSpan startTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Shows the running tray, or starts one. Returns an exit code.
    /// </summary>
    public static async Task<int> StartOrShow(int port, bool show, Cancel cancel)
    {
        var client = new ProtocolClient(port);
        var fault = await Ping(client, cancel);
        if (fault is {Fault: TrayFault.Unproven})
        {
            // Once more, for a tray caught between binding the port and writing its key.
            await Task.Delay(250, cancel);
            fault = await Ping(client, cancel);
        }

        // Whatever holds the port is not this user's tray, so a head started now could not take the
        // port either. Started anyway, it left at once, and the wait for it ran its fifteen seconds
        // to say only that nothing had answered.
        if (fault is {Fault: TrayFault.Unproven})
        {
            await Console.Error.WriteLineAsync(fault.Message, cancel);
            return 2;
        }

        if (fault is null &&
            (!show || await Show(client, cancel)))
        {
            return 0;
        }

        // A tray started only so that something can be asked of it opens no window: show says
        // whether a window was wanted, and it has to reach the head or the head falls back to
        // ShowWindowAtStart and takes the screen for a question the user did not ask on screen.
        if (await Start(port, cancel, hidden: !show))
        {
            return 0;
        }

        return 2;
    }

    /// <summary>
    /// Asks the running tray for its window, false where it has gone since it answered the ping, as
    /// a tray quitting has, which then has a new one started. The refusal was thrown out of the
    /// launcher, so the click on a Start menu entry or a desktop shortcut that came a moment after a
    /// quit ended in an unhandled exception and no window.
    /// </summary>
    static async Task<bool> Show(ProtocolClient client, Cancel cancel)
    {
        try
        {
            await client.Send(new(Verb.Show), cancel);
            return true;
        }
        catch (TrayUnreachableException exception) when (!cancel.IsCancellationRequested)
        {
            if (exception.Fault == TrayFault.NotListening)
            {
                await Console.Error.WriteLineAsync($"{exception.Message} any more, so starting one", cancel);
                return false;
            }

            await Console.Error.WriteLineAsync($"{exception.Message} Starting one.", cancel);
            return false;
        }
    }

    /// <summary>
    /// Null where this user's tray answered, otherwise why it did not.
    /// </summary>
    static async Task<TrayUnreachableException?> Ping(ProtocolClient client, Cancel cancel)
    {
        try
        {
            await client.Send(new(Verb.Ping), cancel);
            return null;
        }
        catch (TrayUnreachableException exception)
        {
            return exception;
        }
    }

    public static async Task<bool> Start(int port, Cancel cancel, bool hidden = false)
    {
        var head = HeadLocator.Find();
        if (head is null)
        {
            await Console.Error.WriteLineAsync($"No BuildMonitor head for {RuntimeInformation.RuntimeIdentifier} under {AppContext.BaseDirectory}", cancel);
            return false;
        }

        Launch(head, hidden);
        var client = new ProtocolClient(port);
        var deadline = DateTime.UtcNow + startTimeout;
        TrayUnreachableException? fault = null;
        while (DateTime.UtcNow < deadline)
        {
            fault = await Ping(client, cancel);
            if (fault is null)
            {
                return true;
            }

            await Task.Delay(200, cancel);
        }

        // Unproven to the last is the port held by something else. The head started here would
        // have answered so only in the moment between binding the port and writing its key.
        if (fault is {Fault: TrayFault.Unproven})
        {
            await Console.Error.WriteLineAsync(fault.Message, cancel);
            return false;
        }

        await Console.Error.WriteLineAsync($"The tray did not answer on port {port} within {startTimeout.TotalSeconds} seconds", cancel);
        return false;
    }

    static void Launch(string head, bool hidden)
    {
        if (OperatingSystem.IsWindows())
        {
            var shim = ShimPath.Resolve(head);
            var started = HeadCopy.Prepare(head, AppPaths.Head);
            using var nothing = File.OpenNullHandle();
            using var process = Process.Start(WindowsStart(started, shim, hidden, nothing));
            return;
        }

        using var shell = Process.Start(UnixStart(head, hidden));
        shell?.WaitForExit(5000);
    }

    /// <summary>
    /// The head as Windows starts it: inheriting no handle of this process's, and with the null
    /// device for its standard ones. Left to the defaults it took this process's standard handles,
    /// and every other one marked inheritable, for as long as it ran, and started by the MCP server
    /// those are the client's pipes. The tray then held the server's stdout open after the server
    /// had exited, so a client waiting for the pipe to close waited on the tray, and anything the
    /// head wrote to its own stdout went into the client's protocol stream.
    /// </summary>
    public static ProcessStartInfo WindowsStart(string started, string shim, bool hidden, SafeFileHandle nothing)
    {
        var info = new ProcessStartInfo(started)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(started),
            InheritedHandles = [],
            StandardInputHandle = nothing,
            StandardOutputHandle = nothing,
            StandardErrorHandle = nothing,
            Environment =
            {
                [ShimPath.Variable] = shim
            }
        };
        if (hidden)
        {
            info.ArgumentList.Add(MonitorProgram.HiddenArgument);
        }

        return info;
    }

    /// <summary>
    /// The head as a shell starts it on macOS and Linux: nohup and the redirects detach it from the
    /// shell, which exits at once, and its stdin is the null device, so it holds no pipe of an MCP
    /// client's either. The head's path is the script's <c>$0</c>, not text spliced into it: spliced,
    /// a path with a quote, a dollar or a backtick in it, which a home directory's name can hold,
    /// ended the quoting and ran the rest as shell, or started nothing.
    /// </summary>
    public static ProcessStartInfo UnixStart(string head, bool hidden)
    {
        var info = new ProcessStartInfo("/bin/sh")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        info.ArgumentList.Add("-c");
        info.ArgumentList.Add("nohup \"$0\" \"$@\" </dev/null >/dev/null 2>&1 &");
        info.ArgumentList.Add(head);
        if (hidden)
        {
            info.ArgumentList.Add(MonitorProgram.HiddenArgument);
        }

        return info;
    }
}
