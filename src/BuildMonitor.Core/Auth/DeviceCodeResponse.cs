/// <summary>
/// The device authorization endpoint's answer: the code the user types, where they type it, and how
/// often the token endpoint may be asked. Or the error, in the same shape as the token endpoint's.
/// </summary>
class DeviceCodeResponse
{
    public string? DeviceCode { get; init; }
    public string? UserCode { get; init; }
    public string? VerificationUri { get; init; }
    public string? VerificationUriComplete { get; init; }
    public int? ExpiresIn { get; init; }
    public int? Interval { get; init; }
    public string? Error { get; init; }
    public string? ErrorDescription { get; init; }
}
