using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using YasinWorkshop.Api.Data;

#nullable disable

namespace YasinWorkshop.Api.Migrations;

[DbContext(typeof(YasinWorkshopDbContext))]
[Migration("20261109000001_RemoveSupplierNameUniqueConstraint")]
public partial class RemoveSupplierNameUniqueConstraint : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
IF EXISTS (
    SELECT 1
    FROM sys.objects
    WHERE type = 'UQ'
      AND name = 'UQ_suppliers_Name'
      AND parent_object_id = OBJECT_ID(N'[dbo].[suppliers]', N'U')
)
BEGIN
    ALTER TABLE [dbo].[suppliers] DROP CONSTRAINT [UQ_suppliers_Name];
END;

IF EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'[dbo].[suppliers]', N'U')
      AND name = 'UQ_suppliers_Name'
      AND is_unique = 1
)
BEGIN
    DROP INDEX [UQ_suppliers_Name] ON [dbo].[suppliers];
END;

IF EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'[dbo].[suppliers]', N'U')
      AND name = 'IX_suppliers_Name'
      AND is_unique = 1
)
BEGIN
    DROP INDEX [IX_suppliers_Name] ON [dbo].[suppliers];
END;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'[dbo].[suppliers]', N'U')
      AND name = 'IX_suppliers_Name'
)
BEGIN
    CREATE INDEX [IX_suppliers_Name] ON [dbo].[suppliers] ([Name]);
END;
");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
IF EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'[dbo].[suppliers]', N'U')
      AND name = 'IX_suppliers_Name'
)
BEGIN
    DROP INDEX [IX_suppliers_Name] ON [dbo].[suppliers];
END;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'[dbo].[suppliers]', N'U')
      AND name = 'IX_suppliers_Name'
)
BEGIN
    CREATE UNIQUE INDEX [IX_suppliers_Name] ON [dbo].[suppliers] ([Name]);
END;
");
    }
}
