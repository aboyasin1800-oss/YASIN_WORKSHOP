using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YasinWorkshop.Api.Migrations;

[DbContext(typeof(YasinWorkshop.Api.Data.YasinWorkshopDbContext))]
[Migration("20261206000000_AddCustomerPieceBatches")]
public partial class AddCustomerPieceBatches : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[customer_piece_batches]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[customer_piece_batches]
    (
        [Id] uniqueidentifier NOT NULL,
        [CustomerId] uniqueidentifier NOT NULL,
        [OperationDate] date NOT NULL,
        [Year] int NOT NULL,
        [Month] int NOT NULL,
        [MonthlyPriceId] uniqueidentifier NULL,
        [AppliedUnitPrice] decimal(18,4) NOT NULL,
        [Currency] nvarchar(16) NOT NULL,
        [PieceCount] int NOT NULL,
        [TotalAmount] decimal(18,4) NOT NULL,
        [Status] nvarchar(32) NOT NULL,
        [IdempotencyKey] nvarchar(128) NOT NULL,
        [Notes] nvarchar(max) NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NULL,
        [CreatedBy] nvarchar(128) NOT NULL,
        CONSTRAINT [PK_customer_piece_batches] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_customer_piece_batches_customers_CustomerId]
            FOREIGN KEY ([CustomerId]) REFERENCES [dbo].[customers] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_customer_piece_batches_customer_monthly_prices_MonthlyPriceId]
            FOREIGN KEY ([MonthlyPriceId]) REFERENCES [dbo].[customer_monthly_prices] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_customer_piece_batches_CustomerId_OperationDate' AND object_id = OBJECT_ID(N'[dbo].[customer_piece_batches]', N'U'))
    CREATE INDEX [IX_customer_piece_batches_CustomerId_OperationDate] ON [dbo].[customer_piece_batches] ([CustomerId], [OperationDate]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_customer_piece_batches_CustomerId_Year_Month' AND object_id = OBJECT_ID(N'[dbo].[customer_piece_batches]', N'U'))
    CREATE INDEX [IX_customer_piece_batches_CustomerId_Year_Month] ON [dbo].[customer_piece_batches] ([CustomerId], [Year], [Month]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_customer_piece_batches_IdempotencyKey' AND object_id = OBJECT_ID(N'[dbo].[customer_piece_batches]', N'U'))
    CREATE UNIQUE INDEX [IX_customer_piece_batches_IdempotencyKey] ON [dbo].[customer_piece_batches] ([IdempotencyKey]);

IF OBJECT_ID(N'[dbo].[customer_pieces]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[customer_pieces]
    (
        [Id] uniqueidentifier NOT NULL,
        [BatchId] uniqueidentifier NOT NULL,
        [CustomerId] uniqueidentifier NOT NULL,
        [OperationDate] date NOT NULL,
        [PieceName] nvarchar(512) NOT NULL,
        [PageNumber] nvarchar(128) NOT NULL,
        [AppliedUnitPrice] decimal(18,4) NOT NULL,
        [Currency] nvarchar(16) NOT NULL,
        [Status] nvarchar(32) NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_customer_pieces] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_customer_pieces_customer_piece_batches_BatchId]
            FOREIGN KEY ([BatchId]) REFERENCES [dbo].[customer_piece_batches] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_customer_pieces_customers_CustomerId]
            FOREIGN KEY ([CustomerId]) REFERENCES [dbo].[customers] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_customer_pieces_BatchId' AND object_id = OBJECT_ID(N'[dbo].[customer_pieces]', N'U'))
    CREATE INDEX [IX_customer_pieces_BatchId] ON [dbo].[customer_pieces] ([BatchId]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_customer_pieces_CustomerId_OperationDate' AND object_id = OBJECT_ID(N'[dbo].[customer_pieces]', N'U'))
    CREATE INDEX [IX_customer_pieces_CustomerId_OperationDate] ON [dbo].[customer_pieces] ([CustomerId], [OperationDate]);
");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "customer_pieces");
        migrationBuilder.DropTable(name: "customer_piece_batches");
    }
}
