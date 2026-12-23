/// <summary>
/// The folder chooser Browse opens beside the code directory. It is modal, and shown from inside the
/// applier it held the host for as long as it was up: every poll's result and every socket verb
/// waited behind it, and the launcher's Show gave up.
/// </summary>
public class DirectoryChooserTests
{
    static (SessionHost Host, ChooserRequest Chooser, MonitorActions Actions) Options(string? typed = null)
    {
        var state = MonitorSession.OpenOptions(Fixtures.WithBuilds());
        if (typed is not null)
        {
            state = MonitorSession.FieldChanged(state, FormFields.CodeDirectory, typed);
        }

        var chooser = new ChooserRequest();
        var actions = new RecordingActions().Actions
            with
            {
                BrowseDirectory = chooser.Ask
            };
        return (new(state), chooser, actions);
    }

    [Test]
    public async Task ThePickedDirectoryGoesInTheField()
    {
        var (host, chooser, actions) = Options();
        var window = new FakeWindow
        {
            Picked = "/code"
        };
        host.Mutate(_ => InputApplier.Apply(_, new(ClickedField: FormFields.CodeDirectory), actions, window));
        await Assert.That(window.Calls).IsEmpty();

        MonitorProgram.Choose(host, window, chooser);
        await Assert.That(host.State.Form!.Value(FormFields.CodeDirectory)).IsEqualTo("/code");
        await Assert.That(window.Calls).IsEquivalentTo(["PickDirectory "]);
    }

    [Test]
    public async Task ItOpensAtWhatIsTypedAndACancelLeavesItAlone()
    {
        var (host, chooser, actions) = Options("/was/here");
        var window = new FakeWindow();
        host.Mutate(_ => InputApplier.Apply(_, new(ClickedField: FormFields.CodeDirectory), actions, window));
        MonitorProgram.Choose(host, window, chooser);
        await Assert.That(host.State.Form!.Value(FormFields.CodeDirectory)).IsEqualTo("/was/here");
        await Assert.That(window.Calls).IsEquivalentTo(["PickDirectory /was/here"]);
    }

    /// <summary>
    /// Another thread changes the state while the chooser is up, as a poll landing does.
    /// </summary>
    [Test]
    public async Task TheHostIsFreeWhileTheChooserIsUp()
    {
        var (host, chooser, actions) = Options();
        var changed = false;
        var window = new FakeWindow
        {
            Picked = "/code",
            Picking = () => changed = Task.Run(() => host.Mutate(_ => MonitorSession.SetStatus(_, "Polled"))).Wait(TimeSpan.FromSeconds(10))
        };
        host.Mutate(_ => InputApplier.Apply(_, new(ClickedField: FormFields.CodeDirectory), actions, window));
        MonitorProgram.Choose(host, window, chooser);
        await Assert.That(changed).IsTrue();
        await Assert.That(host.State.Form!.Value(FormFields.CodeDirectory)).IsEqualTo("/code");
    }

    /// <summary>
    /// The options can be saved or left, from the tray's menu, while the chooser is up, and the
    /// folder picked then has no field to go in.
    /// </summary>
    [Test]
    public async Task APickForOptionsSinceClosedIsDropped()
    {
        var state = Fixtures.WithBuilds();
        await Assert.That(InputApplier.Picked(state, "/code")).IsSameReferenceAs(state);
    }

    [Test]
    public async Task ItIsShownOnce()
    {
        var (host, chooser, actions) = Options();
        var window = new FakeWindow();
        host.Mutate(_ => InputApplier.Apply(_, new(ClickedField: FormFields.CodeDirectory), actions, window));
        MonitorProgram.Choose(host, window, chooser);
        MonitorProgram.Choose(host, window, chooser);
        await Assert.That(window.Calls).IsEquivalentTo(["PickDirectory "]);
    }
}
