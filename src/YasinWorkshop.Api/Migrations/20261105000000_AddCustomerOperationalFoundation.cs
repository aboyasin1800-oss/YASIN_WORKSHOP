using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using YasinWorkshop.Api.Data;

#nullable disable

namespace YasinWorkshop.Api.Migrations;

[DbContext(typeof(YasinWorkshopDbContext))]
[Migration("20261105000000_AddCustomerOperationalFoundation")]
public partial class AddCustomerOperationalFoundation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[customers]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[customers]
    (
        [Id] uniqueidentifier NOT NULL,
        [Name] nvarchar(256) NOT NULL,
        [ContactName] nvarchar(128) NULL,
        [Phone] nvarchar(64) NULL,
        [WhatsApp] nvarchar(64) NULL,
        [Email] nvarchar(256) NULL,
        [RelationshipType] nvarchar(64) NOT NULL,
        [DeliveryLocation] nvarchar(512) NULL,
        [Status] nvarchar(32) NOT NULL,
        [IsArchived] bit NOT NULL,
        [Notes] nvarchar(max) NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NULL,
        CONSTRAINT [PK_customers] PRIMARY KEY ([Id])
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_customers_Name' AND object_id = OBJECT_ID(N'[dbo].[customers]', N'U'))
    CREATE UNIQUE INDEX [IX_customers_Name] ON [dbo].[customers] ([Name]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_customers_Status' AND object_id = OBJECT_ID(N'[dbo].[customers]', N'U'))
    CREATE INDEX [IX_customers_Status] ON [dbo].[customers] ([Status]);

IF OBJECT_ID(N'[dbo].[customer_monthly_prices]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[customer_monthly_prices]
    (
        [Id] uniqueidentifier NOT NULL,
        [CustomerId] uniqueidentifier NOT NULL,
        [Year] int NOT NULL,
        [Month] int NOT NULL,
        [MonthlyRate] decimal(18,4) NOT NULL,
        [Currency] nvarchar(16) NOT NULL,
        [IsCurrent] bit NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NULL,
        CONSTRAINT [PK_customer_monthly_prices] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_customer_monthly_prices_customers_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [dbo].[customers] ([Id]) ON DELETE CASCADE
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_customer_monthly_prices_CustomerId_Year_Month' AND object_id = OBJECT_ID(N'[dbo].[customer_monthly_prices]', N'U'))
    CREATE UNIQUE INDEX [IX_customer_monthly_prices_CustomerId_Year_Month] ON [dbo].[customer_monthly_prices] ([CustomerId], [Year], [Month]);
");
#if false
        migrationBuilder.CreateTable(
            name: "customers",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                ContactName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                Phone = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                WhatsApp = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                RelationshipType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                DeliveryLocation = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true),
                Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                IsArchived = table.Column<bool>(type: "bit", nullable: false),
                Notes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_customers", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_customers_Name",
            table: "customers",
            column: "Name",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_customers_Status",
            table: "customers",
            column: "Status");

        migrationBuilder.CreateTable(
            name: "customer_monthly_prices",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CustomerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Year = table.Column<int>(type: "int", nullable: false),
                Month = table.Column<int>(type: "int", nullable: false),
                MonthlyRate = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                Currency = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                IsCurrent = table.Column<bool>(type: "bit", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_customer_monthly_prices", x => x.Id);
                table.ForeignKey(
                    name: "FK_customer_monthly_prices_customers_CustomerId",
                    column: x => x.CustomerId,
                    principalTable: "customers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_customer_monthly_prices_CustomerId_Year_Month",
            table: "customer_monthly_prices",
            columns: new[] { "CustomerId", "Year", "Month" },
            unique: true);
#endif
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "customer_monthly_prices");

        migrationBuilder.DropTable(
            name: "customers");
    }
}
