public class OwnOriginTests
{
    static readonly Uri connection = new("https://jenkins.example.com/");

    /// <summary>
    /// Jenkins writes the URLs it reports from its configured root URL, which behind a proxy is
    /// often not the address the user connects through.
    /// </summary>
    [Test]
    [Arguments("http://localhost:8080/job/app/", "https://jenkins.example.com/job/app/")]
    [Arguments("http://jenkins.example.com/job/app/", "https://jenkins.example.com/job/app/")]
    [Arguments("https://jenkins.example.com:8443/job/app/", "https://jenkins.example.com/job/app/")]
    [Arguments("https://jenkins.example.com/job/app/", "https://jenkins.example.com/job/app/")]
    [Arguments("job/app/", "job/app/")]
    [Arguments("http://localhost:8080", "https://jenkins.example.com/")]
    [Arguments("http://localhost:8080?x=1", "https://jenkins.example.com/?x=1")]
    [Arguments("http://user@localhost:8080/job/app/", "https://jenkins.example.com/job/app/")]
    public async Task MovesOntoTheConnectionsOrigin([Uri] string reported, string expected) =>
        await Assert.That(OwnOrigin.Rebase(connection, reported)).IsEqualTo(expected);

    /// <summary>
    /// A multibranch branch with a slash in its name is escaped twice in its job's URL, and a URL
    /// parsed and written out again could unescape it once.
    /// </summary>
    [Test]
    public async Task KeepsThePathAsTheServerWroteIt() =>
        await Assert.That(OwnOrigin.Rebase(connection, "http://localhost:8080/job/app/job/feature%252Fx/"))
            .IsEqualTo("https://jenkins.example.com/job/app/job/feature%252Fx/");

    [Test]
    public async Task KeepsTheConnectionsPort() =>
        await Assert.That(OwnOrigin.Rebase(new("http://127.0.0.1:9090/go/api/"), "https://gocd.internal/go/files/web/1/a.zip"))
            .IsEqualTo("http://127.0.0.1:9090/go/files/web/1/a.zip");
}
