/// <summary>
/// How the head is started, short of starting one: what it is handed and how its path reaches the
/// shell.
/// </summary>
public class HeadLauncherTests
{
    /// <summary>
    /// The head is handed no handle of the launcher's and the null device for its standard ones, so
    /// a tray the MCP server started does not hold the client's pipes open after the server exits.
    /// Started for real, so a combination Windows refused would fail here rather than at a user's
    /// first click.
    /// </summary>
    [Test]
    [RunOn(TUnit.Core.Enums.OS.Windows)]
    public async Task OnWindowsTheHeadInheritsNothing()
    {
        var shell = Environment.GetEnvironmentVariable("ComSpec")!;
        using var nothing = File.OpenNullHandle();
        var info = HeadLauncher.WindowsStart(shell, "shim", hidden: false, nothing);
        await Assert.That(info.InheritedHandles).IsEmpty();
        await Assert.That(info.StandardInputHandle).IsSameReferenceAs(nothing);
        await Assert.That(info.StandardOutputHandle).IsSameReferenceAs(nothing);
        await Assert.That(info.StandardErrorHandle).IsSameReferenceAs(nothing);

        info.ArgumentList.Add("/c");
        info.ArgumentList.Add("exit 3");
        using var process = Process.Start(info)!;
        await process.WaitForExitAsync();
        await Assert.That(process.ExitCode).IsEqualTo(3);
    }

    /// <summary>
    /// The head's path goes to the shell as an argument, never as script text, so a path the shell
    /// would read as syntax cannot end the quoting.
    /// </summary>
    [Test]
    public async Task OnUnixTheHeadsPathIsNeverScript()
    {
        var head = "/home/o\"brien/$(touch pwned)/`id`/BuildMonitor.Tray";
        var info = HeadLauncher.UnixStart(head, hidden: true);
        await Assert.That(info.ArgumentList).IsEquivalentTo(["-c", "nohup \"$0\" \"$@\" </dev/null >/dev/null 2>&1 &", head, MonitorProgram.HiddenArgument]);
    }

    [Test]
    public async Task OnUnixAShownHeadHasNoArguments()
    {
        var info = HeadLauncher.UnixStart("/opt/BuildMonitor.Tray", hidden: false);
        await Assert.That(info.ArgumentList.Count).IsEqualTo(3);
    }

    /// <summary>
    /// Something other than this user's tray holds the port, answering as a tray would but without
    /// the signature. A head started now could not take the port, so none is started, and the
    /// launcher says why at once rather than after its fifteen second wait.
    /// </summary>
    [Test]
    public async Task APortHeldByAnotherIsReportedWithoutStartingAHead()
    {
        using var squatter = new TcpListener(IPAddress.Loopback, 0);
        squatter.Start();
        var port = ((IPEndPoint) squatter.LocalEndpoint).Port;
        using var cancel = new CancelSource();
        var answering = Task.Run(async () =>
        {
            while (!cancel.IsCancellationRequested)
            {
                using var accepted = await squatter.AcceptTcpClientAsync(cancel.Token);
                await using var stream = accepted.GetStream();
                await LocalServer.ReadMessage(stream, cancel.Token);
                await stream.WriteAsync(Response.Success("TheVersion").Build(), cancel.Token);
            }
        }, cancel.Token);
        var watch = Stopwatch.StartNew();
        var exit = await HeadLauncher.StartOrShow(port, show: false, Cancel.None);
        await Assert.That(exit).IsEqualTo(2);
        await Assert.That(watch.Elapsed).IsLessThan(TimeSpan.FromSeconds(5));
        await cancel.CancelAsync();
        try
        {
            await answering;
        }
        catch (OperationCanceledException)
        {
        }
    }
}
