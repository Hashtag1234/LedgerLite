using Microsoft.AspNetCore.SignalR;

namespace LedgerLite.Api.Imports;

public class ImportStatusHub : Hub<IImportStatusClient>
{
}

public interface IImportStatusClient
{
    Task ImportStatusChanged(ImportStatusUpdate status);
}

public sealed record ImportStatusUpdate(
    Guid ImportBatchId,
    string Status,
    int ProcessedRows,
    int TotalRows,
    string? ErrorMessage,
    DateTimeOffset? CompletedAt);