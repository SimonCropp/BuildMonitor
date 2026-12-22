class TravisRepositories
{
    public required List<TravisRepository> Repositories { get; init; }

    [JsonPropertyName("@pagination")]
    public TravisPagination? Pagination { get; init; }
}
