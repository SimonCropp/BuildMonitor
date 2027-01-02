/// <summary>
/// A failed run whose log and artifacts are being collected for a prompt, and which prompt: the
/// triage, or the one that asks for the fix. Kept with the run because the two collect the same
/// files: without it, someone who chose Fix was told the whole time that a triage was on its way,
/// and could not tell a slow download from having clicked the wrong item.
/// </summary>
record TriageRun(Build Build, bool Fix);
