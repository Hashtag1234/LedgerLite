namespace LedgerLite.Api.Auth;

public sealed record AuthResponse(
    string AccessToken,
    DateTimeOffset ExpiresAt);
