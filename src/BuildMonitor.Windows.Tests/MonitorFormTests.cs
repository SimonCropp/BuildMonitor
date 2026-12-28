#if DEBUG
/// <summary>
/// The WinForms head drawing each canonical state. These are the pictures the docs show.
/// </summary>
[TUnit.Core.Executors.STAThreadExecutor]
[NotInParallel(Painting.Key)]
public class MonitorFormTests
{
    [Test]
    public Task Builds() =>
        Capture(Fixtures.WithBuilds());

    // What the readme shows: running builds, a failure, a closed group and the filter box in use.
    [Test]
    public Task Searched() =>
        Capture(MonitorSession.Search(Fixtures.WithTwoFailures(), "main"));

    [Test]
    public Task Empty() =>
        Capture(Fixtures.Empty());

    // A pipeline's own row on its main, green at the bottom, and its pull requests that are running,
    // queued or failed on rows of their own among the others. What the docs show for other branches.
    [Test]
    public Task Lanes() =>
        Capture(Fixtures.WithLanes());

    [Test]
    public Task Groups() =>
        Capture(Fixtures.WithTwoFailures());

    // A pull request's push whose every check passed, on one green row among the recent passes,
    // its count a link and its pull request's button beside it.
    [Test]
    public Task PassedPush() =>
        Capture(Fixtures.WithPassedPullRequestPush());

    // A prefix group, open: it names no one repository, so its row has no mark to lead with and
    // its members name the repositories they came from.
    [Test]
    public Task PrefixGroup() =>
        Capture(MonitorSession.ToggleGroup(Fixtures.WithPrefixGroup(), Fixtures.VerifyPassing));

    // An Octopus project group, open. Octopus reports no repository, so neither the group's row nor
    // its members carry a mark before the name; the project each deployed is the name itself.
    [Test]
    public Task ProjectGroup() =>
        Capture(MonitorSession.ToggleGroup(Fixtures.WithProjectGroup(), Fixtures.StorefrontPassing));

    // The rows of the repositories found under the code directory, whose chip is a folder rather
    // than a word. The only baseline that shows it drawn.
    [Test]
    public Task LocalRepos() =>
        Capture(Fixtures.WithLocalRepos());

    [Test]
    public Task NeedsAuth() =>
        Capture(Fixtures.NeedsAuth());

    [Test]
    public Task Connections() =>
        Capture(Fixtures.Connections());

    [Test]
    public Task Options() =>
        Capture(Fixtures.Options());

    [Test]
    public Task Filters() =>
        Capture(Fixtures.Filters());

    [Test]
    public Task ConnectionNew() =>
        Capture(Fixtures.ConnectionNew());

    [Test]
    public Task ConnectionEdit() =>
        Capture(Fixtures.ConnectionEdit());

    [Test]
    public Task SignInDevice() =>
        Capture(Fixtures.SignInDevice());

    // Every line about the MCP servers shares an id, which left all but the last of them blank.
    [Test]
    public Task Update() =>
        Capture(Fixtures.Update());

    [Test]
    public Task BuildsLight() =>
        Capture(Fixtures.WithBuilds(), Theme.Light);

    // Too narrow for the bar, which gives way before the chips or the names.
    [Test]
    public Task Narrow() =>
        Capture(Fixtures.WithBuilds(), width: 760);

    // Pull requests watched in a window too narrow for both lists: the builds behind their tab,
    // the pull requests' beside it marked for the reviews waiting.
    [Test]
    public Task BuildsTab() =>
        Capture(PullRequestFixtures.WithPullRequests());

    // The pull requests' tab: the two sections, each row's checks, review mark and age, and the
    // folder chip on the one checked out under the code directory.
    [Test]
    public Task PullRequests() =>
        Capture(PullRequestFixtures.OnPullRequests(Fixtures.WithLocalRepos()));

    // The tabs on the light theme, whose header and list are all but one grey, so the shown tab's
    // edge is most of what says it is a tab.
    [Test]
    public Task PullRequestsLight() =>
        Capture(PullRequestFixtures.OnPullRequests(Fixtures.WithLocalRepos()), Theme.Light);

    // The code scanning section under the pull requests: a severe alert's square red and the rest
    // grey, the severity in words, and the folder chip on the one checked out.
    [Test]
    public Task CodeAlerts() =>
        Capture(CodeAlertFixtures.OnPullRequests(Fixtures.WithLocalRepos()));

    // Wide enough for both lists side by side, each tab over its own.
    [Test]
    public Task Split() =>
        Capture(PullRequestFixtures.Split(), width: 1600);

    // No page disables a form button yet, so the field is disabled here: WinForms draws a disabled
    // flat button's label near black on the dark chip, and nothing else would show that returning.
    [Test]
    public Task DisabledFormButton() =>
        Capture(Fixtures.Filters(), adjust: DisableButtons);

    static Screen DisableButtons(Screen screen) =>
        screen with
        {
            Form = screen.Form! with
            {
                Fields = [.. screen.Form.Fields.Select(Disable)]
            }
        };

    static Field Disable(Field field)
    {
        if (field.Kind == FieldKind.Button)
        {
            return field with { Enabled = false };
        }

        return field;
    }

    // Pinned rather than System, so a capture does not depend on the theme of whoever ran it.
    static async Task Capture(SessionState state, Theme theme = Theme.Dark, int width = 1000, Func<Screen, Screen>? adjust = null)
    {
        state = state
            with
            {
                Settings = state.Settings
                    with
                    {
                        Theme = theme
                    }
            };
        using var form = new MonitorForm(ScreenBuilder.Title, width, 640);
        // Shown, off screen: a drop down list only paints its text once it has a handle and has
        // been laid out, and DrawToBitmap of a form that was never shown leaves it blank.
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new(-20000, -20000);
        form.Show();
        var screen = ScreenBuilder.Build(state, Fixtures.Now);
        if (adjust is not null)
        {
            screen = adjust(screen);
        }

        form.Apply(screen);
        Application.DoEvents();
        await Verify(form);
    }
}
#endif
