using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Data;

namespace YasinWorkshop.Api.Security;

public sealed record DeliverCustomerPieceRequest
{
    public Guid CustomerId { get; init; }
    public Guid PieceId { get; init; }
    public string? IdempotencyKey { get; init; }
    public string? DeliveredBy { get; init; }
}

public sealed record DeliverCustomerPiecesRequest
{
    public Guid CustomerId { get; init; }
    public List<Guid> PieceIds { get; init; } = new();
    public string? IdempotencyKey { get; init; }
    public string? DeliveredBy { get; init; }
}

public sealed record CustomerPieceDeliveryResult
{
    public bool IsSuccess { get; init; }
    public string ResultCode { get; init; } = "ok";
    public string Message { get; init; } = string.Empty;
    public CustomerPiece? Piece { get; init; }
    public List<CustomerPiece> Pieces { get; init; } = new();
    public int DeliveredCount { get; init; }
    public int RemainingCount { get; init; }
}

public sealed class CustomerPieceDeliveryService
{
    public const string OperationScope = "customer-piece-delivery";

    private readonly YasinWorkshopDbContext _dbContext;

    public CustomerPieceDeliveryService(YasinWorkshopDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<CustomerPieceDeliveryResult> DeliverAsync(
        DeliverCustomerPieceRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await DeliverManyAsync(new DeliverCustomerPiecesRequest
        {
            CustomerId = request.CustomerId,
            PieceIds = new List<Guid> { request.PieceId },
            IdempotencyKey = request.IdempotencyKey,
            DeliveredBy = request.DeliveredBy
        }, cancellationToken);

        return result;
    }

    public async Task<CustomerPieceDeliveryResult> DeliverManyAsync(
        DeliverCustomerPiecesRequest request,
        CancellationToken cancellationToken = default)
    {
        var idempotencyKey = request.IdempotencyKey?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Failed("invalid-request", "IdempotencyKey is required.");
        }

        var pieceIds = request.PieceIds
            .Where(x => x != Guid.Empty)
            .Distinct()
            .OrderBy(x => x)
            .ToList();
        if (pieceIds.Count == 0)
        {
            return Failed("invalid-request", "At least one piece is required.");
        }

        var customer = await _dbContext.Customers
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == request.CustomerId && !x.IsArchived, cancellationToken);
        if (customer is null)
        {
            return Failed("customer-not-found", "Customer was not found.");
        }

        var requestHash = JsonSerializer.Serialize(new
        {
            customerId = request.CustomerId,
            pieceIds
        });
        var existingIdempotency = await _dbContext.IdempotencyKeys
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.OperationScope == OperationScope &&
                x.IdempotencyKeyValue == idempotencyKey,
                cancellationToken);
        if (existingIdempotency is not null)
        {
            if (!string.Equals(existingIdempotency.RequestHash, requestHash, StringComparison.OrdinalIgnoreCase))
            {
                return Failed("conflict", "The delivery idempotency key was already used with different pieces.");
            }

            var replayPieces = await _dbContext.CustomerPieces
                .AsNoTracking()
                .Where(x => x.CustomerId == request.CustomerId && pieceIds.Contains(x.Id))
                .ToListAsync(cancellationToken);
            var replayRemainingCount = await _dbContext.CustomerPieces
                .CountAsync(x => x.CustomerId == request.CustomerId && !x.IsDelivered, cancellationToken);
            return new CustomerPieceDeliveryResult
            {
                IsSuccess = true,
                ResultCode = "idempotent-replay",
                Message = "The piece delivery replay was resolved without changing the pieces again.",
                Piece = replayPieces.FirstOrDefault(),
                Pieces = replayPieces,
                DeliveredCount = 0,
                RemainingCount = replayRemainingCount
            };
        }

        var pieces = await _dbContext.CustomerPieces
            .Where(x => x.CustomerId == request.CustomerId && pieceIds.Contains(x.Id))
            .ToListAsync(cancellationToken);
        if (pieces.Count != pieceIds.Count)
        {
            return Failed("piece-not-found", "One or more pieces were not found for this customer.");
        }

        var deliveredPieces = pieces.Where(x => !x.IsDelivered).ToList();
        if (deliveredPieces.Count == 0)
        {
            var remainingBeforeReplay = await _dbContext.CustomerPieces
                .CountAsync(x => x.CustomerId == request.CustomerId && !x.IsDelivered, cancellationToken);
            return new CustomerPieceDeliveryResult
            {
                IsSuccess = true,
                ResultCode = "idempotent-replay",
                Message = "The piece delivery replay was resolved without changing the pieces again.",
                Piece = pieces.FirstOrDefault(),
                Pieces = pieces,
                DeliveredCount = 0,
                RemainingCount = remainingBeforeReplay
            };
        }

        var now = DateTime.UtcNow;
        foreach (var piece in deliveredPieces)
        {
            piece.IsDelivered = true;
            piece.DeliveredAt = now;
            piece.DeliveredBy = NormalizeOptional(request.DeliveredBy);
            piece.DeliveryIdempotencyKey = $"{idempotencyKey}-piece-{piece.Id:D}";
        }

        _dbContext.IdempotencyKeys.Add(new IdempotencyKey
        {
            Id = Guid.NewGuid(),
            OperationScope = OperationScope,
            IdempotencyKeyValue = idempotencyKey,
            RequestHash = requestHash,
            Status = "Completed",
            ResponsePayload = JsonSerializer.Serialize(new
            {
                customerId = request.CustomerId,
                pieceIds,
                deliveredCount = deliveredPieces.Count,
                isDelivered = true,
                deliveredAt = now
            }),
            CreatedAt = now
        });

        await _dbContext.SaveChangesAsync(cancellationToken);

        var remainingCountAfterDelivery = await _dbContext.CustomerPieces
            .CountAsync(x => x.CustomerId == request.CustomerId && !x.IsDelivered, cancellationToken);
        return new CustomerPieceDeliveryResult
        {
            IsSuccess = true,
            ResultCode = "delivered",
            Message = "Customer pieces marked as delivered.",
            Piece = deliveredPieces.FirstOrDefault(),
            Pieces = deliveredPieces,
            DeliveredCount = deliveredPieces.Count,
            RemainingCount = remainingCountAfterDelivery
        };
    }

    public async Task<List<CustomerPiece>> ListAsync(
        Guid customerId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.CustomerPieces
            .AsNoTracking()
            .Include(x => x.Batch)
            .Where(x => x.CustomerId == customerId)
            .OrderBy(x => x.IsDelivered)
            .ThenByDescending(x => x.OperationDate)
            .ThenByDescending(x => x.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    private static string? NormalizeOptional(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrWhiteSpace(normalized) ? null : normalized;
    }

    private static CustomerPieceDeliveryResult Failed(string code, string message)
    {
        return new CustomerPieceDeliveryResult
        {
            IsSuccess = false,
            ResultCode = code,
            Message = message
        };
    }
}
