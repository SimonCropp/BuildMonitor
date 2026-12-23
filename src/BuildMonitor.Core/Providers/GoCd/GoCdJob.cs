class GoCdJob
{
    public string Name { get; set; } = "";
    public string? State { get; set; }
    public string? Result { get; set; }
    public long? ScheduledDate { get; set; }
    // Only in the stage instance API, which GoCdStageInstance reads; pipeline history leaves it out.
    public List<GoCdStateChange>? JobStateTransitions { get; set; }
}