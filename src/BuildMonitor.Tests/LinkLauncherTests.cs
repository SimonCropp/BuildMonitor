public class LinkLauncherTests
{
    /// <summary>
    /// Most links come from a CI server, and the desktop opens whatever it is handed the way a
    /// double click would, so a server that reported a file, a share or a scheme some program
    /// answers had a click on its row run that.
    /// </summary>
    [Test]
    [Arguments("https://ci.example.com/job/x/3/", true)]
    [Arguments("http://ci.example.com/job/x/3/", true)]
    [Arguments("HTTPS://ci.example.com/", true)]
    [Arguments("x-github-client://openRepo/https://github.com/SimonCropp/BuildMonitor", true)]
    [Arguments("file:///C:/Windows/System32/calc.exe", false)]
    [Arguments(@"C:\Windows\System32\calc.exe", false)]
    [Arguments(@"\\server\share\setup.exe", false)]
    [Arguments("javascript:alert(1)", false)]
    [Arguments("ms-settings:privacy", false)]
    [Arguments("job/x/3/", false)]
    [Arguments("", false)]
    public async Task OpensOnlyWebAddresses(string url, bool opens) =>
        await Assert.That(LinkLauncher.Opens(url)).IsEqualTo(opens);
}
