/// <summary>
/// The status line cuts a path off where the window ends, and the end is the part that says which
/// build it is. A path shortened wrongly would lead somewhere else.
/// </summary>
public class ShortPathTests
{
    const string localAppData = @"C:\Users\Sam\AppData\Local";

    [Test]
    [Arguments(@"C:\Users\Sam\AppData\Local\BuildMonitor\artifacts\Lode-295", @"%LocalAppData%\BuildMonitor\artifacts\Lode-295")]
    [Arguments(@"c:\users\sam\appdata\local\BuildMonitor", @"%LocalAppData%\BuildMonitor")]
    [Arguments(@"D:\BuildMonitor\artifacts\Lode-295", @"D:\BuildMonitor\artifacts\Lode-295")]
    [Arguments(@"C:\Users\Sam\AppData\LocalLow\BuildMonitor", @"C:\Users\Sam\AppData\LocalLow\BuildMonitor")]
    [Arguments(@"C:\Users\Sam\AppData\Roaming\BuildMonitor", @"C:\Users\Sam\AppData\Roaming\BuildMonitor")]
    public async Task OnlyWhatIsInLocalAppDataIsShortened(string path, string expected) =>
        await Assert.That(ShortPath.Of(path, localAppData)).IsEqualTo(expected);

    [Test]
    public async Task ATrailingSlashOnTheVariableIsKeptOnce() =>
        await Assert.That(ShortPath.Of($@"{localAppData}\BuildMonitor", $@"{localAppData}\")).IsEqualTo(@"%LocalAppData%\BuildMonitor");

    [Test]
    [Arguments(null)]
    [Arguments("")]
    public async Task WithoutTheVariableThePathIsWhole(string? variable) =>
        await Assert.That(ShortPath.Of($@"{localAppData}\BuildMonitor", variable)).IsEqualTo($@"{localAppData}\BuildMonitor");
}
