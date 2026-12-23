namespace LedgerLite.Api.Validation;

public sealed record LoginRequest(
    string Email,
    string Password);
