using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LedgerLite.Domain.Common;
using LedgerLite.Domain.Enum;

namespace LedgerLite.Domain.Transactions;

// WHY: Transaction is an entity because it has a unique identity (Id) and represents a distinct event in the ledger.
// WHY: abstract ensures every subclass (Income, Expense) declares its type explicitly. The compiler prevents a Transaction subclass from omitting the type.
public abstract class Transaction
{
    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public Money Amount { get; private set; }
    public Category Category { get; private set; }
    public DateTimeOffset Timestamp { get; private set; }
    public string Description { get; private set; }

    // WHY: private set, not init — computed inside the constructor from other fields, never supplied by a caller.
    // If this were init, callers could (accidentally or not) pass a hash that doesn't match the actual field values.
    public string RowHash { get; private set; } = string.Empty;

    // WHY: nullable — manual entries have no batch. Set only by the import pipeline (Phase 3a), never by direct construction.
    public Guid? ImportBatchId { get; private set; }

    public abstract TransactionType Type { get; }

    // WHY: Parameterless constructor for EF Core. Don't call this directly in domain code.
    protected Transaction()
    {
    }

    public Transaction(
        Guid id,
        Guid accountId,
        Money amount,
        Category category,
        DateTimeOffset timestamp,
        string description)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Transaction ID cannot be empty.", nameof(id));
        }

        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("Account ID cannot be empty.", nameof(accountId));
        }

        if (amount.Amount == 0)
        {
            throw new ArgumentException("Transaction amount cannot be zero.", nameof(amount));
        }

        Id = id;
        AccountId = accountId;
        Amount = amount;
        Category = category;
        Timestamp = timestamp;
        Description = description?.Trim() ?? string.Empty;

        // WHY: computed last, after Description is normalized (trimmed) — the hash must reflect
        // the exact same value that gets persisted, not the raw pre-trim input.
        RowHash = ComputeRowHash(accountId, timestamp, Amount, Description,Type);
    }

    public void AssignToImportBatch(Guid importBatchId)
    {
        if (importBatchId == Guid.Empty)
        {
            throw new ArgumentException("Import batch ID cannot be empty.", nameof(importBatchId));
        }

        ImportBatchId = importBatchId;
    }
private static string ComputeRowHash(Guid accountId, DateTimeOffset timestamp, Money amount, string description, TransactionType type)
{
    var input = string.Join(
        "|",
        accountId.ToString(),
        timestamp.ToString("O", CultureInfo.InvariantCulture),
        amount.Amount.ToString(CultureInfo.InvariantCulture),
        amount.Currency,
        description.Trim(),
        type.ToString());

    var inputBytes = Encoding.UTF8.GetBytes(input);
    var hashBytes = SHA256.HashData(inputBytes);

    return Convert.ToHexString(hashBytes);
}
}