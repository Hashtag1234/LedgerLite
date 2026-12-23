using System.Diagnostics;
using System.Security.Cryptography;
using LedgerLite.Api.Data;
using LedgerLite.Api.Imports;
using LedgerLite.Domain.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using LedgerLite.Api.Telemetry;

namespace LedgerLite.Api.Endpoints;

public static class ImportEndpoints
{
    public static void MapImportEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/imports")
            .WithName("Imports")
            .RequireAuthorization();

        group.MapPost("", CreateImport)
            .WithName("CreateImport")
            .Produces<ImportStatusResponse>(StatusCodes.Status202Accepted)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status409Conflict);

        group.MapGet("/{id:guid}", GetImportStatus)
            .WithName("GetImportStatus")
            .Produces<ImportStatusResponse>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound);
    }

    private static async Task<IResult> CreateImport(
        HttpRequest request,
        ApplicationDbContext dbContext,
        ImportQueue queue,
        CancellationToken cancellationToken)
    {
        var form = await request.ReadFormAsync(cancellationToken);
        var file = form.Files.GetFile("file");

        if (file is null || file.Length == 0)
        {
            return TypedResults.Problem(
                title: "CSV file is required.",
                detail: "Upload a non-empty CSV file using the multipart form field 'file'.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var temporaryFilePath = Path.Combine(Path.GetTempPath(), $"ledgerlite-import-{Guid.NewGuid():N}.csv");

        try
        {
            await using (var output = new FileStream(
                temporaryFilePath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 64 * 1024,
                options: FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await file.CopyToAsync(output, cancellationToken);
            }

            var rows = await File.ReadAllLinesAsync(temporaryFilePath, cancellationToken);
            var totalRows = rows.Length - 1;
            if (totalRows <= 0)
            {
                File.Delete(temporaryFilePath);
                return TypedResults.Problem(
                    title: "CSV contains no data rows.",
                    detail: "The CSV must contain a header and at least one data row.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var fileBytes = await File.ReadAllBytesAsync(temporaryFilePath, cancellationToken);
            var fileHash = Convert.ToHexString(SHA256.HashData(fileBytes));

            var existingBatch = await dbContext.ImportBatches
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    importBatch => importBatch.FileHash == fileHash &&
                                   importBatch.Status != ImportBatchStatus.Failed,
                    cancellationToken);

            if (existingBatch is not null)
            {
                File.Delete(temporaryFilePath);
                return Results.Conflict(new
                {
                    Message = "This file has already been imported.",
                    Import = ToResponse(existingBatch)
                });
            }

            var batch = new ImportBatch(Guid.NewGuid(), fileHash, file.FileName, totalRows);

            using var enqueueActivity = LedgerLiteTelemetry.Source.StartActivity(
                "ImportBatch.Enqueue",
                ActivityKind.Producer);
            enqueueActivity?.SetTag("ledgerlite.import.batch_id", batch.Id);
            enqueueActivity?.SetTag("ledgerlite.import.total_rows", totalRows);

            var job = new ImportJob(
                batch.Id,
                temporaryFilePath,
                enqueueActivity?.Context ?? default);

            try
            {
                dbContext.ImportBatches.Add(batch);
                await dbContext.SaveChangesAsync(cancellationToken);
                await queue.Writer.WriteAsync(job, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                enqueueActivity?.SetStatus(ActivityStatusCode.Error, ex.Message);
                enqueueActivity?.AddException(ex);
                throw;
            }

            return TypedResults.Accepted(
                $"/api/imports/{batch.Id}",
                ToResponse(batch));
        }
        catch
        {
            if (File.Exists(temporaryFilePath))
            {
                File.Delete(temporaryFilePath);
            }

            throw;
        }
    }

    private static async Task<IResult> GetImportStatus(
        Guid id,
        ApplicationDbContext dbContext,
        CancellationToken cancellationToken)
    {
        var batch = await dbContext.ImportBatches
            .AsNoTracking()
            .SingleOrDefaultAsync(importBatch => importBatch.Id == id, cancellationToken);

        if (batch is null)
        {
            return TypedResults.Problem(
                title: "Import not found.",
                detail: $"Import '{id}' does not exist.",
                statusCode: StatusCodes.Status404NotFound);
        }

        return TypedResults.Ok(ToResponse(batch));
    }

    private static ImportStatusResponse ToResponse(ImportBatch batch) => new()
    {
        Id = batch.Id,
        Status = batch.Status.ToString(),
        TotalRows = batch.TotalRows,
        ProcessedRows = batch.ProcessedRows,
        ErrorMessage = batch.ErrorMessage,
        CreatedAt = batch.CreatedAt,
        CompletedAt = batch.CompletedAt
    };
}

public sealed record ImportStatusResponse
{
    public Guid Id { get; init; }
    public string Status { get; init; } = string.Empty;
    public int TotalRows { get; init; }
    public int ProcessedRows { get; init; }
    public string? ErrorMessage { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
}
