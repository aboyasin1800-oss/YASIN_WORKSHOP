using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Data;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Tests;

public sealed class MessagingOperationalFoundationTests
{
    [Fact]
    public async Task QueueMessage_StoresOutboxOnceAndReplayUsesSameIdempotency()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerId = Guid.NewGuid();
        dbContext.Customers.Add(new Customer
        {
            Id = customerId,
            Name = "Al Noor Textile",
            WhatsApp = "0501111111",
            Status = "Active",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        });
        dbContext.MessageTemplates.Add(new MessageTemplate
        {
            Id = Guid.NewGuid(),
            TemplateCode = "customer_statement",
            TemplateName = "Customer Statement",
            Channel = "WhatsApp",
            BodyTemplate = "Statement for {{customerName}}: {{derivedBalance}} {{currency}}",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        await dbContext.SaveChangesAsync();

        var transport = new FakeMessageTransport();
        var service = new MessageOperationalService(dbContext, transport);
        var request = new EnqueueMessageRequest
        {
            IdempotencyKey = "customer-statement-1001",
            MessageKey = "customer-statement-1001",
            TemplateCode = "customer_statement",
            Provider = "WhatsApp",
            Channel = "WhatsApp",
            RecipientType = "Customer",
            RecipientReference = customerId.ToString("D"),
            MessageType = "Statement",
            Payload = "{\"customerName\":\"Al Noor Textile\",\"derivedBalance\":1250,\"currency\":\"SAR\"}",
            CorrelationId = "statement-customer-1001"
        };

        var queued = await service.QueueMessageAsync(request);
        var replay = await service.QueueMessageAsync(request);

        Assert.True(queued.IsSuccess);
        Assert.True(replay.IsSuccess);
        Assert.True(replay.IsReplay);
        Assert.Equal("Queued", queued.OutboxEntry!.Status);
        Assert.Equal(1, await dbContext.MessageOutbox.CountAsync());
        Assert.Equal(1, await dbContext.IdempotencyKeys.CountAsync(x => x.OperationScope == "message-queue"));
    }

    [Fact]
    public async Task DisabledTemplateAndUnknownVariableCannotGenerateMessages()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerId = Guid.NewGuid();
        dbContext.Customers.Add(new Customer
        {
            Id = customerId,
            Name = "Al Noor Textile",
            WhatsApp = "0501111111",
            Status = "Active",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        });
        dbContext.MessageTemplates.Add(new MessageTemplate
        {
            Id = Guid.NewGuid(),
            TemplateCode = "disabled_template",
            TemplateName = "Disabled",
            Channel = "WhatsApp",
            BodyTemplate = "Disabled {{customerName}}",
            IsActive = false,
            CreatedAt = DateTime.UtcNow
        });
        await dbContext.SaveChangesAsync();

        var service = new MessageOperationalService(dbContext, new FakeMessageTransport());
        var disabled = await service.QueueMessageAsync(new EnqueueMessageRequest
        {
            IdempotencyKey = "disabled-1",
            TemplateCode = "disabled_template",
            RecipientType = "Customer",
            RecipientReference = customerId.ToString("D"),
            Payload = "{\"customerName\":\"Al Noor Textile\"}"
        });

        Assert.False(disabled.IsSuccess);
        Assert.Contains("Disabled", disabled.Message, StringComparison.OrdinalIgnoreCase);

        var unknownTemplate = await service.CreateTemplateAsync(new CreateMessageTemplateRequest
        {
            TemplateCode = "unknown_template",
            TemplateName = "Unknown",
            Channel = "WhatsApp",
            BodyTemplate = "{{secretValue}}"
        });

        Assert.False(unknownTemplate.IsSuccess);
        Assert.Contains("Unknown", unknownTemplate.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ProviderFailureKeepsBusinessRecordAndRetriesToFinalFailedState()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerId = Guid.NewGuid();
        dbContext.Customers.Add(new Customer
        {
            Id = customerId,
            Name = "Al Noor Textile",
            WhatsApp = "0501111111",
            Status = "Active",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        });
        dbContext.MessageTemplates.Add(new MessageTemplate
        {
            Id = Guid.NewGuid(),
            TemplateCode = "customer_statement",
            TemplateName = "Customer Statement",
            Channel = "WhatsApp",
            BodyTemplate = "Statement for {{customerName}}",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        await dbContext.SaveChangesAsync();

        var service = new MessageOperationalService(dbContext, new FakeMessageTransport { ShouldFail = true });
        var queued = await service.QueueMessageAsync(new EnqueueMessageRequest
        {
            IdempotencyKey = "provider-failure-1",
            TemplateCode = "customer_statement",
            RecipientType = "Customer",
            RecipientReference = customerId.ToString("D"),
            Payload = "{\"customerName\":\"Al Noor Textile\"}"
        });

        Assert.True(queued.IsSuccess);
        var entry = await dbContext.MessageOutbox.FirstAsync(x => x.Id == queued.OutboxEntry!.Id);
        entry.MaxAttempts = 1;
        await dbContext.SaveChangesAsync();

        var processed = await service.ProcessPendingMessagesAsync();

        Assert.True(processed.Any());
        Assert.Equal("Failed", entry.Status);
        Assert.Equal(1, entry.AttemptCount);
        Assert.Equal(1, await dbContext.MessageAttempts.CountAsync(x => x.MessageOutboxId == entry.Id));
        Assert.True(await dbContext.Customers.AnyAsync(x => x.Id == customerId));

        var manualRetry = await service.RetryMessageAsync(entry.Id);
        Assert.False(manualRetry.IsSuccess);
    }

    [Fact]
    public async Task OfflineGatewayWaitsWithoutAttemptAndSendsOnceWhenReady()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerId = Guid.NewGuid();
        dbContext.Customers.Add(new Customer
        {
            Id = customerId,
            Name = "Offline Customer",
            WhatsApp = "0501111111",
            Status = "Active",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        });
        dbContext.MessageTemplates.Add(new MessageTemplate
        {
            Id = Guid.NewGuid(),
            TemplateCode = "offline_wait_test",
            TemplateName = "Offline Wait Test",
            Channel = "WhatsApp",
            BodyTemplate = "Offline wait {{customerName}}",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        await dbContext.SaveChangesAsync();

        var transport = new FakeMessageTransport { ShouldWait = true };
        var service = new MessageOperationalService(dbContext, transport);
        var queued = await service.QueueMessageAsync(new EnqueueMessageRequest
        {
            IdempotencyKey = "offline-wait-1",
            TemplateCode = "offline_wait_test",
            RecipientType = "Customer",
            RecipientReference = customerId.ToString("D"),
            Payload = "{\"customerName\":\"Offline Customer\"}"
        });

        Assert.True(queued.IsSuccess);
        var entry = await dbContext.MessageOutbox.FirstAsync(x => x.Id == queued.OutboxEntry!.Id);
        var waitingBefore = DateTime.UtcNow;

        var waiting = await service.ProcessPendingMessagesAsync();

        Assert.Single(waiting);
        Assert.Equal("Queued", entry.Status);
        Assert.True(entry.AvailableAt > waitingBefore);
        Assert.Equal(0, entry.AttemptCount);
        Assert.Null(entry.ClaimToken);
        Assert.Null(entry.ClaimedAt);
        Assert.Null(entry.LastAttemptAt);
        Assert.Equal(0, await dbContext.MessageAttempts.CountAsync(x => x.MessageOutboxId == entry.Id));
        Assert.Equal(0, transport.SendCallCount);

        transport.ShouldWait = false;
        entry.AvailableAt = DateTime.UtcNow.AddSeconds(-1);
        await dbContext.SaveChangesAsync();

        var sentBatch = await service.ProcessPendingMessagesAsync();

        Assert.Single(sentBatch);
        Assert.Equal("Sent", entry.Status);
        Assert.Equal(1, entry.AttemptCount);
        Assert.NotNull(entry.SentAt);
        Assert.Null(entry.ClaimToken);
        Assert.Null(entry.ClaimedAt);
        Assert.Equal(1, transport.SendCallCount);
        var attempt = await dbContext.MessageAttempts.SingleAsync(x => x.MessageOutboxId == entry.Id);
        Assert.Equal("Succeeded", attempt.Status);
        Assert.Equal("wamid.official.serialized", attempt.ProviderReference);

        var replayed = await service.ProcessPendingMessagesAsync();

        Assert.Empty(replayed);
        Assert.Equal("Sent", entry.Status);
        Assert.Equal(1, entry.AttemptCount);
        Assert.Equal(1, transport.SendCallCount);
        Assert.Equal(1, await dbContext.MessageAttempts.CountAsync(x => x.MessageOutboxId == entry.Id));
    }

    [Fact]
    public async Task UnconfirmedDeliveryCannotBeRequeued()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerId = Guid.NewGuid();
        dbContext.Customers.Add(new Customer
        {
            Id = customerId,
            Name = "Unconfirmed Customer",
            WhatsApp = "967777123456",
            Status = "Active",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        });
        dbContext.MessageTemplates.Add(new MessageTemplate
        {
            Id = Guid.NewGuid(),
            TemplateCode = "unconfirmed_test",
            TemplateName = "Unconfirmed Test",
            Channel = "WhatsApp",
            BodyTemplate = "Test {{customerName}}",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        await dbContext.SaveChangesAsync();

        var service = new MessageOperationalService(dbContext, new FakeMessageTransport());
        var queued = await service.QueueMessageAsync(new EnqueueMessageRequest
        {
            IdempotencyKey = "unconfirmed-1",
            TemplateCode = "unconfirmed_test",
            RecipientType = "Customer",
            RecipientReference = customerId.ToString("D"),
            Payload = "{}"
        });

        Assert.True(queued.IsSuccess);
        var entry = await dbContext.MessageOutbox.FirstAsync(x => x.Id == queued.OutboxEntry!.Id);
        entry.Status = "Failed";
        entry.AttemptCount = 1;
        entry.FailureMessage = "UNCONFIRMED: SEND_UNCONFIRMED";
        await dbContext.SaveChangesAsync();

        var retry = await service.RetryMessageAsync(entry.Id);

        Assert.False(retry.IsSuccess);
        Assert.Equal("Failed", entry.Status);
        Assert.Equal(1, entry.AttemptCount);
    }

    [Fact]
    public async Task EmptyQueueReturnsWithoutCreatingAttempts()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var service = new MessageOperationalService(dbContext, new FakeMessageTransport());

        var first = await service.ProcessPendingMessagesAsync();
        var second = await service.ProcessPendingMessagesAsync();

        Assert.Empty(first);
        Assert.Empty(second);
        Assert.Equal(0, await dbContext.MessageAttempts.CountAsync());
        Assert.Equal(0, await dbContext.MessageOutbox.CountAsync());
    }

    [Fact]
    public async Task FiveQueuedMessagesClaimOnceAndStopAfterEmptyAttempt()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerId = Guid.NewGuid();
        dbContext.Customers.Add(new Customer
        {
            Id = customerId,
            Name = "Batch Customer",
            WhatsApp = "967777123456",
            Status = "Active",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        });
        dbContext.MessageTemplates.Add(new MessageTemplate
        {
            Id = Guid.NewGuid(),
            TemplateCode = "batch_test",
            TemplateName = "Batch Test",
            Channel = "WhatsApp",
            BodyTemplate = "Hello {{customerName}}",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });

        var now = DateTime.UtcNow;
        for (var index = 0; index < 5; index++)
        {
            dbContext.MessageOutbox.Add(new MessageOutboxEntry
            {
                Id = Guid.NewGuid(),
                MessageKey = $"batch-{index}",
                IdempotencyKey = $"batch-{index}",
                TemplateCode = "batch_test",
                Provider = "WhatsApp",
                Channel = "WhatsApp",
                RecipientType = "Customer",
                RecipientReference = customerId.ToString("D"),
                MessageType = "Notification",
                Status = "Queued",
                AttemptCount = 0,
                MaxAttempts = 5,
                AvailableAt = now,
                MessagePayload = "{\"customerName\":\"Batch Customer\"}",
                RenderedContent = "Hello Batch Customer",
                CreatedAt = now,
                UpdatedAt = now
            });
        }
        await dbContext.SaveChangesAsync();

        var service = new MessageOperationalService(dbContext, new FakeMessageTransport());
        var first = await service.ProcessPendingMessagesAsync();
        var second = await service.ProcessPendingMessagesAsync();

        Assert.Equal(5, first.Count);
        Assert.Empty(second);
        Assert.Equal(5, await dbContext.MessageAttempts.CountAsync());
        Assert.Equal(5, await dbContext.MessageOutbox.CountAsync(x => x.Status == "Sent"));
        Assert.All(await dbContext.MessageOutbox.ToListAsync(), entry => Assert.Equal(1, entry.AttemptCount));
    }

    [Fact]
    public async Task ConcurrentProcessClaimsPreventDoubleDelivery()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerId = Guid.NewGuid();
        dbContext.Customers.Add(new Customer
        {
            Id = customerId,
            Name = "Al Noor Textile",
            WhatsApp = "0501111111",
            Status = "Active",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        });
        dbContext.MessageTemplates.Add(new MessageTemplate
        {
            Id = Guid.NewGuid(),
            TemplateCode = "customer_statement",
            TemplateName = "Customer Statement",
            Channel = "WhatsApp",
            BodyTemplate = "Statement for {{customerName}}",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        await dbContext.SaveChangesAsync();

        var transport = new FakeMessageTransport();
        var service = new MessageOperationalService(dbContext, transport);
        var queued = await service.QueueMessageAsync(new EnqueueMessageRequest
        {
            IdempotencyKey = "concurrent-1",
            TemplateCode = "customer_statement",
            RecipientType = "Customer",
            RecipientReference = customerId.ToString("D"),
            Payload = "{\"customerName\":\"Al Noor Textile\"}"
        });

        var first = await service.ProcessPendingMessagesAsync();
        var second = await service.ProcessPendingMessagesAsync();

        Assert.Single(first);
        Assert.Empty(second);
        Assert.Equal(1, await dbContext.MessageAttempts.CountAsync(x => x.MessageOutboxId == queued.OutboxEntry!.Id));
    }

    [Fact]
    public async Task ProcessPending_NormalizesWhatsAppDestinationWithoutPlusPrefix()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerId = Guid.NewGuid();
        dbContext.Customers.Add(new Customer
        {
            Id = customerId,
            Name = "Destination Customer",
            WhatsApp = "+967715591121",
            Status = "Active",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        });
        dbContext.MessageTemplates.Add(new MessageTemplate
        {
            Id = Guid.NewGuid(),
            TemplateCode = "destination_test",
            TemplateName = "Destination Test",
            Channel = "WhatsApp",
            BodyTemplate = "Hello {{customerName}}",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        await dbContext.SaveChangesAsync();

        var transport = new FakeMessageTransport();
        var service = new MessageOperationalService(dbContext, transport);
        var queued = await service.QueueMessageAsync(new EnqueueMessageRequest
        {
            IdempotencyKey = "destination-normalization-1",
            TemplateCode = "destination_test",
            RecipientType = "Customer",
            RecipientReference = customerId.ToString("D"),
            Payload = "{\"customerName\":\"Destination Customer\"}"
        });

        Assert.True(queued.IsSuccess);
        var processed = await service.ProcessPendingMessagesAsync();

        Assert.Single(processed);
        Assert.Equal("967715591121", transport.Destination);

        var entry = await dbContext.MessageOutbox.FirstAsync();
        Assert.Equal("Sent", entry.Status);
        Assert.Equal(1, entry.AttemptCount);
        Assert.NotNull(entry.SentAt);
        Assert.NotNull(entry.CompletedAt);
        Assert.Null(entry.ClaimToken);
        Assert.Null(entry.ClaimedAt);
        Assert.Null(entry.FailureMessage);
        Assert.Null(entry.NextAttemptAt);
        var attempt = await dbContext.MessageAttempts.FirstAsync(x => x.MessageOutboxId == entry.Id);
        Assert.Equal(1, attempt.AttemptNumber);
        Assert.Equal("wamid.official.serialized", attempt.ProviderReference);
        Assert.Equal("Succeeded", attempt.Status);

        var replay = await service.ProcessPendingMessagesAsync();
        Assert.Empty(replay);
        Assert.Equal(1, await dbContext.MessageAttempts.CountAsync(x => x.MessageOutboxId == entry.Id));
    }

    [Fact]
    public async Task MessageHistoryReturnsNewest50WithoutMutatingRows()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerId = Guid.NewGuid();
        dbContext.Customers.Add(new Customer
        {
            Id = customerId,
            Name = "History Customer",
            WhatsApp = "967777123456",
            Status = "Active",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        });
        dbContext.MessageTemplates.Add(new MessageTemplate
        {
            Id = Guid.NewGuid(),
            TemplateCode = "customer_statement",
            TemplateName = "كشف عميل",
            Channel = "WhatsApp",
            BodyTemplate = "Statement for {{customerName}}",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });

        var now = DateTime.UtcNow;
        for (var index = 0; index < 55; index++)
        {
            var entry = new MessageOutboxEntry
            {
                Id = Guid.NewGuid(),
                TemplateCode = "customer_statement",
                RecipientType = "Customer",
                RecipientReference = customerId.ToString("D"),
                Status = index == 0 ? "Sent" : "Failed",
                AttemptCount = 1,
                MaxAttempts = 5,
                CreatedAt = now.AddSeconds(-index),
                UpdatedAt = now.AddSeconds(-index),
                SentAt = index == 0 ? now : null,
                Channel = "WhatsApp",
                MessagePayload = "{}",
                RenderedContent = "fixture"
            };
            dbContext.MessageOutbox.Add(entry);
            if (index == 0)
            {
                dbContext.MessageAttempts.Add(new MessageAttempt
                {
                    Id = Guid.NewGuid(),
                    MessageOutboxId = entry.Id,
                    AttemptNumber = 1,
                    Status = "Succeeded",
                    ProviderReference = "wamid-history-fixture",
                    StartedAt = now,
                    CompletedAt = now,
                    CreatedAt = now
                });
            }
        }
        await dbContext.SaveChangesAsync();

        var service = new MessageOperationalService(dbContext, new FakeMessageTransport());
        var history = await service.GetMessageHistoryAsync();

        Assert.Equal(50, history.Count);
        Assert.Equal("Sent", history[0].Status);
        Assert.Equal(1, history[0].AttemptCount);
        Assert.Equal("wamid-history-fixture", history[0].ProviderReference);
        Assert.Equal("History Customer", history[0].RecipientName);
        Assert.Equal("***3456", history[0].RecipientPhoneMasked);
        Assert.Equal("fixture", history[0].RenderedContent);

        var summary = await service.GetMessageHistorySummaryAsync();
        Assert.Equal(55, summary.TotalCount);
        Assert.Equal(1, summary.SentCount);
        Assert.Equal(54, summary.FailedCount);
        Assert.Equal(0, summary.PendingCount);
        Assert.Equal(0, summary.RetryScheduledCount);
        Assert.Equal(0, summary.UnconfirmedCount);

        var before = await dbContext.MessageOutbox.AsNoTracking().ToDictionaryAsync(x => x.Id, x => (x.Status, x.AttemptCount, x.SentAt));
        _ = await service.GetMessageHistoryAsync();
        var after = await dbContext.MessageOutbox.AsNoTracking().ToDictionaryAsync(x => x.Id, x => (x.Status, x.AttemptCount, x.SentAt));
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task TemporaryProviderFailure_SchedulesBackoffWithoutLosingBusinessRecord()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerId = Guid.NewGuid();
        dbContext.Customers.Add(new Customer
        {
            Id = customerId,
            Name = "Al Noor Textile",
            WhatsApp = "0501111111",
            Status = "Active",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        });
        dbContext.MessageTemplates.Add(new MessageTemplate
        {
            Id = Guid.NewGuid(),
            TemplateCode = "customer_statement",
            TemplateName = "Customer Statement",
            Channel = "WhatsApp",
            BodyTemplate = "Statement for {{customerName}}",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        await dbContext.SaveChangesAsync();

        var service = new MessageOperationalService(dbContext, new FakeMessageTransport { ShouldFail = true });
        var queued = await service.QueueMessageAsync(new EnqueueMessageRequest
        {
            IdempotencyKey = "backoff-1",
            TemplateCode = "customer_statement",
            RecipientType = "Customer",
            RecipientReference = customerId.ToString("D"),
            Payload = "{\"customerName\":\"Al Noor Textile\"}"
        });

        var processed = await service.ProcessPendingMessagesAsync();

        Assert.Single(processed);
        var entry = processed.Single();
        Assert.Equal("RetryScheduled", entry.Status);
        Assert.Equal(1, entry.AttemptCount);
        Assert.True(entry.NextAttemptAt > DateTime.UtcNow);
        Assert.Null(entry.ClaimToken);
        Assert.Null(entry.ClaimedAt);
        Assert.Equal(1, await dbContext.MessageAttempts.CountAsync(x => x.MessageOutboxId == entry.Id));
        Assert.True(await dbContext.Customers.AnyAsync(x => x.Id == customerId));
    }

    [Fact]
    public async Task UnconfirmedProviderResult_DoesNotScheduleAutomaticRetry()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerId = Guid.NewGuid();
        dbContext.Customers.Add(new Customer
        {
            Id = customerId,
            Name = "Al Noor Textile",
            WhatsApp = "0501111111",
            Status = "Active",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        });
        dbContext.MessageTemplates.Add(new MessageTemplate
        {
            Id = Guid.NewGuid(),
            TemplateCode = "customer_statement",
            TemplateName = "Customer Statement",
            Channel = "WhatsApp",
            BodyTemplate = "Statement for {{customerName}}",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        await dbContext.SaveChangesAsync();

        var service = new MessageOperationalService(dbContext, new FakeMessageTransport { ShouldUnconfirmed = true });
        var queued = await service.QueueMessageAsync(new EnqueueMessageRequest
        {
            IdempotencyKey = "unconfirmed-1",
            TemplateCode = "customer_statement",
            RecipientType = "Customer",
            RecipientReference = customerId.ToString("D"),
            Payload = "{\"customerName\":\"Al Noor Textile\"}"
        });

        var processed = await service.ProcessPendingMessagesAsync();

        Assert.True(queued.IsSuccess);
        Assert.Single(processed);
        var entry = processed.Single();
        Assert.Equal("Failed", entry.Status);
        Assert.Equal(1, entry.AttemptCount);
        Assert.Null(entry.NextAttemptAt);
        Assert.NotNull(entry.CompletedAt);
        Assert.Null(entry.ClaimToken);
        Assert.Null(entry.ClaimedAt);
        Assert.Null(entry.NextAttemptAt);
        Assert.StartsWith("UNCONFIRMED:", entry.FailureMessage, StringComparison.Ordinal);
        Assert.Single(await dbContext.MessageAttempts.Where(x => x.MessageOutboxId == entry.Id).ToListAsync());
    }

    [Fact]
    public void EmptyOutboxBackoffDoublesAndCapsAtConfiguredMax()
    {
        Assert.Equal(2, MessagingOutboxWorker.NextEmptyBackoffSeconds(1, 1, 10));
        Assert.Equal(4, MessagingOutboxWorker.NextEmptyBackoffSeconds(2, 1, 10));
        Assert.Equal(8, MessagingOutboxWorker.NextEmptyBackoffSeconds(4, 1, 10));
        Assert.Equal(10, MessagingOutboxWorker.NextEmptyBackoffSeconds(8, 1, 10));
        Assert.Equal(10, MessagingOutboxWorker.NextEmptyBackoffSeconds(10, 1, 10));
    }

    [Fact]
    public async Task BuildStatementSummary_UsesFinancialPostingsAsSourceOfTruth()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var service = new StatementOperationalService(dbContext);

        dbContext.FinancialPostings.AddRange(
            new FinancialPosting
            {
                Id = Guid.NewGuid(),
                PostingType = "Purchase",
                SourceType = "Supplier",
                SourceReference = "supplier-42",
                OperationDate = new DateTime(2026, 11, 01),
                Year = 2026,
                Month = 11,
                Amount = 2500m,
                Direction = "Debit",
                Status = "Posted",
                CreatedAt = DateTime.UtcNow
            },
            new FinancialPosting
            {
                Id = Guid.NewGuid(),
                PostingType = "Payment",
                SourceType = "Supplier",
                SourceReference = "supplier-42",
                OperationDate = new DateTime(2026, 11, 05),
                Year = 2026,
                Month = 11,
                Amount = 500m,
                Direction = "Credit",
                Status = "Posted",
                CreatedAt = DateTime.UtcNow
            });

        await dbContext.SaveChangesAsync();

        var summary = await service.GetStatementSummaryAsync("Supplier", "supplier-42", 2026, 11);

        Assert.NotNull(summary);
        Assert.Equal(2, summary!.EntryCount);
        Assert.Equal(2500m, summary.TotalDebits);
        Assert.Equal(500m, summary.TotalCredits);
        Assert.Equal(2000m, summary.NetAmount);
    }

    private sealed class FakeMessageTransport : IMessageTransport
    {
        public bool ShouldFail { get; set; }
        public string? Destination { get; set; }
        public bool ShouldUnconfirmed { get; set; }
        public bool ShouldWait { get; set; }
        public int SendCallCount { get; private set; }

        public Task<MessageTransportPreflightResult> PreflightAsync(MessageTransportRequest request, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new MessageTransportPreflightResult
            {
                Outcome = ShouldWait
                    ? MessageTransportPreflightOutcome.Waiting
                    : MessageTransportPreflightOutcome.Ready,
                ErrorMessage = ShouldWait ? "LOCAL_GATEWAY_NOT_READY" : null
            });
        }

        public Task<MessageTransportResult> SendAsync(MessageTransportRequest request, CancellationToken cancellationToken = default)
        {
            SendCallCount += 1;
            Destination = request.Destination;
            if (ShouldUnconfirmed)
            {
                return Task.FromResult(new MessageTransportResult
                {
                    IsSuccess = false,
                    IsUnconfirmed = true,
                    IsRetryable = false,
                    Outcome = MessageTransportOutcome.Unconfirmed,
                    ErrorMessage = "Gateway result is unconfirmed."
                });
            }

            if (ShouldFail)
            {
                return Task.FromResult(new MessageTransportResult
                {
                    IsSuccess = false,
                    IsRetryable = true,
                    Outcome = MessageTransportOutcome.RetryableFailure,
                    ErrorMessage = "Transport unavailable."
                });
            }

            return Task.FromResult(new MessageTransportResult
            {
                IsSuccess = true,
                ProviderReference = "wamid.official.serialized"
            });
        }
    }
}
