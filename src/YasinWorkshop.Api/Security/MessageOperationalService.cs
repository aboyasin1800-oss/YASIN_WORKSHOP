using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using YasinWorkshop.Api.Data;

namespace YasinWorkshop.Api.Security;

public sealed record EnqueueMessageRequest
{
    public string IdempotencyKey { get; init; } = string.Empty;
    public string MessageKey { get; init; } = string.Empty;
    public string TemplateCode { get; init; } = string.Empty;
    public string Provider { get; init; } = "WhatsApp";
    public string Channel { get; init; } = "WhatsApp";
    public string RecipientType { get; init; } = "Customer";
    public string RecipientReference { get; init; } = string.Empty;
    public string MessageType { get; init; } = "Notification";
    public string Payload { get; init; } = "{}";
    public string? CorrelationId { get; init; }
    public string? AttachmentReference { get; init; }
    public string? AttachmentFileName { get; init; }
    public string? AttachmentMimeType { get; init; }
}

public sealed record StatementMessageQueueRequest
{
    public string? IdempotencyKey { get; init; }
    public string? TemplateCode { get; init; }
    public int? Year { get; init; }
    public int? Month { get; init; }
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
    public string? CorrelationId { get; init; }
}

public sealed record MessageQueueResult
{
    public bool IsSuccess { get; init; }
    public bool IsReplay { get; init; }
    public string Message { get; init; } = string.Empty;
    public MessageOutboxEntry? OutboxEntry { get; init; }
}

public sealed record CreateMessageTemplateRequest
{
    public string TemplateCode { get; init; } = string.Empty;
    public string TemplateName { get; init; } = string.Empty;
    public string? Subject { get; init; }
    public string Channel { get; init; } = "WhatsApp";
    public string BodyTemplate { get; init; } = string.Empty;
    public bool IsActive { get; init; } = true;
}

public sealed record UpdateMessageTemplateRequest
{
    public string? TemplateName { get; init; }
    public string? Subject { get; init; }
    public string? Channel { get; init; }
    public string? BodyTemplate { get; init; }
    public bool? IsActive { get; init; }
}

public sealed record MessageTemplateResult
{
    public bool IsSuccess { get; init; }
    public string Message { get; init; } = string.Empty;
    public MessageTemplate? Template { get; init; }
}

public sealed record MessageRetryResult
{
    public bool IsSuccess { get; init; }
    public string Message { get; init; } = string.Empty;
    public MessageOutboxEntry? OutboxEntry { get; init; }
}

public sealed record MessageHistoryEntry
{
    public Guid Id { get; init; }
    public string TemplateCode { get; init; } = string.Empty;
    public string TemplateName { get; init; } = "رسالة نظام";
    public string RecipientType { get; init; } = "Customer";
    public string RecipientName { get; init; } = "مستلم غير متاح";
    public string RecipientPhoneMasked { get; init; } = "رقم غير متاح";
    public string Status { get; init; } = "Queued";
    public int AttemptCount { get; init; }
    public int MaxAttempts { get; init; } = 5;
    public DateTime CreatedAt { get; init; }
    public DateTime? LastAttemptAt { get; init; }
    public DateTime? SentAt { get; init; }
    public DateTime? CompletedAt { get; init; }
    public string Channel { get; init; } = "WhatsApp";
    public string? ProviderReference { get; init; }
    public string? FailureMessage { get; init; }
    public string RenderedContent { get; init; } = string.Empty;
}

public sealed record MessageHistorySummary
{
    public int TotalCount { get; init; }
    public int SentCount { get; init; }
    public int PendingCount { get; init; }
    public int RetryScheduledCount { get; init; }
    public int UnconfirmedCount { get; init; }
    public int FailedCount { get; init; }
}

public sealed record MessageTransportRequest
{
    public string TemplateCode { get; init; } = string.Empty;
    public string Provider { get; init; } = "WhatsApp";
    public string Channel { get; init; } = "WhatsApp";
    public string RecipientType { get; init; } = "Customer";
    public string RecipientReference { get; init; } = string.Empty;
    public string? Destination { get; init; }
    public string MessageType { get; init; } = "Notification";
    public string RenderedContent { get; init; } = string.Empty;
    public string? CorrelationId { get; init; }
    public string? CustomerMessageId { get; init; }
    public string? AttachmentReference { get; init; }
    public string? AttachmentFileName { get; init; }
    public string? AttachmentMimeType { get; init; }
}

public enum MessageTransportOutcome
{
    Sent,
    RetryableFailure,
    PermanentFailure,
    Unconfirmed,
    WaitingForConnectivity
}

public sealed record MessageTransportResult
{
    public bool IsSuccess { get; init; }
    public string? ProviderReference { get; init; }
    public string? ErrorMessage { get; init; }
    public MessageTransportOutcome Outcome { get; init; } = MessageTransportOutcome.PermanentFailure;
    public bool IsRetryable { get; init; }
    public bool IsUnconfirmed { get; init; }
    public bool IsWaitingForConnectivity { get; init; }
}

public enum MessageTransportPreflightOutcome
{
    Ready,
    Waiting,
    PermanentFailure
}

public sealed record MessageTransportPreflightResult
{
    public MessageTransportPreflightOutcome Outcome { get; init; } = MessageTransportPreflightOutcome.Ready;
    public string? ErrorMessage { get; init; }
    public bool IsReady => Outcome == MessageTransportPreflightOutcome.Ready;
    public bool IsWaiting => Outcome == MessageTransportPreflightOutcome.Waiting;
    public bool IsPermanentFailure => Outcome == MessageTransportPreflightOutcome.PermanentFailure;
}

public interface IMessageTransport
{
    Task<MessageTransportPreflightResult> PreflightAsync(MessageTransportRequest request, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(new MessageTransportPreflightResult
        {
            Outcome = MessageTransportPreflightOutcome.Ready
        });
    }

    Task<MessageTransportResult> SendAsync(MessageTransportRequest request, CancellationToken cancellationToken = default);
}

public sealed class NoExternalWhatsAppTransport : IMessageTransport
{
    public Task<MessageTransportResult> SendAsync(MessageTransportRequest request, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(new MessageTransportResult
        {
            IsSuccess = false,
            ErrorMessage = "WhatsApp external provider is not configured.",
            Outcome = MessageTransportOutcome.PermanentFailure,
            IsRetryable = false
        });
    }
}

public sealed class MessageOperationalService
{
    private static readonly HashSet<string> AllowedTemplateVariables = new(StringComparer.OrdinalIgnoreCase)
    {
        "templateCode",
        "channel",
        "recipientType",
        "recipientReference",
        "correlationId",
        "recipientName",
        "customerName",
        "employeeName",
        "supplierName",
        "year",
        "month",
        "statementPeriod",
        "currency",
        "outstandingBalance",
        "derivedBalance",
        "supplierCredit",
        "invoiceNumber",
        "paymentAmount",
        "settlementAmount",
        "debtAmount",
        "date",
        "pieceCount",
        "pieceTotal",
        "newPieceCount",
        "remainingPieces",
        "deliveredCount",
        "remainingBalance",
        "unitRate",
        "productionQuantity",
        "productionValue",
        "expenseAmount",
        "establishmentName",
        "employeeCode",
        "invoiceItemCount",
        "invoiceTotal",
        "paymentReference",
        "allocatedInvoices",
        "reference"
    };

    private static readonly Regex TemplateVariableRegex = new(
        @"{{\s*([A-Za-z][A-Za-z0-9_]*)\s*}}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly SemaphoreSlim ClaimSemaphore = new(1, 1);
    private static readonly TimeSpan ClaimLeaseTimeout = TimeSpan.FromMinutes(5);

    private readonly YasinWorkshopDbContext _dbContext;
    private readonly IMessageTransport _messageTransport;
    private readonly int _maxAttempts;
    private readonly int _baseRetryDelaySeconds;
    private readonly int _batchSize;
    private readonly ILogger<MessageOperationalService>? _logger;

    public MessageOperationalService(
        YasinWorkshopDbContext dbContext,
        IMessageTransport messageTransport,
        Microsoft.Extensions.Configuration.IConfiguration? configuration = null,
        ILogger<MessageOperationalService>? logger = null)
    {
        _dbContext = dbContext;
        _messageTransport = messageTransport;
        _logger = logger;

        _maxAttempts = Math.Clamp(
            configuration?.GetValue<int>("Messaging:MaxAttempts") is int configuredMax && configuredMax > 0
                ? configuredMax
                : 5,
            1,
            10);

        _baseRetryDelaySeconds = Math.Clamp(
            configuration?.GetValue<int>("Messaging:BaseRetryDelaySeconds") is int configuredDelay && configuredDelay > 0
                ? configuredDelay
                : 30,
            1,
            86400);

        _batchSize = Math.Clamp(
            configuration?.GetValue<int>("Messaging:Outbox:BatchSize") is int configuredBatch && configuredBatch > 0
                ? configuredBatch
                : 20,
            1,
            100);
    }

    public async Task<MessageTemplateResult> CreateTemplateAsync(CreateMessageTemplateRequest request, CancellationToken cancellationToken = default)
    {
        var code = request.TemplateCode?.Trim() ?? string.Empty;
        var name = request.TemplateName?.Trim() ?? string.Empty;
        var body = request.BodyTemplate?.Trim() ?? string.Empty;
        var channel = request.Channel?.Trim() ?? "WhatsApp";

        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(body))
        {
            return new MessageTemplateResult { IsSuccess = false, Message = "Template code, name, and body are required." };
        }

        if (!IsSupportedChannel(channel))
        {
            return new MessageTemplateResult { IsSuccess = false, Message = "Only the approved WhatsApp channel is supported." };
        }

        var variableValidation = ValidateTemplateVariables(body);
        if (!variableValidation.IsSuccess)
        {
            return new MessageTemplateResult { IsSuccess = false, Message = variableValidation.Message };
        }

        if (await _dbContext.MessageTemplates.AnyAsync(x => x.TemplateCode == code, cancellationToken))
        {
            return new MessageTemplateResult { IsSuccess = false, Message = "Template code already exists." };
        }

        var now = DateTime.UtcNow;
        var template = new MessageTemplate
        {
            Id = Guid.NewGuid(),
            TemplateCode = code,
            TemplateName = name,
            Subject = string.IsNullOrWhiteSpace(request.Subject) ? null : request.Subject.Trim(),
            Channel = channel,
            BodyTemplate = body,
            IsActive = request.IsActive,
            CreatedAt = now,
            UpdatedAt = now
        };

        _dbContext.MessageTemplates.Add(template);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return new MessageTemplateResult { IsSuccess = true, Message = "Template saved successfully.", Template = template };
    }

    public async Task<MessageTemplateResult> UpdateTemplateAsync(Guid templateId, UpdateMessageTemplateRequest request, CancellationToken cancellationToken = default)
    {
        var template = await _dbContext.MessageTemplates.FirstOrDefaultAsync(x => x.Id == templateId, cancellationToken);
        if (template is null)
        {
            return new MessageTemplateResult { IsSuccess = false, Message = "Template was not found." };
        }

        if (!string.IsNullOrWhiteSpace(request.TemplateName))
        {
            template.TemplateName = request.TemplateName.Trim();
        }

        if (request.Subject is not null)
        {
            template.Subject = string.IsNullOrWhiteSpace(request.Subject) ? null : request.Subject.Trim();
        }

        if (!string.IsNullOrWhiteSpace(request.Channel))
        {
            if (!IsSupportedChannel(request.Channel))
            {
                return new MessageTemplateResult { IsSuccess = false, Message = "Only the approved WhatsApp channel is supported." };
            }

            template.Channel = request.Channel.Trim();
        }

        if (!string.IsNullOrWhiteSpace(request.BodyTemplate))
        {
            var variableValidation = ValidateTemplateVariables(request.BodyTemplate);
            if (!variableValidation.IsSuccess)
            {
                return new MessageTemplateResult { IsSuccess = false, Message = variableValidation.Message };
            }

            template.BodyTemplate = request.BodyTemplate.Trim();
        }

        if (request.IsActive.HasValue)
        {
            template.IsActive = request.IsActive.Value;
        }

        template.UpdatedAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);

        return new MessageTemplateResult { IsSuccess = true, Message = "Template updated successfully.", Template = template };
    }

    public async Task<List<MessageTemplate>> GetTemplatesAsync(CancellationToken cancellationToken = default)
    {
        return await _dbContext.MessageTemplates
            .AsNoTracking()
            .OrderBy(x => x.TemplateCode)
            .ToListAsync(cancellationToken);
    }

    public async Task<MessageTemplate?> GetTemplateAsync(Guid templateId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.MessageTemplates
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == templateId, cancellationToken);
    }

    public async Task<MessageQueueResult> QueueMessageAsync(EnqueueMessageRequest request, CancellationToken cancellationToken = default)
    {
        var idempotencyKey = !string.IsNullOrWhiteSpace(request.IdempotencyKey)
            ? request.IdempotencyKey.Trim()
            : request.MessageKey.Trim();

        var messageKey = !string.IsNullOrWhiteSpace(request.MessageKey)
            ? request.MessageKey.Trim()
            : idempotencyKey;

        if (string.IsNullOrWhiteSpace(idempotencyKey) || string.IsNullOrWhiteSpace(messageKey))
        {
            return new MessageQueueResult { IsSuccess = false, Message = "Message key or idempotency key is required." };
        }

        if (string.IsNullOrWhiteSpace(request.TemplateCode))
        {
            return new MessageQueueResult { IsSuccess = false, Message = "Template code is required." };
        }

        if (string.IsNullOrWhiteSpace(request.RecipientReference))
        {
            return new MessageQueueResult { IsSuccess = false, Message = "Recipient reference is required." };
        }

        var recipientType = NormalizeRecipientType(request.RecipientType);
        if (recipientType is null)
        {
            return new MessageQueueResult { IsSuccess = false, Message = "Recipient type must be Customer, Employee, or Supplier." };
        }

        if (!Guid.TryParse(request.RecipientReference.Trim(), out var recipientId))
        {
            return new MessageQueueResult { IsSuccess = false, Message = "Recipient reference must be a valid entity ID." };
        }

        var recipientExists = await RecipientExistsAsync(recipientType, recipientId, cancellationToken);
        if (!recipientExists)
        {
            return new MessageQueueResult { IsSuccess = false, Message = "Recipient entity was not found or is inactive." };
        }

        var channel = string.IsNullOrWhiteSpace(request.Channel) ? "WhatsApp" : request.Channel.Trim();
        if (!IsSupportedChannel(channel))
        {
            return new MessageQueueResult { IsSuccess = false, Message = "Only the approved WhatsApp channel is supported." };
        }

        var provider = string.IsNullOrWhiteSpace(request.Provider) ? "WhatsApp" : request.Provider.Trim();
        if (!string.Equals(provider, "WhatsApp", StringComparison.OrdinalIgnoreCase))
        {
            return new MessageQueueResult { IsSuccess = false, Message = "Only the approved WhatsApp provider boundary is supported." };
        }

        var effectivePayload = BuildEffectivePayload(request.Payload, request.AttachmentReference, request.AttachmentFileName, request.AttachmentMimeType);
        request = request with { Payload = effectivePayload };

        var templateCode = request.TemplateCode.Trim();
        var template = await _dbContext.MessageTemplates
            .FirstOrDefaultAsync(x => x.TemplateCode == templateCode, cancellationToken);

        if (template is null)
        {
            return new MessageQueueResult { IsSuccess = false, Message = "Message template was not found." };
        }

        if (!template.IsActive)
        {
            return new MessageQueueResult { IsSuccess = false, Message = "Disabled message templates cannot generate messages." };
        }

        if (!IsSupportedChannel(template.Channel))
        {
            return new MessageQueueResult { IsSuccess = false, Message = "Template channel is not approved for delivery." };
        }

        var renderResult = await RenderTemplateAsync(template, recipientType, recipientId, request, cancellationToken);
        if (!renderResult.IsSuccess)
        {
            return new MessageQueueResult { IsSuccess = false, Message = renderResult.Message };
        }

        var requestHash = ComputeRequestHash(
            templateCode,
            recipientType,
            recipientId.ToString("D"),
            request.Payload,
            request.CorrelationId);

        var existingIdempotency = await _dbContext.IdempotencyKeys
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.OperationScope == "message-queue" &&
                x.IdempotencyKeyValue == idempotencyKey,
                cancellationToken);

        if (existingIdempotency is not null)
        {
            if (!string.Equals(existingIdempotency.RequestHash, requestHash, StringComparison.OrdinalIgnoreCase))
            {
                return new MessageQueueResult { IsSuccess = false, Message = "Idempotency key was already used with a different message request." };
            }

            var replayEntry = await _dbContext.MessageOutbox
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.IdempotencyKey == idempotencyKey, cancellationToken);

            return replayEntry is null
                ? new MessageQueueResult { IsSuccess = false, Message = "The idempotency replay record exists but its outbox message was not found." }
                : new MessageQueueResult
                {
                    IsSuccess = true,
                    IsReplay = true,
                    Message = "Replay ignored; the original message remains queued once.",
                    OutboxEntry = replayEntry
                };
        }

        var existingEntry = await _dbContext.MessageOutbox
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.IdempotencyKey == idempotencyKey || x.MessageKey == messageKey, cancellationToken);

        if (existingEntry is not null)
        {
            return new MessageQueueResult
            {
                IsSuccess = true,
                IsReplay = true,
                Message = "Replay ignored; the original message remains queued once.",
                OutboxEntry = existingEntry
            };
        }

        var now = DateTime.UtcNow;
        var entry = new MessageOutboxEntry
        {
            Id = Guid.NewGuid(),
            MessageKey = messageKey,
            IdempotencyKey = idempotencyKey,
            TemplateCode = templateCode,
            Provider = provider,
            Channel = channel,
            RecipientType = recipientType,
            RecipientReference = recipientId.ToString("D"),
            MessageType = string.IsNullOrWhiteSpace(request.MessageType) ? "Notification" : request.MessageType.Trim(),
            Status = "Queued",
            AttemptCount = 0,
            MaxAttempts = _maxAttempts,
            AvailableAt = now,
            MessagePayload = string.IsNullOrWhiteSpace(request.Payload) ? "{}" : request.Payload,
            RenderedContent = renderResult.RenderedContent,
            RequestHash = requestHash,
            CreatedAt = now,
            UpdatedAt = now
        };

        var idempotency = new IdempotencyKey
        {
            Id = Guid.NewGuid(),
            OperationScope = "message-queue",
            IdempotencyKeyValue = idempotencyKey,
            Status = "Committed",
            RequestHash = requestHash,
            ResponsePayload = entry.Id.ToString("D"),
            CreatedAt = now
        };

        _dbContext.MessageOutbox.Add(entry);
        _dbContext.IdempotencyKeys.Add(idempotency);

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            _dbContext.ChangeTracker.Clear();
            var replay = await _dbContext.MessageOutbox
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.IdempotencyKey == idempotencyKey, cancellationToken);
            if (replay is not null)
            {
                return new MessageQueueResult
                {
                    IsSuccess = true,
                    IsReplay = true,
                    Message = "Concurrent replay ignored; the original message remains queued once.",
                    OutboxEntry = replay
                };
            }

            throw;
        }

        _logger?.LogInformation(
            "OUTBOX_MESSAGE_CREATED MessageId={MessageId} TemplateCode={TemplateCode}",
            entry.Id,
            entry.TemplateCode);

        return new MessageQueueResult
        {
            IsSuccess = true,
            Message = "Message queued successfully for approved delivery processing.",
            OutboxEntry = entry
        };
    }

    public async Task<List<MessageOutboxEntry>> GetPendingMessagesAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        return await _dbContext.MessageOutbox
            .AsNoTracking()
            .Where(x =>
                (x.Status == "Queued" || (x.Status == "RetryScheduled" && x.AvailableAt <= now)) &&
                x.AvailableAt <= now)
            .OrderBy(x => x.AvailableAt)
            .ThenBy(x => x.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<MessageHistoryEntry>> GetMessageHistoryAsync(CancellationToken cancellationToken = default)
    {
        var entries = await _dbContext.MessageOutbox
            .AsNoTracking()
            .Include(x => x.Attempts)
            .OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .Take(50)
            .ToListAsync(cancellationToken);

        if (entries.Count == 0)
        {
            return new List<MessageHistoryEntry>();
        }

        var templateCodes = entries
            .Select(x => x.TemplateCode)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var templateNames = await _dbContext.MessageTemplates
            .AsNoTracking()
            .Where(x => templateCodes.Contains(x.TemplateCode))
            .ToDictionaryAsync(x => x.TemplateCode, x => x.TemplateName, cancellationToken);

        var customerIds = entries
            .Where(x => string.Equals(x.RecipientType, "Customer", StringComparison.OrdinalIgnoreCase))
            .Select(x => Guid.TryParse(x.RecipientReference, out var id) ? id : Guid.Empty)
            .Where(x => x != Guid.Empty)
            .Distinct()
            .ToList();
        var employeeIds = entries
            .Where(x => string.Equals(x.RecipientType, "Employee", StringComparison.OrdinalIgnoreCase))
            .Select(x => Guid.TryParse(x.RecipientReference, out var id) ? id : Guid.Empty)
            .Where(x => x != Guid.Empty)
            .Distinct()
            .ToList();
        var supplierIds = entries
            .Where(x => string.Equals(x.RecipientType, "Supplier", StringComparison.OrdinalIgnoreCase))
            .Select(x => Guid.TryParse(x.RecipientReference, out var id) ? id : Guid.Empty)
            .Where(x => x != Guid.Empty)
            .Distinct()
            .ToList();

        var customers = await _dbContext.Customers
            .AsNoTracking()
            .Where(x => customerIds.Contains(x.Id))
            .ToListAsync(cancellationToken);
        var employees = await _dbContext.Employees
            .AsNoTracking()
            .Where(x => employeeIds.Contains(x.Id))
            .ToListAsync(cancellationToken);
        var suppliers = await _dbContext.Suppliers
            .AsNoTracking()
            .Where(x => supplierIds.Contains(x.Id))
            .ToListAsync(cancellationToken);

        var customerLookup = customers.ToDictionary(x => x.Id, x => (Name: x.Name, Phone: x.WhatsApp));
        var employeeLookup = employees.ToDictionary(x => x.Id, x => (Name: x.Name, Phone: x.WhatsApp));
        var supplierLookup = suppliers.ToDictionary(x => x.Id, x => (Name: x.Name, Phone: x.WhatsApp));

        var history = new List<MessageHistoryEntry>(entries.Count);
        foreach (var entry in entries)
        {
            var recipientName = "مستلم غير متاح";
            var recipientPhone = (string?)null;

            if (Guid.TryParse(entry.RecipientReference, out var recipientId))
            {
                if (string.Equals(entry.RecipientType, "Customer", StringComparison.OrdinalIgnoreCase)
                    && customerLookup.TryGetValue(recipientId, out var customer))
                {
                    recipientName = string.IsNullOrWhiteSpace(customer.Name) ? recipientName : customer.Name;
                    recipientPhone = customer.Phone;
                }
                else if (string.Equals(entry.RecipientType, "Employee", StringComparison.OrdinalIgnoreCase)
                    && employeeLookup.TryGetValue(recipientId, out var employee))
                {
                    recipientName = string.IsNullOrWhiteSpace(employee.Name) ? recipientName : employee.Name;
                    recipientPhone = employee.Phone;
                }
                else if (string.Equals(entry.RecipientType, "Supplier", StringComparison.OrdinalIgnoreCase)
                    && supplierLookup.TryGetValue(recipientId, out var supplier))
                {
                    recipientName = string.IsNullOrWhiteSpace(supplier.Name) ? recipientName : supplier.Name;
                    recipientPhone = supplier.Phone;
                }
            }

            var templateName = "رسالة نظام";
            if (!string.IsNullOrWhiteSpace(entry.TemplateCode)
                && templateNames.TryGetValue(entry.TemplateCode, out var configuredTemplateName)
                && !string.IsNullOrWhiteSpace(configuredTemplateName))
            {
                templateName = configuredTemplateName;
            }

            var displayStatus = entry.Status;
            if (entry.Status == "Failed"
                && entry.FailureMessage?.StartsWith("UNCONFIRMED:", StringComparison.OrdinalIgnoreCase) == true)
            {
                displayStatus = "UNCONFIRMED";
            }

            var providerReference = entry.Attempts
                .Where(x => !string.IsNullOrWhiteSpace(x.ProviderReference))
                .OrderByDescending(x => x.AttemptNumber)
                .ThenByDescending(x => x.CompletedAt)
                .Select(x => x.ProviderReference)
                .FirstOrDefault();

            history.Add(new MessageHistoryEntry
            {
                Id = entry.Id,
                TemplateCode = entry.TemplateCode,
                TemplateName = templateName,
                RecipientType = entry.RecipientType,
                RecipientName = recipientName,
                RecipientPhoneMasked = MaskPhoneNumber(recipientPhone),
                Status = displayStatus,
                AttemptCount = entry.AttemptCount,
                MaxAttempts = entry.MaxAttempts,
                CreatedAt = entry.CreatedAt,
                LastAttemptAt = entry.LastAttemptAt,
                SentAt = entry.SentAt,
                CompletedAt = entry.CompletedAt,
                Channel = entry.Channel,
                ProviderReference = providerReference,
                FailureMessage = entry.FailureMessage,
                RenderedContent = entry.RenderedContent
            });
        }

        return history;
    }

    public async Task<MessageHistorySummary> GetMessageHistorySummaryAsync(CancellationToken cancellationToken = default)
    {
        var totalCount = await _dbContext.MessageOutbox.AsNoTracking().CountAsync(cancellationToken);
        var sentCount = await _dbContext.MessageOutbox.AsNoTracking().CountAsync(x => x.Status == "Sent", cancellationToken);
        var pendingCount = await _dbContext.MessageOutbox.AsNoTracking().CountAsync(x => x.Status == "Queued" || x.Status == "Processing", cancellationToken);
        var retryScheduledCount = await _dbContext.MessageOutbox.AsNoTracking().CountAsync(x => x.Status == "RetryScheduled", cancellationToken);
        var unconfirmedCount = await _dbContext.MessageOutbox.AsNoTracking().CountAsync(x =>
            x.Status == "Failed" && x.FailureMessage != null && x.FailureMessage.StartsWith("UNCONFIRMED:"), cancellationToken);
        var failedCount = await _dbContext.MessageOutbox.AsNoTracking().CountAsync(x =>
            x.Status == "Failed" && (x.FailureMessage == null || !x.FailureMessage.StartsWith("UNCONFIRMED:")), cancellationToken);

        return new MessageHistorySummary
        {
            TotalCount = totalCount,
            SentCount = sentCount,
            PendingCount = pendingCount,
            RetryScheduledCount = retryScheduledCount,
            UnconfirmedCount = unconfirmedCount,
            FailedCount = failedCount
        };
    }

    public async Task<List<MessageOutboxEntry>> ProcessPendingMessagesAsync(CancellationToken cancellationToken = default)
    {
        var claimed = await ClaimPendingMessagesAsync(cancellationToken);
        var processed = new List<MessageOutboxEntry>();

        foreach (var entry in claimed)
        {
            var now = DateTime.UtcNow;
            var attachment = ReadAttachmentMetadata(entry.MessagePayload);
            var destination = await ResolveDestinationAsync(entry, cancellationToken);
            var transportRequest = new MessageTransportRequest
            {
                TemplateCode = entry.TemplateCode,
                Provider = entry.Provider,
                Channel = entry.Channel,
                RecipientType = entry.RecipientType,
                RecipientReference = entry.RecipientReference,
                Destination = destination.Destination,
                MessageType = entry.MessageType,
                RenderedContent = entry.RenderedContent,
                CorrelationId = entry.MessageKey,
                CustomerMessageId = entry.MessageKey,
                AttachmentReference = attachment.AttachmentReference,
                AttachmentFileName = attachment.AttachmentFileName,
                AttachmentMimeType = attachment.AttachmentMimeType
            };

            MessageTransportPreflightResult preflight;
            if (!destination.IsSuccess)
            {
                preflight = new MessageTransportPreflightResult
                {
                    Outcome = MessageTransportPreflightOutcome.PermanentFailure,
                    ErrorMessage = destination.Message
                };
            }
            else
            {
                preflight = await _messageTransport.PreflightAsync(transportRequest, cancellationToken);
            }

            if (preflight.IsWaiting)
            {
                var waitingUntil = now.AddSeconds(_baseRetryDelaySeconds);
                entry.Status = "Queued";
                entry.AvailableAt = waitingUntil;
                entry.NextAttemptAt = null;
                entry.CompletedAt = null;
                entry.FailureMessage = null;
                entry.ClaimToken = null;
                entry.ClaimedAt = null;
                entry.UpdatedAt = now;
                await _dbContext.SaveChangesAsync(cancellationToken);
                processed.Add(entry);
                _logger?.LogInformation(
                    "OUTBOX_MESSAGE_WAITING_FOR_CONNECTIVITY MessageId={MessageId} TemplateCode={TemplateCode} AvailableAt={AvailableAt}",
                    entry.Id,
                    entry.TemplateCode,
                    entry.AvailableAt);
                continue;
            }

            var previousAttemptCount = entry.AttemptCount;
            var previousLastAttemptAt = entry.LastAttemptAt;
            entry.AttemptCount += 1;
            entry.LastAttemptAt = now;
            entry.UpdatedAt = now;

            var attemptNumber = entry.AttemptCount;
            var transportResult = preflight.IsPermanentFailure
                ? new MessageTransportResult
                {
                    IsSuccess = false,
                    ErrorMessage = preflight.ErrorMessage,
                    Outcome = MessageTransportOutcome.PermanentFailure,
                    IsRetryable = false
                }
                : destination.IsSuccess
                    ? await _messageTransport.SendAsync(transportRequest, cancellationToken)
                    : new MessageTransportResult
                    {
                        IsSuccess = false,
                        ErrorMessage = destination.Message,
                        Outcome = MessageTransportOutcome.PermanentFailure,
                        IsRetryable = false
                    };

            if (transportResult.IsWaitingForConnectivity)
            {
                entry.AttemptCount = previousAttemptCount;
                entry.LastAttemptAt = previousLastAttemptAt;
                entry.Status = "Queued";
                entry.AvailableAt = now.AddSeconds(_baseRetryDelaySeconds);
                entry.NextAttemptAt = null;
                entry.CompletedAt = null;
                entry.FailureMessage = null;
                entry.ClaimToken = null;
                entry.ClaimedAt = null;
                entry.UpdatedAt = now;
                await _dbContext.SaveChangesAsync(cancellationToken);
                processed.Add(entry);
                continue;
            }

            var attempt = new MessageAttempt
            {
                Id = Guid.NewGuid(),
                MessageOutboxId = entry.Id,
                AttemptNumber = attemptNumber,
                Status = "Started",
                StartedAt = now,
                CompletedAt = now,
                CreatedAt = now
            };


            var completedAt = DateTime.UtcNow;
            attempt.CompletedAt = completedAt;

            if (transportResult.IsSuccess)
            {
                attempt.Status = "Succeeded";
                attempt.ProviderReference = transportResult.ProviderReference;
                attempt.ErrorMessage = null;

                entry.Status = "Sent";
                entry.SentAt = completedAt;
                entry.CompletedAt = completedAt;
                entry.FailureMessage = null;
                entry.NextAttemptAt = null;
                entry.ClaimToken = null;
                entry.ClaimedAt = null;
                entry.UpdatedAt = completedAt;
                TryDeleteAttachment(entry.MessagePayload);
            }
            else
            {
                attempt.Status = "Failed";
                attempt.ProviderReference = null;
                attempt.ErrorMessage = transportResult.IsUnconfirmed
                    ? "UNCONFIRMED: " + SanitizeError(transportResult.ErrorMessage)
                    : SanitizeError(transportResult.ErrorMessage);

                entry.FailureMessage = attempt.ErrorMessage;
                entry.UpdatedAt = completedAt;

                if (transportResult.IsUnconfirmed)
                {
                    entry.Status = "Failed";
                    entry.CompletedAt = completedAt;
                    entry.NextAttemptAt = null;
                    entry.AvailableAt = completedAt;
                    entry.ClaimToken = null;
                    entry.ClaimedAt = null;
                }
                else if (!transportResult.IsRetryable || entry.AttemptCount >= entry.MaxAttempts)
                {
                    entry.Status = "Failed";
                    entry.CompletedAt = completedAt;
                    entry.NextAttemptAt = null;
                    entry.AvailableAt = completedAt;
                    entry.ClaimToken = null;
                    entry.ClaimedAt = null;
                }
                else
                {
                    var retryDelaySeconds = _baseRetryDelaySeconds * (1 << Math.Min(entry.AttemptCount - 1, 8));
                    var nextAttemptAt = completedAt.AddSeconds(retryDelaySeconds);
                    entry.Status = "RetryScheduled";
                    entry.NextAttemptAt = nextAttemptAt;
                    entry.AvailableAt = nextAttemptAt;
                    entry.CompletedAt = null;
                    entry.ClaimToken = null;
                    entry.ClaimedAt = null;
                }
            }

            _dbContext.MessageAttempts.Add(attempt);
            await _dbContext.SaveChangesAsync(cancellationToken);

            if (entry.Status == "Sent")
            {
                _logger?.LogInformation(
                    "OUTBOX_MESSAGE_SENT MessageId={MessageId} TemplateCode={TemplateCode}",
                    entry.Id,
                    entry.TemplateCode);
            }
            else if (entry.Status == "RetryScheduled")
            {
                _logger?.LogWarning(
                    "OUTBOX_MESSAGE_RETRY_SCHEDULED MessageId={MessageId} TemplateCode={TemplateCode} AttemptCount={AttemptCount} NextAttemptAt={NextAttemptAt}",
                    entry.Id,
                    entry.TemplateCode,
                    entry.AttemptCount,
                    entry.NextAttemptAt);
            }
            else if (entry.Status == "Failed")
            {
                _logger?.LogWarning(
                    "OUTBOX_MESSAGE_FAILED MessageId={MessageId} TemplateCode={TemplateCode} AttemptCount={AttemptCount} ErrorKind={ErrorKind}",
                    entry.Id,
                    entry.TemplateCode,
                    entry.AttemptCount,
                    attempt.ErrorMessage?.StartsWith("UNCONFIRMED:", StringComparison.Ordinal) == true
                        ? "UNCONFIRMED"
                        : transportResult.IsRetryable
                            ? "RETRYABLE"
                            : "PERMANENT");
            }

            processed.Add(entry);
        }

        return processed;
    }

    public async Task<MessageRetryResult> RetryMessageAsync(Guid messageId, CancellationToken cancellationToken = default)
    {
        var entry = await _dbContext.MessageOutbox.FirstOrDefaultAsync(x => x.Id == messageId, cancellationToken);
        if (entry is null)
        {
            return new MessageRetryResult { IsSuccess = false, Message = "Outbox message was not found." };
        }

        if (entry.Status == "Processing")
        {
            return new MessageRetryResult { IsSuccess = false, Message = "The message is currently being processed and cannot be retried concurrently." };
        }

        if (entry.Status == "Failed"
            && entry.FailureMessage?.StartsWith("UNCONFIRMED:", StringComparison.OrdinalIgnoreCase) == true)
        {
            return new MessageRetryResult { IsSuccess = false, Message = "An unconfirmed delivery cannot be sent again automatically." };
        }

        if (entry.Status == "Sent")
        {
            return new MessageRetryResult { IsSuccess = false, Message = "A sent message cannot be sent again by manual retry." };
        }

        if (entry.AttemptCount >= entry.MaxAttempts && entry.Status == "Failed")
        {
            return new MessageRetryResult { IsSuccess = false, Message = "The message is at its final failed state and cannot be retried." };
        }

        var now = DateTime.UtcNow;
        entry.Status = "Queued";
        entry.AvailableAt = now;
        entry.NextAttemptAt = null;
        entry.ClaimToken = null;
        entry.ClaimedAt = null;
        entry.CompletedAt = null;
        entry.FailureMessage = null;
        entry.UpdatedAt = now;

        await _dbContext.SaveChangesAsync(cancellationToken);
        return new MessageRetryResult { IsSuccess = true, Message = "Message queued for retry.", OutboxEntry = entry };
    }

    private async Task<List<MessageOutboxEntry>> ClaimPendingMessagesAsync(CancellationToken cancellationToken)
    {
        var claimed = new List<MessageOutboxEntry>();
        var now = DateTime.UtcNow;
        var staleBefore = now.Add(-ClaimLeaseTimeout);

        if (_dbContext.Database.IsRelational())
        {
            for (var index = 0; index < _batchSize; index++)
            {
                var claimToken = Guid.NewGuid().ToString("N");
                var affected = await _dbContext.Database.ExecuteSqlInterpolatedAsync($@"
UPDATE TOP (1) o
SET o.[Status] = 'Processing',
    o.[ClaimToken] = {claimToken},
    o.[ClaimedAt] = {now},
    o.[UpdatedAt] = {now}
FROM [message_outbox] AS o WITH (UPDLOCK, READPAST)
WHERE (
    (o.[Status] IN ('Queued', 'RetryScheduled') AND o.[AvailableAt] <= {now} AND o.[ClaimToken] IS NULL)
    OR
    (o.[Status] = 'Processing' AND o.[ClaimedAt] IS NOT NULL AND o.[ClaimedAt] <= {staleBefore})
)", cancellationToken);

                if (affected == 0)
                {
                    break;
                }

                var entry = await _dbContext.MessageOutbox
                    .FirstOrDefaultAsync(x => x.ClaimToken == claimToken, cancellationToken);
                if (entry is not null)
                {
                    claimed.Add(entry);
                    _logger?.LogInformation(
                        "OUTBOX_MESSAGE_CLAIMED MessageId={MessageId} TemplateCode={TemplateCode}",
                        entry.Id,
                        entry.TemplateCode);
                }
            }

            return claimed;
        }

        await ClaimSemaphore.WaitAsync(cancellationToken);
        try
        {
            for (var index = 0; index < _batchSize; index++)
            {
                var entry = await _dbContext.MessageOutbox
                    .FirstOrDefaultAsync(x =>
                        ((x.Status == "Queued" || x.Status == "RetryScheduled") &&
                         x.AvailableAt <= now && x.ClaimToken == null) ||
                        (x.Status == "Processing" &&
                         x.ClaimedAt != null && x.ClaimedAt <= staleBefore),
                        cancellationToken);

                if (entry is null)
                {
                    break;
                }

                entry.Status = "Processing";
                entry.ClaimToken = Guid.NewGuid().ToString("N");
                entry.ClaimedAt = now;
                entry.UpdatedAt = now;
                await _dbContext.SaveChangesAsync(cancellationToken);
                claimed.Add(entry);
                _logger?.LogInformation(
                    "OUTBOX_MESSAGE_CLAIMED MessageId={MessageId} TemplateCode={TemplateCode}",
                    entry.Id,
                    entry.TemplateCode);
            }
        }
        finally
        {
            ClaimSemaphore.Release();
        }

        return claimed;
    }

    private async Task<(bool IsSuccess, string Message, string? Destination)> ResolveDestinationAsync(MessageOutboxEntry entry, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(entry.RecipientReference, out var recipientId))
        {
            return (false, "Recipient reference is invalid.", null);
        }

        string? destination = entry.RecipientType switch
        {
            "Customer" => (await _dbContext.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == recipientId, cancellationToken))?.WhatsApp,
            "Employee" => (await _dbContext.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == recipientId, cancellationToken))?.WhatsApp,
            "Supplier" => (await _dbContext.Suppliers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == recipientId, cancellationToken))?.WhatsApp,
            _ => null
        };

        if (string.IsNullOrWhiteSpace(destination))
        {
            return (false, "Recipient has no approved WhatsApp destination.", null);
        }

        var normalized = NormalizeDestination(destination);
        if (normalized is null)
        {
            return (false, "Recipient WhatsApp destination is not in the approved normalized format.", null);
        }

        return (true, "Destination resolved.", normalized);
    }

    private async Task<bool> RecipientExistsAsync(string recipientType, Guid recipientId, CancellationToken cancellationToken)
    {
        return recipientType switch
        {
            "Customer" => await _dbContext.Customers.AsNoTracking().AnyAsync(x => x.Id == recipientId && !x.IsArchived && (x.Status == "Active" || x.Status == "نشط"), cancellationToken),
            "Employee" => await _dbContext.Employees.AsNoTracking().AnyAsync(x => x.Id == recipientId && !x.IsArchived && x.Status == "Active", cancellationToken),
            "Supplier" => await _dbContext.Suppliers.AsNoTracking().AnyAsync(x => x.Id == recipientId && !x.IsArchived && x.Status == "Active", cancellationToken),
            _ => false
        };
    }

    private async Task<(bool IsSuccess, string Message, string RenderedContent)> RenderTemplateAsync(
        MessageTemplate template,
        string recipientType,
        Guid recipientId,
        EnqueueMessageRequest request,
        CancellationToken cancellationToken)
    {
        var effectiveBodyTemplate = template.BodyTemplate;
        if (string.Equals(template.TemplateCode, "supplier_payment_recorded", StringComparison.OrdinalIgnoreCase)
            && !effectiveBodyTemplate.Contains("{{supplierCredit}}", StringComparison.OrdinalIgnoreCase))
        {
            effectiveBodyTemplate = effectiveBodyTemplate.Replace(
                "الرصيد المتبقي الرسمي: {{outstandingBalance}} {{currency}}.",
                "المستحق الحالي: {{outstandingBalance}} {{currency}}\nالرصيد المسبق: {{supplierCredit}} {{currency}}.",
                StringComparison.Ordinal);
        }

        var variableValidation = ValidateTemplateVariables(effectiveBodyTemplate);
        if (!variableValidation.IsSuccess)
        {
            return (false, variableValidation.Message, string.Empty);
        }

        Dictionary<string, JsonElement> payloadVariables;
        try
        {
            var deserialized = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(string.IsNullOrWhiteSpace(request.Payload) ? "{}" : request.Payload);
            payloadVariables = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            if (deserialized is not null)
            {
                foreach (var pair in deserialized)
                {
                    payloadVariables[pair.Key] = pair.Value;
                }
            }
        }
        catch (JsonException)
        {
            return (false, "Message payload must be a valid JSON object.", string.Empty);
        }

        var recipientName = await ResolveRecipientNameAsync(recipientType, recipientId, cancellationToken);
        payloadVariables.TryAdd("templateCode", JsonSerializer.SerializeToElement(template.TemplateCode));
        payloadVariables.TryAdd("channel", JsonSerializer.SerializeToElement(template.Channel));
        payloadVariables.TryAdd("recipientType", JsonSerializer.SerializeToElement(recipientType));
        payloadVariables.TryAdd("recipientReference", JsonSerializer.SerializeToElement(recipientId.ToString("D")));
        if (!string.IsNullOrWhiteSpace(request.CorrelationId))
        {
            payloadVariables.TryAdd("correlationId", JsonSerializer.SerializeToElement(request.CorrelationId));
        }

        if (!string.IsNullOrWhiteSpace(recipientName))
        {
            payloadVariables.TryAdd("recipientName", JsonSerializer.SerializeToElement(recipientName));
            payloadVariables.TryAdd(recipientType == "Customer" ? "customerName" : recipientType == "Employee" ? "employeeName" : "supplierName", JsonSerializer.SerializeToElement(recipientName));
        }

        var rendered = effectiveBodyTemplate;
        foreach (Match match in TemplateVariableRegex.Matches(effectiveBodyTemplate))
        {
            var variableName = match.Groups[1].Value;
            if (!AllowedTemplateVariables.Contains(variableName))
            {
                return (false, $"Unknown template variable '{{{{{variableName}}}}}'.", string.Empty);
            }

            if (!payloadVariables.TryGetValue(variableName, out var value) || IsJsonNullOrWhitespace(value))
            {
                return (false, $"Required template variable '{variableName}' was not provided.", string.Empty);
            }

            rendered = rendered.Replace(match.Value, FormatJsonValue(value), StringComparison.Ordinal);
        }

        return (true, "Template rendered successfully.", rendered);
    }

    private async Task<string?> ResolveRecipientNameAsync(string recipientType, Guid recipientId, CancellationToken cancellationToken)
    {
        return recipientType switch
        {
            "Customer" => (await _dbContext.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == recipientId, cancellationToken))?.Name,
            "Employee" => (await _dbContext.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == recipientId, cancellationToken))?.Name,
            "Supplier" => (await _dbContext.Suppliers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == recipientId, cancellationToken))?.Name,
            _ => null
        };
    }

    private static MessageTemplateResult ValidateTemplateVariables(string bodyTemplate)
    {
        foreach (Match match in TemplateVariableRegex.Matches(bodyTemplate))
        {
            var variableName = match.Groups[1].Value;
            if (!AllowedTemplateVariables.Contains(variableName))
            {
                return new MessageTemplateResult
                {
                    IsSuccess = false,
                    Message = $"Unknown template variable '{{{{{variableName}}}}}'."
                };
            }
        }

        return new MessageTemplateResult { IsSuccess = true, Message = "Template variables are approved." };
    }

    private static string MaskPhoneNumber(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone))
        {
            return "رقم غير متاح";
        }

        var digits = new string(phone.Where(char.IsDigit).ToArray());
        if (digits.Length < 5)
        {
            return "رقم مخفي جزئيًا";
        }

        return "***" + digits[^4..];
    }

    private static string? NormalizeDestination(string destination)
    {
        var normalized = destination.Trim();
        normalized = normalized.StartsWith("+", StringComparison.Ordinal) ? normalized[1..] : normalized;
        normalized = normalized.Replace(" ", string.Empty).Replace("-", string.Empty).Replace("(", string.Empty).Replace(")", string.Empty);
        normalized = normalized.StartsWith("00", StringComparison.Ordinal) ? normalized[2..] : normalized;

        if (normalized.StartsWith("967", StringComparison.Ordinal) && normalized.Length == 12 && normalized[3] == '7')
        {
            return normalized;
        }

        if (normalized.StartsWith("966", StringComparison.Ordinal) && normalized.Length is >= 12 and <= 12)
        {
            return normalized;
        }

        if (normalized.StartsWith("05", StringComparison.Ordinal) && normalized.Length == 10)
        {
            return "966" + normalized[1..];
        }

        if (normalized.Length == 9 && normalized.StartsWith("7", StringComparison.Ordinal))
        {
            return "967" + normalized;
        }

        if (normalized.Length is >= 7 and <= 15 && normalized.All(char.IsDigit))
        {
            return normalized;
        }

        return null;
    }

    private static string BuildEffectivePayload(string? payload, string? attachmentReference, string? attachmentFileName, string? attachmentMimeType)
    {
        Dictionary<string, JsonElement> values;
        try
        {
            values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(string.IsNullOrWhiteSpace(payload) ? "{}" : payload)
                ?? new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            values = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        }

        if (!string.IsNullOrWhiteSpace(attachmentReference))
        {
            values["_attachmentReference"] = JsonSerializer.SerializeToElement(attachmentReference.Trim());
        }
        if (!string.IsNullOrWhiteSpace(attachmentFileName))
        {
            values["_attachmentFileName"] = JsonSerializer.SerializeToElement(attachmentFileName.Trim());
        }
        if (!string.IsNullOrWhiteSpace(attachmentMimeType))
        {
            values["_attachmentMimeType"] = JsonSerializer.SerializeToElement(attachmentMimeType.Trim());
        }

        return JsonSerializer.Serialize(values);
    }

    private static (string? AttachmentReference, string? AttachmentFileName, string? AttachmentMimeType) ReadAttachmentMetadata(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return (null, null, null);
        }

        try
        {
            var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(payload);
            if (values is null)
            {
                return (null, null, null);
            }

            values.TryGetValue("_attachmentReference", out var reference);
            values.TryGetValue("_attachmentFileName", out var fileName);
            values.TryGetValue("_attachmentMimeType", out var mimeType);
            return (
                reference.ValueKind == JsonValueKind.String ? reference.GetString() : null,
                fileName.ValueKind == JsonValueKind.String ? fileName.GetString() : null,
                mimeType.ValueKind == JsonValueKind.String ? mimeType.GetString() : null);
        }
        catch (JsonException)
        {
            return (null, null, null);
        }
    }

    private static string NormalizeRecipientType(string recipientType)
    {
        return recipientType?.Trim().ToLowerInvariant() switch
        {
            "customer" => "Customer",
            "employee" => "Employee",
            "supplier" => "Supplier",
            _ => null!
        };
    }

    private static bool IsSupportedChannel(string channel)
    {
        return string.Equals(channel?.Trim(), "WhatsApp", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsJsonNullOrWhitespace(JsonElement value)
    {
        return value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ||
            (value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString()));
    }

    private static string FormatJsonValue(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => string.Empty
        };
    }

    private static string ComputeRequestHash(string templateCode, string recipientType, string recipientReference, string? payload, string? correlationId)
    {
        var canonical = string.Join("\n",
            templateCode.Trim(),
            recipientType.Trim(),
            recipientReference.Trim(),
            payload?.Trim() ?? "{}",
            correlationId?.Trim() ?? string.Empty);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(bytes);
    }

    private static void TryDeleteAttachment(string? payload)
    {
        var attachment = ReadAttachmentMetadata(payload);
        if (string.IsNullOrWhiteSpace(attachment.AttachmentReference))
        {
            return;
        }

        try
        {
            var fullPath = Path.GetFullPath(attachment.AttachmentReference);
            var localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA")?.Trim();
            var root = string.IsNullOrWhiteSpace(localAppData)
                ? Path.Combine(Path.GetTempPath(), "YASIN_WORKSHOP", "Statements")
                : Path.Combine(localAppData, "YASIN_WORKSHOP", "Statements");
            var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, comparison)
                || !File.Exists(fullPath))
            {
                return;
            }

            File.Delete(fullPath);
        }
        catch
        {
        }
    }

    private static string SanitizeError(string? errorMessage)
    {
        if (string.IsNullOrWhiteSpace(errorMessage))
        {
            return "Delivery provider returned an unspecified failure.";
        }

        var safe = errorMessage
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Trim();

        return safe.Length <= 1024 ? safe : safe[..1024];
    }
}

public sealed record CustomerStatementPostingLine
{
    public string PostingType { get; init; } = string.Empty;
    public DateTime OperationDate { get; init; }
    public decimal Amount { get; init; }
    public string Direction { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string? BatchId { get; init; }
    public string? PaymentMethod { get; init; }
    public string? Reference { get; init; }
    public string? Notes { get; init; }
    public string Currency { get; init; } = YasinWorkshopCurrency.Code;
}

public sealed record CustomerStatementPieceBatchLine
{
    public Guid BatchId { get; init; }
    public DateTime OperationDate { get; init; }
    public int PieceCount { get; init; }
    public decimal AppliedUnitPrice { get; init; }
    public decimal TotalAmount { get; init; }
    public string Currency { get; init; } = YasinWorkshopCurrency.Code;
    public string Status { get; init; } = string.Empty;
    public IReadOnlyList<CustomerStatementPieceLine> Pieces { get; init; } = Array.Empty<CustomerStatementPieceLine>();
}

public sealed record CustomerStatementPieceLine
{
    public Guid PieceId { get; init; }
    public string PieceName { get; init; } = string.Empty;
    public string PageNumber { get; init; } = string.Empty;
    public decimal AppliedUnitPrice { get; init; }
    public string Currency { get; init; } = YasinWorkshopCurrency.Code;
    public bool IsDelivered { get; init; }
    public DateTime? DeliveredAt { get; init; }
    public string? DeliveredBy { get; init; }
}

public sealed record CustomerStatementSummary
{
    public Guid CustomerId { get; init; }
    public int Year { get; init; }
    public int Month { get; init; }
    public decimal? MonthlyRate { get; init; }
    public string Currency { get; init; } = YasinWorkshopCurrency.Code;
    public decimal TotalDebits { get; init; }
    public decimal TotalCredits { get; init; }
    public decimal? DerivedBalance { get; init; }
    public int EntryCount { get; init; }
    public bool HasFinancialLedger { get; init; }
    public int PieceBatchCount { get; init; }
    public int PieceCount { get; init; }
    public decimal PieceBatchTotal { get; init; }
    public IReadOnlyList<CustomerStatementPostingLine> Lines { get; init; } = Array.Empty<CustomerStatementPostingLine>();
    public IReadOnlyList<CustomerStatementPieceBatchLine> PieceBatches { get; init; } = Array.Empty<CustomerStatementPieceBatchLine>();
}

public sealed record StatementSummary
{
    public string SourceType { get; init; } = string.Empty;
    public string SourceReference { get; init; } = string.Empty;
    public int Year { get; init; }
    public int Month { get; init; }
    public decimal TotalDebits { get; init; }
    public decimal TotalCredits { get; init; }
    public decimal NetAmount { get; init; }
    public int EntryCount { get; init; }
    public DateTime GeneratedAt { get; init; } = DateTime.UtcNow;
}

public sealed class StatementOperationalService
{
    private readonly YasinWorkshopDbContext _dbContext;

    public StatementOperationalService(YasinWorkshopDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<CustomerStatementSummary?> GetCustomerStatementAsync(Guid customerId, int year, int month)
    {
        if (year < 1900 || month is < 1 or > 12)
        {
            return null;
        }

        var customer = await _dbContext.Customers
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == customerId && !x.IsArchived);
        if (customer is null)
        {
            return null;
        }

        var monthlyPrice = await _dbContext.CustomerMonthlyPrices
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.CustomerId == customerId && x.Year == year && x.Month == month);

        var postings = await _dbContext.FinancialPostings
            .AsNoTracking()
            .Where(x => x.SourceType == "Customer" &&
                x.SourceReference == customerId.ToString("D") &&
                x.Year == year &&
                x.Month == month &&
                x.Status == "Posted")
            .ToListAsync();

        var totalDebits = postings
            .Where(x => x.Direction.Equals("Debit", StringComparison.OrdinalIgnoreCase))
            .Sum(x => x.Amount);
        var totalCredits = postings
            .Where(x => x.Direction.Equals("Credit", StringComparison.OrdinalIgnoreCase))
            .Sum(x => x.Amount);

        var batches = await _dbContext.CustomerPieceBatches
            .AsNoTracking()
            .Include(x => x.Pieces)
            .Where(x => x.CustomerId == customerId && x.Year == year && x.Month == month)
            .OrderByDescending(x => x.OperationDate)
            .ThenByDescending(x => x.CreatedAt)
            .ToListAsync();

        var postingLines = postings
            .OrderByDescending(x => x.OperationDate)
            .ThenByDescending(x => x.CreatedAt)
            .Select(posting => new CustomerStatementPostingLine
            {
                PostingType = posting.PostingType,
                OperationDate = posting.OperationDate,
                Amount = posting.Amount,
                Direction = posting.Direction,
                Status = posting.Status,
                BatchId = posting.ReversalReference,
                PaymentMethod = posting.PaymentMethod,
                Reference = posting.Reference,
                Notes = posting.Notes,
                Currency = YasinWorkshopCurrency.Normalize(monthlyPrice?.Currency ?? batches.FirstOrDefault()?.Currency)
            })
            .ToList();

        var batchLines = batches
            .Select(batch => new CustomerStatementPieceBatchLine
            {
                BatchId = batch.Id,
                OperationDate = batch.OperationDate,
                PieceCount = batch.PieceCount,
                AppliedUnitPrice = batch.AppliedUnitPrice,
                TotalAmount = batch.TotalAmount,
                Currency = YasinWorkshopCurrency.Normalize(batch.Currency),
                Status = batch.Status,
                Pieces = batch.Pieces
                    .OrderBy(piece => piece.CreatedAt)
                    .Select(piece => new CustomerStatementPieceLine
                    {
                        PieceId = piece.Id,
                        PieceName = piece.PieceName,
                        PageNumber = piece.PageNumber,
                        AppliedUnitPrice = piece.AppliedUnitPrice,
                        Currency = YasinWorkshopCurrency.Normalize(piece.Currency),
                        IsDelivered = piece.IsDelivered,
                        DeliveredAt = piece.DeliveredAt,
                        DeliveredBy = piece.DeliveredBy
                    })
                    .ToList()
            })
            .ToList();

        return new CustomerStatementSummary
        {
            CustomerId = customerId,
            Year = year,
            Month = month,
            MonthlyRate = monthlyPrice?.MonthlyRate,
            Currency = YasinWorkshopCurrency.Normalize(monthlyPrice?.Currency),
            TotalDebits = totalDebits,
            TotalCredits = totalCredits,
            DerivedBalance = postings.Count == 0 ? null : totalDebits - totalCredits,
            EntryCount = postings.Count,
            HasFinancialLedger = postings.Count > 0,
            PieceBatchCount = batches.Count,
            PieceCount = batches.Sum(batch => batch.PieceCount),
            PieceBatchTotal = batches.Sum(batch => batch.TotalAmount),
            Lines = postingLines,
            PieceBatches = batchLines
        };
    }

    public async Task<StatementSummary?> GetStatementSummaryAsync(string sourceType, string sourceReference, int year, int month)
    {
        var normalizedType = sourceType?.Trim();
        var normalizedReference = sourceReference?.Trim();

        if (string.IsNullOrWhiteSpace(normalizedType) ||
            string.IsNullOrWhiteSpace(normalizedReference) ||
            year < 1900 ||
            month is < 1 or > 12)
        {
            return null;
        }

        var postings = await _dbContext.FinancialPostings
            .AsNoTracking()
            .Where(x => x.SourceType == normalizedType &&
                x.SourceReference == normalizedReference &&
                x.Year == year &&
                x.Month == month)
            .ToListAsync();

        var totalDebits = postings
            .Where(x => x.Direction.Equals("Debit", StringComparison.OrdinalIgnoreCase))
            .Sum(x => x.Amount);

        var totalCredits = postings
            .Where(x => x.Direction.Equals("Credit", StringComparison.OrdinalIgnoreCase))
            .Sum(x => x.Amount);

        return new StatementSummary
        {
            SourceType = normalizedType,
            SourceReference = normalizedReference,
            Year = year,
            Month = month,
            TotalDebits = totalDebits,
            TotalCredits = totalCredits,
            NetAmount = totalDebits - totalCredits,
            EntryCount = postings.Count,
            GeneratedAt = DateTime.UtcNow
        };
    }
}
