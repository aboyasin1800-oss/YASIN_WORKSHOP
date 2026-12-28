using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YasinWorkshop.Api.Migrations;

[DbContext(typeof(Data.YasinWorkshopDbContext))]
[Migration("20261225000000_AllowPartialEmployeeSettlementAllocations")]
public partial class AllowPartialEmployeeSettlementAllocations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
IF DB_NAME() <> N'YASIN_WORKSHOP_CORRECTION_TEST_14' OR DB_ID() <> 5
   OR CAST(SERVERPROPERTY('InstanceName') AS nvarchar(128)) NOT LIKE N'LOCALDB#%'
   OR NOT EXISTS (SELECT 1 FROM sys.database_recovery_status WHERE database_id = DB_ID() AND database_guid = '43E8540F-3AD3-407B-9105-DEBE2ED4A4FE')
   OR ISNULL(TRY_CONVERT(int, SESSION_CONTEXT(N'YASIN_TASK14_PARTIAL_MIGRATION')), 0) <> 1
    THROW 51000, 'Partial settlement migration is restricted to the explicitly authorized isolated test database.', 1;");
        migrationBuilder.DropIndex(
            name: "IX_employee_settlement_allocations_EmployeeId_SourceType_SourceReference",
            table: "employee_settlement_allocations");
        migrationBuilder.CreateIndex(
            name: "IX_employee_settlement_allocations_EmployeeId_SourceType_SourceReference_SettlementId",
            table: "employee_settlement_allocations",
            columns: new[] { "EmployeeId", "SourceType", "SourceReference", "SettlementId" },
            unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("THROW 51000, 'Restore a verified isolated backup; dropping partial allocation history is prohibited.', 1;");
    }
}