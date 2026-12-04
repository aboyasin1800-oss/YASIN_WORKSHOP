using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using YasinWorkshop.Api.Data;

#nullable disable

namespace YasinWorkshop.Api.Migrations;

[DbContext(typeof(YasinWorkshopDbContext))]
[Migration("20261106000001_AddEmployeeFinancialOperations")]
public partial class AddEmployeeFinancialOperations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[employee_monthly_compensations]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[employee_monthly_compensations]
    (
        [Id] uniqueidentifier NOT NULL,
        [EmployeeId] uniqueidentifier NOT NULL,
        [Year] int NOT NULL,
        [Month] int NOT NULL,
        [CompensationType] nvarchar(32) NOT NULL,
        [Amount] decimal(18,4) NOT NULL,
        [Currency] nvarchar(16) NOT NULL,
        [IsCurrent] bit NOT NULL,
        [Notes] nvarchar(max) NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NULL,
        CONSTRAINT [PK_employee_monthly_compensations] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_employee_monthly_compensations_employees_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[employees] ([Id]) ON DELETE CASCADE
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_employee_monthly_compensations_EmployeeId_Year_Month' AND object_id = OBJECT_ID(N'[dbo].[employee_monthly_compensations]', N'U'))
    CREATE UNIQUE INDEX [IX_employee_monthly_compensations_EmployeeId_Year_Month] ON [dbo].[employee_monthly_compensations] ([EmployeeId], [Year], [Month]);

IF OBJECT_ID(N'[dbo].[employee_production_entries]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[employee_production_entries]
    (
        [Id] uniqueidentifier NOT NULL,
        [EmployeeId] uniqueidentifier NOT NULL,
        [OperationDate] date NOT NULL,
        [Quantity] decimal(18,4) NOT NULL,
        [ResolvedUnitRate] decimal(18,4) NOT NULL,
        [CalculatedAmount] decimal(18,4) NOT NULL,
        [FirstSavedAt] datetime2 NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NULL,
        [CreatedBy] nvarchar(128) NOT NULL,
        [Notes] nvarchar(max) NULL,
        CONSTRAINT [PK_employee_production_entries] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_employee_production_entries_employees_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[employees] ([Id]) ON DELETE CASCADE
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_employee_production_entries_EmployeeId_OperationDate' AND object_id = OBJECT_ID(N'[dbo].[employee_production_entries]', N'U'))
    CREATE INDEX [IX_employee_production_entries_EmployeeId_OperationDate] ON [dbo].[employee_production_entries] ([EmployeeId], [OperationDate]);

IF OBJECT_ID(N'[dbo].[employee_expenses]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[employee_expenses]
    (
        [Id] uniqueidentifier NOT NULL,
        [EmployeeId] uniqueidentifier NOT NULL,
        [OperationDate] date NOT NULL,
        [Amount] decimal(18,4) NOT NULL,
        [FirstSavedAt] datetime2 NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NULL,
        [CreatedBy] nvarchar(128) NOT NULL,
        [Notes] nvarchar(max) NULL,
        CONSTRAINT [PK_employee_expenses] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_employee_expenses_employees_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[employees] ([Id]) ON DELETE CASCADE
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_employee_expenses_EmployeeId_OperationDate' AND object_id = OBJECT_ID(N'[dbo].[employee_expenses]', N'U'))
    CREATE INDEX [IX_employee_expenses_EmployeeId_OperationDate] ON [dbo].[employee_expenses] ([EmployeeId], [OperationDate]);

IF OBJECT_ID(N'[dbo].[employee_settlements]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[employee_settlements]
    (
        [Id] uniqueidentifier NOT NULL,
        [EmployeeId] uniqueidentifier NOT NULL,
        [SettlementDate] date NOT NULL,
        [TotalAmount] decimal(18,4) NOT NULL,
        [TotalAllocated] decimal(18,4) NOT NULL,
        [Currency] nvarchar(16) NOT NULL,
        [Status] nvarchar(32) NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NULL,
        [CreatedBy] nvarchar(128) NOT NULL,
        [Notes] nvarchar(max) NULL,
        CONSTRAINT [PK_employee_settlements] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_employee_settlements_employees_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[employees] ([Id]) ON DELETE CASCADE
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_employee_settlements_EmployeeId_SettlementDate' AND object_id = OBJECT_ID(N'[dbo].[employee_settlements]', N'U'))
    CREATE INDEX [IX_employee_settlements_EmployeeId_SettlementDate] ON [dbo].[employee_settlements] ([EmployeeId], [SettlementDate]);

IF OBJECT_ID(N'[dbo].[employee_settlement_allocations]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[employee_settlement_allocations]
    (
        [Id] uniqueidentifier NOT NULL,
        [SettlementId] uniqueidentifier NOT NULL,
        [EmployeeId] uniqueidentifier NOT NULL,
        [SourceType] nvarchar(32) NOT NULL,
        [SourceReference] nvarchar(128) NOT NULL,
        [Amount] decimal(18,4) NOT NULL,
        [AllocationDate] date NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [CreatedBy] nvarchar(128) NOT NULL,
        [Notes] nvarchar(max) NULL,
        CONSTRAINT [PK_employee_settlement_allocations] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_employee_settlement_allocations_employee_settlements_SettlementId] FOREIGN KEY ([SettlementId]) REFERENCES [dbo].[employee_settlements] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_employee_settlement_allocations_employees_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[employees] ([Id])
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_employee_settlement_allocations_SettlementId' AND object_id = OBJECT_ID(N'[dbo].[employee_settlement_allocations]', N'U'))
    CREATE INDEX [IX_employee_settlement_allocations_SettlementId] ON [dbo].[employee_settlement_allocations] ([SettlementId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_employee_settlement_allocations_EmployeeId_SourceType_SourceReference' AND object_id = OBJECT_ID(N'[dbo].[employee_settlement_allocations]', N'U'))
    CREATE UNIQUE INDEX [IX_employee_settlement_allocations_EmployeeId_SourceType_SourceReference] ON [dbo].[employee_settlement_allocations] ([EmployeeId], [SourceType], [SourceReference]);

IF OBJECT_ID(N'[dbo].[employee_debts]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[employee_debts]
    (
        [Id] uniqueidentifier NOT NULL,
        [EmployeeId] uniqueidentifier NOT NULL,
        [Amount] decimal(18,4) NOT NULL,
        [OutstandingAmount] decimal(18,4) NOT NULL,
        [DebtType] nvarchar(32) NOT NULL,
        [Status] nvarchar(32) NOT NULL,
        [Reason] nvarchar(max) NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NULL,
        [CreatedBy] nvarchar(128) NOT NULL,
        CONSTRAINT [PK_employee_debts] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_employee_debts_employees_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[employees] ([Id]) ON DELETE CASCADE
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_employee_debts_EmployeeId_Status' AND object_id = OBJECT_ID(N'[dbo].[employee_debts]', N'U'))
    CREATE INDEX [IX_employee_debts_EmployeeId_Status] ON [dbo].[employee_debts] ([EmployeeId], [Status]);

IF OBJECT_ID(N'[dbo].[employee_debt_recoveries]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[employee_debt_recoveries]
    (
        [Id] uniqueidentifier NOT NULL,
        [EmployeeId] uniqueidentifier NOT NULL,
        [DebtId] uniqueidentifier NOT NULL,
        [SourceType] nvarchar(32) NOT NULL,
        [SourceReference] nvarchar(128) NOT NULL,
        [Amount] decimal(18,4) NOT NULL,
        [RecoveryDate] date NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [CreatedBy] nvarchar(128) NOT NULL,
        [Notes] nvarchar(max) NULL,
        CONSTRAINT [PK_employee_debt_recoveries] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_employee_debt_recoveries_employee_debts_DebtId] FOREIGN KEY ([DebtId]) REFERENCES [dbo].[employee_debts] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_employee_debt_recoveries_employees_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[employees] ([Id])
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_employee_debt_recoveries_EmployeeId_DebtId_SourceType_SourceReference' AND object_id = OBJECT_ID(N'[dbo].[employee_debt_recoveries]', N'U'))
    CREATE UNIQUE INDEX [IX_employee_debt_recoveries_EmployeeId_DebtId_SourceType_SourceReference] ON [dbo].[employee_debt_recoveries] ([EmployeeId], [DebtId], [SourceType], [SourceReference]);
");
#if false
        migrationBuilder.CreateTable(
            name: "employee_monthly_compensations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Year = table.Column<int>(type: "int", nullable: false),
                Month = table.Column<int>(type: "int", nullable: false),
                CompensationType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                Amount = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                Currency = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                IsCurrent = table.Column<bool>(type: "bit", nullable: false),
                Notes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_employee_monthly_compensations", x => x.Id);
                table.ForeignKey(
                    name: "FK_employee_monthly_compensations_employees_EmployeeId",
                    column: x => x.EmployeeId,
                    principalTable: "employees",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_employee_monthly_compensations_EmployeeId_Year_Month",
            table: "employee_monthly_compensations",
            columns: new[] { "EmployeeId", "Year", "Month" },
            unique: true);

        migrationBuilder.CreateTable(
            name: "employee_production_entries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OperationDate = table.Column<DateTime>(type: "date", nullable: false),
                Quantity = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                ResolvedUnitRate = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                CalculatedAmount = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                FirstSavedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                Notes = table.Column<string>(type: "nvarchar(max)", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_employee_production_entries", x => x.Id);
                table.ForeignKey(
                    name: "FK_employee_production_entries_employees_EmployeeId",
                    column: x => x.EmployeeId,
                    principalTable: "employees",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_employee_production_entries_EmployeeId_OperationDate",
            table: "employee_production_entries",
            columns: new[] { "EmployeeId", "OperationDate" });

        migrationBuilder.CreateTable(
            name: "employee_expenses",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OperationDate = table.Column<DateTime>(type: "date", nullable: false),
                Amount = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                FirstSavedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                Notes = table.Column<string>(type: "nvarchar(max)", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_employee_expenses", x => x.Id);
                table.ForeignKey(
                    name: "FK_employee_expenses_employees_EmployeeId",
                    column: x => x.EmployeeId,
                    principalTable: "employees",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_employee_expenses_EmployeeId_OperationDate",
            table: "employee_expenses",
            columns: new[] { "EmployeeId", "OperationDate" });

        migrationBuilder.CreateTable(
            name: "employee_settlements",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                SettlementDate = table.Column<DateTime>(type: "date", nullable: false),
                TotalAmount = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                TotalAllocated = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                Currency = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                Notes = table.Column<string>(type: "nvarchar(max)", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_employee_settlements", x => x.Id);
                table.ForeignKey(
                    name: "FK_employee_settlements_employees_EmployeeId",
                    column: x => x.EmployeeId,
                    principalTable: "employees",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_employee_settlements_EmployeeId_SettlementDate",
            table: "employee_settlements",
            columns: new[] { "EmployeeId", "SettlementDate" });

        migrationBuilder.CreateTable(
            name: "employee_settlement_allocations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                SettlementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                SourceType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                SourceReference = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                Amount = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                AllocationDate = table.Column<DateTime>(type: "date", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                Notes = table.Column<string>(type: "nvarchar(max)", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_employee_settlement_allocations", x => x.Id);
                table.ForeignKey(
                    name: "FK_employee_settlement_allocations_employee_settlements_SettlementId",
                    column: x => x.SettlementId,
                    principalTable: "employee_settlements",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_employee_settlement_allocations_employees_EmployeeId",
                    column: x => x.EmployeeId,
                    principalTable: "employees",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.NoAction);
            });

        migrationBuilder.CreateIndex(
            name: "IX_employee_settlement_allocations_SettlementId",
            table: "employee_settlement_allocations",
            column: "SettlementId");

        migrationBuilder.CreateIndex(
            name: "IX_employee_settlement_allocations_EmployeeId_SourceType_SourceReference",
            table: "employee_settlement_allocations",
            columns: new[] { "EmployeeId", "SourceType", "SourceReference" },
            unique: true);

        migrationBuilder.CreateTable(
            name: "employee_debts",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Amount = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                OutstandingAmount = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                DebtType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                Reason = table.Column<string>(type: "nvarchar(max)", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_employee_debts", x => x.Id);
                table.ForeignKey(
                    name: "FK_employee_debts_employees_EmployeeId",
                    column: x => x.EmployeeId,
                    principalTable: "employees",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_employee_debts_EmployeeId_Status",
            table: "employee_debts",
            columns: new[] { "EmployeeId", "Status" });

        migrationBuilder.CreateTable(
            name: "employee_debt_recoveries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                DebtId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                SourceType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                SourceReference = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                Amount = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                RecoveryDate = table.Column<DateTime>(type: "date", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                Notes = table.Column<string>(type: "nvarchar(max)", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_employee_debt_recoveries", x => x.Id);
                table.ForeignKey(
                    name: "FK_employee_debt_recoveries_employee_debts_DebtId",
                    column: x => x.DebtId,
                    principalTable: "employee_debts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_employee_debt_recoveries_employees_EmployeeId",
                    column: x => x.EmployeeId,
                    principalTable: "employees",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.NoAction);
            });

        migrationBuilder.CreateIndex(
            name: "IX_employee_debt_recoveries_EmployeeId_DebtId_SourceType_SourceReference",
            table: "employee_debt_recoveries",
            columns: new[] { "EmployeeId", "DebtId", "SourceType", "SourceReference" },
            unique: true);
#endif
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "employee_debt_recoveries");
        migrationBuilder.DropTable(name: "employee_debts");
        migrationBuilder.DropTable(name: "employee_settlement_allocations");
        migrationBuilder.DropTable(name: "employee_settlements");
        migrationBuilder.DropTable(name: "employee_expenses");
        migrationBuilder.DropTable(name: "employee_production_entries");
        migrationBuilder.DropTable(name: "employee_monthly_compensations");
    }
}
