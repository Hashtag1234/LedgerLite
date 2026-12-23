using FluentValidation;
using Serilog;
using LedgerLite.Api.Auth;
using LedgerLite.Api.Data;
using LedgerLite.Api.Middleware;
using LedgerLite.Api.Validation;
using LedgerLite.Api.Endpoints;
using LedgerLite.Api.Imports;
using Microsoft.EntityFrameworkCore;
using LedgerLite.Api.Telemetry;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Text;
var builder = WebApplication.CreateBuilder(args);

// WHY: Serilog replaces default logging with structured JSON output, enabling
// better observability in production (Phase 4: OpenTelemetry integration).
Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Debug()
    .WriteTo.Console(outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss}] {Level:u3} {Message:lj}{NewLine}{Exception}")
    .CreateLogger();

builder.Host.UseSerilog();
builder.Services.AddSingleton<ImportQueue>();
builder.Services.AddHostedService<ImportProcessorService>();
builder.Services.AddSignalR();

var authOptions = builder.Configuration
    .GetSection(AuthOptions.SectionName)
    .Get<AuthOptions>() ?? throw new InvalidOperationException("JWT configuration is missing.");

if (string.IsNullOrWhiteSpace(authOptions.SigningKey) ||
    authOptions.SigningKey.Length < 32 ||
    string.IsNullOrWhiteSpace(authOptions.Issuer) ||
    string.IsNullOrWhiteSpace(authOptions.Audience) ||
    authOptions.ExpiryMinutes <= 0)
{
    throw new InvalidOperationException("JWT configuration is incomplete.");
}

builder.Services.Configure<AuthOptions>(
    builder.Configuration.GetSection(AuthOptions.SectionName));
builder.Services.AddSingleton<PasswordHasher<AppUser>>();
builder.Services.AddSingleton<TokenService>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.RequireHttpsMetadata = builder.Environment.IsProduction();
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = authOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = authOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(authOptions.SigningKey)),
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.Zero,
            NameClaimType = JwtRegisteredClaimNames.Sub
        };
    });
builder.Services.AddAuthorization();
// Add services to the container.
builder.Services.AddOpenApi();

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
});

// WHY: DbContext uses SQLite in Phase 1. Phase 5 will switch to Azure SQL via configuration.
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlite(
        builder.Configuration.GetConnectionString("DefaultConnection") ??
        "Data Source=ledgerlite.db")
);

// WHY: FluentValidation integrates validators with DI.
// Validators are auto-discovered and registered.
builder.Services.AddValidatorsFromAssemblyContaining<CreateTransactionValidator>();

// WHY: Allow endpoints to inject `ValidationFilter<T>.AddEndpointFilter`.
// Register the open-generic nested type so DI can resolve the closed generic
// wrapper that forwards to FluentValidation's `IValidator<T>`.
builder.Services.AddTransient(typeof(ValidationFilter<>.AddEndpointFilter));

// WHY: Add logging and health checks.
builder.Services.AddLogging();
builder.Services.AddHealthChecks();

builder.Services.AddCors(options =>
{
    options.AddPolicy("AngularDev", policy =>
    {
        policy.WithOrigins("http://localhost:4200")
              .AllowAnyMethod()
              .AllowAnyHeader()
              .AllowCredentials();
    });
});
builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService(LedgerLiteTelemetry.ServiceName))
    .WithTracing(tracing => tracing
        .AddSource(LedgerLiteTelemetry.ServiceName)
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddOtlpExporter());

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    db.Database.Migrate();
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}


app.UseMiddleware<ErrorHandlingMiddleware>();
app.UseMiddleware<CorrelationIdMiddleware>();


app.UseHttpsRedirection();

// WHY: Apply EF Core migrations at startup so the SQLite schema is ready.
app.UseCors("AngularDev");
app.UseAuthentication();
app.UseAuthorization();
// WHY: Map all endpoints for the domain.
app.MapTransactionEndpoints();
app.MapAccountEndpoints();
app.MapImportEndpoints();
app.MapAuthEndpoints();
app.MapHub<ImportStatusHub>("/import-status")
    .RequireAuthorization();

// WHY: Health check endpoint for monitoring and orchestrators.
app.MapHealthChecks("/health");

Log.Information("Starting LedgerLite API...");

try
{
    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Application terminated unexpectedly");
}
finally
{
    await Log.CloseAndFlushAsync();
}
