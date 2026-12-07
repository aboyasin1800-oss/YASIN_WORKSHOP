using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YasinWorkshop.Api.Migrations;

[DbContext(typeof(YasinWorkshop.Api.Data.YasinWorkshopDbContext))]
[Migration("20261207000000_AddCustomerPaymentFields")]
public partial class AddCustomerPaymentFields : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
IF COL_LENGTH(N'[dbo].[financial_postings]', N'PaymentMethod') IS NULL
    ALTER TABLE [dbo].[financial_postings] ADD [PaymentMethod] nvarchar(64) NULL;

IF COL_LENGTH(N'[dbo].[financial_postings]', N'Reference') IS NULL
    ALTER TABLE [dbo].[financial_postings] ADD [Reference] nvarchar(128) NULL;

IF COL_LENGTH(N'[dbo].[financial_postings]', N'Notes') IS NULL
    ALTER TABLE [dbo].[financial_postings] ADD [Notes] nvarchar(max) NULL;

IF COL_LENGTH(N'[dbo].[financial_postings]', N'CreatedBy') IS NULL
    ALTER TABLE [dbo].[financial_postings] ADD [CreatedBy] nvarchar(128) NULL;

IF COL_LENGTH(N'[dbo].[financial_postings]', N'IdempotencyKey') IS NULL
    ALTER TABLE [dbo].[financial_postings] ADD [IdempotencyKey] nvarchar(256) NULL;
");

        migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_financial_postings_CustomerPayment_Idempotency' AND object_id = OBJECT_ID(N'[dbo].[financial_postings]', N'U'))
    CREATE UNIQUE INDEX [IX_financial_postings_CustomerPayment_Idempotency]
        ON [dbo].[financial_postings] ([IdempotencyKey])
        WHERE [PostingType] = N'CustomerPayment' AND [IdempotencyKey] IS NOT NULL;
");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_financial_postings_CustomerPayment_Idempotency' AND object_id = OBJECT_ID(N'[dbo].[financial_postings]', N'U'))
    DROP INDEX [IX_financial_postings_CustomerPayment_Idempotency] ON [dbo].[financial_postings];

IF COL_LENGTH(N'[dbo].[financial_postings]', N'IdempotencyKey') IS NOT NULL
    ALTER TABLE [dbo].[financial_postings] DROP COLUMN [IdempotencyKey];
IF COL_LENGTH(N'[dbo].[financial_postings]', N'CreatedBy') IS NOT NULL
    ALTER TABLE [dbo].[financial_postings] DROP COLUMN [CreatedBy];
IF COL_LENGTH(N'[dbo].[financial_postings]', N'Notes') IS NOT NULL
    ALTER TABLE [dbo].[financial_postings] DROP COLUMN [Notes];
IF COL_LENGTH(N'[dbo].[financial_postings]', N'Reference') IS NOT NULL
    ALTER TABLE [dbo].[financial_postings] DROP COLUMN [Reference];
IF COL_LENGTH(N'[dbo].[financial_postings]', N'PaymentMethod') IS NOT NULL
    ALTER TABLE [dbo].[financial_postings] DROP COLUMN [PaymentMethod];
");
    }
}
