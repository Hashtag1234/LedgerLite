namespace LedgerLite.Api.Validation;

public sealed record RegisterRequest(
    string Email,
    string Password);
