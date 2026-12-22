/// <summary>
/// One line of the builds page before it is composed for display: a build, a group's header, or a
/// build under its open group. What <see cref="SessionState.SelectedRow"/> indexes.
/// </summary>
/// <param name="Connection">The build's connection as configured. Null for a group, whose members can
/// come from several. Its settings rather than its <see cref="ConnectionState"/>, which a poll
/// replaces with every health or timing it reports: held here, it made every poll's rows a new
/// projection, each a sort and a grouping of every build, though nothing a row shows had moved.</param>
/// <param name="Build">Null for a group, so nothing that acts on one build can act on a row that
/// stands for several.</param>
/// <param name="Group">The group a header or member row belongs to. Null for a build on its own.</param>
/// <param name="Expanded">Whether a group's members follow its row.</param>
/// <param name="Members">The builds a group stands for, a repository's together, the most recently
/// active repository first. Empty otherwise.</param>
/// <param name="Folded">The pipeline's other branches that get no row, because their newest run
/// settled without failing or failed on a branch that is gone, for the hover of the row that names
/// the pipeline. Empty on every other row.</param>
/// <param name="NamedAbove">Whether a member's repository is the one the member row above it
/// names, so its own first cell is left empty.</param>
/// <param name="Passed">How many runs of a run set's push have already passed, which have left
/// the set for the passing rows, or no row at all on another branch. Zero on every other row.</param>
/// <param name="Failed">How many runs of a run set's push have already failed, each on a row of its
/// own. Zero on every other row.</param>
/// <param name="Blocker">The older run still running that a queued pipeline's own run waits on, as
/// <see cref="PipelineBuilds.Blocker"/> says, whose progress the row shows. Null on every other
/// row.</param>
/// <param name="FullName">Whether a member named as its group is names its repository in full, as
/// one whose group holds two repositories of that name from different owners, such as a project
/// and a fork of it. Each was left blank under the group's name, which said neither which one a
/// row ran nor linked to either, since the group's row links only to a repository all its members
/// share.</param>
record Row(RowKind Kind, Connection? Connection, Build? Build, GroupKey? Group, bool Expanded, ImmutableArray<Build> Members, ImmutableArray<FoldedBranch> Folded, bool NamedAbove = false, int Passed = 0, int Failed = 0, Build? Blocker = null, bool FullName = false)
{
    /// <summary>
    /// Every build the row stands for, so a search does not lose the ones a closed group hides.
    /// </summary>
    public ImmutableArray<Build> Builds
    {
        get
        {
            if (Build is null)
            {
                return Members;
            }

            return [Build];
        }
    }
}
