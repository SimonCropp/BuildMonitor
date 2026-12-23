/// <summary>
/// The token endpoint's answer, success or error, in the shape every provider here uses.
/// </summary>
class TokenResponse
{
    public string? AccessToken { get; init; }
    public string? RefreshToken { get; init; }
    public int? ExpiresIn { get; init; }
    public string? Error { get; init; }
    public string? ErrorDescription { get; init; }
    public int? Interval { get; init; }
}
