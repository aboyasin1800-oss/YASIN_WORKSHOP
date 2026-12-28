using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YasinWorkshop.Api.Migrations;

[DbContext(typeof(Data.YasinWorkshopDbContext))]
[Migration("20261224000000_AddEmployeeEmploymentPeriods")]
public partial class AddEmployeeEmploymentPeriods : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
IF DB_NAME() <> N'YASIN_WORKSHOP_CORRECTION_TEST_14' OR DB_ID() <> 5
   OR CAST(SERVERPROPERTY('InstanceName') AS nvarchar(128)) NOT LIKE N'LOCALDB#%'
   OR NOT EXISTS (SELECT 1 FROM sys.database_recovery_status WHERE database_id = DB_ID() AND database_guid = '43E8540F-3AD3-407B-9105-DEBE2ED4A4FE')
   OR ISNULL(TRY_CONVERT(int, SESSION_CONTEXT(N'YASIN_TASK15_MIGRATION')), 0) <> 1
    THROW 51000, 'Employment period migration is restricted to the explicitly authorized isolated test database.', 1;
IF EXISTS (SELECT 1 FROM dbo.employees WHERE StartDate IS NOT NULL AND EndDate < StartDate)
    THROW 51000, 'Employment dates require review before migration.', 1;");

        migrationBuilder.CreateTable(
            name: "employee_employment_periods",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                StartDate = table.Column<DateTime>(type: "date", nullable: false),
                EndDate = table.Column<DateTime>(type: "date", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_employee_employment_periods", item => item.Id);
                table.CheckConstraint("CK_employee_employment_periods_Dates", "[EndDate] IS NULL OR [EndDate] >= [StartDate]");
                table.ForeignKey("FK_employee_employment_periods_employees_EmployeeId", item => item.EmployeeId,
                    "employees", "Id", onDelete: ReferentialAction.Restrict);
            });
        migrationBuilder.CreateIndex("IX_employee_employment_periods_EmployeeId_StartDate", "employee_employment_periods", new[] { "EmployeeId", "StartDate" }, unique: true);
        migrationBuilder.CreateIndex("IX_employee_employment_periods_EmployeeId", "employee_employment_periods", "EmployeeId", unique: true, filter: "[EndDate] IS NULL");
        migrationBuilder.Sql(@"
INSERT INTO dbo.employee_employment_periods (Id, EmployeeId, StartDate, EndDate)
SELECT NEWID(), Id, StartDate, EndDate FROM dbo.employees WHERE StartDate IS NOT NULL;");
        migrationBuilder.Sql(@"
CREATE TRIGGER dbo.TR_employee_employment_periods_NoOverlap ON dbo.employee_employment_periods
AFTER INSERT, UPDATE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (
        SELECT 1 FROM inserted AS added
        INNER JOIN dbo.employee_employment_periods AS existing WITH (UPDLOCK, HOLDLOCK)
            ON existing.EmployeeId = added.EmployeeId AND existing.Id <> added.Id
            AND existing.StartDate <= ISNULL(added.EndDate, CONVERT(date, '99991231'))
            AND added.StartDate <= ISNULL(existing.EndDate, CONVERT(date, '99991231'))
    )
        THROW 51000, 'Employment periods cannot overlap.', 1;
END");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("THROW 51000, 'Restoring the verified isolated backup is required; dropping employment history is prohibited.', 1;");
    }
}