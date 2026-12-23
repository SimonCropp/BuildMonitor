/// <summary>
/// One run of a stage, from the stage instance API, which is read only for when the stage finished:
/// pipeline history gives each job only when it was scheduled. GoCD sends
/// <see cref="LastTransitionedTime"/> from 20.9, and each job's state changes before that.
/// </summary>
class GoCdStageInstance
{
    public long? LastTransitionedTime { get; set; }
    public List<GoCdJob>? Jobs { get; set; }

    /// <summary>
    /// When the stage last changed, which for a finished stage is when its last job finished.
    /// </summary>
    public long? Finished()
    {
        if (LastTransitionedTime is { } transitioned)
        {
            return transitioned;
        }

        return Jobs?
            .SelectMany(_ => _.JobStateTransitions ?? [])
            .Max(_ => _.StateChangeTime);
    }
}
