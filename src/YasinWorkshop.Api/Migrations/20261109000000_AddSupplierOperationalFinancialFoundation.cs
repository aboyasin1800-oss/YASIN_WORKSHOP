using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using YasinWorkshop.Api.Data;

#nullable disable

namespace YasinWorkshop.Api.Migrations;

[DbContext(typeof(YasinWorkshopDbContext))]
[Migration("20261109000000_AddSupplierOperationalFinancialFoundation")]
public partial class AddSupplierOperationalFinancialFoundation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_suppliers_Name",
            table: "suppliers");

        migrationBuilder.CreateIndex(
            name: "IX_suppliers_Name",
            table: "suppliers",
            column: "Name");

        migrationBuilder.CreateTable(
            name: "supplier_invoices",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                SupplierId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                InvoiceNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                OperationDate = table.Column<DateTime>(type: "date", nullable: false),
                Currency = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                TotalAmount = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                Reference = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                Notes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                ReversalReference = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                ReversedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                ReversalReason = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_supplier_invoices", x => x.Id);
                table.CheckConstraint("CK_supplier_invoices_TotalAmount_NonNegative", "TotalAmount >= 0");
                table.ForeignKey(
                    name: "FK_supplier_invoices_suppliers_SupplierId",
                    column: x => x.SupplierId,
                    principalTable: "suppliers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_supplier_invoices_SupplierId_InvoiceNumber",
            table: "supplier_invoices",
            columns: new[] { "SupplierId", "InvoiceNumber" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_supplier_invoices_SupplierId_OperationDate",
            table: "supplier_invoices",
            columns: new[] { "SupplierId", "OperationDate" });

        migrationBuilder.CreateIndex(
            name: "IX_supplier_invoices_Status",
            table: "supplier_invoices",
            column: "Status");

        migrationBuilder.CreateTable(
            name: "supplier_invoice_lines",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                InvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                LineNumber = table.Column<int>(type: "int", nullable: false),
                Description = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                Quantity = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                UnitPrice = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                LineTotal = table.Column<decimal>(type: "decimal(18,4)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_supplier_invoice_lines", x => x.Id);
                table.CheckConstraint("CK_supplier_invoice_lines_Quantity_Positive", "Quantity > 0");
                table.CheckConstraint("CK_supplier_invoice_lines_UnitPrice_NonNegative", "UnitPrice >= 0");
                table.CheckConstraint("CK_supplier_invoice_lines_LineTotal_NonNegative", "LineTotal >= 0");
                table.ForeignKey(
                    name: "FK_supplier_invoice_lines_supplier_invoices_InvoiceId",
                    column: x => x.InvoiceId,
                    principalTable: "supplier_invoices",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_supplier_invoice_lines_InvoiceId_LineNumber",
            table: "supplier_invoice_lines",
            columns: new[] { "InvoiceId", "LineNumber" },
            unique: true);

        migrationBuilder.CreateTable(
            name: "supplier_payments",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                SupplierId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OperationDate = table.Column<DateTime>(type: "date", nullable: false),
                Currency = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                Amount = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                Reference = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                Notes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                ReversalReference = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                ReversedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                ReversalReason = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_supplier_payments", x => x.Id);
                table.CheckConstraint("CK_supplier_payments_Amount_Positive", "Amount > 0");
                table.ForeignKey(
                    name: "FK_supplier_payments_suppliers_SupplierId",
                    column: x => x.SupplierId,
                    principalTable: "suppliers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_supplier_payments_SupplierId_OperationDate",
            table: "supplier_payments",
            columns: new[] { "SupplierId", "OperationDate" });

        migrationBuilder.CreateIndex(
            name: "IX_supplier_payments_Status",
            table: "supplier_payments",
            column: "Status");

        migrationBuilder.CreateTable(
            name: "supplier_payment_allocations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                PaymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                InvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Amount = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                AllocationDate = table.Column<DateTime>(type: "date", nullable: false),
                Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                Notes = table.Column<string>(type: "nvarchar(max)", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_supplier_payment_allocations", x => x.Id);
                table.CheckConstraint("CK_supplier_payment_allocations_Amount_Positive", "Amount > 0");
                table.ForeignKey(
                    name: "FK_supplier_payment_allocations_supplier_payments_PaymentId",
                    column: x => x.PaymentId,
                    principalTable: "supplier_payments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_supplier_payment_allocations_supplier_invoices_InvoiceId",
                    column: x => x.InvoiceId,
                    principalTable: "supplier_invoices",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.NoAction);
            });

        migrationBuilder.CreateIndex(
            name: "IX_supplier_payment_allocations_PaymentId_InvoiceId",
            table: "supplier_payment_allocations",
            columns: new[] { "PaymentId", "InvoiceId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_supplier_payment_allocations_InvoiceId_Status",
            table: "supplier_payment_allocations",
            columns: new[] { "InvoiceId", "Status" });

        migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [permissions] WHERE [Code] = 'suppliers.read')
BEGIN
    INSERT INTO [permissions] ([Id], [Code], [Description], [IsActive], [CreatedAt], [UpdatedAt])
    VALUES ('00000000-0000-0000-0000-000000000901', 'suppliers.read', 'Read supplier operational records.', 1, '2026-12-05T00:00:00', NULL);
END;
IF NOT EXISTS (SELECT 1 FROM [permissions] WHERE [Code] = 'suppliers.write')
BEGIN
    INSERT INTO [permissions] ([Id], [Code], [Description], [IsActive], [CreatedAt], [UpdatedAt])
    VALUES ('00000000-0000-0000-0000-000000000902', 'suppliers.write', 'Create and update supplier operational records.', 1, '2026-12-05T00:00:00', NULL);
END;
IF NOT EXISTS (SELECT 1 FROM [permissions] WHERE [Code] = 'supplier_invoices.read')
BEGIN
    INSERT INTO [permissions] ([Id], [Code], [Description], [IsActive], [CreatedAt], [UpdatedAt])
    VALUES ('00000000-0000-0000-0000-000000000903', 'supplier_invoices.read', 'Read supplier invoices and statements.', 1, '2026-12-05T00:00:00', NULL);
END;
IF NOT EXISTS (SELECT 1 FROM [permissions] WHERE [Code] = 'supplier_invoices.create')
BEGIN
    INSERT INTO [permissions] ([Id], [Code], [Description], [IsActive], [CreatedAt], [UpdatedAt])
    VALUES ('00000000-0000-0000-0000-000000000904', 'supplier_invoices.create', 'Create and reverse supplier invoices.', 1, '2026-12-05T00:00:00', NULL);
END;
IF NOT EXISTS (SELECT 1 FROM [permissions] WHERE [Code] = 'supplier_payments.read')
BEGIN
    INSERT INTO [permissions] ([Id], [Code], [Description], [IsActive], [CreatedAt], [UpdatedAt])
    VALUES ('00000000-0000-0000-0000-000000000905', 'supplier_payments.read', 'Read supplier payments and allocations.', 1, '2026-12-05T00:00:00', NULL);
END;
IF NOT EXISTS (SELECT 1 FROM [permissions] WHERE [Code] = 'supplier_payments.create')
BEGIN
    INSERT INTO [permissions] ([Id], [Code], [Description], [IsActive], [CreatedAt], [UpdatedAt])
    VALUES ('00000000-0000-0000-0000-000000000906', 'supplier_payments.create', 'Create and reverse supplier payments.', 1, '2026-12-05T00:00:00', NULL);
END;
");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "supplier_payment_allocations");
        migrationBuilder.DropTable(name: "supplier_invoice_lines");
        migrationBuilder.DropTable(name: "supplier_payments");
        migrationBuilder.DropTable(name: "supplier_invoices");

        migrationBuilder.DropIndex(
            name: "IX_suppliers_Name",
            table: "suppliers");

        migrationBuilder.CreateIndex(
            name: "IX_suppliers_Name",
            table: "suppliers",
            column: "Name",
            unique: true);

        migrationBuilder.Sql(@"
DELETE FROM [role_permissions]
WHERE [PermissionId] IN (
    SELECT [Id] FROM [permissions]
    WHERE [Code] IN ('suppliers.read','suppliers.write','supplier_invoices.read','supplier_invoices.create','supplier_payments.read','supplier_payments.create')
);
DELETE FROM [permissions]
WHERE [Code] IN ('suppliers.read','suppliers.write','supplier_invoices.read','supplier_invoices.create','supplier_payments.read','supplier_payments.create');
");
    }
}
