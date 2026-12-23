/// <summary>
/// What was said on an Azure DevOps pull request, from the listing of its threads, which holds the
/// entries Azure DevOps writes itself beside them.
/// </summary>
public class AzureDevOpsPullRequestCommentsTests
{
    const string organization = "https://dev.azure.com/contoso";

    static PullRequest PullRequest(string repoUrl = $"{organization}/Web%20Site/_git/Web") =>
        PullRequestFixtures.Make(20, repo: "Web Site/Web", connectionId: "azure-devops") with
        {
            RepoUrl = repoUrl,
            Url = $"{repoUrl}/pullrequest/20"
        };

    static Task<PullRequestComments> Fetch(FakeHttpHandler handler, PullRequest pullRequest) =>
        ProviderTestHelpers.Provider("azure-devops").FetchComments(
            ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso")),
            pullRequest,
            Cancel.None);

    /// <summary>
    /// A person's comments, and a bot's that did not say what kind it was, without the push and the
    /// vote Azure DevOps wrote itself, a comment since deleted, or a thread since deleted. Settled
    /// any way at all is resolved, and a status it does not know is no answer. A comment on a line
    /// the change removes has only a line of the base.
    /// </summary>
    [Test]
    public async Task FetchesWhatPeopleSaid()
    {
        var handler = new FakeHttpHandler().Get(
            $"{organization}/Web Site/_apis/git/repositories/Web/pullRequests/20/threads?api-version=7.1",
            """
            {"count":9,"value":[
              {"id":1,"publishedDate":"2026-01-01T07:00:00Z","threadContext":null,"properties":{"CodeReviewThreadType":{"$type":"System.String","$value":"RefUpdate"}},"comments":[{"id":1,"author":{"displayName":"Microsoft.VisualStudio.Services.TFS"},"content":"The reference refs/heads/pr-pane was updated.","publishedDate":"2026-01-01T07:00:00Z","commentType":"system"}],"isDeleted":false},
              {"id":2,"status":"active","threadContext":null,"comments":[{"id":1,"author":{"displayName":"Jane Doe"},"content":"This new feature looks good!","publishedDate":"2026-01-01T08:00:00Z","commentType":"text"}],"isDeleted":false},
              {"id":3,"status":"active","threadContext":{"filePath":"/src/new_feature.cpp","rightFileStart":{"line":5,"offset":1},"rightFileEnd":{"line":5,"offset":13}},"comments":[
                {"id":1,"author":{"displayName":"Jane Doe"},"content":"Should we add a comment about what this value means?","publishedDate":"2026-01-01T08:10:00Z","commentType":"text"},
                {"id":2,"author":{"displayName":"Jane Doe"},"publishedDate":"2026-01-01T08:11:00Z","isDeleted":true,"commentType":"text"},
                {"id":3,"author":{"displayName":"Simon"},"content":"Yes, will do","publishedDate":"2026-01-01T08:20:00Z","commentType":"text"}
              ],"isDeleted":false},
              {"id":4,"status":"fixed","threadContext":{"filePath":"/src/a.cpp","rightFileStart":{"line":9,"offset":1}},"comments":[{"id":1,"author":{"displayName":"Jane Doe"},"content":"Typo","publishedDate":"2026-01-01T08:12:00Z","commentType":"text"}],"isDeleted":false},
              {"id":5,"status":"wontFix","threadContext":{"filePath":"/src/b.cpp"},"comments":[{"id":1,"author":{"displayName":"Jane Doe"},"content":"Split this file?","publishedDate":"2026-01-01T08:13:00Z","commentType":"text"}],"isDeleted":false},
              {"id":6,"status":"pending","threadContext":{"filePath":"/src/old.cpp","leftFileStart":{"line":30,"offset":1}},"comments":[{"id":1,"author":{"displayName":"Jane Doe"},"content":"Why remove this?","publishedDate":"2026-01-01T08:14:00Z","commentType":"text"}],"isDeleted":false},
              {"id":7,"status":"unknown","threadContext":null,"comments":[{"id":1,"author":{"displayName":"Coverage"},"content":"81%","publishedDate":"2026-01-01T08:15:00Z","commentType":"unknown"}],"isDeleted":false},
              {"id":8,"status":"active","threadContext":null,"comments":[{"id":1,"author":{"displayName":"Jane Doe"},"publishedDate":"2026-01-01T08:16:00Z","isDeleted":true,"commentType":"text"}],"isDeleted":true},
              {"id":9,"threadContext":null,"properties":{"CodeReviewThreadType":{"$type":"System.String","$value":"VoteUpdate"}},"comments":[{"id":1,"author":{"displayName":"Jane Doe"},"content":"Jane Doe voted 10","publishedDate":"2026-01-01T08:30:00Z","commentType":"system"}],"isDeleted":false}
            ]}
            """);
        await Verify(await Fetch(handler, PullRequest()));
    }

    [Test]
    public async Task ARepositoryOfAnotherOrganizationIsNotAsked()
    {
        var handler = new FakeHttpHandler();
        await Assert.That(async () => await Fetch(handler, PullRequest("https://dev.azure.com/other/Web/_git/Web"))).Throws<InvalidOperationException>();
        await Assert.That(handler.Requests).IsEmpty();
    }
}
