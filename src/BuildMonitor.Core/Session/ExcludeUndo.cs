/// <summary>
/// An exclude or a deferral made from a row's menu, kept for as long as the status line reports it
/// so the Undo beside that message can take it back. Either is saved at once and takes its rows
/// with it, and an org or a repo can take dozens, so a slip on the menu otherwise meant the filters
/// page: find the entry, remove it, save.
/// </summary>
/// <param name="Filter">The filter an exclude added, or null for a deferral.</param>
/// <param name="What">What the status line calls it, such as "VerifyTests org", for the message
/// the Undo leaves in its place.</param>
/// <param name="Deferrals">The deferrals added, or empty for an exclude. Several where several
/// failed builds picked out together were deferred at once, which the one Undo takes back
/// together.</param>
record ExcludeUndo(Filter? Filter, string What, ImmutableArray<Deferral> Deferrals);
