using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using YasinWorkshop.Api.Data;

#nullable disable

namespace YasinWorkshop.Api.Migrations;

[DbContext(typeof(YasinWorkshopDbContext))]
[Migration("20261106000000_AddEmployeeOperationalFoundation")]
public partial class AddEmployeeOperationalFoundation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[employees]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[employees]
    (
        [Id] uniqueidentifier NOT NULL,
        [EmployeeCode] nvarchar(64) NOT NULL,
        [Name] nvarchar(256) NOT NULL,
        [Phone] nvarchar(64) NULL,
        [WhatsApp] nvarchar(64) NULL,
        [Email] nvarchar(256) NULL,
        [EmployeeType] nvarchar(32) NOT NULL,
        [Status] nvarchar(32) NOT NULL,
        [IsArchived] bit NOT NULL,
        [StartDate] date NULL,
        [EndDate] date NULL,
        [Notes] nvarchar(max) NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NULL,
        CONSTRAINT [PK_employees] PRIMARY KEY ([Id])
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_employees_EmployeeCode' AND object_id = OBJECT_ID(N'[dbo].[employees]', N'U'))
    CREATE UNIQUE INDEX [IX_employees_EmployeeCode] ON [dbo].[employees] ([EmployeeCode]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_employees_Status' AND object_id = OBJECT_ID(N'[dbo].[employees]', N'U'))
    CREATE INDEX [IX_employees_Status] ON [dbo].[employees] ([Status]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_employees_EmployeeType' AND object_id = OBJECT_ID(N'[dbo].[employees]', N'U'))
    CREATE INDEX [IX_employees_EmployeeType] ON [dbo].[employees] ([EmployeeType]);
");
#if false
        migrationBuilder.CreateTable(
            name: "employees",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                EmployeeCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                Phone = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                WhatsApp = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                EmployeeType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                IsArchived = table.Column<bool>(type: "bit", nullable: false),
                StartDate = table.Column<DateTime>(type: "date", nullable: true),
                EndDate = table.Column<DateTime>(type: "date", nullable: true),
                Notes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_employees", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_employees_EmployeeCode",
            table: "employees",
            column: "EmployeeCode",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_employees_Status",
            table: "employees",
            column: "Status");

        migrationBuilder.CreateIndex(
            name: "IX_employees_EmployeeType",
            table: "employees",
            column: "EmployeeType");
#endif
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "employees");
    }
}
