using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using YasinWorkshop.Api.Data;

#nullable disable

namespace YasinWorkshop.Api.Migrations;

[DbContext(typeof(YasinWorkshopDbContext))]
[Migration("20261205000000_AddMessagingStatementsOperationalFoundation")]
public partial class AddMessagingStatementsOperationalFoundation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Subject",
            table: "message_templates",
            type: "nvarchar(256)",
            maxLength: 256,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Channel",
            table: "message_templates",
            type: "nvarchar(32)",
            maxLength: 32,
            nullable: true);

        migrationBuilder.Sql(@"
UPDATE [message_templates]
SET [Channel] = 'WhatsApp'
WHERE [Channel] IS NULL;

ALTER TABLE [message_templates] ALTER COLUMN [Channel] nvarchar(32) NOT NULL;
");

        migrationBuilder.AddColumn<string>(
            name: "IdempotencyKey",
            table: "message_outbox",
            type: "nvarchar(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Channel",
            table: "message_outbox",
            type: "nvarchar(32)",
            maxLength: 32,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "RenderedContent",
            table: "message_outbox",
            type: "nvarchar(max)",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "AvailableAt",
            table: "message_outbox",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "NextAttemptAt",
            table: "message_outbox",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ClaimToken",
            table: "message_outbox",
            type: "nvarchar(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ClaimedAt",
            table: "message_outbox",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "CompletedAt",
            table: "message_outbox",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "MaxAttempts",
            table: "message_outbox",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "RequestHash",
            table: "message_outbox",
            type: "nvarchar(512)",
            maxLength: 512,
            nullable: true);

        migrationBuilder.Sql(@"
UPDATE [message_outbox]
SET [IdempotencyKey] = [MessageKey]
WHERE [IdempotencyKey] IS NULL;

UPDATE [message_outbox]
SET [Channel] = 'WhatsApp'
WHERE [Channel] IS NULL;

UPDATE [message_outbox]
SET [RenderedContent] = [MessagePayload]
WHERE [RenderedContent] IS NULL;

UPDATE [message_outbox]
SET [AvailableAt] = COALESCE([CreatedAt], SYSUTCDATETIME())
WHERE [AvailableAt] IS NULL;

UPDATE [message_outbox]
SET [MaxAttempts] = 5
WHERE [MaxAttempts] IS NULL;

UPDATE [message_outbox]
SET [CompletedAt] = [SentAt]
WHERE [Status] = 'Sent' AND [SentAt] IS NOT NULL;

UPDATE [message_outbox]
SET [CompletedAt] = [LastAttemptAt]
WHERE [Status] = 'Failed' AND [LastAttemptAt] IS NOT NULL;

ALTER TABLE [message_outbox] ALTER COLUMN [IdempotencyKey] nvarchar(128) NOT NULL;
ALTER TABLE [message_outbox] ALTER COLUMN [Channel] nvarchar(32) NOT NULL;
ALTER TABLE [message_outbox] ALTER COLUMN [RenderedContent] nvarchar(max) NOT NULL;
ALTER TABLE [message_outbox] ALTER COLUMN [AvailableAt] datetime2 NOT NULL;
ALTER TABLE [message_outbox] ALTER COLUMN [MaxAttempts] int NOT NULL;
");

        migrationBuilder.AddColumn<int>(
            name: "AttemptNumber",
            table: "message_attempts",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "StartedAt",
            table: "message_attempts",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "CompletedAt",
            table: "message_attempts",
            type: "datetime2",
            nullable: true);

        migrationBuilder.Sql(@"
WITH RankedAttempts AS
(
    SELECT [Id], ROW_NUMBER() OVER (PARTITION BY [MessageOutboxId] ORDER BY [CreatedAt], [Id]) AS [RankNumber]
    FROM [message_attempts]
)
UPDATE [a]
SET [a].[AttemptNumber] = [r].[RankNumber]
FROM [message_attempts] AS [a]
INNER JOIN [RankedAttempts] AS [r] ON [r].[Id] = [a].[Id];

UPDATE [message_attempts]
SET [AttemptNumber] = 1
WHERE [AttemptNumber] IS NULL;

UPDATE [message_attempts]
SET [StartedAt] = [CreatedAt]
WHERE [StartedAt] IS NULL;

UPDATE [message_attempts]
SET [CompletedAt] = [CreatedAt]
WHERE [CompletedAt] IS NULL;

ALTER TABLE [message_attempts] ALTER COLUMN [AttemptNumber] int NOT NULL;
ALTER TABLE [message_attempts] ALTER COLUMN [StartedAt] datetime2 NOT NULL;
ALTER TABLE [message_attempts] ALTER COLUMN [CompletedAt] datetime2 NOT NULL;
");

        migrationBuilder.CreateIndex(
            name: "IX_message_templates_Channel_IsActive",
            table: "message_templates",
            columns: new[] { "Channel", "IsActive" });

        migrationBuilder.CreateIndex(
            name: "IX_message_outbox_IdempotencyKey",
            table: "message_outbox",
            column: "IdempotencyKey",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_message_outbox_Status_AvailableAt",
            table: "message_outbox",
            columns: new[] { "Status", "AvailableAt" });

        migrationBuilder.CreateIndex(
            name: "IX_message_outbox_ClaimToken",
            table: "message_outbox",
            column: "ClaimToken",
            unique: true,
            filter: "[ClaimToken] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_message_attempts_MessageOutboxId_AttemptNumber",
            table: "message_attempts",
            columns: new[] { "MessageOutboxId", "AttemptNumber" },
            unique: true);

        migrationBuilder.Sql(@"
IF NOT EXISTS (
    SELECT 1 FROM sys.check_constraints
    WHERE [name] = 'CK_message_outbox_Status'
)
BEGIN
    ALTER TABLE [message_outbox]
    ADD CONSTRAINT [CK_message_outbox_Status]
    CHECK ([Status] IN ('Queued', 'Processing', 'RetryScheduled', 'Sent', 'Failed'));
END;

IF NOT EXISTS (
    SELECT 1 FROM sys.check_constraints
    WHERE [name] = 'CK_message_outbox_MaxAttempts'
)
BEGIN
    ALTER TABLE [message_outbox]
    ADD CONSTRAINT [CK_message_outbox_MaxAttempts]
    CHECK ([MaxAttempts] > 0);
END;

IF NOT EXISTS (
    SELECT 1 FROM sys.check_constraints
    WHERE [name] = 'CK_message_attempt_Status'
)
BEGIN
    ALTER TABLE [message_attempts]
    ADD CONSTRAINT [CK_message_attempt_Status]
    CHECK ([Status] IN ('Pending', 'Started', 'Succeeded', 'Failed', 'TimedOut'));
END;

IF NOT EXISTS (
    SELECT 1 FROM sys.check_constraints
    WHERE [name] = 'CK_message_attempt_AttemptNumber'
)
BEGIN
    ALTER TABLE [message_attempts]
    ADD CONSTRAINT [CK_message_attempt_AttemptNumber]
    CHECK ([AttemptNumber] > 0);
END;
");

        migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [permissions] WHERE [Code] = 'statements.read')
BEGIN
    INSERT INTO [permissions] ([Id], [Code], [Description], [IsActive], [CreatedAt], [UpdatedAt])
    VALUES ('00000000-0000-0000-0000-000000001001', 'statements.read', 'Read structured customer, employee, and supplier statements.', 1, '2026-12-05T00:00:00', NULL);
END;

IF NOT EXISTS (SELECT 1 FROM [permissions] WHERE [Code] = 'messages.read')
BEGIN
    INSERT INTO [permissions] ([Id], [Code], [Description], [IsActive], [CreatedAt], [UpdatedAt])
    VALUES ('00000000-0000-0000-0000-000000001002', 'messages.read', 'Read message outbox and delivery attempts.', 1, '2026-12-05T00:00:00', NULL);
END;

IF NOT EXISTS (SELECT 1 FROM [permissions] WHERE [Code] = 'messages.queue')
BEGIN
    INSERT INTO [permissions] ([Id], [Code], [Description], [IsActive], [CreatedAt], [UpdatedAt])
    VALUES ('00000000-0000-0000-0000-000000001003', 'messages.queue', 'Queue messages and statement delivery requests.', 1, '2026-12-05T00:00:00', NULL);
END;

IF NOT EXISTS (SELECT 1 FROM [permissions] WHERE [Code] = 'messages.retry')
BEGIN
    INSERT INTO [permissions] ([Id], [Code], [Description], [IsActive], [CreatedAt], [UpdatedAt])
    VALUES ('00000000-0000-0000-0000-000000001004', 'messages.retry', 'Process or manually retry message delivery.', 1, '2026-12-05T00:00:00', NULL);
END;

IF NOT EXISTS (SELECT 1 FROM [permissions] WHERE [Code] = 'templates.read')
BEGIN
    INSERT INTO [permissions] ([Id], [Code], [Description], [IsActive], [CreatedAt], [UpdatedAt])
    VALUES ('00000000-0000-0000-0000-000000001005', 'templates.read', 'Read message templates.', 1, '2026-12-05T00:00:00', NULL);
END;

IF NOT EXISTS (SELECT 1 FROM [permissions] WHERE [Code] = 'templates.update')
BEGIN
    INSERT INTO [permissions] ([Id], [Code], [Description], [IsActive], [CreatedAt], [UpdatedAt])
    VALUES ('00000000-0000-0000-0000-000000001006', 'templates.update', 'Create or update message templates.', 1, '2026-12-05T00:00:00', NULL);
END;
");

        migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [message_templates] WHERE [TemplateCode] = 'customer_statement')
BEGIN
    INSERT INTO [message_templates] ([Id], [TemplateCode], [TemplateName], [Subject], [Channel], [BodyTemplate], [IsActive], [CreatedAt], [UpdatedAt])
    VALUES ('00000000-0000-0000-0000-000000002001', 'customer_statement', 'Customer Statement', 'Customer statement', 'WhatsApp', 'Customer statement for {{customerName}} - period {{year}}-{{month}}. Outstanding balance: {{outstandingBalance}} {{currency}}.', 1, '2026-12-05T00:00:00', NULL);
END;

IF NOT EXISTS (SELECT 1 FROM [message_templates] WHERE [TemplateCode] = 'employee_statement')
BEGIN
    INSERT INTO [message_templates] ([Id], [TemplateCode], [TemplateName], [Subject], [Channel], [BodyTemplate], [IsActive], [CreatedAt], [UpdatedAt])
    VALUES ('00000000-0000-0000-0000-000000002002', 'employee_statement', 'Employee Statement', 'Employee statement', 'WhatsApp', 'Employee statement for {{employeeName}} - period {{year}}-{{month}}. Derived balance: {{derivedBalance}} {{currency}}.', 1, '2026-12-05T00:00:00', NULL);
END;

IF NOT EXISTS (SELECT 1 FROM [message_templates] WHERE [TemplateCode] = 'supplier_statement')
BEGIN
    INSERT INTO [message_templates] ([Id], [TemplateCode], [TemplateName], [Subject], [Channel], [BodyTemplate], [IsActive], [CreatedAt], [UpdatedAt])
    VALUES ('00000000-0000-0000-0000-000000002003', 'supplier_statement', 'Supplier Statement', 'Supplier statement', 'WhatsApp', 'Supplier statement for {{supplierName}} - period {{year}}-{{month}}. Outstanding balance: {{outstandingBalance}} {{currency}}.', 1, '2026-12-05T00:00:00', NULL);
END;
");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE [name] = 'CK_message_attempt_AttemptNumber')
    ALTER TABLE [message_attempts] DROP CONSTRAINT [CK_message_attempt_AttemptNumber];
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE [name] = 'CK_message_attempt_Status')
    ALTER TABLE [message_attempts] DROP CONSTRAINT [CK_message_attempt_Status];
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE [name] = 'CK_message_outbox_MaxAttempts')
    ALTER TABLE [message_outbox] DROP CONSTRAINT [CK_message_outbox_MaxAttempts];
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE [name] = 'CK_message_outbox_Status')
    ALTER TABLE [message_outbox] DROP CONSTRAINT [CK_message_outbox_Status];
");

        migrationBuilder.DropIndex(
            name: "IX_message_attempts_MessageOutboxId_AttemptNumber",
            table: "message_attempts");

        migrationBuilder.DropIndex(
            name: "IX_message_outbox_ClaimToken",
            table: "message_outbox");

        migrationBuilder.DropIndex(
            name: "IX_message_outbox_Status_AvailableAt",
            table: "message_outbox");

        migrationBuilder.DropIndex(
            name: "IX_message_outbox_IdempotencyKey",
            table: "message_outbox");

        migrationBuilder.DropIndex(
            name: "IX_message_templates_Channel_IsActive",
            table: "message_templates");

        migrationBuilder.DropColumn(name: "CompletedAt", table: "message_attempts");
        migrationBuilder.DropColumn(name: "StartedAt", table: "message_attempts");
        migrationBuilder.DropColumn(name: "AttemptNumber", table: "message_attempts");

        migrationBuilder.DropColumn(name: "RequestHash", table: "message_outbox");
        migrationBuilder.DropColumn(name: "MaxAttempts", table: "message_outbox");
        migrationBuilder.DropColumn(name: "CompletedAt", table: "message_outbox");
        migrationBuilder.DropColumn(name: "ClaimedAt", table: "message_outbox");
        migrationBuilder.DropColumn(name: "ClaimToken", table: "message_outbox");
        migrationBuilder.DropColumn(name: "NextAttemptAt", table: "message_outbox");
        migrationBuilder.DropColumn(name: "AvailableAt", table: "message_outbox");
        migrationBuilder.DropColumn(name: "RenderedContent", table: "message_outbox");
        migrationBuilder.DropColumn(name: "Channel", table: "message_outbox");
        migrationBuilder.DropColumn(name: "IdempotencyKey", table: "message_outbox");

        migrationBuilder.DropColumn(name: "Channel", table: "message_templates");
        migrationBuilder.DropColumn(name: "Subject", table: "message_templates");

        migrationBuilder.Sql(@"
DELETE FROM [message_templates]
WHERE [TemplateCode] IN ('customer_statement', 'employee_statement', 'supplier_statement')
AND [Id] IN ('00000000-0000-0000-0000-000000002001', '00000000-0000-0000-0000-000000002002', '00000000-0000-0000-0000-000000002003');

DELETE FROM [permissions]
WHERE [Code] IN ('statements.read', 'messages.read', 'messages.queue', 'messages.retry', 'templates.read', 'templates.update');
");
    }
}
