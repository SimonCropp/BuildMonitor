public class ActionRefusedTests
{
    [Test]
    [Arguments(HttpStatusCode.Conflict, true)]
    [Arguments(HttpStatusCode.UnprocessableEntity, true)]
    [Arguments(HttpStatusCode.NotFound, true)]
    [Arguments(HttpStatusCode.Unauthorized, false)]
    [Arguments(HttpStatusCode.TooManyRequests, false)]
    [Arguments(HttpStatusCode.BadGateway, false)]
    public async Task Http(HttpStatusCode status, bool refused) =>
        await Assert.That(RealActions.Refused(new HttpRequestException("x", null, status))).IsEqualTo(refused);

    [Test]
    [Arguments(HttpStatusCode.Forbidden, true)]
    [Arguments(HttpStatusCode.Unauthorized, false)]
    public async Task Auth(HttpStatusCode status, bool refused) =>
        await Assert.That(RealActions.Refused(new AuthException("x", status))).IsEqualTo(refused);

    [Test]
    public async Task NoAnswer()
    {
        await Assert.That(RealActions.Refused(new HttpRequestException("No such host is known."))).IsFalse();
        await Assert.That(RealActions.Refused(new TaskCanceledException())).IsFalse();
    }
}
