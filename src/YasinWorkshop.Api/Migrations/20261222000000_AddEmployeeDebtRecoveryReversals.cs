using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YasinWorkshop.Api.Migrations;

[DbContext(typeof(Data.YasinWorkshopDbContext))]
[Migration("20261222000000_AddEmployeeDebtRecoveryReversals")]
public partial class AddEmployeeDebtRecoveryReversals : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "employee_debt_recovery_reversals",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RecoveryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Amount = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                Reason = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_employee_debt_recovery_reversals", item => item.Id);
                table.CheckConstraint("CK_employee_debt_recovery_reversals_Amount", "[Amount] > 0");
                table.ForeignKey("FK_employee_debt_recovery_reversals_employee_debt_recoveries_RecoveryId", item => item.RecoveryId,
                    "employee_debt_recoveries", "Id", onDelete: ReferentialAction.NoAction);
            });
        migrationBuilder.CreateIndex("IX_employee_debt_recovery_reversals_RecoveryId", "employee_debt_recovery_reversals", "RecoveryId", unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM [employee_debt_recovery_reversals]) THROW 51000, 'Cannot downgrade while recovery reversals exist.', 1;");
        migrationBuilder.DropTable(name: "employee_debt_recovery_reversals");
    }
}