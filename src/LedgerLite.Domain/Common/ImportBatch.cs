using LedgerLite.Domain.Enum;

namespace LedgerLite.Domain.Common;

// WHY: ImportBatch is the source of truth for "is this bulk import done" — independent of
// individual Transaction rows, which only know which batch they belong to (or null, for manual entries).
public class ImportBatch
{
    public Guid Id { get; private set; }

    // WHY: SHA-256 of raw file bytes. Short-circuits an exact re-upload before any row parsing happens.
    public string FileHash { get; private set; } = string.Empty;

    // WHY: display/debugging only — never used for dedup logic. Two files can have the same name
    // and different content, or different names and identical content; only FileHash matters for identity.
    public string FileName { get; private set; } = string.Empty;

    public ImportBatchStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }

    // WHY: fail-fast semantics (Phase 3a decision) — one error kills the batch, so there's only
    // ever one error to capture, not a collection of per-row errors.
    public string? ErrorMessage { get; private set; }

    public int TotalRows { get; private set; }
    public int ProcessedRows { get; private set; }

    // WHY: parameterless constructor for EF Core materialization only.
    protected ImportBatch()
    {
    }

    public ImportBatch(Guid id, string fileHash, string fileName, int totalRows)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("ImportBatch ID cannot be empty.", nameof(id));
        }

        if (string.IsNullOrWhiteSpace(fileHash))
        {
            throw new ArgumentException("FileHash cannot be empty.", nameof(fileHash));
        }

        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new ArgumentException("FileName cannot be empty.", nameof(fileName));
        }

        if (totalRows <= 0)
        {
            throw new ArgumentException("TotalRows must be positive.", nameof(totalRows));
        }

        Id = id;
        FileHash = fileHash;
        FileName = fileName;
        TotalRows = totalRows;
        Status = ImportBatchStatus.Pending;
        CreatedAt = DateTimeOffset.UtcNow;
    }

    // WHY: state transitions live as behavior on the entity, not as external code setting properties
    // directly — this keeps invalid transitions (e.g. Completed -> Processing) impossible from outside.
    public void MarkProcessing()
    {
        if (Status != ImportBatchStatus.Pending)
        {
            throw new InvalidOperationException($"Cannot start processing a batch in status {Status}.");
        }

        Status = ImportBatchStatus.Processing;
    }

    public void IncrementProcessedRows()
    {
        if (Status != ImportBatchStatus.Processing)
        {
            throw new InvalidOperationException($"Cannot record progress on a batch in status {Status}.");
        }

        ProcessedRows++;
    }

    public void SetProcessedRows(int processedRows)
    {
        if (Status != ImportBatchStatus.Processing)
        {
            throw new InvalidOperationException($"Cannot record progress on a batch in status {Status}.");
        }

        if (processedRows < 0 || processedRows > TotalRows)
        {
            throw new ArgumentOutOfRangeException(nameof(processedRows));
        }

        ProcessedRows = processedRows;
    }

    public void MarkCompleted()
    {
        if (Status != ImportBatchStatus.Processing)
        {
            throw new InvalidOperationException($"Cannot complete a batch in status {Status}.");
        }

        Status = ImportBatchStatus.Completed;
        CompletedAt = DateTimeOffset.UtcNow;
    }

    public void MarkFailed(string errorMessage)
    {
        if (Status is not (ImportBatchStatus.Processing or ImportBatchStatus.Pending))
        {
            throw new InvalidOperationException($"Cannot fail a batch already in status {Status}.");
        }

        Status = ImportBatchStatus.Failed;
        ErrorMessage = errorMessage;
        CompletedAt = DateTimeOffset.UtcNow;
    }
}