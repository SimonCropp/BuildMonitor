/// <summary>
/// A triage from the click to the tray. The prompt only reaches the clipboard once the download is
/// done, so the row shows it is still going, the footer keeps saying so, and the tray speaks only
/// once the prompt is really there: whoever clicked has usually gone to another window to paste.
/// </summary>
public class TriageTests
{
    [Test]
    public async Task TheChipIsBusyWhileItCollects()
    {
        var state = Fixtures.Triaging();
        var chip = Chip(state);
        await Assert.That(chip.Icon).IsEqualTo("busy-0");
        await Assert.That(chip.Label).IsEqualTo("Triaging");
        // The same kind, so it keeps its place on the row and a click on it still reaches the
        // applier, which is what turns the click down.
        await Assert.That(chip.Kind).IsEqualTo(ChipKind.Triage);
    }

    /// <summary>
    /// A retry puts a new run on the row, which is a triage of its own. The busy chip belongs to
    /// the run before it.
    /// </summary>
    [Test]
    public async Task ANewRunOnTheRowIsNotBusy()
    {
        var state = Fixtures.Triaging();
        var collecting = state.Triaging.Single().Build;
        await Assert.That(MonitorSession.IsTriaging(state, collecting)).IsTrue();
        await Assert.That(MonitorSession.IsTriaging(
            state,
            collecting
                with
                {
                    RunNumber = "78"
                }))
            .IsFalse();
    }

    [Test]
    public async Task SeveralCollectingAreCounted()
    {
        var state = Fixtures.Triaging();
        var other = state.Builds.First(_ => _.Status == BuildStatus.Running);
        state = MonitorSession.StartTriage(state, other);
        await Assert.That(ScreenBuilder.Status(state, Fixtures.Now)).IsEqualTo("Collecting 2 builds for triage");
    }

    /// <summary>
    /// The footer is the only thing that says which of the two was clicked until the prompt is
    /// there, so a fix is never called a triage. Beside a triage, neither names them both.
    /// </summary>
    [Test]
    public async Task TheFooterSaysAFixIsCollecting()
    {
        var state = Fixing();
        await Assert.That(ScreenBuilder.Status(state, Fixtures.Now)).IsEqualTo("Collecting test.yml #77 to fix");

        var other = state.Builds.First(_ => _.Status == BuildStatus.Running);
        var fixes = MonitorSession.StartTriage(state, other, fix: true);
        await Assert.That(ScreenBuilder.Status(fixes, Fixtures.Now)).IsEqualTo("Collecting 2 builds to fix");

        var mixed = MonitorSession.StartTriage(state, other);
        await Assert.That(ScreenBuilder.Status(mixed, Fixtures.Now)).IsEqualTo("Collecting 2 builds for triage");
    }

    [Test]
    public async Task AFixIsAnnouncedAsOne()
    {
        var state = Fixing();
        var build = state.Triaging.Single().Build;
        var landed = MonitorSession.Triaged(state, build, "the prompt", "Copied a fix prompt for test.yml #77");
        var copied = MonitorSession.Copied(landed, landed.Clipboard!);
        await Assert.That(copied.Notification).IsEqualTo(new("Ready to paste", "The fix prompt for test.yml #77 is on the clipboard.", build.Key, NotificationKind.Info));
        var refused = MonitorSession.CopyFailed(landed, landed.Clipboard!);
        await Assert.That(refused.Notification!.Title).IsEqualTo("Fix prompt not copied");

        var failed = MonitorSession.TriageFailed(state, build, "Preparing a fix for test.yml #77 failed: 502 Bad Gateway");
        await Assert.That(failed.Notification!.Title).IsEqualTo("Fix prompt failed");
    }

    /// <summary>
    /// The message of whatever the user did since comes first, as it does over the standing
    /// problems, and the triage is back once the next click has cleared it.
    /// </summary>
    [Test]
    public async Task ANewerMessageComesFirst()
    {
        var state = MonitorSession.SetStatus(Fixtures.Triaging(), "Opened /code/DiffEngine");
        await Assert.That(ScreenBuilder.Status(state, Fixtures.Now)).IsEqualTo("Opened /code/DiffEngine");
    }

    /// <summary>
    /// The chip is back, and the prompt waits for the window, but nothing is announced yet: until
    /// the window takes it, the clipboard still holds whatever was copied before.
    /// </summary>
    [Test]
    public async Task ThePromptIsAnnouncedOnlyOnceTheWindowTakesIt()
    {
        var state = Fixtures.Triaging();
        var build = state.Triaging.Single().Build;
        var landed = MonitorSession.Triaged(state, build, "the prompt", "Copied a triage prompt for test.yml #77");
        await Assert.That(landed.Triaging).IsEmpty();
        await Assert.That(Chip(landed).Icon).IsEqualTo("triage");
        await Assert.That(landed.Clipboard?.Text).IsEqualTo("the prompt");
        await Assert.That(landed.Notification).IsNull();

        var copied = MonitorSession.Copied(landed, landed.Clipboard!);
        await Assert.That(copied.Notification).IsEqualTo(new("Ready to paste", "The triage prompt for test.yml #77 is on the clipboard.", build.Key, NotificationKind.Info));
    }

    /// <summary>
    /// The app coming forward with the prompt typed says it is ready. A notification to paste on
    /// top of that sends someone off to paste it a second time, so it is copied without one.
    /// </summary>
    [Test]
    public async Task APromptOpenedInAnAppIsCopiedQuietly()
    {
        var state = Fixtures.Triaging();
        var build = state.Triaging.Single().Build;
        const string status = "Opened a triage prompt for test.yml #77 in Claude: the log only, in /triage";
        var landed = MonitorSession.Triaged(state, build, "the prompt", status, Assistants.ById("claude"));
        await Assert.That(landed.Triaging).IsEmpty();
        await Assert.That(landed.Status).IsEqualTo(status);
        await Assert.That(landed.Clipboard?.Text).IsEqualTo("the prompt");
        var copied = MonitorSession.Copied(landed, landed.Clipboard!);
        await Assert.That(copied.Notification).IsNull();
    }

    [Test]
    public async Task TheChipNamesTheAppItOpens()
    {
        var state = Fixtures.Triaging() with
        {
            InstalledAssistants = [Assistants.ById("claude")!]
        };
        await Assert.That(Chip(state).Tooltip).IsEqualTo(Tooltips.Wrap("Collecting artifacts and log. Claude opens with the prompt when they are in."));

        var idle = MonitorSession.Triaged(state, state.Triaging.Single().Build, "the prompt", "Opened", Assistants.ById("claude"));
        await Assert.That(Chip(idle).Tooltip).IsEqualTo(Tooltips.Wrap("Download artifacts and log, and open a prompt in Claude\n/code/Verify"));
    }

    [Test]
    public async Task TheChipSaysCopyWhereTheSettingIsTheClipboard()
    {
        var state = Fixtures.Triaging() with
        {
            InstalledAssistants = [Assistants.ById("claude")!]
        };
        state = state with
        {
            Settings = state.Settings with
            {
                TriageAssistant = Assistants.Clipboard
            }
        };
        var idle = MonitorSession.Triaged(state, state.Triaging.Single().Build, "the prompt", "Copied");
        await Assert.That(Chip(idle).Tooltip).IsEqualTo("Download artifacts and log, and copy a prompt\n/code/Verify");
    }

    [Test]
    public async Task APromptTheWindowWouldNotTakeIsAnnouncedAsNotCopied()
    {
        var state = Fixtures.Triaging();
        var build = state.Triaging.Single().Build;
        var landed = MonitorSession.Triaged(state, build, "the prompt", "Copied a triage prompt for test.yml #77");
        var failed = MonitorSession.CopyFailed(landed, landed.Clipboard!);
        await Assert.That(failed.Status).IsEqualTo(MonitorSession.ClipboardBusy);
        await Assert.That(failed.Notification).IsEqualTo(new("Triage prompt not copied", "Another app is holding the clipboard. Try again.", build.Key));
    }

    /// <summary>
    /// A log that lands between the prompt being composed and the window taking it replaces the
    /// prompt on the clipboard, and must not then be announced as the prompt.
    /// </summary>
    [Test]
    public async Task ACopyThatOvertakesThePromptIsNotAnnouncedAsIt()
    {
        var state = Fixtures.Triaging();
        var landed = MonitorSession.Triaged(state, state.Triaging.Single().Build, "the prompt", "Copied a triage prompt for test.yml #77");
        var overtaken = MonitorSession.Copy(landed, "the log", "Copied the log of test.yml #77");
        var copied = MonitorSession.Copied(overtaken, overtaken.Clipboard!);
        await Assert.That(copied.Notification).IsNull();
    }

    [Test]
    public async Task AFailedTriageIsAnnounced()
    {
        var state = Fixtures.Triaging();
        var build = state.Triaging.Single().Build;
        const string status = "Triaging test.yml #77 failed: 502 Bad Gateway";
        var failed = MonitorSession.TriageFailed(state, build, status);
        await Assert.That(failed.Triaging).IsEmpty();
        await Assert.That(failed.Status).IsEqualTo(status);
        await Assert.That(failed.Clipboard).IsSameReferenceAs(state.Clipboard);
        await Assert.That(failed.Notification).IsEqualTo(new("Triage failed", status, build.Key));
    }

    [Test]
    public async Task StartingATriageClearsTheClipboard()
    {
        var state = Fixtures.Triaging();
        await Assert.That(state.Clipboard!.Text).IsEmpty();
        await Assert.That(state.Clipboard.Copied).IsNull();
    }

    /// <summary>
    /// A still picture was taken for a copy already made, so the hand steps with each rebuild the
    /// clock makes, and goes round again after the last frame. Fixtures.Now is on a whole twelve
    /// seconds, so it starts at the top.
    /// </summary>
    [Test]
    [Arguments(0, "busy-0")]
    [Arguments(1, "busy-1")]
    [Arguments(11, "busy-11")]
    [Arguments(12, "busy-0")]
    public async Task TheBusyChipsHandStepsWithTheClock(int seconds, string icon)
    {
        var chip = Chip(Fixtures.Triaging(), Fixtures.Now.AddSeconds(seconds));
        await Assert.That(chip.Icon).IsEqualTo(icon);
    }

    static SessionState Fixing()
    {
        var state = Fixtures.WithTriageableFailure();
        return MonitorSession.StartTriage(state, state.Builds.Single(_ => _.Status == BuildStatus.Failed), fix: true);
    }

    static RowChip Chip(SessionState state) =>
        Chip(state, Fixtures.Now);

    static RowChip Chip(SessionState state, DateTimeOffset now)
    {
        var row = Fixtures.RowOf(state, _ => _.Build?.Key == "gh/Verify/test.yml/feature/inline");
        return ScreenBuilder.Build(state, now)
            .Builds!
            .Rows[row]
            .Chips
            .Single(_ => _.Kind == ChipKind.Triage);
    }
}
