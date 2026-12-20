/// <summary>
/// The Windows head's keymap. The keys that change what runs on a CI service take Control: R
/// alone, typed into the rows by someone who took the filter box to have the keyboard, reran the
/// selected build.
/// </summary>
public class MonitorFormKeyTests
{
    [Test]
    [Arguments(Keys.R, true, false, CommandKind.Retry)]
    [Arguments(Keys.R, false, false, CommandKind.None)]
    [Arguments(Keys.OemPeriod, true, false, CommandKind.Cancel)]
    [Arguments(Keys.OemPeriod, false, false, CommandKind.None)]
    [Arguments(Keys.L, true, false, CommandKind.CopyLog)]
    [Arguments(Keys.T, true, false, CommandKind.Triage)]
    [Arguments(Keys.F10, false, true, CommandKind.OpenMenu)]
    [Arguments(Keys.F10, false, false, CommandKind.None)]
    [Arguments(Keys.Apps, false, false, CommandKind.OpenMenu)]
    [Arguments(Keys.C, true, false, CommandKind.CopyBuildUrl)]
    [Arguments(Keys.Enter, false, false, CommandKind.OpenBuild)]
    [Arguments(Keys.F5, false, false, CommandKind.Refresh)]
    [Arguments(Keys.Escape, false, false, CommandKind.Hide)]
    [Arguments(Keys.Tab, true, false, CommandKind.NextPane)]
    [Arguments(Keys.Tab, true, true, CommandKind.NextPane)]
    [Arguments(Keys.Tab, false, false, CommandKind.None)]
    [Arguments(Keys.D1, true, false, CommandKind.ShowBuildsPane)]
    [Arguments(Keys.D2, true, false, CommandKind.ShowPullRequestsPane)]
    [Arguments(Keys.D2, false, false, CommandKind.None)]
    [Arguments(Keys.A, true, false, CommandKind.SelectAll)]
    [Arguments(Keys.A, false, false, CommandKind.None)]
    [Arguments(Keys.Up, false, true, CommandKind.ExtendUp)]
    [Arguments(Keys.Down, false, true, CommandKind.ExtendDown)]
    [Arguments(Keys.Down, false, false, CommandKind.NextRow)]
    public async Task OnTheBuildsPage(Keys key, bool control, bool shift, CommandKind command) =>
        await Assert.That(MonitorForm.Command(key, control, shift, form: false)).IsEqualTo(command);

    /// <summary>
    /// A form's page has no selected build, so the keys that act on one do nothing there.
    /// </summary>
    [Test]
    [Arguments(Keys.R, true, false, CommandKind.None)]
    [Arguments(Keys.OemPeriod, true, false, CommandKind.None)]
    [Arguments(Keys.Apps, false, false, CommandKind.None)]
    [Arguments(Keys.Tab, true, false, CommandKind.None)]
    [Arguments(Keys.D2, true, false, CommandKind.None)]
    [Arguments(Keys.A, true, false, CommandKind.None)]
    [Arguments(Keys.Down, false, true, CommandKind.NextRow)]
    [Arguments(Keys.Escape, false, false, CommandKind.CancelForm)]
    public async Task OnAForm(Keys key, bool control, bool shift, CommandKind command) =>
        await Assert.That(MonitorForm.Command(key, control, shift, form: true)).IsEqualTo(command);
}
