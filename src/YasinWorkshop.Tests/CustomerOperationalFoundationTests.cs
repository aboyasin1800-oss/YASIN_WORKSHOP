using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Data;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Tests;

public sealed class CustomerOperationalFoundationTests
{
    [Fact]
    public async Task CorrectDeliveredPiece_PreservesChargeHistoryAndRejectsConflicts()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        var customer = new Customer { Id = Guid.NewGuid(), Name = "Correction", Status = "Active" };
        var batch = new CustomerPieceBatch
        {
            Id = Guid.NewGuid(), CustomerId = customer.Id, OperationDate = new DateTime(2026, 12, 1),
            CreatedAt = DateTime.UtcNow, IdempotencyKey = "batch", TotalAmount = 100m, PieceCount = 1
        };
        var piece = new CustomerPiece
        {
            Id = Guid.NewGuid(), BatchId = batch.Id, CustomerId = customer.Id,
            OperationDate = batch.OperationDate, PieceName = "old", PageNumber = "1",
            AppliedUnitPrice = 100m, IsDelivered = true, CreatedAt = DateTime.UtcNow
        };
        dbContext.Customers.Add(customer);
        dbContext.CustomerPieceBatches.Add(batch);
        dbContext.CustomerPieces.Add(piece);
        dbContext.FinancialPostings.Add(new FinancialPosting
        {
            Id = Guid.NewGuid(), SourceType = "Customer", SourceReference = customer.Id.ToString("D"),
            PostingType = "CustomerPieceBatchCharge", Amount = 100m, Direction = "Debit", CreatedAt = DateTime.UtcNow
        });
        await dbContext.SaveChangesAsync();
        var request = new CorrectCustomerPieceRequest
        {
            CustomerId = customer.Id, PieceId = piece.Id, OriginalPieceName = "old", OriginalPageNumber = "1",
            ExpectedVersion = CustomerPieceBatchService.GetPieceCorrectionVersion(batch),
            PieceName = "new", PageNumber = "2", Reason = "correction", ActorUserName = "owner", IdempotencyKey = "correct-1"
        };
        var service = new CustomerPieceBatchService(dbContext);
        var result = await service.CorrectPieceAsync(request);
        var replay = await service.CorrectPieceAsync(request);
        var conflict = await service.CorrectPieceAsync(request with { IdempotencyKey = "correct-2" });
        var staleVersion = await service.CorrectPieceAsync(request with
        {
            IdempotencyKey = "correct-3", OriginalPieceName = "new", OriginalPageNumber = "2"
        });
        var reusedKey = await service.CorrectPieceAsync(request with { PieceName = "different" });

        Assert.True(result.IsSuccess);
        Assert.True(replay.IsSuccess);
        Assert.Equal("idempotent-replay", replay.ResultCode);
        Assert.Equal("conflict", conflict.ResultCode);
        Assert.Equal("conflict", staleVersion.ResultCode);
        Assert.Equal("conflict", reusedKey.ResultCode);
        var saved = await dbContext.CustomerPieces.SingleAsync();
        Assert.Equal(piece.Id, saved.Id);
        Assert.Equal("new", saved.PieceName);
        Assert.True(saved.IsDelivered);
        Assert.Equal(batch.OperationDate, saved.OperationDate);
        Assert.Equal(100m, saved.AppliedUnitPrice);
        Assert.Equal(100m, (await dbContext.FinancialPostings.SingleAsync()).Amount);
        var audit = await dbContext.AuditLogs.SingleAsync();
        Assert.Contains("old", audit.BeforeJson);
        Assert.Contains("new", audit.AfterJson);
        Assert.Equal("owner", audit.ActorUserName);
        Assert.Equal("correction", audit.Reason);
    }

    [Fact]
    public async Task CreateCustomer_StoresCustomerAndRejectsDuplicateName()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var service = new CustomerOperationalService(dbContext);

        var created = await service.CreateCustomerAsync(new CreateCustomerRequest
        {
            Name = "Al Noor Textile",
            ContactName = "Ahmed",
            Phone = "0500000000",
            RelationshipType = "Wholesale",
            Status = "Active",
            Notes = "Preferred customer"
        });

        Assert.True(created.IsSuccess);
        Assert.NotNull(created.Customer);
        Assert.Equal("Al Noor Textile", created.Customer!.Name);

        var duplicate = await service.CreateCustomerAsync(new CreateCustomerRequest
        {
            Name = "Al Noor Textile",
            ContactName = "Another",
            Phone = "0555555555",
            RelationshipType = "Retail",
            Status = "Active"
        });

        Assert.False(duplicate.IsSuccess);
        Assert.Contains("already exists", duplicate.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SetMonthlyPrice_RejectsDuplicateYearMonthAndTracksCurrentPrice()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var service = new CustomerOperationalService(dbContext);

        var customer = await service.CreateCustomerAsync(new CreateCustomerRequest
        {
            Name = "Yasin Fashion",
            ContactName = "Yasin",
            Phone = "0550000000",
            RelationshipType = "Wholesale",
            Status = "Active"
        });

        Assert.True(customer.IsSuccess);

        var firstPrice = await service.SetMonthlyPriceAsync(customer.Customer!.Id, 2026, 11, 1500m, "SAR");
        var duplicatePrice = await service.SetMonthlyPriceAsync(customer.Customer.Id, 2026, 11, 1700m, "SAR");
        var currentPrice = await service.GetCurrentMonthlyPriceAsync(customer.Customer.Id, 2026, 11);

        Assert.True(firstPrice.IsSuccess);
        Assert.False(duplicatePrice.IsSuccess);
        Assert.NotNull(currentPrice);
        Assert.Equal(1500m, currentPrice!.MonthlyRate);
        Assert.Equal("SAR", currentPrice.Currency);
    }

    [Fact]
    public async Task CustomerStatement_UsesMonthlyPriceAndExistingFinancialPostingsOnly()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerService = new CustomerOperationalService(dbContext);
        var customer = await customerService.CreateCustomerAsync(new CreateCustomerRequest
        {
            Name = "Statement Customer",
            Phone = "0500000001",
            RelationshipType = "Wholesale",
            Status = "Active"
        });
        Assert.True(customer.IsSuccess);

        await customerService.SetMonthlyPriceAsync(customer.Customer!.Id, 2026, 11, 1500m, "SAR");
        dbContext.FinancialPostings.AddRange(
            new FinancialPosting
            {
                Id = Guid.NewGuid(),
                PostingType = "CustomerCharge",
                SourceType = "Customer",
                SourceReference = customer.Customer.Id.ToString("D"),
                OperationDate = new DateTime(2026, 11, 5),
                Year = 2026,
                Month = 11,
                Amount = 100m,
                Direction = "Debit",
                Status = "Posted",
                CreatedAt = DateTime.UtcNow
            },
            new FinancialPosting
            {
                Id = Guid.NewGuid(),
                PostingType = "CustomerPayment",
                SourceType = "Customer",
                SourceReference = customer.Customer.Id.ToString("D"),
                OperationDate = new DateTime(2026, 11, 6),
                Year = 2026,
                Month = 11,
                Amount = 40m,
                Direction = "Credit",
                Status = "Posted",
                CreatedAt = DateTime.UtcNow
            });
        await dbContext.SaveChangesAsync();

        var statementService = new StatementOperationalService(dbContext);
        var statement = await statementService.GetCustomerStatementAsync(customer.Customer.Id, 2026, 11);

        Assert.NotNull(statement);
        Assert.True(statement!.HasFinancialLedger);
        Assert.Equal(1500m, statement.MonthlyRate);
        Assert.Equal(100m, statement.TotalDebits);
        Assert.Equal(40m, statement.TotalCredits);
        Assert.Equal(60m, statement.DerivedBalance);
        Assert.Equal(2, statement.EntryCount);
    }

    [Fact]
    public async Task CreatePieceBatch_AppliesMonthlyPrice_CreatesPiecesAndFinancialPosting()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerService = new CustomerOperationalService(dbContext);
        var customer = await customerService.CreateCustomerAsync(new CreateCustomerRequest
        {
            Name = "Piece Batch Customer",
            RelationshipType = "Wholesale",
            Status = "Active"
        });
        Assert.True(customer.IsSuccess);

        await customerService.SetMonthlyPriceAsync(customer.Customer!.Id, 2026, 12, 5000m, "SAR");

        var batchService = new CustomerPieceBatchService(dbContext);
        var result = await batchService.CreateAsync(new CreateCustomerPieceBatchRequest
        {
            CustomerId = customer.Customer.Id,
            OperationDate = new DateTime(2026, 12, 6),
            IdempotencyKey = "piece-batch-proof-1",
            Pieces = Enumerable.Range(1, 20)
                .Select(index => new CustomerPieceInput
                {
                    PieceName = $"قطعة {index}",
                    PageNumber = index.ToString("D2")
                })
                .ToList()
        });

        Assert.True(result.IsSuccess, result.Message);
        Assert.NotNull(result.Batch);
        Assert.Equal(20, result.Batch!.PieceCount);
        Assert.Equal(5000m, result.Batch.AppliedUnitPrice);
        Assert.Equal(100000m, result.Batch.TotalAmount);
        Assert.Equal(20, await dbContext.CustomerPieces.CountAsync(x => x.BatchId == result.Batch.Id));
        Assert.Single(dbContext.FinancialPostings.Where(x =>
            x.SourceType == "Customer" &&
            x.SourceReference == customer.Customer.Id.ToString("D") &&
            x.PostingType == "CustomerPieceBatchCharge"));
    }

    [Fact]
    public async Task CreatePieceBatch_RejectsMissingCustomerAndMissingMonthlyPrice()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerService = new CustomerOperationalService(dbContext);
        var customer = await customerService.CreateCustomerAsync(new CreateCustomerRequest
        {
            Name = "Missing Price Customer",
            RelationshipType = "Wholesale",
            Status = "Active"
        });

        var batchService = new CustomerPieceBatchService(dbContext);
        var missingCustomer = await batchService.CreateAsync(new CreateCustomerPieceBatchRequest
        {
            CustomerId = Guid.NewGuid(),
            OperationDate = new DateTime(2026, 12, 6),
            IdempotencyKey = "missing-customer-proof",
            Pieces = new List<CustomerPieceInput>
            {
                new() { PieceName = "قطع", PageNumber = "1" }
            }
        });

        Assert.False(missingCustomer.IsSuccess);
        Assert.Equal("customer-not-found", missingCustomer.ResultCode);

        var missingPrice = await batchService.CreateAsync(new CreateCustomerPieceBatchRequest
        {
            CustomerId = customer.Customer!.Id,
            OperationDate = new DateTime(2026, 12, 6),
            IdempotencyKey = "missing-price-proof",
            Pieces = new List<CustomerPieceInput>
            {
                new() { PieceName = "قطع", PageNumber = "1" }
            }
        });

        Assert.False(missingPrice.IsSuccess);
        Assert.Equal("monthly-price-missing", missingPrice.ResultCode);
        Assert.Contains("سعر قطعة العميل", missingPrice.Message);
    }

    [Fact]
    public async Task CreatePieceBatch_SameIdempotencyKeyReplaysWithoutDuplicates()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerService = new CustomerOperationalService(dbContext);
        var customer = await customerService.CreateCustomerAsync(new CreateCustomerRequest
        {
            Name = "Replay Customer",
            RelationshipType = "Wholesale",
            Status = "Active"
        });
        await customerService.SetMonthlyPriceAsync(customer.Customer!.Id, 2026, 12, 5000m, "SAR");

        var request = new CreateCustomerPieceBatchRequest
        {
            CustomerId = customer.Customer.Id,
            OperationDate = new DateTime(2026, 12, 6),
            IdempotencyKey = "stable-replay-key",
            Pieces = new List<CustomerPieceInput>
            {
                new() { PieceName = "أكواء أ", PageNumber = "10" },
                new() { PieceName = "أكواء ب", PageNumber = "11" }
            }
        };

        var batchService = new CustomerPieceBatchService(dbContext);
        var first = await batchService.CreateAsync(request);
        var replay = await batchService.CreateAsync(request);

        Assert.True(first.IsSuccess);
        Assert.True(replay.IsSuccess);
        Assert.Equal("idempotent-replay", replay.ResultCode);
        Assert.Equal(first.Batch!.Id, replay.Batch!.Id);
        Assert.Single(await dbContext.CustomerPieceBatches.Where(x => x.CustomerId == customer.Customer.Id).ToListAsync());
        Assert.Equal(2, await dbContext.CustomerPieces.CountAsync());
        Assert.Equal(1, await dbContext.IdempotencyKeys.CountAsync(x => x.OperationScope == CustomerPieceBatchService.OperationScope && x.IdempotencyKeyValue == "stable-replay-key"));
    }

    [Fact]
    public async Task CreatePieceBatch_PreservesHistoricalAppliedPrice()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerService = new CustomerOperationalService(dbContext);
        var customer = await customerService.CreateCustomerAsync(new CreateCustomerRequest
        {
            Name = "Historical Price Customer",
            RelationshipType = "Wholesale",
            Status = "Active"
        });
        await customerService.SetMonthlyPriceAsync(customer.Customer!.Id, 2026, 11, 5000m, "SAR");
        await customerService.SetMonthlyPriceAsync(customer.Customer.Id, 2026, 12, 7000m, "SAR");

        var batchService = new CustomerPieceBatchService(dbContext);
        var november = await batchService.CreateAsync(new CreateCustomerPieceBatchRequest
        {
            CustomerId = customer.Customer.Id,
            OperationDate = new DateTime(2026, 11, 30),
            IdempotencyKey = "historical-november",
            Pieces = new List<CustomerPieceInput> { new() { PieceName = "قديم", PageNumber = "1" } }
        });
        var december = await batchService.CreateAsync(new CreateCustomerPieceBatchRequest
        {
            CustomerId = customer.Customer.Id,
            OperationDate = new DateTime(2026, 12, 1),
            IdempotencyKey = "historical-december",
            Pieces = new List<CustomerPieceInput> { new() { PieceName = "جديد", PageNumber = "1" } }
        });

        Assert.True(november.IsSuccess);
        Assert.True(december.IsSuccess);
        Assert.Equal(5000m, november.Batch!.AppliedUnitPrice);
        Assert.Equal(7000m, december.Batch!.AppliedUnitPrice);
        Assert.Equal(5000m, november.Batch.Pieces.Single().AppliedUnitPrice);
        Assert.Equal(7000m, december.Batch.Pieces.Single().AppliedUnitPrice);
    }

    [Fact]
    public async Task CustomerPieceBatchSync_ReplayReturnsSameBatchWithoutDuplicates()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerService = new CustomerOperationalService(dbContext);
        var customer = await customerService.CreateCustomerAsync(new CreateCustomerRequest
        {
            Name = "Sync Replay Customer",
            RelationshipType = "Wholesale",
            Status = "Active"
        });
        await customerService.SetMonthlyPriceAsync(customer.Customer!.Id, 2026, 12, 5000m, "SAR");

        var batchId = Guid.NewGuid();
        var pieceAId = Guid.NewGuid();
        var pieceBId = Guid.NewGuid();
        var directService = new CustomerPieceBatchService(dbContext);
        var direct = await directService.CreateAsync(new CreateCustomerPieceBatchRequest
        {
            CustomerId = customer.Customer.Id,
            BatchId = batchId,
            OperationDate = new DateTime(2026, 12, 6),
            IdempotencyKey = "sync-piece-replay-1",
            Notes = "sync replay proof",
            Pieces = new List<CustomerPieceInput>
            {
                new() { PieceId = pieceAId, PieceName = "قماش أ", PageNumber = "1" },
                new() { PieceId = pieceBId, PieceName = "قماش ب", PageNumber = "2" }
            }
        });
        Assert.True(direct.IsSuccess);

        var pieceA = direct.Batch!.Pieces.Single(piece => piece.PageNumber == "1");
        var pieceB = direct.Batch.Pieces.Single(piece => piece.PageNumber == "2");
        var payload = JsonSerializer.Serialize(new
        {
            batchId,
            customerId = customer.Customer.Id,
            operationDate = new DateTime(2026, 12, 6),
            notes = "sync replay proof",
            pieces = new[]
            {
                new { pieceId = (Guid?)pieceBId, pieceName = "قماش ب", pageNumber = "2" },
                new { pieceId = (Guid?)pieceAId, pieceName = "قماش أ", pageNumber = "1" }
            }
        });

        var syncRequest = new CustomerSyncRequest
        {
            OperationId = batchId,
            ClientId = batchId,
            EntityType = "customer_piece_batch",
            EntityId = customer.Customer.Id.ToString("D"),
            OperationType = "create",
            Payload = payload,
            BaseVersion = string.Empty,
            IdempotencyKey = "sync-piece-replay-1"
        };

        var syncService = new CustomerSyncService(dbContext);
        var first = await syncService.ApplyCustomerSyncAsync(syncRequest);
        var replay = await syncService.ApplyCustomerSyncAsync(syncRequest);

        Assert.True(first.IsSuccess, first.Message);
        Assert.True(replay.IsSuccess, replay.Message);
        Assert.Equal(batchId, first.PieceBatch!.Id);
        Assert.Equal(first.PieceBatch.Id, replay.PieceBatch!.Id);
        Assert.Equal(2, replay.PieceBatch.Pieces.Count);
        Assert.Single(await dbContext.CustomerPieceBatches.Where(x => x.Id == batchId).ToListAsync());
        Assert.Equal(2, await dbContext.CustomerPieces.CountAsync(x => x.BatchId == batchId));
    }

    [Fact]
    public async Task CustomerStatement_IncludesPieceBatchAndPieceDetails()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerService = new CustomerOperationalService(dbContext);
        var customer = await customerService.CreateCustomerAsync(new CreateCustomerRequest
        {
            Name = "Statement Piece Customer",
            RelationshipType = "Wholesale",
            Status = "Active"
        });
        await customerService.SetMonthlyPriceAsync(customer.Customer!.Id, 2026, 12, 5000m, "SAR");

        var batchService = new CustomerPieceBatchService(dbContext);
        await batchService.CreateAsync(new CreateCustomerPieceBatchRequest
        {
            CustomerId = customer.Customer.Id,
            OperationDate = new DateTime(2026, 12, 6),
            IdempotencyKey = "statement-piece-batch",
            Pieces = new List<CustomerPieceInput>
            {
                new() { PieceName = "عباية", PageNumber = "A-1" },
                new() { PieceName = "قميص", PageNumber = "A-2" }
            }
        });

        var statement = await new StatementOperationalService(dbContext)
            .GetCustomerStatementAsync(customer.Customer.Id, 2026, 12);

        Assert.NotNull(statement);
        Assert.Equal(1, statement!.PieceBatchCount);
        Assert.Equal(2, statement.PieceCount);
        Assert.Equal(10000m, statement.PieceBatchTotal);
        Assert.Equal(10000m, statement.TotalDebits);
        Assert.Equal(1, statement.EntryCount);
        Assert.Single(statement.PieceBatches);
        Assert.Equal(2, statement.PieceBatches[0].Pieces.Count);
        Assert.Contains(statement.PieceBatches[0].Pieces, piece => piece.PieceName == "عباية" && piece.PageNumber == "A-1");
    }

    [Fact]
    public async Task CustomerPieceDelivery_ExampleFivePiecesTwoDeliveredThreeRemaining()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerService = new CustomerOperationalService(dbContext);
        var customer = await customerService.CreateCustomerAsync(new CreateCustomerRequest
        {
            Name = "Delivery Customer",
            RelationshipType = "Wholesale",
            Status = "Active"
        });
        Assert.True(customer.IsSuccess);

        await customerService.SetMonthlyPriceAsync(customer.Customer!.Id, 2026, 12, 5000m, "SAR");

        var batchService = new CustomerPieceBatchService(dbContext);
        var batch = await batchService.CreateAsync(new CreateCustomerPieceBatchRequest
        {
            CustomerId = customer.Customer.Id,
            OperationDate = new DateTime(2026, 12, 7),
            IdempotencyKey = "delivery-proof-batch",
            Pieces = Enumerable.Range(1, 5)
                .Select(index => new CustomerPieceInput
                {
                    PieceName = index switch
                    {
                        1 => "عباية نواف",
                        2 => "قميص أبيض",
                        3 => "فستان مخمل",
                        4 => "بنطلون جينز",
                        _ => "جاكيت جلد"
                    },
                    PageNumber = index.ToString("D3")
                })
                .ToList()
        });

        Assert.True(batch.IsSuccess, batch.Message);
        Assert.Equal(5, batch.Batch!.PieceCount);

        var financialPostingCount = await dbContext.FinancialPostings.CountAsync();
        var pieceOne = batch.Batch.Pieces.Single(piece => piece.PageNumber == "001");
        var pieceTwo = batch.Batch.Pieces.Single(piece => piece.PageNumber == "002");

        var deliveryService = new CustomerPieceDeliveryService(dbContext);
        var first = await deliveryService.DeliverManyAsync(new DeliverCustomerPiecesRequest
        {
            CustomerId = customer.Customer.Id,
            PieceIds = new List<Guid> { pieceOne.Id, pieceTwo.Id },
            IdempotencyKey = "deliver-proof-bulk-001",
            DeliveredBy = "admin"
        });
        var replay = await deliveryService.DeliverManyAsync(new DeliverCustomerPiecesRequest
        {
            CustomerId = customer.Customer.Id,
            PieceIds = new List<Guid> { pieceOne.Id, pieceTwo.Id },
            IdempotencyKey = "deliver-proof-bulk-001",
            DeliveredBy = "admin"
        });

        Assert.True(first.IsSuccess);
        Assert.True(replay.IsSuccess);
        Assert.Equal("delivered", first.ResultCode);
        Assert.Equal(2, first.DeliveredCount);
        Assert.Equal(3, first.RemainingCount);
        Assert.Equal("idempotent-replay", replay.ResultCode);
        Assert.Equal(0, replay.DeliveredCount);
        Assert.Equal(3, replay.RemainingCount);
        Assert.NotNull(first.Pieces.First().DeliveredAt);
        Assert.Equal("admin", first.Pieces.First().DeliveredBy);

        var pieces = await deliveryService.ListAsync(customer.Customer.Id);
        Assert.Equal(5, pieces.Count);
        Assert.Equal(2, pieces.Count(piece => piece.IsDelivered));
        Assert.Equal(3, pieces.Count(piece => !piece.IsDelivered));
        Assert.Contains(pieces, piece => piece.PieceName.Contains("نواف", StringComparison.Ordinal));
        Assert.Contains(pieces, piece => piece.PageNumber == "002");
        Assert.Equal(financialPostingCount, await dbContext.FinancialPostings.CountAsync());

        var statement = await new StatementOperationalService(dbContext)
            .GetCustomerStatementAsync(customer.Customer.Id, 2026, 12);
        Assert.NotNull(statement);
        Assert.Equal(25000m, statement!.PieceBatchTotal);
        Assert.Equal(25000m, statement.TotalDebits);
    }

    [Fact]
    public async Task CustomerPayment_Example50000Minus20000Equals30000AndIsIdempotent()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerService = new CustomerOperationalService(dbContext);
        var customer = await customerService.CreateCustomerAsync(new CreateCustomerRequest
        {
            Name = "Payment Proof Customer",
            RelationshipType = "Wholesale",
            Status = "نشط"
        });
        Assert.True(customer.IsSuccess);

        customer.Customer!.Status = "نشط";
        await dbContext.SaveChangesAsync();

        await customerService.SetMonthlyPriceAsync(customer.Customer.Id, 2026, 12, 5000m, "SAR");

        var batchService = new CustomerPieceBatchService(dbContext);
        var batch = await batchService.CreateAsync(new CreateCustomerPieceBatchRequest
        {
            CustomerId = customer.Customer.Id,
            OperationDate = new DateTime(2026, 12, 6),
            IdempotencyKey = "payment-proof-charge",
            Pieces = Enumerable.Range(1, 10)
                .Select(index => new CustomerPieceInput
                {
                    PieceName = $"قطعة {index}",
                    PageNumber = index.ToString("D2")
                })
                .ToList()
        });
        Assert.True(batch.IsSuccess);
        Assert.Equal(50000m, batch.Batch!.TotalAmount);

        var paymentService = new CustomerPaymentService(dbContext);
        var zero = await paymentService.CreateAsync(new CreateCustomerPaymentRequest
        {
            CustomerId = customer.Customer.Id,
            OperationDate = new DateTime(2026, 12, 6),
            Amount = 0m,
            IdempotencyKey = "payment-zero"
        });
        Assert.False(zero.IsSuccess);

        var negative = await paymentService.CreateAsync(new CreateCustomerPaymentRequest
        {
            CustomerId = customer.Customer.Id,
            OperationDate = new DateTime(2026, 12, 6),
            Amount = -1m,
            IdempotencyKey = "payment-negative"
        });
        Assert.False(negative.IsSuccess);

        var paymentRequest = new CreateCustomerPaymentRequest
        {
            CustomerId = customer.Customer.Id,
            OperationDate = new DateTime(2026, 12, 6),
            Amount = 20000m,
            PaymentMethod = "Cash",
            Reference = "REC-20000",
            Notes = "Proof payment",
            IdempotencyKey = "payment-proof-20000",
            CreatedBy = "admin"
        };

        var first = await paymentService.CreateAsync(paymentRequest);
        var replay = await paymentService.CreateAsync(paymentRequest);

        Assert.True(first.IsSuccess, first.Message);
        Assert.True(replay.IsSuccess);
        Assert.Equal("idempotent-replay", replay.ResultCode);
        Assert.Equal(first.Payment!.Id, replay.Payment!.Id);

        var mismatchedReplay = await paymentService.CreateAsync(new CreateCustomerPaymentRequest
        {
            CustomerId = customer.Customer.Id,
            OperationDate = new DateTime(2026, 12, 6),
            Amount = 19000m,
            IdempotencyKey = "payment-proof-20000",
            CreatedBy = "admin"
        });
        Assert.False(mismatchedReplay.IsSuccess);
        Assert.Equal("conflict", mismatchedReplay.ResultCode);

        var advancePayment = await paymentService.CreateAsync(new CreateCustomerPaymentRequest
        {
            CustomerId = customer.Customer.Id,
            OperationDate = new DateTime(2026, 12, 6),
            Amount = 30001m,
            IdempotencyKey = "payment-overproof"
        });
        Assert.True(advancePayment.IsSuccess, advancePayment.Message);

        var advanceReplay = await paymentService.CreateAsync(new CreateCustomerPaymentRequest
        {
            CustomerId = customer.Customer.Id,
            OperationDate = new DateTime(2026, 12, 6),
            Amount = 30001m,
            IdempotencyKey = "payment-overproof"
        });
        Assert.True(advanceReplay.IsSuccess);
        Assert.Equal("idempotent-replay", advanceReplay.ResultCode);
        Assert.Equal(advancePayment.Payment!.Id, advanceReplay.Payment!.Id);

        var payments = await paymentService.ListAsync(customer.Customer.Id);
        Assert.Equal(2, payments.Count);

        var statement = await new StatementOperationalService(dbContext)
            .GetCustomerStatementAsync(customer.Customer.Id, 2026, 12);

        Assert.NotNull(statement);
        Assert.Equal(50000m, statement!.TotalDebits);
        Assert.Equal(50001m, statement.TotalCredits);
        Assert.Equal(-1m, statement.DerivedBalance);
        Assert.Equal(3, statement.EntryCount);
        Assert.Contains(statement.Lines, line => line.PostingType == "CustomerPayment" && line.Amount == 20000m && line.Direction == "Credit");
        Assert.Equal(50000m, statement.PieceBatchTotal);
    }

    [Fact]
    public async Task CorrectCustomerPayment_PreservesPostingAndBalancesAndReplaysOnce()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        var customer = new Customer { Id = Guid.NewGuid(), Name = "Correction customer", Status = "Active", CreatedAt = DateTime.UtcNow };
        dbContext.Customers.Add(customer);
        await dbContext.SaveChangesAsync();
        var service = new CustomerPaymentService(dbContext);
        var date = DateTime.UtcNow.Date;
        var created = await service.CreateAsync(new CreateCustomerPaymentRequest
        {
            CustomerId = customer.Id, OperationDate = date, Amount = 100m, PaymentMethod = "Cash",
            IdempotencyKey = "customer-payment-before-correction", CreatedBy = "manager"
        });
        Assert.True(created.IsSuccess);
        var paymentId = created.Payment!.Id;
        var state = await service.ReadCorrectionStateAsync(created.Payment);
        var request = new CorrectCustomerPaymentRequest
        {
            CustomerId = customer.Id, PaymentId = paymentId, ExpectedVersion = state.Version,
            Amount = 70m, PaymentMethod = "Cash", Reason = "wrong amount", ActorUserName = "manager", IdempotencyKey = "customer-payment-correct"
        };
        var corrected = await service.CorrectAsync(request);
        var replay = await service.CorrectAsync(request);
        var changed = await service.CorrectAsync(request with { Amount = 60m });
        var stale = await service.CorrectAsync(request with { IdempotencyKey = "customer-payment-stale" });
        Assert.True(corrected.IsSuccess);
        Assert.True(replay.IsSuccess);
        Assert.Equal("idempotent-replay", replay.ResultCode);
        Assert.Equal("conflict", changed.ResultCode);
        Assert.Equal("conflict", stale.ResultCode);
        var original = await dbContext.FinancialPostings.SingleAsync(item => item.Id == paymentId);
        Assert.Equal(100m, original.Amount);
        var difference = await dbContext.FinancialPostings.SingleAsync(item => item.PostingType == "CustomerPaymentCorrection");
        Assert.Equal(30m, difference.Amount);
        Assert.Equal("Debit", difference.Direction);
        Assert.Equal(paymentId.ToString("D"), difference.ReversalReference);
        var audit = await dbContext.AuditLogs.SingleAsync(item => item.EntityName == "customer_payments" && item.Action == "correct");
        Assert.Contains("\"Amount\":100", audit.BeforeJson);
        Assert.Contains("\"Amount\":70", audit.AfterJson);
        Assert.Equal("manager", audit.ActorUserName);
        Assert.Equal("wrong amount", audit.Reason);
        var current = await service.ReadCorrectionStateAsync(original);
        Assert.Equal(70m, current.Amount);
        var statement = await new StatementOperationalService(dbContext).GetCustomerStatementAsync(customer.Id, date.Year, date.Month);
        Assert.Equal(-70m, statement!.DerivedBalance);
        var pdfHtml = (string)typeof(StatementPdfService)
            .GetMethod("BuildCustomerStatementHtml", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, new object[] { customer.Name, "period", statement })!;
        var summaryHtml = pdfHtml.Split("</table>")[0];
        Assert.Contains("<td>70.00 ", summaryHtml);
        Assert.DoesNotContain("<td>100.00 ", summaryHtml);
        Assert.Contains("-30.00 ", pdfHtml);
        var revenue = await new WorkshopRevenueService(dbContext).GetSummaryAsync();
        Assert.Equal(70m, revenue.TotalPaid);
        Assert.Equal(70m, revenue.Monthly.Single(item => item.Year == date.Year && item.Month == date.Month).Paid);
    }

    [Fact]
    public async Task CustomerPayment_AdvanceExamplesAndNegativeBalanceAreAccepted()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var paymentService = new CustomerPaymentService(dbContext);
        var scenarios = new[]
        {
            new { InitialBalance = 0m, PaymentAmount = 5000m, ExpectedBalance = -5000m },
            new { InitialBalance = 3000m, PaymentAmount = 5000m, ExpectedBalance = -2000m },
            new { InitialBalance = 8000m, PaymentAmount = 5000m, ExpectedBalance = 3000m },
            new { InitialBalance = -5000m, PaymentAmount = 2000m, ExpectedBalance = -7000m }
        };

        foreach (var scenario in scenarios)
        {
            var customerId = Guid.NewGuid();
            var operationDate = new DateTime(2026, 12, 17);
            dbContext.Customers.Add(new Customer
            {
                Id = customerId,
                Name = $"Advance proof {customerId:D}",
                Status = "نشط",
                IsArchived = false,
                CreatedAt = DateTime.UtcNow
            });

            if (scenario.InitialBalance > 0m)
            {
                dbContext.FinancialPostings.Add(new FinancialPosting
                {
                    Id = Guid.NewGuid(),
                    PostingType = "CustomerPieceBatchCharge",
                    SourceType = "Customer",
                    SourceReference = customerId.ToString("D"),
                    OperationDate = operationDate,
                    Year = operationDate.Year,
                    Month = operationDate.Month,
                    Amount = scenario.InitialBalance,
                    Direction = "Debit",
                    Status = "Posted",
                    CreatedAt = DateTime.UtcNow
                });
            }
            else if (scenario.InitialBalance < 0m)
            {
                dbContext.FinancialPostings.Add(new FinancialPosting
                {
                    Id = Guid.NewGuid(),
                    PostingType = "CustomerPayment",
                    SourceType = "Customer",
                    SourceReference = customerId.ToString("D"),
                    OperationDate = operationDate,
                    Year = operationDate.Year,
                    Month = operationDate.Month,
                    Amount = Math.Abs(scenario.InitialBalance),
                    Direction = "Credit",
                    Status = "Posted",
                    IdempotencyKey = $"initial-{customerId:D}",
                    CreatedAt = DateTime.UtcNow
                });
            }

            await dbContext.SaveChangesAsync();

            var key = $"advance-{customerId:D}";
            var request = new CreateCustomerPaymentRequest
            {
                CustomerId = customerId,
                OperationDate = operationDate,
                Amount = scenario.PaymentAmount,
                IdempotencyKey = key,
                CreatedBy = "proof"
            };

            var first = await paymentService.CreateAsync(request);
            var replay = await paymentService.CreateAsync(request);

            Assert.True(first.IsSuccess, first.Message);
            Assert.True(replay.IsSuccess);
            Assert.Equal("idempotent-replay", replay.ResultCode);
            Assert.Equal(first.Payment!.Id, replay.Payment!.Id);

            var postings = await dbContext.FinancialPostings
                .AsNoTracking()
                .Where(x => x.SourceType == "Customer" && x.SourceReference == customerId.ToString("D") && x.Status == "Posted")
                .ToListAsync();
            var debits = postings.Where(x => x.Direction == "Debit").Sum(x => x.Amount);
            var credits = postings.Where(x => x.Direction == "Credit").Sum(x => x.Amount);
            var balance = decimal.Round(debits - credits, 4, MidpointRounding.AwayFromZero);

            Assert.Equal(scenario.ExpectedBalance, balance);
            Assert.Equal(1, postings.Count(x => x.IdempotencyKey == key));
        }
    }

    [Fact]
    public async Task WorkshopRevenueSummary_MatchesPieceValueAndPaymentsWithMultipleRates()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerService = new CustomerOperationalService(dbContext);

        var customerOne = await customerService.CreateCustomerAsync(new CreateCustomerRequest
        {
            Name = "Revenue Customer 1",
            RelationshipType = "Wholesale",
            Status = "Active"
        });
        var customerTwo = await customerService.CreateCustomerAsync(new CreateCustomerRequest
        {
            Name = "Revenue Customer 2",
            RelationshipType = "Wholesale",
            Status = "Active"
        });

        await customerService.SetMonthlyPriceAsync(customerOne.Customer!.Id, 2026, 12, 5000m, "SAR");
        await customerService.SetMonthlyPriceAsync(customerTwo.Customer!.Id, 2026, 12, 4000m, "SAR");

        var batchService = new CustomerPieceBatchService(dbContext);
        var firstBatch = await batchService.CreateAsync(new CreateCustomerPieceBatchRequest
        {
            CustomerId = customerOne.Customer.Id,
            OperationDate = new DateTime(2026, 12, 6),
            IdempotencyKey = "revenue-batch-10",
            Pieces = Enumerable.Range(1, 10)
                .Select(index => new CustomerPieceInput { PieceName = $"عميل1 قطعة{index}", PageNumber = index.ToString("D2") })
                .ToList()
        });
        var secondBatch = await batchService.CreateAsync(new CreateCustomerPieceBatchRequest
        {
            CustomerId = customerTwo.Customer!.Id,
            OperationDate = new DateTime(2026, 12, 6),
            IdempotencyKey = "revenue-batch-5",
            Pieces = Enumerable.Range(1, 5)
                .Select(index => new CustomerPieceInput { PieceName = $"عميل2 قطعة{index}", PageNumber = index.ToString("D2") })
                .ToList()
        });

        Assert.True(firstBatch.IsSuccess);
        Assert.True(secondBatch.IsSuccess);

        var deliveredPieces = await dbContext.CustomerPieces
            .Where(x => x.Status == "Posted")
            .OrderBy(x => x.PageNumber)
            .Take(4)
            .ToListAsync();
        foreach (var piece in deliveredPieces)
        {
            piece.IsDelivered = true;
            piece.DeliveredAt = DateTime.UtcNow;
        }
        await dbContext.SaveChangesAsync();

        dbContext.FinancialPostings.AddRange(
            new FinancialPosting
            {
                Id = Guid.NewGuid(),
                PostingType = "CustomerPayment",
                SourceType = "Customer",
                SourceReference = customerOne.Customer.Id.ToString("D"),
                OperationDate = new DateTime(2026, 12, 6),
                Year = 2026,
                Month = 12,
                Amount = 20000m,
                Direction = "Credit",
                Status = "Posted",
                CreatedAt = DateTime.UtcNow
            },
            new FinancialPosting
            {
                Id = Guid.NewGuid(),
                PostingType = "CustomerPayment",
                SourceType = "Customer",
                SourceReference = customerTwo.Customer.Id.ToString("D"),
                OperationDate = new DateTime(2026, 12, 6),
                Year = 2026,
                Month = 12,
                Amount = 5000m,
                Direction = "Credit",
                Status = "Posted",
                CreatedAt = DateTime.UtcNow
            });
        await dbContext.SaveChangesAsync();

        var revenue = await new WorkshopRevenueService(dbContext).GetSummaryAsync();

        Assert.Equal(15, revenue.TotalPieces);
        Assert.Equal(4, revenue.DeliveredPieces);
        Assert.Equal(11, revenue.RemainingUndeliveredPieces);
        Assert.Equal(revenue.DeliveredPieces + revenue.RemainingUndeliveredPieces, revenue.TotalPieces);
        Assert.Equal(70000m, revenue.TotalPieceValue);
        Assert.Equal(25000m, revenue.TotalPaid);
        Assert.Equal(45000m, revenue.TotalRemaining);

        var december = Assert.Single(revenue.Monthly, month => month.Year == 2026 && month.Month == 12);
        Assert.True(december.HasMultipleRates);
        Assert.Null(december.SingleRate);
        Assert.Equal(15, december.TotalPieces);
        Assert.Equal(70000m, december.PieceValue);
        Assert.Equal(25000m, december.Paid);
        Assert.Equal(45000m, december.Remaining);
    }
}
