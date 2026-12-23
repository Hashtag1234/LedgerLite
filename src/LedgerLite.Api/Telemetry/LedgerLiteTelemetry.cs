using System.Diagnostics;

namespace LedgerLite.Api.Telemetry;

public static class LedgerLiteTelemetry
{
    public const string ServiceName = "LedgerLite.Api";
    public static readonly ActivitySource Source = new(ServiceName, "1.0.0");
}