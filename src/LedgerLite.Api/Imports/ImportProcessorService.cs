using System.Globalization;
using System.Diagnostics;
using System.Text;
using LedgerLite.Api.Data;
using LedgerLite.Api.Telemetry;
using LedgerLite.Domain.Common;
using LedgerLite.Domain.Enum;
using LedgerLite.Domain.Transactions;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.SignalR;

namespace LedgerLite.Api.Imports;


// WHY: BackgroundService gives you a long-running hosted loop tied to app lifetime,
// registered once via DI, started/stopped automatically by the host.
public class ImportProcessorService : BackgroundService
{
    private readonly ImportQueue _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ImportProcessorService> _logger;
    private readonly IHubContext<ImportStatusHub, IImportStatusClient> _hubContext;

    public ImportProcessorService(
        ImportQueue queue,
        IServiceScopeFactory scopeFactory,
        ILogger<ImportProcessorService> logger,
        IHubContext<ImportStatusHub, IImportStatusClient> hubContext)
    {
        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
        _hubContext = hubContext;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var job in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            using var activity = LedgerLiteTelemetry.Source.StartActivity(
                "ImportBatch.Process",
                ActivityKind.Consumer,
                parentContext: job.ParentContext);
            activity?.SetTag("ledgerlite.import.batch_id", job.ImportBatchId);

            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            try
            {
                await ProcessImportAsync(db, job, activity, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                activity?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
                activity?.AddException(ex);
                _logger.LogError(ex, "Import batch {BatchId} failed", job.ImportBatchId);
            }
            finally
            {
                try
                {
                    File.Delete(job.FilePath);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(
                        ex,
                        "Could not delete import file {FilePath}",
                        job.FilePath);
                }
            }
        }
    }

    private async Task ProcessImportAsync(
        ApplicationDbContext db,
        ImportJob job,
        Activity? activity,
        CancellationToken ct)
    {
        var batch = await db.ImportBatches
            .SingleOrDefaultAsync(importBatch => importBatch.Id == job.ImportBatchId, ct)
            ?? throw new InvalidOperationException($"Import batch '{job.ImportBatchId}' was not found.");

        batch.MarkProcessing();
        await db.SaveChangesAsync(ct);
        await PublishStatusAsync(batch, ct);
        var stagedTransactions = new List<Transaction>();
        var processedCount = 0;

        try
        {
            var rows = await File.ReadAllLinesAsync(job.FilePath, ct);
            if (rows.Length == 0 || !HasExpectedHeader(rows[0]))
            {
                throw new FormatException(
                    "The CSV header must be: AccountId,Type,Amount,Currency,Category,Timestamp,Description.");
            }

            for (var rowIndex = 1; rowIndex < rows.Length; rowIndex++)
            {
                ct.ThrowIfCancellationRequested();
                var fields = ParseCsvRow(rows[rowIndex], rowIndex + 1);
                var transaction = await ParseTransactionAsync(db, fields, rowIndex + 1, ct);
                transaction.AssignToImportBatch(batch.Id);
                stagedTransactions.Add(transaction);
                processedCount++;
            }

            try
            {
                db.Transactions.AddRange(stagedTransactions);
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex)
            {
                foreach (var transaction in stagedTransactions)
                {
                    db.Entry(transaction).State = EntityState.Detached;
                }

                var errorMessage = ex.InnerException?.Message ?? ex.Message;
                batch.MarkFailed(errorMessage);
                await db.SaveChangesAsync(ct);
                await PublishStatusAsync(batch, ct);
                _logger.LogError(ex, "Import batch {BatchId} failed", batch.Id);
                return;
            }

            batch.SetProcessedRows(processedCount);
            batch.MarkCompleted();
            activity?.SetTag("ledgerlite.import.rows_processed", processedCount);
            await db.SaveChangesAsync(ct);
            await PublishStatusAsync(batch, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            foreach (var transaction in stagedTransactions)
            {
                db.Entry(transaction).State = EntityState.Detached;
            }

            batch.MarkFailed(ex.Message);
            activity?.SetStatus(ActivityStatusCode.Error, "import failed");
            activity?.AddException(ex);
            await db.SaveChangesAsync(ct);
            await PublishStatusAsync(batch, ct);
            _logger.LogError(ex, "Import batch {BatchId} failed", batch.Id);
        }
    }

    private async Task PublishStatusAsync(
        ImportBatch batch,
        CancellationToken ct)
    {
        using var activity = LedgerLiteTelemetry.Source.StartActivity(
            "ImportBatch.PublishStatus",
            ActivityKind.Producer);
        activity?.SetTag("ledgerlite.import.batch_id", batch.Id);
        activity?.SetTag("ledgerlite.import.status", batch.Status.ToString());

        try
        {
            await _hubContext.Clients.All.ImportStatusChanged(
                new ImportStatusUpdate(
                    batch.Id,
                    batch.Status.ToString(),
                    batch.ProcessedRows,
                    batch.TotalRows,
                    batch.ErrorMessage,
                    batch.CompletedAt));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
            activity?.AddException(ex);
            _logger.LogWarning(
                ex,
                "Failed to publish status for import batch {BatchId}",
                batch.Id);
        }
    }

    private static bool HasExpectedHeader(string header)
    {
        var fields = ParseCsvRow(header, 1);
        return fields.SequenceEqual(new[]
        {
            "AccountId", "Type", "Amount", "Currency", "Category", "Timestamp", "Description"
        }, StringComparer.OrdinalIgnoreCase);
    }

    private static async Task<Transaction> ParseTransactionAsync(
        ApplicationDbContext db,
        IReadOnlyList<string> fields,
        int rowNumber,
        CancellationToken ct)
    {
        if (fields.Count != 7)
        {
            throw new FormatException($"Row {rowNumber} must contain 7 columns.");
        }

        if (!Guid.TryParse(fields[0], out var accountId) || accountId == Guid.Empty)
        {
            throw new FormatException($"Row {rowNumber} has an invalid AccountId.");
        }

        if (!Enum.TryParse<TransactionType>(fields[1], true, out var type) ||
            type is not (TransactionType.Income or TransactionType.Expense))
        {
            throw new FormatException($"Row {rowNumber} has an invalid Type.");
        }

        if (!decimal.TryParse(fields[2], NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
        {
            throw new FormatException($"Row {rowNumber} has an invalid Amount.");
        }

        if (!DateTimeOffset.TryParse(
                fields[5], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var timestamp))
        {
            throw new FormatException($"Row {rowNumber} has an invalid Timestamp.");
        }

        if (!await db.Accounts.AnyAsync(account => account.Id == accountId, ct))
        {
            throw new InvalidOperationException($"Row {rowNumber} references unknown account '{accountId}'.");
        }

        try
        {
            return TransactionFactory.Create(
                type,
                Guid.NewGuid(),
                accountId,
                new Money(amount, fields[3]),
                new Category(fields[4]),
                timestamp,
                fields[6]);
        }
        catch (ArgumentException ex)
        {
            throw new FormatException($"Row {rowNumber} is invalid: {ex.Message}", ex);
        }
    }

    private static IReadOnlyList<string> ParseCsvRow(string row, int rowNumber)
    {
        var fields = new List<string>();
        var field = new StringBuilder();
        var quoted = false;

        for (var index = 0; index < row.Length; index++)
        {
            var character = row[index];
            if (character == '"')
            {
                if (quoted && index + 1 < row.Length && row[index + 1] == '"')
                {
                    field.Append('"');
                    index++;
                }
                else
                {
                    quoted = !quoted;
                }
            }
            else if (character == ',' && !quoted)
            {
                fields.Add(field.ToString().Trim());
                field.Clear();
            }
            else
            {
                field.Append(character);
            }
        }

        if (quoted)
        {
            throw new FormatException($"Row {rowNumber} contains an unterminated quoted field.");
        }

        fields.Add(field.ToString().Trim());
        return fields;
    }
}