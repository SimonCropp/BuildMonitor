public class ActionFailureTests
{
    [Test]
    public async Task RefusedNamesThePermission()
    {
        var message = ActionFailure.Describe(ProviderDescriptors.AzureDevOps, "Retrying TheProject e2e", new AuthException("403 Forbidden", HttpStatusCode.Forbidden));
        await Assert.That(message).IsEqualTo("Retrying TheProject e2e failed: the connection can watch builds but not change them. Azure DevOps needs Build (Read & execute)");
    }

    /// <summary>
    /// A 401 is the credential refused, which a refresh did not mend, rather than a permission the
    /// credential lacks: worded as that, an expired sign in sent the user to the service's settings.
    /// </summary>
    [Test]
    public async Task UnauthorizedSaysToSignInAgain()
    {
        var message = ActionFailure.Describe(ProviderDescriptors.GitHub, "Retrying Verify build", new AuthException("401 Unauthorized"));
        await Assert.That(message).IsEqualTo("Retrying Verify build failed: 401 Unauthorized. GitHub Actions did not accept the connection's sign in, which may have expired: sign in again, or enter a new token");
    }

    [Test]
    public async Task RunNextUnauthorizedSaysToSignInAgain()
    {
        var message = ActionFailure.DescribeRunNext(ProviderDescriptors.AzureDevOps, "Moving TheProject e2e to the front of the queue", new AuthException("401 Unauthorized"));
        await Assert.That(message).IsEqualTo("Moving TheProject e2e to the front of the queue failed: 401 Unauthorized. Azure DevOps did not accept the connection's sign in, which may have expired: sign in again, or enter a new token");
    }

    [Test]
    public async Task RunNextRefusedNamesTheQueuePermission()
    {
        var message = ActionFailure.DescribeRunNext(ProviderDescriptors.AzureDevOps, "Moving TheProject e2e to the front of the queue", new AuthException("403 Forbidden", HttpStatusCode.Forbidden));
        await Assert.That(message).IsEqualTo("Moving TheProject e2e to the front of the queue failed: Azure DevOps needs the Manage build queue permission on the pipeline");
    }

    [Test]
    public async Task RunNextWithoutAQueuePermission()
    {
        var message = ActionFailure.DescribeRunNext(ProviderDescriptors.TeamCity, "Moving deploy to the front of the queue", new AuthException("403 Forbidden", HttpStatusCode.Forbidden));
        await Assert.That(message).IsEqualTo("Moving deploy to the front of the queue failed: 403 Forbidden. The connection may not be allowed to change builds");
    }

    [Test]
    public async Task RefusedWithoutADocumentedPermission()
    {
        var message = ActionFailure.Describe(ProviderDescriptors.Jenkins, "Cancelling deploy", new AuthException("403 Forbidden", HttpStatusCode.Forbidden));
        await Assert.That(message).IsEqualTo("Cancelling deploy failed: 403 Forbidden. The connection may not be allowed to change builds");
    }

    [Test]
    public async Task OtherFailuresKeepTheirMessage()
    {
        var message = ActionFailure.Describe(ProviderDescriptors.AzureDevOps, "Retrying TheProject e2e", new HttpRequestException("500 Internal Server Error"));
        await Assert.That(message).IsEqualTo("Retrying TheProject e2e failed: 500 Internal Server Error");
    }

    [Test]
    public async Task UnknownConnectionKeepsTheMessage()
    {
        var message = ActionFailure.Describe(Fixtures.WithBuilds(), "missing", "Retrying TheProject e2e", new AuthException("401 Unauthorized"));
        await Assert.That(message).IsEqualTo("Retrying TheProject e2e failed: 401 Unauthorized");
    }
}
