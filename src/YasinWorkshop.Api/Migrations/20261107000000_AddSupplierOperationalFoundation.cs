using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using YasinWorkshop.Api.Data;

#nullable disable

namespace YasinWorkshop.Api.Migrations;

[DbContext(typeof(YasinWorkshopDbContext))]
[Migration("20261107000000_AddSupplierOperationalFoundation")]
public partial class AddSupplierOperationalFoundation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[suppliers]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[suppliers]
    (
        [Id] uniqueidentifier NOT NULL,
        [SupplierCode] nvarchar(64) NOT NULL,
        [Name] nvarchar(256) NOT NULL,
        [ContactName] nvarchar(128) NULL,
        [Phone] nvarchar(64) NULL,
        [WhatsApp] nvarchar(64) NULL,
        [Email] nvarchar(256) NULL,
        [SupplierType] nvarchar(32) NOT NULL,
        [Status] nvarchar(32) NOT NULL,
        [IsArchived] bit NOT NULL,
        [Notes] nvarchar(max) NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NULL,
        CONSTRAINT [PK_suppliers] PRIMARY KEY ([Id])
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_suppliers_SupplierCode' AND object_id = OBJECT_ID(N'[dbo].[suppliers]', N'U'))
    CREATE UNIQUE INDEX [IX_suppliers_SupplierCode] ON [dbo].[suppliers] ([SupplierCode]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_suppliers_Name' AND object_id = OBJECT_ID(N'[dbo].[suppliers]', N'U'))
    CREATE UNIQUE INDEX [IX_suppliers_Name] ON [dbo].[suppliers] ([Name]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_suppliers_Status' AND object_id = OBJECT_ID(N'[dbo].[suppliers]', N'U'))
    CREATE INDEX [IX_suppliers_Status] ON [dbo].[suppliers] ([Status]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_suppliers_SupplierType' AND object_id = OBJECT_ID(N'[dbo].[suppliers]', N'U'))
    CREATE INDEX [IX_suppliers_SupplierType] ON [dbo].[suppliers] ([SupplierType]);
");
#if false
        migrationBuilder.CreateTable(
            name: "suppliers",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                SupplierCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                ContactName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                Phone = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                WhatsApp = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                SupplierType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                IsArchived = table.Column<bool>(type: "bit", nullable: false),
                Notes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_suppliers", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_suppliers_SupplierCode",
            table: "suppliers",
            column: "SupplierCode",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_suppliers_Name",
            table: "suppliers",
            column: "Name",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_suppliers_Status",
            table: "suppliers",
            column: "Status");

        migrationBuilder.CreateIndex(
            name: "IX_suppliers_SupplierType",
            table: "suppliers",
            column: "SupplierType");
#endif
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "suppliers");
    }
}
