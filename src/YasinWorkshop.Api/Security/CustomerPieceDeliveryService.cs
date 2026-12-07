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

public sealed record CustomerPieceDeliveryResult
{
    public bool IsSuccess { get; init; }
    public string ResultCode { get; init; } = "ok";
    public string Message { get; init; } = string.Empty;
    public CustomerPiece? Piece { get; init; }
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
        var idempotencyKey = request.IdempotencyKey?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Failed("invalid-request", "IdempotencyKey is required.");
        }

        var customer = await _dbContext.Customers
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == request.CustomerId && !x.IsArchived, cancellationToken);
        if (customer is null)
        {
            return Failed("customer-not-found", "Customer was not found.");
        }

        var piece = await _dbContext.CustomerPieces
            .FirstOrDefaultAsync(x => x.Id == request.PieceId && x.CustomerId == request.CustomerId, cancellationToken);
        if (piece is null)
        {
            return Failed("piece-not-found", "The piece was not found for this customer.");
        }

        if (piece.IsDelivered)
        {
            return new CustomerPieceDeliveryResult
            {
                IsSuccess = true,
                ResultCode = "idempotent-replay",
                Message = "The piece delivery replay was resolved without changing the piece again.",
                Piece = piece
            };
        }

        var existingIdempotency = await _dbContext.IdempotencyKeys
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.OperationScope == OperationScope &&
                x.IdempotencyKeyValue == idempotencyKey,
                cancellationToken);
        if (existingIdempotency is not null)
        {
            return new CustomerPieceDeliveryResult
            {
                IsSuccess = true,
                ResultCode = "idempotent-replay",
                Message = "The piece delivery replay was resolved without changing the piece again.",
                Piece = piece
            };
        }

        var now = DateTime.UtcNow;
        piece.IsDelivered = true;
        piece.DeliveredAt = now;
        piece.DeliveredBy = NormalizeOptional(request.DeliveredBy);
        piece.DeliveryIdempotencyKey = idempotencyKey;

        _dbContext.IdempotencyKeys.Add(new IdempotencyKey
        {
            Id = Guid.NewGuid(),
            OperationScope = OperationScope,
            IdempotencyKeyValue = idempotencyKey,
            RequestHash = JsonSerializer.Serialize(new
            {
                customerId = request.CustomerId,
                pieceId = request.PieceId
            }),
            Status = "Completed",
            ResponsePayload = JsonSerializer.Serialize(new
            {
                customerId = request.CustomerId,
                pieceId = request.PieceId,
                isDelivered = true,
                deliveredAt = now
            }),
            CreatedAt = now
        });

        await _dbContext.SaveChangesAsync(cancellationToken);

        return new CustomerPieceDeliveryResult
        {
            IsSuccess = true,
            ResultCode = "delivered",
            Message = "Customer piece marked as delivered.",
            Piece = piece
        };
    }

    public async Task<List<CustomerPiece>> ListAsync(
        Guid customerId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.CustomerPieces
            .AsNoTracking()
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
