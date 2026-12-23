using LedgerLite.Api.Auth;
using LedgerLite.Api.Validation;
using Microsoft.AspNetCore.Mvc;

namespace LedgerLite.Api.Endpoints;

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/auth")
            .WithName("Auth");

        group.MapPost("/register", Register)
            .WithName("Register")
            .Accepts<RegisterRequest>("application/json")
            .Produces<AuthResponse>(StatusCodes.Status201Created)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict);

        group.MapPost("/login", Login)
            .WithName("Login")
            .Accepts<LoginRequest>("application/json")
            .Produces<AuthResponse>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized);
    }

    private static async Task<IResult> Register(
        RegisterRequest request,
        AuthService authService,
        ValidationFilter<RegisterRequest>.AddEndpointFilter validator,
        CancellationToken cancellationToken)
    {
        var validationResult = await validator.ValidateAsync(
            request,
            cancellationToken);

        if (!validationResult.IsValid)
        {
            return TypedResults.ValidationProblem(
                validationResult.Errors
                    .GroupBy(error => error.PropertyName)
                    .ToDictionary(
                        group => group.Key,
                        group => group.Select(error => error.ErrorMessage).ToArray()));
        }

        var response = await authService.RegisterAsync(
            request,
            cancellationToken);

        if (response is null)
        {
            return TypedResults.Problem(
                title: "Email already registered.",
                statusCode: StatusCodes.Status409Conflict);
        }

        return TypedResults.Created("/api/v1/auth/login", response);
    }

    private static async Task<IResult> Login(
        LoginRequest request,
        AuthService authService,
        ValidationFilter<LoginRequest>.AddEndpointFilter validator,
        CancellationToken cancellationToken)
    {
        var validationResult = await validator.ValidateAsync(
            request,
            cancellationToken);

        if (!validationResult.IsValid)
        {
            return TypedResults.ValidationProblem(
                validationResult.Errors
                    .GroupBy(error => error.PropertyName)
                    .ToDictionary(
                        group => group.Key,
                        group => group.Select(error => error.ErrorMessage).ToArray()));
        }

        var response = await authService.LoginAsync(
            request,
            cancellationToken);

        if (response is null)
        {
            return TypedResults.Problem(
                title: "Invalid email or password.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        return TypedResults.Ok(response);
    }
}
