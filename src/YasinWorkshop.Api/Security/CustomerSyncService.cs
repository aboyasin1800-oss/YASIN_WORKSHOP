using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Data;

namespace YasinWorkshop.Api.Security;

public sealed record CustomerSyncRequest
{
    public Guid OperationId { get; init; }
    public Guid ClientId { get; init; }
    public string EntityType { get; init; } = "customer";
    public string EntityId { get; init; } = string.Empty;
    public string OperationType { get; init; } = "create";
    public string Payload { get; init; } = "{}";
    public string BaseVersion { get; init; } = string.Empty;
    public string IdempotencyKey { get; init; } = string.Empty;
}

public sealed record CustomerSyncResult
{
    public bool IsSuccess { get; init; }
    public string ResultCode { get; init; } = "ok";
    public string Message { get; init; } = string.Empty;
    public string ServerVersion { get; init; } = string.Empty;
    public Customer? Customer { get; init; }
    public CustomerPieceBatch? PieceBatch { get; init; }
}

public sealed record CustomerSyncPullItem
{
    public string EntityType { get; init; } = "customer";
    public string EntityId { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string Payload { get; init; } = "{}";
}

public sealed record CustomerSyncPullResult
{
    public string NextVersion { get; init; } = string.Empty;
    public bool HasMore { get; init; }
    public List<CustomerSyncPullItem> Items { get; init; } = new();
}

public sealed class CustomerSyncService
{
    private const string OperationScope = "customer-sync";
    private readonly YasinWorkshopDbContext _dbContext;

    public CustomerSyncService(YasinWorkshopDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<CustomerSyncResult> ApplyCustomerSyncAsync(CustomerSyncRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            return new CustomerSyncResult { IsSuccess = false, ResultCode = "invalid-request", Message = "IdempotencyKey is required." };
        }

        if (string.Equals(request.EntityType, "customer_piece_batch", StringComparison.OrdinalIgnoreCase))
        {
            return await ApplyPieceBatchSyncAsync(request);
        }

        if (!string.Equals(request.EntityType, "customer", StringComparison.OrdinalIgnoreCase))
        {
            return new CustomerSyncResult { IsSuccess = false, ResultCode = "unsupported-entity", Message = "Only customer and customer_piece_batch sync are supported." };
        }

        var existingIdempotency = await _dbContext.IdempotencyKeys
            .FirstOrDefaultAsync(x => x.OperationScope == OperationScope && x.IdempotencyKeyValue == request.IdempotencyKey);

        if (existingIdempotency is not null)
        {
            return new CustomerSyncResult
            {
                IsSuccess = true,
                ResultCode = "idempotent-replay",
                Message = "Operation replayed from safe idempotency record.",
                ServerVersion = existingIdempotency.ResponsePayload ?? string.Empty,
                Customer = await TryResolveCustomerByIdempotencyAsync(request)
            };
        }

        var payloadNode = JsonNode.Parse(request.Payload) as JsonObject ?? new JsonObject();
        var name = payloadNode["name"]?.GetValue<string>() ?? "Customer";
        var email = payloadNode["email"]?.GetValue<string>() ?? string.Empty;
        var contactName = payloadNode["contactName"]?.GetValue<string>();
        var phone = payloadNode["phone"]?.GetValue<string>();
        var whatsApp = payloadNode["whatsApp"]?.GetValue<string>() ?? payloadNode["whats_app"]?.GetValue<string>();
        var relationshipType = payloadNode["relationshipType"]?.GetValue<string>() ?? "Wholesale";
        var deliveryLocation = payloadNode["deliveryLocation"]?.GetValue<string>() ?? payloadNode["delivery_location"]?.GetValue<string>();
        var status = payloadNode["status"]?.GetValue<string>() ?? "Active";
        var isArchived = payloadNode["isArchived"]?.GetValue<bool>() ?? false;
        var notes = payloadNode["notes"]?.GetValue<string>();

        if (string.Equals(request.OperationType, "create", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(request.OperationType, "upsert", StringComparison.OrdinalIgnoreCase))
        {
            var customer = await ResolveCustomerByNameOrEmailAsync(name, email);
            if (customer is not null)
            {
                var version = GetCustomerVersion(customer);
                if (!string.IsNullOrWhiteSpace(request.BaseVersion) && !string.Equals(request.BaseVersion, version, StringComparison.Ordinal))
                {
                    return new CustomerSyncResult { IsSuccess = false, ResultCode = "conflict", Message = "Customer version differs from base version." };
                }

                return await SaveIdempotencyAndReturnAsync(request, customer, "create-existing");
            }

            customer = new Customer
            {
                Id = Guid.NewGuid(),
                Name = name,
                ContactName = contactName,
                Phone = phone,
                WhatsApp = string.IsNullOrWhiteSpace(whatsApp) ? null : whatsApp.Trim(),
                Email = email,
                RelationshipType = relationshipType,
                DeliveryLocation = string.IsNullOrWhiteSpace(deliveryLocation) ? null : deliveryLocation.Trim(),
                Status = status,
                IsArchived = isArchived,
                Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            _dbContext.Customers.Add(customer);
            await _dbContext.SaveChangesAsync();

            return await SaveIdempotencyAndReturnAsync(request, customer, "created");
        }

        if (string.Equals(request.OperationType, "update", StringComparison.OrdinalIgnoreCase))
        {
            var customer = await ResolveCustomerByExternalIdAsync(request.EntityId, name, email);
            if (customer is null)
            {
                return new CustomerSyncResult { IsSuccess = false, ResultCode = "not-found", Message = "Customer not found for update." };
            }

            var currentVersion = GetCustomerVersion(customer);
            if (!string.IsNullOrWhiteSpace(request.BaseVersion) && !string.Equals(request.BaseVersion, currentVersion, StringComparison.Ordinal))
            {
                return new CustomerSyncResult { IsSuccess = false, ResultCode = "conflict", Message = "Conflict: server version differs from supplied base version." };
            }

            customer.Name = name;
            customer.ContactName = contactName;
            customer.Phone = phone;
            customer.WhatsApp = string.IsNullOrWhiteSpace(whatsApp) ? null : whatsApp.Trim();
            customer.Email = email;
            customer.RelationshipType = relationshipType;
            customer.DeliveryLocation = string.IsNullOrWhiteSpace(deliveryLocation) ? null : deliveryLocation.Trim();
            customer.Status = status;
            customer.IsArchived = isArchived;
            customer.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
            customer.UpdatedAt = DateTime.UtcNow;
            await _dbContext.SaveChangesAsync();

            return await SaveIdempotencyAndReturnAsync(request, customer, "updated");
        }

        return new CustomerSyncResult { IsSuccess = false, ResultCode = "unsupported-operation", Message = "Unsupported sync operation." };
    }

    private async Task<CustomerSyncResult> ApplyPieceBatchSyncAsync(CustomerSyncRequest request)
    {
        JsonObject payloadNode;
        try
        {
            payloadNode = JsonNode.Parse(request.Payload) as JsonObject ?? new JsonObject();
        }
        catch
        {
            return new CustomerSyncResult
            {
                IsSuccess = false,
                ResultCode = "invalid-request",
                Message = "Piece batch payload is invalid."
            };
        }

        var customerIdValue = payloadNode["customerId"]?.GetValue<string>()
            ?? payloadNode["CustomerId"]?.GetValue<string>()
            ?? request.EntityId;
        if (!Guid.TryParse(customerIdValue, out var customerId))
        {
            return new CustomerSyncResult
            {
                IsSuccess = false,
                ResultCode = "invalid-request",
                Message = "CustomerId is required for a piece batch."
            };
        }

        var operationDateValue = payloadNode["operationDate"]?.GetValue<string>()
            ?? payloadNode["OperationDate"]?.GetValue<string>();
        if (!DateTime.TryParse(operationDateValue, out var operationDate))
        {
            return new CustomerSyncResult
            {
                IsSuccess = false,
                ResultCode = "invalid-request",
                Message = "OperationDate is required for a piece batch."
            };
        }

        Guid? batchId = null;
        var batchIdValue = payloadNode["batchId"]?.GetValue<string>()
            ?? payloadNode["BatchId"]?.GetValue<string>();
        if (!string.IsNullOrWhiteSpace(batchIdValue) && Guid.TryParse(batchIdValue, out var parsedBatchId))
        {
            batchId = parsedBatchId;
        }

        var pieces = new List<CustomerPieceInput>();
        if (payloadNode["pieces"] is JsonArray pieceArray)
        {
            foreach (var pieceNode in pieceArray)
            {
                if (pieceNode is not JsonObject pieceObject)
                {
                    continue;
                }

                Guid? pieceId = null;
                var pieceIdValue = pieceObject["pieceId"]?.GetValue<string>()
                    ?? pieceObject["PieceId"]?.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(pieceIdValue) && Guid.TryParse(pieceIdValue, out var parsedPieceId))
                {
                    pieceId = parsedPieceId;
                }

                pieces.Add(new CustomerPieceInput
                {
                    PieceId = pieceId,
                    PieceName = pieceObject["pieceName"]?.GetValue<string>()
                        ?? pieceObject["PieceName"]?.GetValue<string>()
                        ?? string.Empty,
                    PageNumber = pieceObject["pageNumber"]?.GetValue<string>()
                        ?? pieceObject["PageNumber"]?.GetValue<string>()
                        ?? string.Empty
                });
            }
        }

        var notes = payloadNode["notes"]?.GetValue<string>()
            ?? payloadNode["Notes"]?.GetValue<string>();

        var service = new CustomerPieceBatchService(_dbContext);
        var result = await service.CreateAsync(new CreateCustomerPieceBatchRequest
        {
            CustomerId = customerId,
            BatchId = batchId,
            OperationDate = operationDate,
            IdempotencyKey = request.IdempotencyKey,
            Notes = notes,
            Pieces = pieces
        }, "sync");

        if (!result.IsSuccess)
        {
            var resultCode = result.ResultCode == "conflict" ? "conflict" : result.ResultCode;
            return new CustomerSyncResult
            {
                IsSuccess = false,
                ResultCode = resultCode,
                Message = result.Message
            };
        }

        return new CustomerSyncResult
        {
            IsSuccess = true,
            ResultCode = result.ResultCode,
            Message = result.Message,
            ServerVersion = CustomerPieceBatchService.GetBatchVersion(result.Batch!),
            PieceBatch = result.Batch
        };
    }

    public async Task<CustomerSyncPullResult> PullCustomerChangesAsync(string? fromVersion)
    {
        DateTime fromDate = DateTime.MinValue;
        if (!string.IsNullOrWhiteSpace(fromVersion) && DateTimeOffset.TryParse(fromVersion, out var parsed))
        {
            fromDate = parsed.UtcDateTime;
        }

        var customers = await _dbContext.Customers
            .AsNoTracking()
            .Where(x => x.UpdatedAt != null && x.UpdatedAt > fromDate || x.UpdatedAt == null && x.CreatedAt > fromDate)
            .OrderBy(x => x.CreatedAt)
            .ToListAsync();

        var items = customers
            .Select(customer => new CustomerSyncPullItem
            {
                EntityType = "customer",
                EntityId = customer.Id.ToString(),
                Version = GetCustomerVersion(customer),
                Payload = JsonSerializer.Serialize(new
                {
                    id = customer.Id,
                    name = customer.Name,
                    email = customer.Email,
                    phone = customer.Phone,
                    whatsApp = customer.WhatsApp,
                    contactName = customer.ContactName,
                    relationshipType = customer.RelationshipType,
                    deliveryLocation = customer.DeliveryLocation,
                    status = customer.Status,
                    isArchived = customer.IsArchived,
                    notes = customer.Notes,
                    updatedAt = customer.UpdatedAt ?? customer.CreatedAt
                })
            })
            .ToList();

        var pieceBatchService = new CustomerPieceBatchService(_dbContext);
        var changedBatches = await pieceBatchService.GetChangedBatchesAsync(fromDate);
        items.AddRange(changedBatches.Select(batch => new CustomerSyncPullItem
        {
            EntityType = "customer_piece_batch",
            EntityId = batch.Id.ToString("D"),
            Version = CustomerPieceBatchService.GetBatchVersion(batch),
            Payload = JsonSerializer.Serialize(new
            {
                id = batch.Id,
                customerId = batch.CustomerId,
                operationDate = batch.OperationDate,
                year = batch.Year,
                month = batch.Month,
                monthlyPriceId = batch.MonthlyPriceId,
                appliedUnitPrice = batch.AppliedUnitPrice,
                currency = batch.Currency,
                pieceCount = batch.PieceCount,
                totalAmount = batch.TotalAmount,
                status = batch.Status,
                idempotencyKey = batch.IdempotencyKey,
                notes = batch.Notes,
                createdAt = batch.CreatedAt,
                updatedAt = batch.UpdatedAt,
                pieces = batch.Pieces.Select(piece => new
                {
                    id = piece.Id,
                    pieceName = piece.PieceName,
                    pageNumber = piece.PageNumber,
                    appliedUnitPrice = piece.AppliedUnitPrice,
                    currency = piece.Currency,
                    operationDate = piece.OperationDate,
                    status = piece.Status,
                    isDelivered = piece.IsDelivered,
                    deliveredAt = piece.DeliveredAt,
                    deliveredBy = piece.DeliveredBy,
                    createdAt = piece.CreatedAt
                }).ToList()
            })
        }));

        var nextVersion = items.Count > 0 ? items[^1].Version : fromVersion ?? string.Empty;

        return new CustomerSyncPullResult
        {
            NextVersion = nextVersion,
            HasMore = false,
            Items = items
        };
    }

    private static string GetCustomerVersion(Customer customer)
    {
        return (customer.UpdatedAt ?? customer.CreatedAt).ToString("O");
    }

    private async Task<Customer?> ResolveCustomerByNameOrEmailAsync(string name, string email)
    {
        if (!string.IsNullOrWhiteSpace(email))
        {
            var byEmail = await _dbContext.Customers.FirstOrDefaultAsync(x => x.Email == email);
            if (byEmail is not null)
            {
                return byEmail;
            }
        }

        return await _dbContext.Customers.FirstOrDefaultAsync(x => x.Name == name);
    }

    private async Task<Customer?> ResolveCustomerByExternalIdAsync(string externalId, string fallbackName, string fallbackEmail)
    {
        if (Guid.TryParse(externalId, out var customerId))
        {
            return await _dbContext.Customers.FirstOrDefaultAsync(x => x.Id == customerId);
        }

        if (!string.IsNullOrWhiteSpace(fallbackEmail))
        {
            var byEmail = await _dbContext.Customers.FirstOrDefaultAsync(x => x.Email == fallbackEmail);
            if (byEmail is not null)
            {
                return byEmail;
            }
        }

        return await _dbContext.Customers.FirstOrDefaultAsync(x => x.Name == fallbackName);
    }

    private async Task<CustomerSyncResult> SaveIdempotencyAndReturnAsync(CustomerSyncRequest request, Customer customer, string action)
    {
        var payload = JsonSerializer.Serialize(new
        {
            action,
            customerId = customer.Id,
            customerName = customer.Name,
            email = customer.Email,
            version = GetCustomerVersion(customer)
        });

        var record = new IdempotencyKey
        {
            Id = Guid.NewGuid(),
            OperationScope = OperationScope,
            IdempotencyKeyValue = request.IdempotencyKey,
            Status = "Completed",
            RequestHash = request.Payload,
            ResponsePayload = payload,
            CreatedAt = DateTime.UtcNow
        };

        _dbContext.IdempotencyKeys.Add(record);
        await _dbContext.SaveChangesAsync();

        return new CustomerSyncResult
        {
            IsSuccess = true,
            ResultCode = action,
            Message = action switch
            {
                "created" => "Customer created successfully.",
                "updated" => "Customer updated successfully.",
                _ => "Customer sync replayed successfully."
            },
            ServerVersion = GetCustomerVersion(customer),
            Customer = customer
        };
    }

    private async Task<Customer?> TryResolveCustomerByIdempotencyAsync(CustomerSyncRequest request)
    {
        var record = await _dbContext.IdempotencyKeys
            .FirstOrDefaultAsync(x => x.OperationScope == OperationScope && x.IdempotencyKeyValue == request.IdempotencyKey);

        if (record is null || string.IsNullOrWhiteSpace(record.ResponsePayload))
        {
            return null;
        }

        try
        {
            using var payload = JsonDocument.Parse(record.ResponsePayload);
            var customerId = payload.RootElement.TryGetProperty("customerId", out var idElement) ? idElement.GetGuid() : default;
            if (customerId == Guid.Empty)
            {
                return null;
            }

            return await _dbContext.Customers.FirstOrDefaultAsync(x => x.Id == customerId);
        }
        catch
        {
            return null;
        }
    }
}
