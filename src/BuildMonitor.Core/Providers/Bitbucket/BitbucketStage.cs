/// <summary>
/// Where an in progress pipeline is: RUNNING, or PAUSED on a manual step until someone runs it,
/// which can be days.
/// </summary>
class BitbucketStage
{
    public string? Name { get; set; }
}
