using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YasinWorkshop.Api.Migrations;

[DbContext(typeof(YasinWorkshop.Api.Data.YasinWorkshopDbContext))]
[Migration("20261207010000_AddCustomerPieceDeliveryFields")]
public partial class AddCustomerPieceDeliveryFields : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
IF COL_LENGTH(N'[dbo].[customer_pieces]', N'IsDelivered') IS NULL
    ALTER TABLE [dbo].[customer_pieces] ADD [IsDelivered] bit NOT NULL CONSTRAINT [DF_customer_pieces_IsDelivered] DEFAULT 0;

IF COL_LENGTH(N'[dbo].[customer_pieces]', N'DeliveredAt') IS NULL
    ALTER TABLE [dbo].[customer_pieces] ADD [DeliveredAt] datetime2 NULL;

IF COL_LENGTH(N'[dbo].[customer_pieces]', N'DeliveredBy') IS NULL
    ALTER TABLE [dbo].[customer_pieces] ADD [DeliveredBy] nvarchar(128) NULL;

IF COL_LENGTH(N'[dbo].[customer_pieces]', N'DeliveryIdempotencyKey') IS NULL
    ALTER TABLE [dbo].[customer_pieces] ADD [DeliveryIdempotencyKey] nvarchar(256) NULL;
");

        migrationBuilder.CreateIndex(
            name: "IX_customer_pieces_CustomerId_IsDelivered",
            table: "customer_pieces",
            columns: new[] { "CustomerId", "IsDelivered" });

        migrationBuilder.CreateIndex(
            name: "IX_customer_pieces_DeliveryIdempotencyKey",
            table: "customer_pieces",
            column: "DeliveryIdempotencyKey",
            unique: true,
            filter: "[DeliveryIdempotencyKey] IS NOT NULL");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_customer_pieces_CustomerId_IsDelivered", table: "customer_pieces");
        migrationBuilder.DropIndex(name: "IX_customer_pieces_DeliveryIdempotencyKey", table: "customer_pieces");
        migrationBuilder.DropColumn(name: "DeliveryIdempotencyKey", table: "customer_pieces");
        migrationBuilder.DropColumn(name: "DeliveredBy", table: "customer_pieces");
        migrationBuilder.DropColumn(name: "DeliveredAt", table: "customer_pieces");
        migrationBuilder.DropColumn(name: "IsDelivered", table: "customer_pieces");
    }
}
