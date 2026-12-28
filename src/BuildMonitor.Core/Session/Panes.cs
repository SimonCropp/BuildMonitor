/// <summary>
/// How the builds page lays out its two lists, as a pure function of the state, so the text
/// snapshots show the layout and every head splits at the same width. A head that decided for
/// itself would each pick a threshold of its own, and none of them could be tested as text.
/// </summary>
static class Panes
{
    /// <summary>
    /// The narrowest window, in <see cref="SessionState.Columns"/>, that holds both lists side by
    /// side. Below it each list gets the whole width behind a tab. In the Windows head's font a
    /// column is a little over eight pixels, so this is about 1530: each half then shows a build's
    /// row with every chip, its bar having given way, and leaves a pull request's title the room
    /// the builds' half has spare. Split from 150, the pull requests' half cut most titles to their
    /// first word. No hysteresis: dragging across the line flips the layout and back, and each
    /// list keeps its own selection and scroll throughout.
    /// </summary>
    public const int SplitColumns = 185;

    /// <summary>
    /// The page holds the builds alone unless pull requests are watched and some connection can list
    /// them, so a user of a service that cannot sees the page as it always was, with no tab leading
    /// to a list that can never fill. With pull requests turned off, the list is there only while
    /// there is an alert in it: someone who turned them off did so to be rid of the tab, and an
    /// alert is worth it back where an empty list is not.
    /// </summary>
    public static PaneArrangement Arrangement(SessionState state)
    {
        if (!ListsPullRequests(state) &&
            AlertList.Shown(state).IsEmpty)
        {
            return PaneArrangement.Single;
        }

        if (state.Columns >= SplitColumns)
        {
            return PaneArrangement.Split;
        }

        return PaneArrangement.Tabs;
    }

    static bool ListsPullRequests(SessionState state) =>
        state.Settings.ShowPullRequests &&
        state.Connections.Any(_ => ProviderDescriptors.Get(_.Connection.ProviderId).ListsPullRequests);

    /// <summary>
    /// How many of <paramref name="width"/> columns the builds take in a split window, the rest less
    /// the divider going to the pull requests. One rule, so the text renderer and every head divide
    /// the window at the same place. Half: given three fifths, the builds' rows left a hundred
    /// pixels empty past their chips while the pull requests' titles beside them were cut short,
    /// since a build's row stops growing once its chips fit and a title does not.
    /// </summary>
    /// <param name="divider">The columns the divider itself takes.</param>
    public static int BuildsWidth(int width, int divider) =>
        Math.Max(0, width - divider) / 2;
}
