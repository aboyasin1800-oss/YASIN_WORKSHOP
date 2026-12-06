using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Data;

namespace YasinWorkshop.Api.Security;

public sealed record CustomerPieceInput
{
    public Guid? PieceId { get; init; }
    public string PieceName { get; init; } = string.Empty;
    public string PageNumber { get; init; } = string.Empty;
}

public sealed record CreateCustomerPieceBatchRequest
{
    public Guid CustomerId { get; init; }
    public Guid? BatchId { get; init; }
    public DateTime OperationDate { get; init; }
    public string? IdempotencyKey { get; init; }
    public string? Notes { get; init; }
    public List<CustomerPieceInput> Pieces { get; init; } = new();
}

public sealed record CustomerPieceBatchResult
{
    public bool IsSuccess { get; init; }
    public string ResultCode { get; init; } = "ok";
    public string Message { get; init; } = string.Empty;
    public CustomerPieceBatch? Batch { get; init; }
}

public sealed class CustomerPieceBatchService
{
    public const string OperationScope = "customer-piece-batch";
    private readonly YasinWorkshopDbContext _dbContext;

    public CustomerPieceBatchService(YasinWorkshopDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<CustomerPieceBatchResult> CreateAsync(
        CreateCustomerPieceBatchRequest request,
        string createdBy = "system",
        CancellationToken cancellationToken = default)
    {
        var idempotencyKey = request.IdempotencyKey?.Trim();
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Failed("invalid-request", "IdempotencyKey is required.");
        }

        var operationDate = NormalizeOperationDate(request.OperationDate);
        if (operationDate is null)
        {
            return Failed("invalid-request", "Operation date is required.");
        }

        var normalizedPieces = request.Pieces
            .Select(piece => new CustomerPieceInput
            {
                PieceId = piece.PieceId,
                PieceName = piece.PieceName?.Trim() ?? string.Empty,
                PageNumber = piece.PageNumber?.Trim() ?? string.Empty
            })
            .ToList();

        if (normalizedPieces.Count == 0)
        {
            return Failed("invalid-request", "At least one piece is required.");
        }

        for (var index = 0; index < normalizedPieces.Count; index++)
        {
            if (string.IsNullOrWhiteSpace(normalizedPieces[index].PieceName))
            {
                return Failed("invalid-request", $"Piece name is required at row {index + 1}.");
            }

            if (string.IsNullOrWhiteSpace(normalizedPieces[index].PageNumber))
            {
                return Failed("invalid-request", $"Page number is required at row {index + 1}.");
            }
        }

        var requestHash = ComputeRequestHash(request.CustomerId, operationDate.Value, request.Notes, normalizedPieces);
        var existingIdempotency = await _dbContext.IdempotencyKeys
            .FirstOrDefaultAsync(x =>
                x.OperationScope == OperationScope &&
                x.IdempotencyKeyValue == idempotencyKey,
                cancellationToken);

        if (existingIdempotency is not null)
        {
            var replayBatch = await TryResolveReplayBatchAsync(existingIdempotency.ResponsePayload, cancellationToken);
            if (!string.Equals(existingIdempotency.RequestHash, requestHash, StringComparison.OrdinalIgnoreCase))
            {
                if (replayBatch is not null && ReplayMatchesRequest(replayBatch, request, operationDate.Value, normalizedPieces))
                {
                    return new CustomerPieceBatchResult
                    {
                        IsSuccess = true,
                        ResultCode = "idempotent-replay",
                        Message = "The piece batch replay was resolved without creating duplicates.",
                        Batch = replayBatch
                    };
                }

                return Failed("conflict", "The idempotency key was already used with a different piece batch.");
            }

            if (replayBatch is not null)
            {
                return new CustomerPieceBatchResult
                {
                    IsSuccess = true,
                    ResultCode = "idempotent-replay",
                    Message = "The piece batch replay was resolved without creating duplicates.",
                    Batch = replayBatch
                };
            }

            return Failed("conflict", "The replay record exists but the original piece batch could not be resolved.");
        }

        var customer = await _dbContext.Customers
            .FirstOrDefaultAsync(x => x.Id == request.CustomerId && !x.IsArchived, cancellationToken);
        if (customer is null)
        {
            return Failed("customer-not-found", "Customer was not found.");
        }

        var year = operationDate.Value.Year;
        var month = operationDate.Value.Month;
        var monthlyPrice = await _dbContext.CustomerMonthlyPrices
            .FirstOrDefaultAsync(x =>
                x.CustomerId == request.CustomerId &&
                x.Year == year &&
                x.Month == month,
                cancellationToken);
        if (monthlyPrice is null)
        {
            return Failed("monthly-price-missing", "سعر قطعة العميل لهذا الشهر غير محدد. يرجى إعداد سعر القطعة للشهر قبل الحفظ.");
        }

        if (request.BatchId is Guid requestedBatchId && requestedBatchId != Guid.Empty)
        {
            if (await _dbContext.CustomerPieceBatches.AnyAsync(x => x.Id == requestedBatchId, cancellationToken))
            {
                return Failed("conflict", "A piece batch with this batch id already exists.");
            }
        }

        var pieceIds = normalizedPieces
            .Where(x => x.PieceId is Guid)
            .Select(x => x.PieceId!.Value)
            .ToList();
        if (pieceIds.Any(x => x == Guid.Empty) || pieceIds.Count != pieceIds.Distinct().Count())
        {
            return Failed("invalid-request", "Piece ids must be unique within the piece batch.");
        }

        if (pieceIds.Count > 0)
        {
            if (await _dbContext.CustomerPieces.AnyAsync(x => pieceIds.Contains(x.Id), cancellationToken))
            {
                return Failed("conflict", "One or more piece ids already belong to another record.");
            }
        }

        var batchId = request.BatchId is Guid clientBatchId && clientBatchId != Guid.Empty
            ? clientBatchId
            : Guid.NewGuid();
        var appliedUnitPrice = monthlyPrice.MonthlyRate;
        var pieceCount = normalizedPieces.Count;
        var totalAmount = appliedUnitPrice * pieceCount;
        var now = DateTime.UtcNow;

        var batch = new CustomerPieceBatch
        {
            Id = batchId,
            CustomerId = request.CustomerId,
            OperationDate = operationDate.Value,
            Year = year,
            Month = month,
            MonthlyPriceId = monthlyPrice.Id,
            AppliedUnitPrice = appliedUnitPrice,
            Currency = monthlyPrice.Currency,
            PieceCount = pieceCount,
            TotalAmount = totalAmount,
            Status = "Posted",
            IdempotencyKey = idempotencyKey,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            CreatedAt = now,
            UpdatedAt = now,
            CreatedBy = string.IsNullOrWhiteSpace(createdBy) ? "system" : createdBy.Trim()
        };

        foreach (var pieceInput in normalizedPieces)
        {
            batch.Pieces.Add(new CustomerPiece
            {
                Id = pieceInput.PieceId is Guid suppliedPieceId && suppliedPieceId != Guid.Empty
                    ? suppliedPieceId
                    : Guid.NewGuid(),
                BatchId = batch.Id,
                CustomerId = request.CustomerId,
                OperationDate = operationDate.Value,
                PieceName = pieceInput.PieceName,
                PageNumber = pieceInput.PageNumber,
                AppliedUnitPrice = appliedUnitPrice,
                Currency = monthlyPrice.Currency,
                Status = "Posted",
                CreatedAt = now
            });
        }

        _dbContext.CustomerPieceBatches.Add(batch);
        _dbContext.FinancialPostings.Add(new FinancialPosting
        {
            Id = Guid.NewGuid(),
            PostingType = "CustomerPieceBatchCharge",
            SourceType = "Customer",
            SourceReference = request.CustomerId.ToString("D"),
            OperationDate = operationDate.Value,
            Year = year,
            Month = month,
            Amount = totalAmount,
            Direction = "Debit",
            Status = "Posted",
            ReversalReference = batch.Id.ToString("D"),
            CreatedAt = now
        });

        var responsePayload = JsonSerializer.Serialize(new
        {
            batchId = batch.Id,
            customerId = batch.CustomerId,
            operationDate = batch.OperationDate,
            pieceCount = batch.PieceCount,
            totalAmount = batch.TotalAmount,
            serverVersion = GetBatchVersion(batch)
        });

        _dbContext.IdempotencyKeys.Add(new IdempotencyKey
        {
            Id = Guid.NewGuid(),
            OperationScope = OperationScope,
            IdempotencyKeyValue = idempotencyKey,
            RequestHash = requestHash,
            Status = "Completed",
            ResponsePayload = responsePayload,
            CreatedAt = now
        });

        await _dbContext.SaveChangesAsync(cancellationToken);

        return new CustomerPieceBatchResult
        {
            IsSuccess = true,
            ResultCode = "created",
            Message = "Customer piece batch created successfully.",
            Batch = batch
        };
    }

    public async Task<List<CustomerPieceBatch>> ListAsync(Guid customerId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.CustomerPieceBatches
            .AsNoTracking()
            .Include(x => x.Pieces)
            .Where(x => x.CustomerId == customerId)
            .OrderByDescending(x => x.OperationDate)
            .ThenByDescending(x => x.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<CustomerPieceBatch?> GetAsync(Guid customerId, Guid batchId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.CustomerPieceBatches
            .AsNoTracking()
            .Include(x => x.Pieces)
            .FirstOrDefaultAsync(x => x.CustomerId == customerId && x.Id == batchId, cancellationToken);
    }

    public async Task<List<CustomerPieceBatch>> GetChangedBatchesAsync(DateTime fromDate, CancellationToken cancellationToken = default)
    {
        return await _dbContext.CustomerPieceBatches
            .AsNoTracking()
            .Include(x => x.Pieces)
            .Where(x => (x.UpdatedAt ?? x.CreatedAt) > fromDate)
            .OrderBy(x => x.UpdatedAt ?? x.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public static string GetBatchVersion(CustomerPieceBatch batch)
    {
        return (batch.UpdatedAt ?? batch.CreatedAt).ToString("O");
    }

    private async Task<CustomerPieceBatch?> TryResolveReplayBatchAsync(string? responsePayload, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(responsePayload))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(responsePayload);
            if (!document.RootElement.TryGetProperty("batchId", out var batchIdElement) ||
                !batchIdElement.TryGetGuid(out var batchId))
            {
                return null;
            }

            return await _dbContext.CustomerPieceBatches
                .AsNoTracking()
                .Include(x => x.Pieces)
                .FirstOrDefaultAsync(x => x.Id == batchId, cancellationToken);
        }
        catch
        {
            return null;
        }
    }

    private static bool ReplayMatchesRequest(
        CustomerPieceBatch replayBatch,
        CreateCustomerPieceBatchRequest request,
        DateTime operationDate,
        List<CustomerPieceInput> normalizedPieces)
    {
        if (replayBatch.CustomerId != request.CustomerId)
        {
            return false;
        }

        if (replayBatch.OperationDate.Date != operationDate.Date)
        {
            return false;
        }

        if (request.BatchId is Guid requestedBatchId && requestedBatchId != Guid.Empty && replayBatch.Id != requestedBatchId)
        {
            return false;
        }

        if (replayBatch.Pieces.Count != normalizedPieces.Count)
        {
            return false;
        }

        var replayPieces = replayBatch.Pieces
            .OrderBy(piece => piece.Id.ToString("D"), StringComparer.Ordinal)
            .ThenBy(piece => piece.PieceName, StringComparer.Ordinal)
            .ThenBy(piece => piece.PageNumber, StringComparer.Ordinal)
            .ToList();
        var requestedPieces = normalizedPieces
            .OrderBy(piece => piece.PieceId?.ToString("D") ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(piece => piece.PieceName, StringComparer.Ordinal)
            .ThenBy(piece => piece.PageNumber, StringComparer.Ordinal)
            .ToList();

        for (var index = 0; index < replayPieces.Count; index++)
        {
            var replayPiece = replayPieces[index];
            var requestedPiece = requestedPieces[index];

            if (!string.Equals(replayPiece.PieceName, requestedPiece.PieceName, StringComparison.Ordinal) ||
                !string.Equals(replayPiece.PageNumber, requestedPiece.PageNumber, StringComparison.Ordinal))
            {
                return false;
            }

            if (requestedPiece.PieceId is Guid requestedPieceId && replayPiece.Id != requestedPieceId)
            {
                return false;
            }
        }

        return true;
    }

    private static DateTime? NormalizeOperationDate(DateTime operationDate)
    {
        if (operationDate == default)
        {
            return null;
        }

        return new DateTime(operationDate.Year, operationDate.Month, operationDate.Day, 0, 0, 0, DateTimeKind.Utc);
    }

    private static string ComputeRequestHash(Guid customerId, DateTime operationDate, string? notes, List<CustomerPieceInput> pieces)
    {
        var canonical = JsonSerializer.Serialize(new
        {
            customerId,
            operationDate = operationDate.ToString("yyyy-MM-dd"),
            notes = notes?.Trim() ?? string.Empty,
            pieces = pieces
                .OrderBy(piece => piece.PieceId?.ToString("D") ?? string.Empty, StringComparer.Ordinal)
                .ThenBy(piece => piece.PieceName, StringComparer.Ordinal)
                .ThenBy(piece => piece.PageNumber, StringComparer.Ordinal)
                .Select(piece => new
                {
                    pieceId = piece.PieceId,
                    pieceName = piece.PieceName,
                    pageNumber = piece.PageNumber
                }).ToList()
        });

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }

    private static CustomerPieceBatchResult Failed(string resultCode, string message)
    {
        return new CustomerPieceBatchResult
        {
            IsSuccess = false,
            ResultCode = resultCode,
            Message = message
        };
    }
}
