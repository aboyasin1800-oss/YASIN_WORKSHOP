using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using YasinWorkshop.Api.Api;
using YasinWorkshop.Api.Data;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Tests;

public sealed class EmployeeOperationalFoundationTests
{
    private const string SqlServerTestConnection = "Server=YASIN-YASIN\\SQLEXPRESS;Database=YASIN_WORKSHOP_ES_VALIDATION;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True;";
    private const string IsolatedTask14Connection = @"Server=(localdb)\YasinTask14CorrectionTest_20261222;Database=YASIN_WORKSHOP_CORRECTION_TEST_14;Trusted_Connection=True;TrustServerCertificate=True;";
    private const string IsolatedTask14IdentityCheck = "DB_NAME() = N'YASIN_WORKSHOP_CORRECTION_TEST_14' AND DB_ID() = 5 AND CAST(SERVERPROPERTY('InstanceName') AS nvarchar(128)) LIKE N'LOCALDB#%' AND EXISTS (SELECT 1 FROM sys.database_recovery_status WHERE database_id = DB_ID() AND database_guid = '43E8540F-3AD3-407B-9105-DEBE2ED4A4FE')";

    [Fact]
    public async Task EmployeeProduction_RequiresActiveEmployeeButAllowsOutsidePeriodAndReplay()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        var employee = await CreateEmployeeAsync(dbContext, "EMP-ACTIVITY", "Production activity");
        var operational = new EmployeeOperationalService(dbContext);
        Assert.True((await operational.CreateEmploymentPeriodAsync(employee.Id, Guid.NewGuid(), new DateTime(2026, 5, 1), new DateTime(2026, 5, 10))).IsSuccess);
        var service = new EmployeeFinancialService(dbContext, new FixedClock(new DateTime(2026, 5, 20)));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 10m, "SAR")).IsSuccess);
        var request = new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = new DateTime(2026, 5, 20), Quantity = 1m, IdempotencyKey = "production-activity"
        };
        var created = await service.CreateProductionAsync(request);
        Assert.True(created.IsSuccess);

        var storedEmployee = await dbContext.Employees.SingleAsync(item => item.Id == employee.Id);
        storedEmployee.Status = "Inactive";
        await dbContext.SaveChangesAsync();
        var replay = await service.CreateProductionAsync(request);
        Assert.True(replay.IsSuccess);
        Assert.Equal("replay", replay.Message);
        Assert.Equal(created.Production!.Id, replay.Production!.Id);
        var rejected = await service.CreateProductionAsync(request with { IdempotencyKey = "production-inactive" });
        Assert.False(rejected.IsSuccess);
        Assert.Single(await dbContext.EmployeeProductionEntries.ToListAsync());
    }

    [Fact]
    public void EmploymentPeriod_ModelRequiresStartAndProtectsUniqueOpenPeriod()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseSqlServer(IsolatedTask14Connection)
            .Options;
        using var dbContext = new YasinWorkshopDbContext(options);
        var period = dbContext.Model.FindEntityType(typeof(EmployeeEmploymentPeriod));

        Assert.NotNull(period);
        Assert.False(period!.FindProperty(nameof(EmployeeEmploymentPeriod.StartDate))!.IsNullable);
        Assert.Contains(period.GetIndexes(), index => index.IsUnique && index.GetFilter() == "[EndDate] IS NULL");
        Assert.Contains(period.GetIndexes(), index => index.IsUnique && index.Properties.Count == 2);
    }

    [Fact]
    public async Task EmploymentPeriods_RehireKeepsIdentityAndRejectsOverlapAndDuplicate()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        var employee = await CreateEmployeeAsync(dbContext, "EMP-PERIODS", "Employment periods");
        var service = new EmployeeOperationalService(dbContext);
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();

        Assert.True((await service.CreateEmploymentPeriodAsync(employee.Id, firstId, new DateTime(2026, 1, 1), null)).IsSuccess);
        Assert.Equal("replay", (await service.CreateEmploymentPeriodAsync(employee.Id, firstId, new DateTime(2026, 1, 1), null)).Message);
        Assert.False((await service.CreateEmploymentPeriodAsync(employee.Id, secondId, new DateTime(2026, 2, 1), null)).IsSuccess);
        Assert.True((await service.EndEmploymentPeriodAsync(employee.Id, firstId, new DateTime(2026, 2, 28))).IsSuccess);
        Assert.Equal("replay", (await service.EndEmploymentPeriodAsync(employee.Id, firstId, new DateTime(2026, 2, 28))).Message);
        Assert.False((await service.CreateEmploymentPeriodAsync(employee.Id, secondId, new DateTime(2026, 2, 28), null)).IsSuccess);
        Assert.True((await service.CreateEmploymentPeriodAsync(employee.Id, secondId, new DateTime(2026, 3, 1), null)).IsSuccess);
        Assert.False((await service.CreateEmploymentPeriodAsync(employee.Id, Guid.NewGuid(), new DateTime(2026, 3, 1), null)).IsSuccess);
        Assert.Equal(2, await dbContext.EmployeeEmploymentPeriods.CountAsync(item => item.EmployeeId == employee.Id));
        Assert.Equal("EMP-PERIODS", employee.EmployeeCode);
        Assert.Equal(new DateTime(2026, 3, 1), employee.StartDate);
        Assert.Null(employee.EndDate);
    }

    [Fact]
    public async Task EmployeeCreate_RejectsEmploymentEndBeforeStart()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var dbContext = new YasinWorkshopDbContext(options);

        var result = await new EmployeeOperationalService(dbContext).CreateEmployeeAsync(new CreateEmployeeRequest
        {
            EmployeeCode = "EMP-INVALID-DATES",
            Name = "Invalid dates",
            StartDate = new DateTime(2026, 6, 10),
            EndDate = new DateTime(2026, 6, 9)
        });

        Assert.False(result.IsSuccess);
        Assert.Empty(await dbContext.Employees.ToListAsync());
    }

    public sealed class IsolatedTask14InitializationAttribute : FactAttribute
    {
        public IsolatedTask14InitializationAttribute()
        {
            if (Environment.GetEnvironmentVariable("YASIN_TASK14_INITIALIZE_SQL") != "1")
                Skip = "Requires explicit isolated Task 14 SQL initialization.";
        }
    }

    public sealed class IsolatedTask14SqlAttribute : FactAttribute
    {
        public IsolatedTask14SqlAttribute()
        {
            if (Environment.GetEnvironmentVariable("YASIN_TASK14_EXECUTE_SQL") != "1")
                Skip = "Requires explicit isolated Task 14 SQL testing.";
        }
    }

    public sealed class IsolatedTask14ReversalMigrationAttribute : FactAttribute
    {
        public IsolatedTask14ReversalMigrationAttribute()
        {
            if (Environment.GetEnvironmentVariable("YASIN_TASK14_APPLY_REVERSAL_MIGRATION") != "1")
                Skip = "Requires explicit isolated Task 14 reversal migration authorization.";
        }
    }

    public sealed class IsolatedTask15MigrationAttribute : FactAttribute
    {
        public IsolatedTask15MigrationAttribute()
        {
            if (Environment.GetEnvironmentVariable("YASIN_TASK15_APPLY_MIGRATION") != "1")
                Skip = "Requires explicit isolated Task 15 migration authorization.";
        }
    }

    public sealed class IsolatedTask14PartialMigrationAttribute : FactAttribute
    {
        public IsolatedTask14PartialMigrationAttribute()
        {
            if (Environment.GetEnvironmentVariable("YASIN_TASK14_APPLY_PARTIAL_MIGRATION") != "1")
                Skip = "Requires explicit isolated partial settlement migration authorization.";
        }
    }

    public sealed class IsolatedTask14HttpAttribute : FactAttribute
    {
        public IsolatedTask14HttpAttribute()
        {
            if (Environment.GetEnvironmentVariable("YASIN_TASK14_EXECUTE_HTTP") != "1")
                Skip = "Requires explicit isolated Task 14 HTTP testing.";
        }
    }

    [IsolatedTask14PartialMigration]
    public async Task IsolatedTask14Database_ApplyPartialAllocationMigrationWithoutChangingHistory()
    {
        var backupPath = Environment.GetEnvironmentVariable("YASIN_TASK14_PARTIAL_BACKUP_PATH");
        Assert.False(string.IsNullOrWhiteSpace(backupPath));
        Assert.True(File.Exists(backupPath));
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        await dbContext.Database.OpenConnectionAsync();
        await using (var verify = dbContext.Database.GetDbConnection().CreateCommand())
        {
            verify.CommandText = "RESTORE VERIFYONLY FROM DISK = @backup WITH CHECKSUM";
            var parameter = verify.CreateParameter();
            parameter.ParameterName = "@backup";
            parameter.Value = backupPath!;
            verify.Parameters.Add(parameter);
            await verify.ExecuteNonQueryAsync();
        }
        var allocations = await dbContext.EmployeeSettlementAllocations.AsNoTracking().OrderBy(item => item.Id)
            .Select(item => new { item.Id, item.SettlementId, item.EmployeeId, item.SourceType, item.SourceReference, item.Amount }).ToListAsync();
        Assert.Equal(new[] { "20261225000000_AllowPartialEmployeeSettlementAllocations" }, await dbContext.Database.GetPendingMigrationsAsync());
        await dbContext.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'YASIN_TASK14_PARTIAL_MIGRATION', @value=1");
        await dbContext.Database.MigrateAsync();
        Assert.Empty(await dbContext.Database.GetPendingMigrationsAsync());
        Assert.Equal(allocations, await dbContext.EmployeeSettlementAllocations.AsNoTracking().OrderBy(item => item.Id)
            .Select(item => new { item.Id, item.SettlementId, item.EmployeeId, item.SourceType, item.SourceReference, item.Amount }).ToListAsync());
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_PartialSettlementPreservesAllocationsAndShortfall()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var date = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        foreach (var secondAmount in new[] { 60m, 70m })
        {
            var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Partial settlement test");
            var service = new EmployeeFinancialService(dbContext, new FixedClock(date));
            Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
            Assert.True((await service.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employee.Id, OperationDate = date, Quantity = 1m })).IsSuccess);
            Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = date, Amount = 40m })).IsSuccess);
            var second = await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = date, Amount = secondAmount });
            Assert.True(second.IsSuccess);
            Assert.Equal(60m, second.Settlement!.TotalAllocated);
            Assert.Equal(new[] { 40m, 60m }, (await dbContext.EmployeeSettlementAllocations.Where(item => item.EmployeeId == employee.Id).Select(item => item.Amount).ToListAsync()).Order().ToArray());
            Assert.Equal(secondAmount - 60m, await dbContext.EmployeeDebts.Where(item => item.EmployeeId == employee.Id).SumAsync(item => (decimal?)item.Amount) ?? 0m);
            Assert.Equal(60m - secondAmount, (await service.GetStatementAsync(employee.Id, 2026, 5))!.AccountBalance);
        }
        await transaction.RollbackAsync();
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_SalaryIsAllocatedOnceBeforeCreatingShortfall()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var date = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Salary settlement test");
        employee.EmployeeType = "Salary";
        await dbContext.SaveChangesAsync();
        var service = new EmployeeFinancialService(dbContext, new FixedClock(date));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Salary", 100m, "SAR")).IsSuccess);
        var first = new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = date, Amount = 70m, IdempotencyKey = $"t14-salary-{Guid.NewGuid():N}" };
        var second = first with { Amount = 40m, IdempotencyKey = $"t14-salary-{Guid.NewGuid():N}" };
        var firstResult = await service.CreateSettlementAsync(first);
        Assert.True(firstResult.IsSuccess, firstResult.Message);
        Assert.Equal(70m, firstResult.Settlement!.TotalAllocated);
        Assert.Empty(await dbContext.EmployeeDebts.Where(item => item.EmployeeId == employee.Id).ToListAsync());
        var secondResult = await service.CreateSettlementAsync(second);
        Assert.True(secondResult.IsSuccess, secondResult.Message);
        Assert.Equal(30m, secondResult.Settlement!.TotalAllocated);
        Assert.Equal("replay", (await service.CreateSettlementAsync(second)).Message);
        Assert.Equal(100m, await dbContext.EmployeeSettlementAllocations.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.Amount));
        Assert.Equal(10m, await dbContext.EmployeeDebts.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.Amount));
        var statement = (await service.GetStatementAsync(employee.Id, 2026, 5))!;
        Assert.Equal(100m, statement.MonthlySalaryEntitlement);
        Assert.Equal(-10m, statement.AccountBalance);
        Assert.Equal(-10m, statement.DerivedBalance);
        await transaction.RollbackAsync();
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_NewSalaryRecoversPriorDebtWithoutDuplicateRecovery()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var date = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Salary debt recovery test");
        var service = new EmployeeFinancialService(dbContext, new FixedClock(date));
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = date, Amount = 100m })).IsSuccess);
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Salary", 60m, "SAR")).IsSuccess);
        dbContext.ChangeTracker.Clear();
        Assert.Equal(60m, await dbContext.EmployeeDebtRecoveries.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.Amount));
        Assert.Equal(40m, await dbContext.EmployeeDebts.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.OutstandingAmount));
        var statement = (await service.GetStatementAsync(employee.Id, 2026, 5))!;
        Assert.Equal(-40m, statement.AccountBalance);
        Assert.Equal(-40m, statement.DerivedBalance);
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Salary", 60m, "SAR")).IsSuccess);
        Assert.Equal(60m, await dbContext.EmployeeDebtRecoveries.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.Amount));
        await transaction.RollbackAsync();
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_SalaryRecoveryAndPieceRateDoNotDoubleCountDebt()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var date = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Salary and piece debt test");
        var service = new EmployeeFinancialService(dbContext, new FixedClock(date));
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = date, Amount = 100m })).IsSuccess);
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 4, "Piece", 10m, "SAR")).IsSuccess);
        dbContext.ChangeTracker.Clear();
        Assert.Empty(await dbContext.EmployeeDebtRecoveries.Where(item => item.EmployeeId == employee.Id).ToListAsync());
        Assert.Equal(100m, await dbContext.EmployeeDebts.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.OutstandingAmount));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Salary", 150m, "SAR")).IsSuccess);
        dbContext.ChangeTracker.Clear();
        var request = new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = date, Amount = 60m, IdempotencyKey = $"t14-salary-recovery-{Guid.NewGuid():N}" };
        var settlement = await service.CreateSettlementAsync(request);
        Assert.True(settlement.IsSuccess, settlement.Message);
        Assert.Equal(50m, settlement.Settlement!.TotalAllocated);
        Assert.Equal("replay", (await service.CreateSettlementAsync(request)).Message);
        Assert.Equal(100m, await dbContext.EmployeeDebtRecoveries.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.Amount));
        Assert.Equal(10m, await dbContext.EmployeeDebts.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.OutstandingAmount));
        var statement = (await service.GetStatementAsync(employee.Id, 2026, 5))!;
        Assert.Equal(-10m, statement.AccountBalance);
        Assert.Equal(-10m, statement.DerivedBalance);
        await transaction.RollbackAsync();
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_ConcurrentSalaryAndProductionDoNotRecoverDebtTwice()
    {
        var barrier = new Task14DebtReadBarrier();
        var baseOptions = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseSqlServer(IsolatedTask14Connection, sql => sql.EnableRetryOnFailure()).Options;
        var concurrentOptions = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseSqlServer(IsolatedTask14Connection, sql => sql.EnableRetryOnFailure()).AddInterceptors(barrier).Options;
        await using var setup = new YasinWorkshopDbContext(baseOptions);
        await VerifyIsolatedTask14DatabaseAsync(setup);
        var date = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(setup, $"T14-{Guid.NewGuid():N}"[..20], "Concurrent debt recovery test");
        var service = new EmployeeFinancialService(setup, new FixedClock(date));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 4, "Piece", 100m, "SAR")).IsSuccess);
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = date, Amount = 100m })).IsSuccess);
        async Task<EmployeeFinancialActionResult> Salary()
        {
            await using var context = new YasinWorkshopDbContext(concurrentOptions);
            return await new EmployeeFinancialService(context, new FixedClock(date)).SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Salary", 100m, "SAR");
        }
        async Task<EmployeeFinancialActionResult> Production()
        {
            await using var context = new YasinWorkshopDbContext(concurrentOptions);
            return await new EmployeeFinancialService(context, new FixedClock(date)).CreateProductionAsync(new CreateEmployeeProductionRequest
            {
                EmployeeId = employee.Id, OperationDate = date.AddMonths(-1), Quantity = 1m
            });
        }
        var results = await Task.WhenAll(Salary(), Production());
        Assert.True(barrier.BothReadsObserved);
        Assert.All(results, result => Assert.True(result.IsSuccess, result.Message));
        setup.ChangeTracker.Clear();
        Assert.Equal(100m, await setup.EmployeeDebtRecoveries.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.Amount));
        Assert.Equal(0m, await setup.EmployeeDebts.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.OutstandingAmount));
        Assert.Equal(100m, (await service.GetStatementAsync(employee.Id, 2026, 5))!.AccountBalance);
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_MixedSalaryProductionAndExpenseAllocateOnlyNetBalance()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var date = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Mixed salary settlement test");
        var service = new EmployeeFinancialService(dbContext, new FixedClock(date));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 4, "Piece", 100m, "SAR")).IsSuccess);
        var production = await service.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employee.Id, OperationDate = date.AddMonths(-1), Quantity = 1m });
        Assert.True(production.IsSuccess);
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Salary", 100m, "SAR")).IsSuccess);
        Assert.True((await service.CreateExpenseAsync(new CreateEmployeeExpenseRequest { EmployeeId = employee.Id, OperationDate = date, Amount = 30m })).IsSuccess);
        var first = await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = date, Amount = 120m });
        var second = await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = date, Amount = 60m });
        Assert.True(first.IsSuccess, first.Message);
        Assert.True(second.IsSuccess, second.Message);
        Assert.Equal(120m, first.Settlement!.TotalAllocated);
        Assert.Equal(50m, second.Settlement!.TotalAllocated);
        Assert.Equal(70m, await dbContext.EmployeeSettlementAllocations.Where(item => item.EmployeeId == employee.Id && item.SourceType == "production").SumAsync(item => item.Amount));
        Assert.Equal(100m, await dbContext.EmployeeSettlementAllocations.Where(item => item.EmployeeId == employee.Id && item.SourceType == "monthly-compensation").SumAsync(item => item.Amount));
        Assert.Equal(10m, await dbContext.EmployeeDebts.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.Amount));
        var statement = (await service.GetStatementAsync(employee.Id, 2026, 5))!;
        Assert.Equal(-10m, statement.AccountBalance);
        Assert.Equal(-10m, statement.DerivedBalance);
        await transaction.RollbackAsync();
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_ConcurrentSalarySettlementsCannotUseSalaryTwice()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseSqlServer(IsolatedTask14Connection, sql => sql.EnableRetryOnFailure()).Options;
        await using var setup = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(setup);
        var date = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(setup, $"T14-{Guid.NewGuid():N}"[..20], "Concurrent salary settlement test");
        var service = new EmployeeFinancialService(setup, new FixedClock(date));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Salary", 100m, "SAR")).IsSuccess);
        async Task<EmployeeFinancialActionResult> Settle()
        {
            await using var context = new YasinWorkshopDbContext(options);
            return await new EmployeeFinancialService(context, new FixedClock(date)).CreateSettlementAsync(new CreateEmployeeSettlementRequest
            {
                EmployeeId = employee.Id, SettlementDate = date, Amount = 70m, IdempotencyKey = $"t14-salary-concurrent-{Guid.NewGuid():N}"
            });
        }
        var results = await Task.WhenAll(Settle(), Settle());
        Assert.All(results, result => Assert.True(result.IsSuccess, result.Message));
        Assert.Equal(100m, await setup.EmployeeSettlementAllocations.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.Amount));
        Assert.Equal(40m, await setup.EmployeeDebts.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.Amount));
        Assert.Equal(-40m, (await service.GetStatementAsync(employee.Id, 2026, 5))!.AccountBalance);
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_PriorShortfallReplayAndNewSettlementRemainDistinct()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var date = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Prior shortfall test");
        var service = new EmployeeFinancialService(dbContext, new FixedClock(date));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 10m, "SAR")).IsSuccess);
        Assert.True((await service.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employee.Id, OperationDate = date, Quantity = 6m, CreatedBy = "test" })).IsSuccess);
        var first = new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = date, Amount = 70m, CreatedBy = "test", IdempotencyKey = $"t14-first-{Guid.NewGuid():N}" };
        var second = first with { Amount = 10m, IdempotencyKey = $"t14-second-{Guid.NewGuid():N}" };
        var created = await service.CreateSettlementAsync(first);
        Assert.True(created.IsSuccess, created.Message);
        Assert.Equal(60m, created.Settlement!.TotalAllocated);
        Assert.Equal("replay", (await service.CreateSettlementAsync(first)).Message);
        var newSettlement = await service.CreateSettlementAsync(second);
        Assert.True(newSettlement.IsSuccess, newSettlement.Message);
        Assert.Equal(0m, newSettlement.Settlement!.TotalAllocated);
        Assert.Equal("replay", (await service.CreateSettlementAsync(second)).Message);
        Assert.Equal(2, await dbContext.EmployeeSettlements.CountAsync(item => item.EmployeeId == employee.Id));
        Assert.Equal(60m, await dbContext.EmployeeSettlementAllocations.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.Amount));
        Assert.Equal(20m, await dbContext.EmployeeDebts.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.Amount));
        Assert.Equal(-20m, (await service.GetStatementAsync(employee.Id, 2026, 5))!.AccountBalance);
        Assert.True((await service.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employee.Id, OperationDate = date, Quantity = 1.5m, CreatedBy = "test" })).IsSuccess);
        var statement = (await service.GetStatementAsync(employee.Id, 2026, 5))!;
        Assert.Equal(15m, statement.DebtRecovery);
        Assert.Equal(5m, statement.OutstandingDebt);
        Assert.Equal(-5m, statement.AccountBalance);
        Assert.Equal(-5m, statement.DerivedBalance);
        Assert.Equal("replay", (await service.CreateSettlementAsync(first)).Message);
        Assert.Equal(20m, await dbContext.EmployeeDebts.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.Amount));
        Assert.Equal(15m, await dbContext.EmployeeDebtRecoveries.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.Amount));
        await transaction.RollbackAsync();
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_CancelPendingSettlementCannotRaceIntoDuplicate()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseSqlServer(IsolatedTask14Connection, sql => sql.EnableRetryOnFailure()).Options;
        await using var setup = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(setup);
        var date = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(setup, $"T14-{Guid.NewGuid():N}"[..20], "Cancellation race test");
        var service = new EmployeeFinancialService(setup, new FixedClock(date));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 60m, "SAR")).IsSuccess);
        Assert.True((await service.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employee.Id, OperationDate = date, Quantity = 1m })).IsSuccess);
        var request = new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = date, Amount = 70m, IdempotencyKey = $"t14-cancel-{Guid.NewGuid():N}" };
        async Task<EmployeeFinancialActionResult> Settle()
        {
            await using var context = new YasinWorkshopDbContext(options);
            return await new EmployeeFinancialService(context, new FixedClock(date)).CreateSettlementAsync(request);
        }
        async Task<EmployeeFinancialActionResult> Cancel()
        {
            await using var context = new YasinWorkshopDbContext(options);
            return await new EmployeeFinancialService(context, new FixedClock(date)).CancelPendingSettlementAsync(employee.Id, request.IdempotencyKey);
        }
        var settlementTask = Settle();
        var cancellationTask = Cancel();
        await Task.WhenAll(settlementTask, cancellationTask);
        var settlement = await settlementTask;
        var cancellation = await cancellationTask;
        Assert.NotEqual(settlement.IsSuccess, cancellation.IsSuccess);
        if (cancellation.IsSuccess)
        {
            Assert.Equal("settlement-cancelled", (await Settle()).Message);
            Assert.True((await Cancel()).IsSuccess);
            Assert.Equal(0, await setup.EmployeeSettlements.CountAsync(item => item.EmployeeId == employee.Id));
            Assert.Equal(0, await setup.EmployeeDebts.CountAsync(item => item.EmployeeId == employee.Id));
        }
        else
        {
            Assert.Equal("settlement-already-recorded-or-key-conflict", cancellation.Message);
            Assert.Equal("replay", (await Settle()).Message);
            Assert.Equal(1, await setup.EmployeeSettlements.CountAsync(item => item.EmployeeId == employee.Id));
            Assert.Equal(10m, await setup.EmployeeDebts.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.Amount));
        }
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_CorrectionPreservesMultiplePartialAllocations()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        var date = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Partial allocation correction test");
        var service = new EmployeeFinancialService(dbContext, new FixedClock(date));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        var production = await service.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employee.Id, OperationDate = date, Quantity = 1m, CreatedBy = "test" });
        Assert.True(production.IsSuccess);
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = date, Amount = 40m, CreatedBy = "test" })).IsSuccess);
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = date, Amount = 60m, CreatedBy = "test" })).IsSuccess);
        var allocations = await dbContext.EmployeeSettlementAllocations.AsNoTracking().Where(item => item.EmployeeId == employee.Id)
            .OrderBy(item => item.Id).Select(item => new { item.Id, item.SettlementId, item.SourceReference, item.Amount }).ToListAsync();
        var correction = await service.CorrectProductionAsync(new CorrectEmployeeProductionRequest
        {
            EmployeeId = employee.Id, ProductionId = production.Production!.Id,
            ExpectedVersion = EmployeeFinancialService.ProductionVersion(production.Production), Quantity = 0.5m,
            ActorUserName = "test", IdempotencyKey = $"t14-multiple-allocations-{Guid.NewGuid():N}"
        });
        Assert.True(correction.IsSuccess, correction.Message);
        Assert.Equal(2, allocations.Count);
        Assert.Equal(allocations, await dbContext.EmployeeSettlementAllocations.AsNoTracking().Where(item => item.EmployeeId == employee.Id)
            .OrderBy(item => item.Id).Select(item => new { item.Id, item.SettlementId, item.SourceReference, item.Amount }).ToListAsync());
        Assert.Equal(-50m, (await service.GetStatementAsync(employee.Id, 2026, 5))!.AccountBalance);
        Assert.Empty(await dbContext.EmployeeDebts.Where(item => item.EmployeeId == employee.Id).ToListAsync());
        Assert.True((await service.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employee.Id, OperationDate = date, Quantity = 1m, CreatedBy = "test" })).IsSuccess);
        var later = await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = date, Amount = 60m, CreatedBy = "test" });
        Assert.True(later.IsSuccess, later.Message);
        Assert.Equal(50m, later.Settlement!.TotalAllocated);
        Assert.Equal(10m, await dbContext.EmployeeDebts.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.Amount));
        Assert.Equal(-10m, (await service.GetStatementAsync(employee.Id, 2026, 5))!.AccountBalance);
    }

    [IsolatedTask15Migration]
    public async Task IsolatedTask15Database_ApplyEmploymentPeriodsWithoutChangingHistory()
    {
        var backupPath = Environment.GetEnvironmentVariable("YASIN_TASK15_BACKUP_PATH");
        Assert.False(string.IsNullOrWhiteSpace(backupPath));
        Assert.True(File.Exists(backupPath));
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        await dbContext.Database.OpenConnectionAsync();
        await using (var verify = dbContext.Database.GetDbConnection().CreateCommand())
        {
            verify.CommandText = "RESTORE VERIFYONLY FROM DISK = @backup WITH CHECKSUM";
            var parameter = verify.CreateParameter();
            parameter.ParameterName = "@backup";
            parameter.Value = backupPath!;
            verify.Parameters.Add(parameter);
            await verify.ExecuteNonQueryAsync();
        }

        var employees = await dbContext.Employees.AsNoTracking().OrderBy(item => item.Id)
            .Select(item => new { item.Id, item.EmployeeCode, item.StartDate, item.EndDate }).ToListAsync();
        var production = await dbContext.EmployeeProductionEntries.AsNoTracking().OrderBy(item => item.Id)
            .Select(item => new { item.Id, item.EmployeeId, item.OperationDate, item.Quantity, item.CalculatedAmount, item.CreatedAt, item.FirstSavedAt }).ToListAsync();
        var expenses = await dbContext.EmployeeExpenses.AsNoTracking().OrderBy(item => item.Id)
            .Select(item => new { item.Id, item.EmployeeId, item.OperationDate, item.Amount, item.CreatedAt, item.FirstSavedAt }).ToListAsync();
        var settlements = await dbContext.EmployeeSettlementAllocations.CountAsync();
        var debts = await dbContext.EmployeeDebts.CountAsync();

        Assert.Equal(new[] { "20261224000000_AddEmployeeEmploymentPeriods" }, await dbContext.Database.GetPendingMigrationsAsync());
        await dbContext.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'YASIN_TASK15_MIGRATION', @value=1");
        await dbContext.Database.MigrateAsync();
        Assert.Empty(await dbContext.Database.GetPendingMigrationsAsync());

        Assert.Equal(employees, await dbContext.Employees.AsNoTracking().OrderBy(item => item.Id)
            .Select(item => new { item.Id, item.EmployeeCode, item.StartDate, item.EndDate }).ToListAsync());
        Assert.Equal(production, await dbContext.EmployeeProductionEntries.AsNoTracking().OrderBy(item => item.Id)
            .Select(item => new { item.Id, item.EmployeeId, item.OperationDate, item.Quantity, item.CalculatedAmount, item.CreatedAt, item.FirstSavedAt }).ToListAsync());
        Assert.Equal(expenses, await dbContext.EmployeeExpenses.AsNoTracking().OrderBy(item => item.Id)
            .Select(item => new { item.Id, item.EmployeeId, item.OperationDate, item.Amount, item.CreatedAt, item.FirstSavedAt }).ToListAsync());
        Assert.Equal(settlements, await dbContext.EmployeeSettlementAllocations.CountAsync());
        Assert.Equal(debts, await dbContext.EmployeeDebts.CountAsync());
        var periods = await dbContext.EmployeeEmploymentPeriods.AsNoTracking().ToListAsync();
        Assert.Equal(employees.Count(item => item.StartDate.HasValue), periods.Count);
        foreach (var employee in employees.Where(item => item.StartDate.HasValue))
            Assert.Single(periods, item => item.EmployeeId == employee.Id && item.StartDate == employee.StartDate && item.EndDate == employee.EndDate);
    }

    [IsolatedTask14ReversalMigration]
    public async Task IsolatedTask14Database_ApplyReversalMigration()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        Assert.Equal(new[] { "20261222000000_AddEmployeeDebtRecoveryReversals" }, await dbContext.Database.GetPendingMigrationsAsync());
        await dbContext.Database.MigrateAsync();
        Assert.Empty(await dbContext.Database.GetPendingMigrationsAsync());
    }

    [IsolatedTask14Initialization]
    public async Task IsolatedTask14Database_ApplyOfficialMigrations()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await dbContext.Database.OpenConnectionAsync();
        await using var command = dbContext.Database.GetDbConnection().CreateCommand();
        command.CommandText = $"SELECT CASE WHEN {IsolatedTask14IdentityCheck} AND NOT EXISTS (SELECT 1 FROM sys.tables WHERE is_ms_shipped = 0) THEN 1 ELSE 0 END";
        Assert.Equal(1, Convert.ToInt32(await command.ExecuteScalarAsync()));
        await dbContext.Database.MigrateAsync();
        Assert.NotEmpty(await dbContext.Database.GetAppliedMigrationsAsync());
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_ConcurrentRehireSyncReplaysWithoutDuplicatePeriod()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseSqlServer(IsolatedTask14Connection, sql => sql.EnableRetryOnFailure()).Options;
        await using var setup = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(setup);
        var code = $"T15-{Guid.NewGuid():N}"[..20];
        var created = await new EmployeeOperationalService(setup).CreateEmployeeAsync(new CreateEmployeeRequest
        {
            EmployeeCode = code, Name = "Synthetic sync rehire", StartDate = new DateTime(2026, 5, 1), EndDate = new DateTime(2026, 5, 10)
        });
        var employeeId = created.Employee!.Id;
        var request = new EmployeeSyncRequest
        {
            OperationId = Guid.NewGuid(), ClientId = Guid.NewGuid(), EntityType = "employee", EntityId = employeeId.ToString(), OperationType = "update",
            Payload = $"{{\"employeeCode\":\"{code}\",\"name\":\"Synthetic sync rehire\",\"employeeType\":\"Piece\",\"startDate\":\"2026-05-20\",\"endDate\":null}}",
            IdempotencyKey = $"t15-rehire-{Guid.NewGuid():N}"
        };
        async Task<EmployeeSyncResult> Sync()
        {
            await using var context = new YasinWorkshopDbContext(options);
            return await new EmployeeSyncService(context).ApplyEmployeeSyncAsync(request);
        }
        var results = await Task.WhenAll(Sync(), Sync());
        Assert.All(results, result => Assert.True(result.IsSuccess, result.Message));
        Assert.Contains(results, result => result.ResultCode == "replay");
        Assert.Equal(2, await setup.EmployeeEmploymentPeriods.CountAsync(item => item.EmployeeId == employeeId));
        Assert.Equal(1, await setup.Employees.CountAsync(item => item.EmployeeCode == code));
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_RehirePreservesSignedBalanceAndPeriodStatements()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var employment = new EmployeeOperationalService(dbContext);
        var financial = new EmployeeFinancialService(dbContext, new FixedClock(new DateTime(2026, 5, 25, 8, 0, 0, DateTimeKind.Utc)));
        foreach (var scenario in new[] { (Production: 100m, Expense: 80m, Balance: 20m), (Production: 30m, Expense: 50m, Balance: -20m) })
        {
            var code = $"T15-{Guid.NewGuid():N}"[..20];
            var created = await employment.CreateEmployeeAsync(new CreateEmployeeRequest { EmployeeCode = code, Name = "Synthetic rehire", StartDate = new DateTime(2026, 5, 1) });
            Assert.True(created.IsSuccess);
            var employeeId = created.Employee!.Id;
            var firstPeriodId = await dbContext.EmployeeEmploymentPeriods.Where(item => item.EmployeeId == employeeId).Select(item => item.Id).SingleAsync();
            Assert.True((await financial.SetMonthlyCompensationAsync(employeeId, 2026, 5, "Piece", 10m, "SAR")).IsSuccess);
            Assert.True((await financial.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employeeId, OperationDate = new DateTime(2026, 5, 10), Quantity = scenario.Production / 10m })).IsSuccess);
            Assert.True((await financial.CreateExpenseAsync(new CreateEmployeeExpenseRequest { EmployeeId = employeeId, OperationDate = new DateTime(2026, 5, 10), Amount = scenario.Expense })).IsSuccess);
            Assert.Equal(scenario.Balance, (await financial.GetStatementAsync(employeeId, 2026, 5))!.AccountBalance);
            Assert.True((await employment.EndEmploymentPeriodAsync(employeeId, firstPeriodId, new DateTime(2026, 5, 10))).IsSuccess);
            Assert.Equal(scenario.Balance, (await financial.GetStatementAsync(employeeId, 2026, 5))!.AccountBalance);
            Assert.True((await employment.CreateEmploymentPeriodAsync(employeeId, Guid.NewGuid(), new DateTime(2026, 5, 20), null)).IsSuccess);
            Assert.True((await financial.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employeeId, OperationDate = new DateTime(2026, 5, 20), Quantity = 2m })).IsSuccess);
            Assert.True((await financial.CreateExpenseAsync(new CreateEmployeeExpenseRequest { EmployeeId = employeeId, OperationDate = new DateTime(2026, 5, 21), Amount = 10m })).IsSuccess);
            var statement = (await financial.GetStatementAsync(employeeId, 2026, 5))!;
            Assert.Equal(scenario.Balance + 10m, statement.AccountBalance);
            Assert.Equal(2, statement.EmploymentPeriods.Count);
            Assert.Equal(scenario.Balance, statement.EmploymentPeriods[0].ProductionExpenseNet);
            Assert.Equal(10m, statement.EmploymentPeriods[1].ProductionExpenseNet);
            Assert.Equal(0, statement.UnassignedProductionCount);
            Assert.Equal(0, statement.UnassignedExpenseCount);
            Assert.Equal(code, (await dbContext.Employees.AsNoTracking().SingleAsync(item => item.Id == employeeId)).EmployeeCode);
            Assert.Equal(0, await dbContext.EmployeeSettlements.CountAsync(item => item.EmployeeId == employeeId));
        }
        await transaction.RollbackAsync();
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_ConcurrentEmploymentPeriodsCannotOverlap()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseSqlServer(IsolatedTask14Connection, sql => sql.EnableRetryOnFailure())
            .Options;
        await using var setup = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(setup);
        var employee = await CreateEmployeeAsync(setup, $"T15-{Guid.NewGuid():N}"[..20], "Synthetic period concurrency");
        var start = new DateTime(2026, 5, 1);

        async Task<EmployeeEmploymentPeriodResult> CreatePeriod(Guid periodId)
        {
            await using var context = new YasinWorkshopDbContext(options);
            return await new EmployeeOperationalService(context).CreateEmploymentPeriodAsync(employee.Id, periodId, start, new DateTime(2026, 5, 31));
        }

        var results = await Task.WhenAll(CreatePeriod(Guid.NewGuid()), CreatePeriod(Guid.NewGuid()));
        Assert.Single(results, item => item.IsSuccess);
        Assert.Single(results, item => !item.IsSuccess);
        Assert.Equal(1, await setup.EmployeeEmploymentPeriods.CountAsync(item => item.EmployeeId == employee.Id));
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => setup.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO dbo.employee_employment_periods (Id, EmployeeId, StartDate, EndDate) VALUES ({Guid.NewGuid()}, {employee.Id}, {new DateTime(2026, 5, 20)}, {new DateTime(2026, 6, 10)})"));
        Assert.Equal(1, await setup.EmployeeEmploymentPeriods.CountAsync(item => item.EmployeeId == employee.Id));
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_SettlementUsesOnlyUnrecoveredProductionAndRollsBackFixtures()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await dbContext.Database.OpenConnectionAsync();
        await using var command = dbContext.Database.GetDbConnection().CreateCommand();
        command.CommandText = $"SELECT CASE WHEN {IsolatedTask14IdentityCheck} THEN 1 ELSE 0 END";
        Assert.Equal(1, Convert.ToInt32(await command.ExecuteScalarAsync()));
        var employeeIds = new List<Guid>();
        await using (var transaction = await dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable))
        {
            try
            {
                var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
                var service = new EmployeeFinancialService(dbContext, new FixedClock(now));
                foreach (var recovered in new[] { 100m, 40m })
                {
                    var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Synthetic Task 14");
                    employeeIds.Add(employee.Id);
                    Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
                    Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest
                    {
                        EmployeeId = employee.Id, SettlementDate = now, Amount = recovered, CreatedBy = "test"
                    })).IsSuccess);
                    var production = await service.CreateProductionAsync(new CreateEmployeeProductionRequest
                    {
                        EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "test"
                    });
                    Assert.True(production.IsSuccess);
                    var settlement = await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest
                    {
                        EmployeeId = employee.Id, SettlementDate = now, Amount = 100m, CreatedBy = "test"
                    });
                    Assert.True(settlement.IsSuccess, settlement.Message);
                    Assert.Equal(100m - recovered, settlement.Settlement!.TotalAllocated);
                    Assert.Equal(recovered, (await dbContext.EmployeeDebtRecoveries.SingleAsync(item => item.EmployeeId == employee.Id)).Amount);
                    Assert.Equal(recovered, (await dbContext.EmployeeDebts.SingleAsync(item => item.EmployeeId == employee.Id && item.Status == "Open")).OutstandingAmount);
                }
            }
            finally
            {
                await transaction.RollbackAsync();
            }
        }
        dbContext.ChangeTracker.Clear();
        Assert.Equal(0, await dbContext.Employees.CountAsync(item => employeeIds.Contains(item.Id)));
    }

    [IsolatedTask14Http]
    public async Task IsolatedTask14Sql_LiveHttpHonorsPermissionsActivityPeriodsAndSettlementReplay()
    {
        var databaseName = Environment.GetEnvironmentVariable("YASIN_TASK14_HTTP_DATABASE");
        var databaseGuid = Environment.GetEnvironmentVariable("YASIN_TASK14_HTTP_DATABASE_GUID");
        Assert.Matches("^YASIN_TASK14_HTTP_TEST_[0-9a-f]{32}$", databaseName ?? string.Empty);
        Assert.True(Guid.TryParse(databaseGuid, out var expectedGuid));
        var httpConnection = $@"Server=(localdb)\YasinTask14CorrectionTest_20261222;Database={databaseName};Trusted_Connection=True;TrustServerCertificate=True;";
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseSqlServer(httpConnection, sql => sql.EnableRetryOnFailure()).Options;
        await using var setup = new YasinWorkshopDbContext(options);
        await setup.Database.OpenConnectionAsync();
        await using (var identity = setup.Database.GetDbConnection().CreateCommand())
        {
            identity.CommandText = "SELECT database_guid FROM sys.database_recovery_status WHERE database_id=DB_ID() AND CAST(SERVERPROPERTY('InstanceName') AS nvarchar(128)) LIKE N'LOCALDB#%'";
            Assert.Equal(expectedGuid, (Guid)(await identity.ExecuteScalarAsync())!);
        }
        var security = new UserSecurityService(setup);
        var authorized = await security.CreateUserAsync(new CreateUserRequest { UserName = $"t14-{Guid.NewGuid():N}"[..20], Password = "isolated-test-password" });
        var restricted = await security.CreateUserAsync(new CreateUserRequest { UserName = $"t14-{Guid.NewGuid():N}"[..20], Password = "isolated-test-password" });
        Assert.True(authorized.IsSuccess);
        Assert.True(restricted.IsSuccess);
        Assert.True((await security.SetAllowedScreenKeysAsync(authorized.User!.Id, new[] { "employees", "statements_messages" })).IsSuccess);
        var authorizedSession = await security.CreateAuthSessionAsync(authorized.User.Id);
        var restrictedSession = await security.CreateAuthSessionAsync(restricted.User!.Id);
        var created = await new EmployeeOperationalService(setup).CreateEmployeeAsync(new CreateEmployeeRequest
        {
            EmployeeCode = $"T14-{Guid.NewGuid():N}"[..20], Name = "Live HTTP test",
            StartDate = new DateTime(2026, 5, 1), EndDate = new DateTime(2026, 5, 10)
        });
        Assert.True(created.IsSuccess);
        var employee = created.Employee!;
        Assert.True((await new EmployeeFinancialService(setup).SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);

        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<YasinWorkshopDbContext>(item => item.UseSqlServer(httpConnection, sql => sql.EnableRetryOnFailure()));
        builder.Services.AddAuthentication("XUserName").AddScheme<AuthenticationSchemeOptions, XUserNameAuthenticationHandler>("XUserName", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddScoped<UserSecurityService>();
        builder.Services.AddScoped<MessageOperationalService>();
        builder.Services.AddScoped<MessagingAutomationService>();
        builder.Services.AddScoped<StatementPdfService>();
        builder.Services.AddSingleton<IMessageTransport, NoExternalWhatsAppTransport>();
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapEmployeeOperationalEndpoints();
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        var productionPath = $"/api/employees/{employee.Id}/production";
        var production = new { OperationDate = new DateTime(2026, 5, 20), Quantity = 1m, IdempotencyKey = $"http-production-{Guid.NewGuid():N}" };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", restrictedSession.Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(productionPath, production)).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", authorizedSession.Token);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(productionPath, production)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync($"/api/employees/{employee.Id}", new { Status = "Inactive" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(productionPath, new { production.OperationDate, production.Quantity, IdempotencyKey = $"http-new-{Guid.NewGuid():N}" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(productionPath, production)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync($"/api/employees/{employee.Id}", new { Status = "Active", StartDate = new DateTime(2026, 6, 1) })).StatusCode);
        var firstSettlement = new { SettlementDate = new DateTime(2026, 5, 20), Amount = 40m, IdempotencyKey = $"http-settlement-{Guid.NewGuid():N}" };
        var secondSettlement = new { SettlementDate = new DateTime(2026, 5, 20), Amount = 70m, IdempotencyKey = $"http-settlement-{Guid.NewGuid():N}" };
        var settlementPath = $"/api/employees/{employee.Id}/settlements";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(settlementPath, new { SettlementDate = new DateTime(2026, 5, 20), Amount = 1m })).StatusCode);
        var cancelledKey = $"http-cancel-{Guid.NewGuid():N}";
        using var cancelRequest = new HttpRequestMessage(HttpMethod.Post, $"{settlementPath}/cancel-pending");
        cancelRequest.Headers.Add("Idempotency-Key", cancelledKey);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", restrictedSession.Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(cancelRequest)).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", authorizedSession.Token);
        using var authorizedCancel = new HttpRequestMessage(HttpMethod.Post, $"{settlementPath}/cancel-pending");
        authorizedCancel.Headers.Add("Idempotency-Key", cancelledKey);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(authorizedCancel)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(settlementPath, new { SettlementDate = new DateTime(2026, 5, 20), Amount = 70m, IdempotencyKey = cancelledKey })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(settlementPath, firstSettlement)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(settlementPath, secondSettlement)).StatusCode);
        using var recordedCancel = new HttpRequestMessage(HttpMethod.Post, $"{settlementPath}/cancel-pending");
        recordedCancel.Headers.Add("Idempotency-Key", secondSettlement.IdempotencyKey);
        Assert.Equal(HttpStatusCode.Conflict, (await client.SendAsync(recordedCancel)).StatusCode);
        var replay = await client.PostAsJsonAsync(settlementPath, secondSettlement);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        using var replayJson = JsonDocument.Parse(await replay.Content.ReadAsStringAsync());
        Assert.Equal("replay", replayJson.RootElement.GetProperty("message").GetString());
        var statement = await client.GetAsync($"/api/employees/{employee.Id}/statement?year=2026&month=5");
        Assert.Equal(HttpStatusCode.OK, statement.StatusCode);
        using var statementJson = JsonDocument.Parse(await statement.Content.ReadAsStringAsync());
        Assert.Equal(-10m, statementJson.RootElement.GetProperty("accountBalance").GetDecimal());
        setup.ChangeTracker.Clear();
        Assert.Equal(employee.EmployeeCode, (await setup.Employees.SingleAsync(item => item.Id == employee.Id)).EmployeeCode);
        Assert.Equal(2, await setup.EmployeeEmploymentPeriods.CountAsync(item => item.EmployeeId == employee.Id));
        Assert.Equal(1, await setup.EmployeeProductionEntries.CountAsync(item => item.EmployeeId == employee.Id));
        Assert.Equal(100m, await setup.EmployeeSettlementAllocations.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.Amount));
        Assert.Equal(10m, await setup.EmployeeDebts.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.Amount));
        var salaryEmployee = await new EmployeeOperationalService(setup).CreateEmployeeAsync(new CreateEmployeeRequest
        {
            EmployeeCode = $"T14-{Guid.NewGuid():N}"[..20], Name = "Live salary settlement test", EmployeeType = "Salary"
        });
        Assert.True(salaryEmployee.IsSuccess);
        var salaryEmployeeId = salaryEmployee.Employee!.Id;
        Assert.True((await new EmployeeFinancialService(setup).SetMonthlyCompensationAsync(salaryEmployeeId, 2026, 5, "Salary", 100m, "SAR")).IsSuccess);
        var salaryPath = $"/api/employees/{salaryEmployeeId}/settlements";
        var salaryFirst = new { SettlementDate = new DateTime(2026, 5, 20), Amount = 70m, IdempotencyKey = $"http-salary-{Guid.NewGuid():N}" };
        var salarySecond = new { SettlementDate = new DateTime(2026, 5, 20), Amount = 40m, IdempotencyKey = $"http-salary-{Guid.NewGuid():N}" };
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(salaryPath, salaryFirst)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(salaryPath, salarySecond)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(salaryPath, salarySecond)).StatusCode);
        var salaryStatement = await client.GetAsync($"/api/employees/{salaryEmployeeId}/statement?year=2026&month=5");
        Assert.Equal(HttpStatusCode.OK, salaryStatement.StatusCode);
        using var salaryStatementJson = JsonDocument.Parse(await salaryStatement.Content.ReadAsStringAsync());
        Assert.Equal(-10m, salaryStatementJson.RootElement.GetProperty("accountBalance").GetDecimal());
        setup.ChangeTracker.Clear();
        Assert.Equal(100m, await setup.EmployeeSettlementAllocations.Where(item => item.EmployeeId == salaryEmployeeId).SumAsync(item => item.Amount));
        Assert.Equal(10m, await setup.EmployeeDebts.Where(item => item.EmployeeId == salaryEmployeeId).SumAsync(item => item.Amount));
        await app.StopAsync();
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_ConcurrentSettlementReplayDoesNotDuplicateShortfall()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseSqlServer(IsolatedTask14Connection, sql => sql.EnableRetryOnFailure()).Options;
        await using var setup = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(setup);
        var date = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(setup, $"T14-{Guid.NewGuid():N}"[..20], "Settlement replay concurrency");
        var service = new EmployeeFinancialService(setup, new FixedClock(date));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 60m, "SAR")).IsSuccess);
        Assert.True((await service.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employee.Id, OperationDate = date, Quantity = 1m })).IsSuccess);
        var request = new CreateEmployeeSettlementRequest
        {
            EmployeeId = employee.Id, SettlementDate = date, Amount = 70m, IdempotencyKey = $"t14-settlement-{Guid.NewGuid():N}"
        };
        async Task<EmployeeFinancialActionResult> Settle()
        {
            await using var context = new YasinWorkshopDbContext(options);
            return await new EmployeeFinancialService(context, new FixedClock(date)).CreateSettlementAsync(request);
        }
        var results = await Task.WhenAll(Settle(), Settle());
        Assert.All(results, item => Assert.True(item.IsSuccess));
        Assert.Single(results, item => item.Message == "replay");
        Assert.Equal(results[0].Settlement!.Id, results[1].Settlement!.Id);
        Assert.Equal(1, await setup.EmployeeSettlements.CountAsync(item => item.EmployeeId == employee.Id));
        Assert.Equal(60m, await setup.EmployeeSettlementAllocations.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.Amount));
        Assert.Equal(10m, await setup.EmployeeDebts.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.Amount));
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_ExactSignedBalancesAllowFurtherMovementsWithoutDebt()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var date = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        foreach (var scenario in new[]
        {
            (Production: 100000m, Expense: 120000m, Balance: -20000m),
            (Production: 150000m, Expense: 100000m, Balance: 50000m)
        })
        {
            var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Exact signed balance");
            var service = new EmployeeFinancialService(dbContext, new FixedClock(date));
            Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 10000m, "SAR")).IsSuccess);
            Assert.True((await service.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employee.Id, OperationDate = date, Quantity = scenario.Production / 10000m })).IsSuccess);
            Assert.True((await service.CreateExpenseAsync(new CreateEmployeeExpenseRequest { EmployeeId = employee.Id, OperationDate = date, Amount = scenario.Expense })).IsSuccess);
            var statement = (await service.GetStatementAsync(employee.Id, 2026, 5))!;
            Assert.Equal(scenario.Balance, statement.AccountBalance);
            Assert.Equal(scenario.Balance, statement.DerivedBalance);
            if (scenario.Balance < 0m)
            {
                Assert.True((await service.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employee.Id, OperationDate = date, Quantity = 1m })).IsSuccess);
                Assert.True((await service.CreateExpenseAsync(new CreateEmployeeExpenseRequest { EmployeeId = employee.Id, OperationDate = date, Amount = 10000m })).IsSuccess);
                Assert.Equal(scenario.Balance, (await service.GetStatementAsync(employee.Id, 2026, 5))!.AccountBalance);
            }
            Assert.Empty(await dbContext.EmployeeDebts.Where(item => item.EmployeeId == employee.Id).ToListAsync());
            Assert.Empty(await dbContext.EmployeeSettlementAllocations.Where(item => item.EmployeeId == employee.Id).ToListAsync());
        }
        await transaction.RollbackAsync();
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_ConcurrentSettlementsCannotUseProductionTwice()
    {
        var interceptor = new Task14ProductionReadBarrier();
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseSqlServer(IsolatedTask14Connection, sql => sql.EnableRetryOnFailure())
            .Options;
        await using var setup = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(setup);
        var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(setup, $"T14-{Guid.NewGuid():N}"[..20], "Synthetic concurrency test");
        var service = new EmployeeFinancialService(setup, new FixedClock(now));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        var productionRequest = new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "test", IdempotencyKey = $"t14-{Guid.NewGuid():N}"
        };
        var production = await service.CreateProductionAsync(productionRequest);
        Assert.True(production.IsSuccess);
        var replay = await service.CreateProductionAsync(productionRequest);
        Assert.Equal("replay", replay.Message);
        Assert.Equal(production.Production!.Id, replay.Production!.Id);
        var concurrentOptions = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseSqlServer(IsolatedTask14Connection, sql => sql.EnableRetryOnFailure())
            .AddInterceptors(interceptor)
            .Options;
        async Task<EmployeeFinancialActionResult> Settle()
        {
            await using var context = new YasinWorkshopDbContext(concurrentOptions);
            return await new EmployeeFinancialService(context, new FixedClock(now)).CreateSettlementAsync(new CreateEmployeeSettlementRequest
            {
                EmployeeId = employee.Id, SettlementDate = now, Amount = 70m, CreatedBy = "test"
            });
        }
        var results = await Task.WhenAll(Settle(), Settle());
        Assert.True(interceptor.BothReadsObserved);
        Assert.All(results, item => Assert.True(item.IsSuccess));
        Assert.Equal(100m, await setup.EmployeeSettlementAllocations.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.Amount));
        Assert.Equal(2, await setup.EmployeeSettlements.CountAsync(item => item.EmployeeId == employee.Id));
        Assert.Equal(40m, await setup.EmployeeDebts.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.Amount));
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_CorrectionRespectsWindowAndIdempotency()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Synthetic correction test");
        var creator = new EmployeeFinancialService(dbContext, new FixedClock(now));
        Assert.True((await creator.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        var production = await creator.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "test"
        });
        var request = new CorrectEmployeeProductionRequest
        {
            EmployeeId = employee.Id, ProductionId = production.Production!.Id,
            ExpectedVersion = EmployeeFinancialService.ProductionVersion(production.Production),
            Quantity = 2m, ActorUserName = "test", IdempotencyKey = $"t14-correction-{Guid.NewGuid():N}"
        };
        var withinWindow = new EmployeeFinancialService(dbContext, new FixedClock(now.AddHours(23)));
        var corrected = await withinWindow.CorrectProductionAsync(request);
        Assert.True(corrected.IsSuccess, corrected.Message);
        Assert.Equal(200m, corrected.Production!.CalculatedAmount);
        Assert.Equal("replay", (await withinWindow.CorrectProductionAsync(request)).Message);
        Assert.Equal("conflict", (await withinWindow.CorrectProductionAsync(request with { Quantity = 3m })).Message);
        var lateProduction = await creator.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "test"
        });
        var late = new EmployeeFinancialService(dbContext, new FixedClock(now.AddHours(25)));
        var lateRequest = request with
        {
            ProductionId = lateProduction.Production!.Id, ExpectedVersion = EmployeeFinancialService.ProductionVersion(lateProduction.Production), Quantity = 0.5m,
            IdempotencyKey = $"t14-correction-{Guid.NewGuid():N}", Reason = "quantity correction"
        };
        Assert.Equal("privilege-or-reason-required", (await late.CorrectProductionAsync(lateRequest)).Message);
        Assert.Equal("privilege-or-reason-required", (await late.CorrectProductionAsync(lateRequest with { IsPrivileged = true, Reason = null })).Message);
        var privileged = await late.CorrectProductionAsync(lateRequest with { IsPrivileged = true });
        Assert.True(privileged.IsSuccess, privileged.Message);
        Assert.Equal(50m, privileged.Production!.CalculatedAmount);
        Assert.Equal(now, privileged.Production.FirstSavedAt);
        Assert.Equal(1, await dbContext.AuditLogs.CountAsync(item => item.EntityName == "employee_production_entries" && item.EntityId == production.Production.Id.ToString()));
        Assert.Equal(1, await dbContext.AuditLogs.CountAsync(item => item.EntityName == "employee_production_entries" && item.EntityId == lateProduction.Production.Id.ToString()));
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_CorrectionPreservesCoveredSettlementAllocation()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Synthetic covered correction");
        var creator = new EmployeeFinancialService(dbContext, new FixedClock(now));
        Assert.True((await creator.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        var production = await creator.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "test"
        });
        Assert.True(production.IsSuccess);
        Assert.True((await creator.CreateSettlementAsync(new CreateEmployeeSettlementRequest
        {
            EmployeeId = employee.Id, SettlementDate = now, Amount = 40m, CreatedBy = "test"
        })).IsSuccess);
        var originalAllocation = await dbContext.EmployeeSettlementAllocations.SingleAsync(item => item.EmployeeId == employee.Id);
        var request = new CorrectEmployeeProductionRequest
        {
            EmployeeId = employee.Id, ProductionId = production.Production!.Id,
            ExpectedVersion = EmployeeFinancialService.ProductionVersion(production.Production), Quantity = 2m,
            ActorUserName = "test", Reason = "quantity correction", IdempotencyKey = $"t14-covered-{Guid.NewGuid():N}"
        };
        var service = new EmployeeFinancialService(dbContext, new FixedClock(now.AddHours(1)));
        var increased = await service.CorrectProductionAsync(request);
        Assert.True(increased.IsSuccess, increased.Message);
        Assert.Equal(200m, increased.Production!.CalculatedAmount);
        Assert.Equal("replay", (await service.CorrectProductionAsync(request)).Message);
        Assert.Equal(160m, (await service.GetStatementAsync(employee.Id, 2026, 5))!.DerivedBalance);
        var decrease = request with
        {
            ExpectedVersion = EmployeeFinancialService.ProductionVersion(increased.Production), Quantity = 0.5m,
            IdempotencyKey = $"t14-covered-{Guid.NewGuid():N}"
        };
        Assert.Equal("already-corrected", (await service.CorrectProductionAsync(decrease)).Message);
        var afterWindow = new EmployeeFinancialService(dbContext, new FixedClock(now.AddHours(25)));
        var lateRequest = decrease with
        {
            ExpectedVersion = EmployeeFinancialService.ProductionVersion(increased.Production), Quantity = 0.4m,
            IdempotencyKey = $"t14-covered-{Guid.NewGuid():N}"
        };
        Assert.Equal("already-corrected", (await afterWindow.CorrectProductionAsync(lateRequest with { IsPrivileged = true })).Message);
        Assert.Equal(160m, (await afterWindow.GetStatementAsync(employee.Id, 2026, 5))!.DerivedBalance);
        var allocation = await dbContext.EmployeeSettlementAllocations.SingleAsync(item => item.EmployeeId == employee.Id);
        Assert.Equal(originalAllocation.Id, allocation.Id);
        Assert.Equal(40m, allocation.Amount);
        Assert.Empty(await dbContext.EmployeeDebtRecoveries.Where(item => item.EmployeeId == employee.Id).ToListAsync());
        Assert.Empty(await dbContext.EmployeeDebts.Where(item => item.EmployeeId == employee.Id).ToListAsync());
        var audits = await dbContext.AuditLogs.Where(item => item.EntityName == "employee_production_entries" && item.EntityId == production.Production.Id.ToString()).ToListAsync();
        Assert.Single(audits);
        Assert.Contains(audits, item => item.AfterJson!.Contains("\"AmountDelta\":100"));
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_DecreaseReopensPartiallyOutstandingDebtAcrossMonths()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        var now = new DateTime(2026, 5, 31, 23, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Synthetic open debt correction");
        var service = new EmployeeFinancialService(dbContext, new FixedClock(now));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = now, Amount = 150m, CreatedBy = "test" })).IsSuccess);
        var production = await service.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "test" });
        var recovery = await dbContext.EmployeeDebtRecoveries.AsNoTracking().SingleAsync(item => item.EmployeeId == employee.Id);
        var correction = new EmployeeFinancialService(dbContext, new FixedClock(now.AddHours(2)));
        var request = new CorrectEmployeeProductionRequest
        {
            EmployeeId = employee.Id, ProductionId = production.Production!.Id, ExpectedVersion = EmployeeFinancialService.ProductionVersion(production.Production),
            Quantity = 0.4m, ActorUserName = "test", IdempotencyKey = $"t14-open-{Guid.NewGuid():N}"
        };
        Assert.Equal("invalid-request", (await correction.CorrectProductionAsync(request with { Quantity = -0.1m })).Message);
        var result = await correction.CorrectProductionAsync(request);
        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(60m, (await dbContext.EmployeeDebtRecoveryReversals.SingleAsync(item => item.RecoveryId == recovery.Id)).Amount);
        var may = (await correction.GetStatementAsync(employee.Id, 2026, 5))!;
        var june = (await correction.GetStatementAsync(employee.Id, 2026, 6))!;
        Assert.Equal(40m, may.DebtRecovery);
        Assert.Equal(110m, may.OutstandingDebt);
        Assert.Equal(-110m, may.DerivedBalance);
        Assert.Equal(0m, june.DebtRecovery);
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_ConcurrentRecoveryCorrectionsCreateOneReversal()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection, sql => sql.EnableRetryOnFailure()).Options;
        await using var setup = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(setup);
        var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(setup, $"T14-{Guid.NewGuid():N}"[..20], "Synthetic reversal concurrency");
        var service = new EmployeeFinancialService(setup, new FixedClock(now));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = now, Amount = 100m, CreatedBy = "test" })).IsSuccess);
        var production = await service.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "test" });
        var recovery = await setup.EmployeeDebtRecoveries.AsNoTracking().SingleAsync(item => item.EmployeeId == employee.Id);
        var productionId = production.Production!.Id;
        var version = EmployeeFinancialService.ProductionVersion(production.Production);
        var barrier = new Task14ProductionReadBarrier();
        var concurrentOptions = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseSqlServer(IsolatedTask14Connection, sql => sql.EnableRetryOnFailure()).AddInterceptors(barrier).Options;
        async Task<EmployeeFinancialActionResult> Correct(decimal quantity)
        {
            await using var context = new YasinWorkshopDbContext(concurrentOptions);
            return await new EmployeeFinancialService(context, new FixedClock(now.AddHours(1))).CorrectProductionAsync(new CorrectEmployeeProductionRequest
            {
                EmployeeId = employee.Id, ProductionId = productionId, ExpectedVersion = version,
                Quantity = quantity, ActorUserName = "test", IdempotencyKey = $"t14-reversal-race-{Guid.NewGuid():N}"
            });
        }
        var results = await Task.WhenAll(Correct(0.6m), Correct(0.8m));
        Assert.True(barrier.BothReadsObserved);
        Assert.Single(results, item => item.IsSuccess);
        Assert.Single(results, item => item.Message == "already-corrected");
        var corrected = await setup.EmployeeProductionEntries.AsNoTracking().SingleAsync(item => item.Id == productionId);
        var reversal = await setup.EmployeeDebtRecoveryReversals.AsNoTracking().SingleAsync(item => item.RecoveryId == recovery.Id);
        Assert.Equal(100m - corrected.CalculatedAmount, reversal.Amount);
        Assert.Equal(reversal.Amount, (await setup.EmployeeDebts.AsNoTracking().SingleAsync(item => item.Id == recovery.DebtId)).OutstandingAmount);
        Assert.Equal(1, await setup.AuditLogs.CountAsync(item => item.EntityId == productionId.ToString() && item.Action == "correct"));
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_ExpenseCorrectionCarriesSignedBalance()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var service = new EmployeeFinancialService(dbContext, new FixedClock(now));
        foreach (var scenario in new[]
        {
            (Original: 100000m, Expense: 80000m, Corrected: 60000m, Before: 20000m, After: -20000m),
            (Original: 30000m, Expense: 50000m, Corrected: 70000m, Before: -20000m, After: 20000m)
        })
        {
            var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Synthetic signed balance");
            Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 10000m, "SAR")).IsSuccess);
            var production = await service.CreateProductionAsync(new CreateEmployeeProductionRequest
            {
                EmployeeId = employee.Id, OperationDate = now, Quantity = scenario.Original / 10000m, CreatedBy = "test"
            });
            Assert.True(production.IsSuccess);
            Assert.True((await service.CreateExpenseAsync(new CreateEmployeeExpenseRequest
            {
                EmployeeId = employee.Id, OperationDate = now, Amount = scenario.Expense, CreatedBy = "test"
            })).IsSuccess);
            Assert.Equal(scenario.Before, (await service.GetStatementAsync(employee.Id, 2026, 5))!.DerivedBalance);
            var corrected = await service.CorrectProductionAsync(new CorrectEmployeeProductionRequest
            {
                EmployeeId = employee.Id, ProductionId = production.Production!.Id,
                ExpectedVersion = EmployeeFinancialService.ProductionVersion(production.Production),
                Quantity = scenario.Corrected / 10000m, ActorUserName = "test", IdempotencyKey = $"t14-signed-{Guid.NewGuid():N}"
            });
            Assert.True(corrected.IsSuccess, corrected.Message);
            var correctedMonth = (await service.GetStatementAsync(employee.Id, 2026, 5))!;
            Assert.Equal(scenario.After, correctedMonth.DerivedBalance);
            Assert.Equal(scenario.Corrected / 10000m, correctedMonth.ProductionQuantity);
            Assert.Equal(scenario.After, correctedMonth.MonthlyNet);
            Assert.Equal(scenario.Corrected / 10000m, correctedMonth.AccountProductionQuantity);
            Assert.Equal(scenario.Corrected, correctedMonth.AccountProductionEarnings);
            Assert.Equal(scenario.Expense, correctedMonth.AccountExpenseTotal);
            Assert.Equal(scenario.After, correctedMonth.AccountBalance);
            var nextMonth = (await service.GetStatementAsync(employee.Id, 2026, 6))!;
            Assert.Equal(scenario.After, nextMonth.OpeningBalance);
            Assert.Equal(scenario.After, nextMonth.DerivedBalance);
            Assert.Equal(0m, nextMonth.MonthlyNet);
            Assert.Equal(correctedMonth.AccountBalance, nextMonth.AccountBalance);
            Assert.Equal(scenario.After, (await service.GetStatementAsync(employee.Id, 2026, 7))!.DerivedBalance);
            Assert.Empty(await dbContext.EmployeeDebts.Where(item => item.EmployeeId == employee.Id).ToListAsync());
            Assert.Empty(await dbContext.EmployeeDebtRecoveries.Where(item => item.EmployeeId == employee.Id).ToListAsync());
            if (scenario.After < 0m)
            {
                var later = await service.CreateProductionAsync(new CreateEmployeeProductionRequest
                {
                    EmployeeId = employee.Id, OperationDate = now, Quantity = 4m, CreatedBy = "test"
                });
                Assert.True(later.IsSuccess);
                var settlement = await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest
                {
                    EmployeeId = employee.Id, SettlementDate = now, Amount = 40000m, CreatedBy = "test"
                });
                Assert.True(settlement.IsSuccess, settlement.Message);
                Assert.Equal(20000m, settlement.Settlement!.TotalAllocated);
                Assert.Equal(-20000m, (await service.GetStatementAsync(employee.Id, 2026, 5))!.DerivedBalance);
            }
        }
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_AccountSummarySeparatesMonthsAndSettlement()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        var mayDate = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var juneDate = new DateTime(2026, 6, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Synthetic two-month summary");
        employee.StartDate = mayDate.Date;
        await dbContext.SaveChangesAsync();
        var service = new EmployeeFinancialService(dbContext, new FixedClock(juneDate));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 10m, "SAR")).IsSuccess);
        foreach (var (date, quantity, expense) in new[] { (mayDate, 10m, 30m), (juneDate, 5m, 70m) })
        {
            Assert.True((await service.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employee.Id, OperationDate = date, Quantity = quantity, CreatedBy = "test" })).IsSuccess);
            Assert.True((await service.CreateExpenseAsync(new CreateEmployeeExpenseRequest { EmployeeId = employee.Id, OperationDate = date, Amount = expense, CreatedBy = "test" })).IsSuccess);
        }
        var ongoing = (await service.GetStatementAsync(employee.Id, 2026, 5))!;
        Assert.Null(ongoing.AccountPeriodEnd);
        Assert.Equal(50m, ongoing.AccountBalance);
        var savedEmployee = await dbContext.Employees.SingleAsync(item => item.Id == employee.Id);
        savedEmployee.EndDate = juneDate.Date;
        await dbContext.SaveChangesAsync();
        var may = (await service.GetStatementAsync(employee.Id, 2026, 5))!;
        var june = (await service.GetStatementAsync(employee.Id, 2026, 6))!;
        Assert.Equal(10m, may.ProductionQuantity);
        Assert.Equal(5m, june.ProductionQuantity);
        Assert.Equal(70m, may.MonthlyNet);
        Assert.Equal(-20m, june.MonthlyNet);
        Assert.Equal(15m, may.AccountProductionQuantity);
        Assert.Equal(150m, may.AccountProductionEarnings);
        Assert.Equal(100m, may.AccountExpenseTotal);
        Assert.True(may.AccountPeriodValid);
        Assert.Equal(mayDate.Date, may.AccountPeriodStart);
        Assert.Equal(juneDate.Date, may.AccountPeriodEnd);
        Assert.False(may.AccountHasOutsidePeriodMovements);
        Assert.Equal(may.MonthlyNet + june.MonthlyNet, may.AccountBalance);
        Assert.Equal(may.AccountBalance, june.AccountBalance);
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = juneDate, Amount = 20m, CreatedBy = "test" })).IsSuccess);
        var afterSettlement = (await service.GetStatementAsync(employee.Id, 2026, 6))!;
        Assert.Equal(-20m, afterSettlement.AccountAdjustments);
        Assert.Equal(30m, afterSettlement.AccountBalance);
        Assert.Equal(-20m, afterSettlement.MonthlyNet);
        Assert.Equal(30m, afterSettlement.DerivedBalance);
        var afterEnd = juneDate.AddDays(1);
        Assert.True((await service.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employee.Id, OperationDate = afterEnd, Quantity = 1m, CreatedBy = "test" })).IsSuccess);
        Assert.True((await service.CreateExpenseAsync(new CreateEmployeeExpenseRequest { EmployeeId = employee.Id, OperationDate = afterEnd, Amount = 10m, CreatedBy = "test" })).IsSuccess);
        var withOutsideMovements = (await service.GetStatementAsync(employee.Id, 2026, 6))!;
        Assert.True(withOutsideMovements.AccountHasOutsidePeriodMovements);
        Assert.Equal(0m, withOutsideMovements.AccountOutsidePeriodNet);
        Assert.Equal(15m, withOutsideMovements.AccountProductionQuantity);
        Assert.Equal(30m, withOutsideMovements.AccountBalance);
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_EmploymentEndPreservesPositiveAndNegativeBalances()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        var date = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var service = new EmployeeFinancialService(dbContext, new FixedClock(date));
        foreach (var scenario in new[] { (Production: 100m, Expense: 80m, Balance: 20m), (Production: 30m, Expense: 50m, Balance: -20m) })
        {
            var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Synthetic employment end");
            employee.StartDate = date.Date;
            await dbContext.SaveChangesAsync();
            Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 10m, "SAR")).IsSuccess);
            Assert.True((await service.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employee.Id, OperationDate = date, Quantity = scenario.Production / 10m, CreatedBy = "test" })).IsSuccess);
            Assert.True((await service.CreateExpenseAsync(new CreateEmployeeExpenseRequest { EmployeeId = employee.Id, OperationDate = date, Amount = scenario.Expense, CreatedBy = "test" })).IsSuccess);
            var ongoing = (await service.GetStatementAsync(employee.Id, 2026, 5))!;
            Assert.Null(ongoing.AccountPeriodEnd);
            Assert.Equal(scenario.Balance, ongoing.AccountBalance);
            var saved = await dbContext.Employees.SingleAsync(item => item.Id == employee.Id);
            saved.EndDate = date.Date;
            await dbContext.SaveChangesAsync();
            var ended = (await service.GetStatementAsync(employee.Id, 2026, 5))!;
            Assert.Equal(scenario.Balance, ended.AccountBalance);
            Assert.Equal(scenario.Production, ended.AccountProductionEarnings);
            Assert.Equal(scenario.Expense, ended.AccountExpenseTotal);
            Assert.Single(await dbContext.EmployeeProductionEntries.Where(item => item.EmployeeId == employee.Id).ToListAsync());
            Assert.Single(await dbContext.EmployeeExpenses.Where(item => item.EmployeeId == employee.Id).ToListAsync());
            Assert.Empty(await dbContext.EmployeeSettlements.Where(item => item.EmployeeId == employee.Id).ToListAsync());
        }
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_AllocationDecreaseCarriesDeficitWithoutDoubleAllocation()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Synthetic protected allocation");
        var service = new EmployeeFinancialService(dbContext, new FixedClock(now));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        var production = await service.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "test" });
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = now, Amount = 80m, CreatedBy = "test" })).IsSuccess);
        var allocation = await dbContext.EmployeeSettlementAllocations.AsNoTracking().SingleAsync(item => item.EmployeeId == employee.Id);
        var request = new CorrectEmployeeProductionRequest
        {
            EmployeeId = employee.Id, ProductionId = production.Production!.Id, ExpectedVersion = EmployeeFinancialService.ProductionVersion(production.Production),
            Quantity = 0.5m, ActorUserName = "test", IdempotencyKey = $"t14-allocated-{Guid.NewGuid():N}"
        };
        var corrected = await service.CorrectProductionAsync(request);
        Assert.True(corrected.IsSuccess, corrected.Message);
        Assert.Equal(80m, (await dbContext.EmployeeSettlementAllocations.AsNoTracking().SingleAsync(item => item.Id == allocation.Id)).Amount);
        Assert.Equal(-30m, (await service.GetStatementAsync(employee.Id, 2026, 5))!.DerivedBalance);
        Assert.Equal(-30m, (await service.GetStatementAsync(employee.Id, 2026, 6))!.DerivedBalance);
        var later = await service.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "test" });
        Assert.True(later.IsSuccess);
        var settlement = await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = now, Amount = 80m, CreatedBy = "test" });
        Assert.True(settlement.IsSuccess, settlement.Message);
        Assert.Equal(70m, settlement.Settlement!.TotalAllocated);
        Assert.Equal(-10m, (await service.GetStatementAsync(employee.Id, 2026, 5))!.DerivedBalance);
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_CorrectionBalancesPartialRecoveryAndAllocation()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Synthetic partial recovery");
        var service = new EmployeeFinancialService(dbContext, new FixedClock(now));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = now, Amount = 40m, CreatedBy = "test" })).IsSuccess);
        var production = await service.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "test" });
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = now, Amount = 30m, CreatedBy = "test" })).IsSuccess);
        var allocation = await dbContext.EmployeeSettlementAllocations.AsNoTracking().SingleAsync(item => item.EmployeeId == employee.Id);
        var recovery = await dbContext.EmployeeDebtRecoveries.AsNoTracking().SingleAsync(item => item.EmployeeId == employee.Id);
        var result = await service.CorrectProductionAsync(new CorrectEmployeeProductionRequest
        {
            EmployeeId = employee.Id, ProductionId = production.Production!.Id, ExpectedVersion = EmployeeFinancialService.ProductionVersion(production.Production),
            Quantity = 0.6m, ActorUserName = "test", IdempotencyKey = $"t14-partial-{Guid.NewGuid():N}"
        });
        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(10m, (await dbContext.EmployeeDebtRecoveryReversals.SingleAsync(item => item.RecoveryId == recovery.Id)).Amount);
        Assert.Equal(40m, recovery.Amount);
        Assert.Equal(30m, (await dbContext.EmployeeSettlementAllocations.AsNoTracking().SingleAsync(item => item.Id == allocation.Id)).Amount);
        var statement = (await service.GetStatementAsync(employee.Id, 2026, 5))!;
        Assert.Equal(30m, statement.DebtRecovery);
        Assert.Equal(10m, statement.OutstandingDebt);
        Assert.Equal(30m, statement.Settlements);
        Assert.Equal(-10m, statement.DerivedBalance);
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_IncreaseAfterRecoveryIsNotDoubleCounted()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Synthetic increased recovery");
        var service = new EmployeeFinancialService(dbContext, new FixedClock(now));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = now, Amount = 100m, CreatedBy = "test" })).IsSuccess);
        var production = await service.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "test" });
        var result = await service.CorrectProductionAsync(new CorrectEmployeeProductionRequest
        {
            EmployeeId = employee.Id, ProductionId = production.Production!.Id, ExpectedVersion = EmployeeFinancialService.ProductionVersion(production.Production),
            Quantity = 1.5m, ActorUserName = "test", IdempotencyKey = $"t14-increase-{Guid.NewGuid():N}"
        });
        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(50m, (await service.GetStatementAsync(employee.Id, 2026, 5))!.DerivedBalance);
        var settlement = await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = now, Amount = 50m, CreatedBy = "test" });
        Assert.True(settlement.IsSuccess, settlement.Message);
        Assert.Equal(50m, settlement.Settlement!.TotalAllocated);
        Assert.Equal(100m, (await dbContext.EmployeeDebtRecoveries.AsNoTracking().SingleAsync(item => item.EmployeeId == employee.Id)).Amount);
        Assert.Empty(await dbContext.EmployeeDebtRecoveryReversals.Where(item => item.Recovery.EmployeeId == employee.Id).ToListAsync());
        Assert.Equal(0m, (await service.GetStatementAsync(employee.Id, 2026, 5))!.DerivedBalance);
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_FailedReversalLeavesCorrectionAvailable()
    {
        var interceptor = new ThrowAfterSettlementSqlInterceptor { Statement = "INSERT INTO [employee_debt_recovery_reversals]" };
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).AddInterceptors(interceptor).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Synthetic reversal rollback");
        var service = new EmployeeFinancialService(dbContext, new FixedClock(now));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = now, Amount = 100m, CreatedBy = "test" })).IsSuccess);
        var production = await service.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "test" });
        var request = new CorrectEmployeeProductionRequest
        {
            EmployeeId = employee.Id, ProductionId = production.Production!.Id, ExpectedVersion = EmployeeFinancialService.ProductionVersion(production.Production),
            Quantity = 0.6m, ActorUserName = "test", IdempotencyKey = $"t14-failure-{Guid.NewGuid():N}"
        };
        interceptor.Enabled = true;
        await Assert.ThrowsAsync<DbUpdateException>(() => service.CorrectProductionAsync(request));
        Assert.True(interceptor.Executed);
        dbContext.ChangeTracker.Clear();
        Assert.Equal(100m, (await dbContext.EmployeeProductionEntries.SingleAsync(item => item.Id == request.ProductionId)).CalculatedAmount);
        Assert.Equal(0m, (await dbContext.EmployeeDebts.SingleAsync(item => item.EmployeeId == employee.Id)).OutstandingAmount);
        Assert.Empty(await dbContext.EmployeeDebtRecoveryReversals.Where(item => item.Recovery.EmployeeId == employee.Id).ToListAsync());
        Assert.Equal(0, await dbContext.AuditLogs.CountAsync(item => item.EntityId == request.ProductionId.ToString() && item.Action == "correct"));
        var retried = await service.CorrectProductionAsync(request);
        Assert.True(retried.IsSuccess, retried.Message);
        Assert.Equal(40m, (await dbContext.EmployeeDebtRecoveryReversals.SingleAsync(item => item.Recovery.EmployeeId == employee.Id)).Amount);
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_FirstCorrectionReversesRecoveryAtomically()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Synthetic recovery reversal");
        var service = new EmployeeFinancialService(dbContext, new FixedClock(now));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest
        {
            EmployeeId = employee.Id, SettlementDate = now, Amount = 100m, CreatedBy = "test"
        })).IsSuccess);
        var production = await service.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "test"
        });
        var originalRecovery = await dbContext.EmployeeDebtRecoveries.AsNoTracking().SingleAsync(item => item.EmployeeId == employee.Id);
        var request = new CorrectEmployeeProductionRequest
        {
            EmployeeId = employee.Id, ProductionId = production.Production!.Id,
            ExpectedVersion = EmployeeFinancialService.ProductionVersion(production.Production), Quantity = 0.6m,
            ActorUserName = "manager", Reason = "quantity correction", IdempotencyKey = $"t14-reversal-{Guid.NewGuid():N}"
        };
        var result = await service.CorrectProductionAsync(request);
        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(60m, result.Production!.CalculatedAmount);
        Assert.Equal("replay", (await service.CorrectProductionAsync(request)).Message);
        var reversal = await dbContext.EmployeeDebtRecoveryReversals.SingleAsync(item => item.RecoveryId == originalRecovery.Id);
        Assert.Equal(40m, reversal.Amount);
        Assert.Equal("quantity correction", reversal.Reason);
        Assert.Equal("manager", reversal.CreatedBy);
        Assert.Equal(100m, (await dbContext.EmployeeDebtRecoveries.AsNoTracking().SingleAsync(item => item.Id == originalRecovery.Id)).Amount);
        var statement = (await service.GetStatementAsync(employee.Id, 2026, 5))!;
        Assert.Equal(60m, statement.DebtRecovery);
        Assert.Equal(40m, statement.OutstandingDebt);
        Assert.Equal(-40m, statement.DerivedBalance);
        Assert.Equal("already-corrected", (await service.CorrectProductionAsync(request with
        {
            ExpectedVersion = EmployeeFinancialService.ProductionVersion(result.Production), Quantity = 1m,
            IdempotencyKey = $"t14-reversal-{Guid.NewGuid():N}", IsPrivileged = true
        })).Message);
        Assert.Equal(1, await dbContext.EmployeeDebtRecoveryReversals.CountAsync(item => item.RecoveryId == originalRecovery.Id));
        Assert.Equal(1, await dbContext.AuditLogs.CountAsync(item => item.EntityId == request.ProductionId.ToString() && item.Action == "correct"));
        var migrator = dbContext.GetService<IMigrator>();
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => migrator.MigrateAsync("20261212000000_AddUserScreenPermissionsAndAuthSessions"));
        dbContext.ChangeTracker.Clear();
        Assert.Equal(40m, (await dbContext.EmployeeDebtRecoveryReversals.SingleAsync(item => item.RecoveryId == originalRecovery.Id)).Amount);
        Assert.Equal(100m, (await dbContext.EmployeeDebtRecoveries.SingleAsync(item => item.Id == originalRecovery.Id)).Amount);
        Assert.Contains("20261222000000_AddEmployeeDebtRecoveryReversals", await dbContext.Database.GetAppliedMigrationsAsync());
        var later = await service.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "test"
        });
        Assert.True(later.IsSuccess);
        var laterSettlement = await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest
        {
            EmployeeId = employee.Id, SettlementDate = now, Amount = 50m, CreatedBy = "test"
        });
        Assert.True(laterSettlement.IsSuccess, laterSettlement.Message);
        Assert.Equal(50m, laterSettlement.Settlement!.TotalAllocated);
        var laterStatement = (await service.GetStatementAsync(employee.Id, 2026, 5))!;
        Assert.Equal(100m, laterStatement.DebtRecovery);
        Assert.Equal(0m, laterStatement.OutstandingDebt);
        Assert.Equal(10m, laterStatement.DerivedBalance);
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_RecoveryAwareFallbackPreservesNetBalances()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Synthetic fallback net test");
        var service = new EmployeeFinancialService(dbContext, new FixedClock(now));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest
        {
            EmployeeId = employee.Id, SettlementDate = now, Amount = 100m, CreatedBy = "test"
        })).IsSuccess);
        var production = await service.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "test"
        });
        var recovery = await dbContext.EmployeeDebtRecoveries.SingleAsync(item => item.EmployeeId == employee.Id);
        var debt = await dbContext.EmployeeDebts.SingleAsync(item => item.Id == recovery.DebtId);
        production.Production!.Quantity = 0.6m;
        production.Production.CalculatedAmount = 60m;
        debt.OutstandingAmount = 40m;
        debt.Status = "Open";
        dbContext.EmployeeDebtRecoveryReversals.Add(new EmployeeDebtRecoveryReversal
        {
            Id = Guid.NewGuid(), RecoveryId = recovery.Id, Amount = 40m, Reason = "synthetic fixture", CreatedBy = "test", CreatedAt = now
        });
        await dbContext.SaveChangesAsync();
        var statement = (await service.GetStatementAsync(employee.Id, 2026, 5))!;
        Assert.Equal(60m, statement.DebtRecovery);
        Assert.Equal(40m, statement.OutstandingDebt);
        Assert.Equal(-40m, statement.DerivedBalance);
        Assert.Equal("financial-reconciliation-required", (await service.CorrectProductionAsync(new CorrectEmployeeProductionRequest
        {
            EmployeeId = employee.Id, ProductionId = production.Production.Id,
            ExpectedVersion = EmployeeFinancialService.ProductionVersion(production.Production), Quantity = 1m,
            ActorUserName = "test", IdempotencyKey = $"t14-fallback-{Guid.NewGuid():N}"
        })).Message);
        var later = await service.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "test"
        });
        Assert.True(later.IsSuccess);
        var settlement = await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest
        {
            EmployeeId = employee.Id, SettlementDate = now, Amount = 50m, CreatedBy = "test"
        });
        Assert.True(settlement.IsSuccess, settlement.Message);
        Assert.Equal(50m, settlement.Settlement!.TotalAllocated);
        Assert.Equal(100m, recovery.Amount);
        Assert.Equal(40m, (await dbContext.EmployeeDebtRecoveryReversals.SingleAsync(item => item.RecoveryId == recovery.Id)).Amount);
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_ProductionCorrectionIsAllowedOnlyOnce()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Synthetic single correction");
        var service = new EmployeeFinancialService(dbContext, new FixedClock(now));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        var production = await service.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "test"
        });
        Assert.True(production.IsSuccess);
        var request = new CorrectEmployeeProductionRequest
        {
            EmployeeId = employee.Id, ProductionId = production.Production!.Id,
            ExpectedVersion = EmployeeFinancialService.ProductionVersion(production.Production), Quantity = 2m,
            ActorUserName = "test", IdempotencyKey = $"t14-single-{Guid.NewGuid():N}"
        };
        var corrected = await service.CorrectProductionAsync(request);
        Assert.True(corrected.IsSuccess, corrected.Message);
        Assert.Equal("replay", (await service.CorrectProductionAsync(request)).Message);
        var second = request with
        {
            ExpectedVersion = EmployeeFinancialService.ProductionVersion(corrected.Production!), Quantity = 3m,
            IsPrivileged = true, Reason = "manager", IdempotencyKey = $"t14-single-{Guid.NewGuid():N}"
        };
        Assert.Equal("already-corrected", (await service.CorrectProductionAsync(second)).Message);
        Assert.Equal(200m, (await dbContext.EmployeeProductionEntries.AsNoTracking().SingleAsync(item => item.Id == request.ProductionId)).CalculatedAmount);
        Assert.Equal(1, await dbContext.AuditLogs.CountAsync(item => item.EntityName == "employee_production_entries" && item.EntityId == request.ProductionId.ToString() && item.Action == "correct"));
        Assert.True(Assert.Single((await service.GetStatementAsync(employee.Id, 2026, 5))!.ProductionEntries).IsCorrected);
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_ConcurrentCorrectionsRequireCurrentVersion()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseSqlServer(IsolatedTask14Connection, sql => sql.EnableRetryOnFailure())
            .Options;
        await using var setup = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(setup);
        var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(setup, $"T14-{Guid.NewGuid():N}"[..20], "Synthetic correction concurrency");
        var service = new EmployeeFinancialService(setup, new FixedClock(now));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        var created = await service.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "test"
        });
        Assert.True(created.IsSuccess);
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest
        {
            EmployeeId = employee.Id, SettlementDate = now, Amount = 40m, CreatedBy = "test"
        })).IsSuccess);
        var productionId = created.Production!.Id;
        var version = EmployeeFinancialService.ProductionVersion(created.Production);
        var barrier = new Task14ProductionReadBarrier();
        var concurrentOptions = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseSqlServer(IsolatedTask14Connection, sql => sql.EnableRetryOnFailure())
            .AddInterceptors(barrier)
            .Options;
        async Task<EmployeeFinancialActionResult> Correct(decimal quantity)
        {
            await using var context = new YasinWorkshopDbContext(concurrentOptions);
            return await new EmployeeFinancialService(context, new FixedClock(now.AddHours(1))).CorrectProductionAsync(new CorrectEmployeeProductionRequest
            {
                EmployeeId = employee.Id, ProductionId = productionId, ExpectedVersion = version,
                Quantity = quantity, ActorUserName = "test", IdempotencyKey = $"t14-concurrent-correction-{Guid.NewGuid():N}"
            });
        }
        var results = await Task.WhenAll(Correct(1.5m), Correct(2m));
        Assert.True(barrier.BothReadsObserved);
        Assert.Single(results, item => item.IsSuccess);
        Assert.Single(results, item => item.Message == "already-corrected");
        Assert.Equal(1, await setup.AuditLogs.CountAsync(item => item.EntityName == "employee_production_entries" && item.EntityId == productionId.ToString()));
        var production = await setup.EmployeeProductionEntries.AsNoTracking().SingleAsync(item => item.Id == productionId);
        Assert.Contains(production.CalculatedAmount, new[] { 150m, 200m });
        Assert.Equal(production.CalculatedAmount - 40m, (await service.GetStatementAsync(employee.Id, 2026, 5))!.DerivedBalance);
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_ConcurrentSettlementAndCorrectionNeverOverallocate()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseSqlServer(IsolatedTask14Connection, sql => sql.EnableRetryOnFailure()).Options;
        await using var setup = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(setup);
        var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(setup, $"T14-{Guid.NewGuid():N}"[..20], "Synthetic settlement correction race");
        var creator = new EmployeeFinancialService(setup, new FixedClock(now));
        Assert.True((await creator.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        var created = await creator.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "test"
        });
        var productionId = created.Production!.Id;
        var version = EmployeeFinancialService.ProductionVersion(created.Production);
        var barrier = new Task14ProductionReadBarrier();
        var concurrentOptions = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseSqlServer(IsolatedTask14Connection, sql => sql.EnableRetryOnFailure())
            .AddInterceptors(barrier).Options;
        async Task<EmployeeFinancialActionResult> Settle()
        {
            await using var context = new YasinWorkshopDbContext(concurrentOptions);
            return await new EmployeeFinancialService(context, new FixedClock(now.AddHours(1))).CreateSettlementAsync(new CreateEmployeeSettlementRequest
            {
                EmployeeId = employee.Id, SettlementDate = now, Amount = 80m, CreatedBy = "test"
            });
        }
        async Task<EmployeeFinancialActionResult> Correct()
        {
            await using var context = new YasinWorkshopDbContext(concurrentOptions);
            return await new EmployeeFinancialService(context, new FixedClock(now.AddHours(1))).CorrectProductionAsync(new CorrectEmployeeProductionRequest
            {
                EmployeeId = employee.Id, ProductionId = productionId, ExpectedVersion = version,
                Quantity = 0.5m, ActorUserName = "test", IdempotencyKey = $"t14-race-{Guid.NewGuid():N}"
            });
        }
        var results = await Task.WhenAll(Settle(), Correct());
        Assert.True(barrier.BothReadsObserved);
        Assert.True(results[0].IsSuccess, results[0].Message);
        Assert.True(results[1].IsSuccess, results[1].Message);
        var production = await setup.EmployeeProductionEntries.AsNoTracking().SingleAsync(item => item.Id == productionId);
        var allocated = await setup.EmployeeSettlementAllocations.Where(item => item.EmployeeId == employee.Id).SumAsync(item => item.Amount);
        var outstanding = await setup.EmployeeDebts.Where(item => item.EmployeeId == employee.Id && item.Status == "Open").SumAsync(item => (decimal?)item.OutstandingAmount) ?? 0m;
        Assert.InRange(allocated, 0m, 80m);
        Assert.Equal(80m, allocated + outstanding);
        Assert.Equal(production.CalculatedAmount - allocated - outstanding, (await creator.GetStatementAsync(employee.Id, 2026, 5))!.DerivedBalance);
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_IncreaseWithOpenDebtPreservesRecoveryHistory()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseSqlServer(IsolatedTask14Connection).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Synthetic protected correction");
        var service = new EmployeeFinancialService(dbContext, new FixedClock(now));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest
        {
            EmployeeId = employee.Id, SettlementDate = now, Amount = 150m, CreatedBy = "test"
        })).IsSuccess);
        var production = await service.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "test"
        });
        var recovery = await dbContext.EmployeeDebtRecoveries.SingleAsync(item => item.EmployeeId == employee.Id);
        var request = new CorrectEmployeeProductionRequest
        {
            EmployeeId = employee.Id, ProductionId = production.Production!.Id,
            ExpectedVersion = EmployeeFinancialService.ProductionVersion(production.Production),
            Quantity = 1.5m, ActorUserName = "test", IdempotencyKey = $"t14-protected-{Guid.NewGuid():N}"
        };
        Assert.Equal(-50m, (await service.GetStatementAsync(employee.Id, 2026, 5))!.DerivedBalance);
        var corrected = await service.CorrectProductionAsync(request);
        Assert.True(corrected.IsSuccess, corrected.Message);
        Assert.Equal(150m, (await dbContext.EmployeeProductionEntries.SingleAsync(item => item.Id == production.Production.Id)).CalculatedAmount);
        var preserved = await dbContext.EmployeeDebtRecoveries.SingleAsync(item => item.EmployeeId == employee.Id);
        Assert.Equal(recovery.Id, preserved.Id);
        Assert.Equal(100m, preserved.Amount);
        Assert.Equal(0m, (await service.GetStatementAsync(employee.Id, 2026, 5))!.DerivedBalance);
        Assert.Equal(50m, (await dbContext.EmployeeDebts.SingleAsync(item => item.EmployeeId == employee.Id)).OutstandingAmount);
        Assert.Equal(1, await dbContext.AuditLogs.CountAsync(item => item.EntityName == "employee_production_entries" && item.EntityId == production.Production.Id.ToString()));
        var settlement = await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = now, Amount = 50m, CreatedBy = "test" });
        Assert.True(settlement.IsSuccess, settlement.Message);
        Assert.Equal(0m, settlement.Settlement!.TotalAllocated);
    }

    [IsolatedTask14Sql]
    public async Task IsolatedTask14Sql_FailedSettlementRollsBackAllFinancialRows()
    {
        var interceptor = new ThrowAfterSettlementSqlInterceptor();
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseSqlServer(IsolatedTask14Connection)
            .AddInterceptors(interceptor)
            .Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        await VerifyIsolatedTask14DatabaseAsync(dbContext);
        var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var employee = await CreateEmployeeAsync(dbContext, $"T14-{Guid.NewGuid():N}"[..20], "Synthetic rollback test");
        var service = new EmployeeFinancialService(dbContext, new FixedClock(now));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        Assert.True((await service.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "test"
        })).IsSuccess);
        interceptor.Enabled = true;
        var failure = await Assert.ThrowsAsync<DbUpdateException>(() => service.CreateSettlementAsync(new CreateEmployeeSettlementRequest
        {
            EmployeeId = employee.Id, SettlementDate = now, Amount = 120m, CreatedBy = "test"
        }));
        Assert.IsType<InvalidOperationException>(failure.InnerException);
        Assert.True(interceptor.Executed);
        dbContext.ChangeTracker.Clear();
        Assert.Equal(0, await dbContext.EmployeeSettlements.CountAsync(item => item.EmployeeId == employee.Id));
        Assert.Equal(0, await dbContext.EmployeeSettlementAllocations.CountAsync(item => item.EmployeeId == employee.Id));
        Assert.Equal(0, await dbContext.EmployeeDebts.CountAsync(item => item.EmployeeId == employee.Id));
        Assert.Equal(100m, (await dbContext.EmployeeProductionEntries.SingleAsync(item => item.EmployeeId == employee.Id)).CalculatedAmount);
    }

    [Fact]
    public async Task CreateEmployee_StoresEmployeeAndRejectsDuplicateCode()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var service = new EmployeeOperationalService(dbContext);

        var created = await service.CreateEmployeeAsync(new CreateEmployeeRequest
        {
            EmployeeCode = "EMP-1001",
            Name = "Ali Ahmed",
            Phone = "0501111111",
            WhatsApp = "0501111111",
            EmployeeType = "Piece",
            Status = "Active",
            Notes = "Primary production worker"
        });

        Assert.True(created.IsSuccess);
        Assert.NotNull(created.Employee);
        Assert.Equal("EMP-1001", created.Employee!.EmployeeCode);

        var duplicate = await service.CreateEmployeeAsync(new CreateEmployeeRequest
        {
            EmployeeCode = "EMP-1001",
            Name = "Another Worker",
            Phone = "0502222222",
            EmployeeType = "Salary",
            Status = "Active"
        });

        Assert.False(duplicate.IsSuccess);
        Assert.Contains("already exists", duplicate.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ListEmployees_FiltersByTypeAndStatus()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var service = new EmployeeOperationalService(dbContext);

        await service.CreateEmployeeAsync(new CreateEmployeeRequest
        {
            EmployeeCode = "EMP-2001",
            Name = "Worker A",
            Phone = "0503333333",
            EmployeeType = "Piece",
            Status = "Active"
        });

        await service.CreateEmployeeAsync(new CreateEmployeeRequest
        {
            EmployeeCode = "EMP-2002",
            Name = "Worker B",
            Phone = "0504444444",
            EmployeeType = "Salary",
            Status = "Stopped"
        });

        var pieceEmployees = await service.ListEmployeesAsync(status: "Active");
        var salaryStopped = await service.ListEmployeesAsync(type: "Salary", status: "Stopped");

        Assert.Equal(1, pieceEmployees.Count(x => x.EmployeeType == "Piece"));
        Assert.Single(salaryStopped);
        Assert.Equal("Worker B", salaryStopped[0].Name);
    }

    [Fact]
    public async Task CreateEmployee_AllowsSameNameButRejectsDuplicateCode()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var service = new EmployeeOperationalService(dbContext);

        var first = await service.CreateEmployeeAsync(new CreateEmployeeRequest
        {
            EmployeeCode = "EMP-3001",
            Name = "محمد علي",
            EmployeeType = "Piece",
            Status = "Active"
        });

        var second = await service.CreateEmployeeAsync(new CreateEmployeeRequest
        {
            EmployeeCode = "EMP-3002",
            Name = "محمد علي",
            EmployeeType = "Salary",
            Status = "Active"
        });

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal(2, await dbContext.Employees.CountAsync());
    }

    [Fact]
    public async Task EmployeeSync_RejectsOldBaseVersionAndReplaysIdempotently()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var service = new EmployeeSyncService(dbContext);

        var created = await service.ApplyEmployeeSyncAsync(new EmployeeSyncRequest
        {
            OperationId = Guid.NewGuid(),
            ClientId = Guid.NewGuid(),
            EntityType = "employee",
            EntityId = string.Empty,
            OperationType = "create",
            Payload = "{\"employeeCode\":\"EMP-9001\",\"name\":\"Worker One\",\"phone\":\"0500000001\",\"whatsApp\":\"967700000001\",\"email\":\"worker@example.com\",\"employeeType\":\"Piece\",\"status\":\"Active\",\"startDate\":\"2026-05-10\",\"pieceUnitRate\":12.5}",
            BaseVersion = string.Empty,
            IdempotencyKey = "emp-sync-9001"
        });

        Assert.True(created.IsSuccess);
        Assert.Equal("success", created.ResultCode, ignoreCase: true);

        var employee = await dbContext.Employees.SingleAsync(x => x.EmployeeCode == "EMP-9001");
        Assert.Equal("967700000001", employee.WhatsApp);
        Assert.Equal("worker@example.com", employee.Email);
        Assert.Equal(new DateTime(2026, 5, 10), employee.StartDate);
        Assert.Null(employee.EndDate);
        var initialPeriod = await dbContext.EmployeeEmploymentPeriods.SingleAsync(item => item.EmployeeId == employee.Id);
        Assert.Equal(employee.StartDate, initialPeriod.StartDate);
        Assert.Null(initialPeriod.EndDate);
        var now = DateTime.UtcNow;
        var createCompensation = await dbContext.EmployeeMonthlyCompensations.SingleAsync(x => x.EmployeeId == employee.Id);
        Assert.Equal(12.5m, createCompensation.Amount);
        var stale = await service.ApplyEmployeeSyncAsync(new EmployeeSyncRequest
        {
            OperationId = Guid.NewGuid(),
            ClientId = Guid.NewGuid(),
            EntityType = "employee",
            EntityId = employee.Id.ToString(),
            OperationType = "update",
            Payload = "{\"employeeCode\":\"EMP-9001\",\"name\":\"Worker One Updated\",\"phone\":\"0500000002\",\"employeeType\":\"Piece\",\"status\":\"Active\",\"endDate\":\"2026-06-10\"}",
            BaseVersion = "stale-version",
            IdempotencyKey = "emp-sync-9001-old"
        });

        Assert.False(stale.IsSuccess);
        Assert.Equal("conflict", stale.ResultCode, ignoreCase: true);

        var replay = await service.ApplyEmployeeSyncAsync(new EmployeeSyncRequest
        {
            OperationId = Guid.NewGuid(),
            ClientId = Guid.NewGuid(),
            EntityType = "employee",
            EntityId = employee.Id.ToString(),
            OperationType = "update",
            Payload = "{\"employeeCode\":\"EMP-9001\",\"name\":\"Worker One Updated\",\"phone\":\"0500000002\",\"employeeType\":\"Piece\",\"status\":\"Active\",\"endDate\":\"2026-06-10\"}",
            BaseVersion = created.ServerVersion,
            IdempotencyKey = "emp-sync-9001-repeat"
        });

        Assert.True(replay.IsSuccess);
        Assert.Equal("success", replay.ResultCode, ignoreCase: true);
        Assert.Equal(new DateTime(2026, 5, 10), employee.StartDate);
        Assert.Equal(new DateTime(2026, 6, 10), employee.EndDate);
        Assert.Equal(new DateTime(2026, 6, 10), initialPeriod.EndDate);

        var idempotentReplay = await service.ApplyEmployeeSyncAsync(new EmployeeSyncRequest
        {
            OperationId = Guid.NewGuid(),
            ClientId = Guid.NewGuid(),
            EntityType = "employee",
            EntityId = employee.Id.ToString(),
            OperationType = "update",
            Payload = "{\"employeeCode\":\"EMP-9001\",\"name\":\"Worker One Updated\",\"phone\":\"0500000002\",\"employeeType\":\"Piece\",\"status\":\"Active\"}",
            BaseVersion = created.ServerVersion,
            IdempotencyKey = "emp-sync-9001-repeat"
        });

        Assert.True(idempotentReplay.IsSuccess);
        Assert.Equal("replay", idempotentReplay.ResultCode, ignoreCase: true);
        Assert.Equal(1, await dbContext.Employees.CountAsync(x => x.EmployeeCode == "EMP-9001"));

        var changedCodeRehire = await service.ApplyEmployeeSyncAsync(new EmployeeSyncRequest
        {
            OperationId = Guid.NewGuid(), ClientId = Guid.NewGuid(), EntityType = "employee",
            EntityId = employee.Id.ToString(), OperationType = "update",
            Payload = "{\"employeeCode\":\"EMP-OTHER\",\"name\":\"Worker One Updated\",\"employeeType\":\"Piece\",\"startDate\":\"2026-07-01\"}",
            BaseVersion = replay.ServerVersion, IdempotencyKey = "emp-sync-9001-rehire-wrong-code"
        });
        Assert.False(changedCodeRehire.IsSuccess);
        Assert.Equal("EMP-9001", employee.EmployeeCode);
        Assert.Equal(1, await dbContext.EmployeeEmploymentPeriods.CountAsync(item => item.EmployeeId == employee.Id));

        var rehireRequest = new EmployeeSyncRequest
        {
            OperationId = Guid.NewGuid(), ClientId = Guid.NewGuid(), EntityType = "employee",
            EntityId = employee.Id.ToString(), OperationType = "update",
            Payload = "{\"employeeCode\":\"EMP-9001\",\"name\":\"Worker One Updated\",\"employeeType\":\"Piece\",\"status\":\"Active\",\"startDate\":\"2026-07-01\",\"endDate\":null}",
            BaseVersion = replay.ServerVersion, IdempotencyKey = "emp-sync-9001-rehire"
        };
        var rehired = await service.ApplyEmployeeSyncAsync(rehireRequest);
        var rehireReplay = await service.ApplyEmployeeSyncAsync(rehireRequest);
        Assert.True(rehired.IsSuccess);
        Assert.True(rehireReplay.IsSuccess);
        Assert.Equal("replay", rehireReplay.ResultCode);
        Assert.Equal(employee.Id, rehired.Employee!.Id);
        Assert.Equal("EMP-9001", rehired.Employee.EmployeeCode);
        Assert.Equal(new DateTime(2026, 7, 1), employee.StartDate);
        Assert.Null(employee.EndDate);
        Assert.Equal(2, await dbContext.EmployeeEmploymentPeriods.CountAsync(item => item.EmployeeId == employee.Id));
        Assert.Equal(new DateTime(2026, 6, 10), initialPeriod.EndDate);
    }

    [Fact]
    public async Task MonthlyCompensation_InheritsPreviousMonthAndKeepsHistoricalMonthsIndependent()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var employee = await CreateEmployeeAsync(dbContext, "EMP-4001", "Ali");
        var compensationService = new EmployeeFinancialService(dbContext, new FixedClock(new DateTime(2026, 1, 10, 8, 0, 0, DateTimeKind.Utc)));

        var firstMonth = await compensationService.SetMonthlyCompensationAsync(employee.Id, 2026, 1, "Piece", 25m, "SAR");
        Assert.True(firstMonth.IsSuccess);

        var secondMonth = await compensationService.SetMonthlyCompensationAsync(employee.Id, 2026, 2, "Piece", 30m, "SAR");
        Assert.True(secondMonth.IsSuccess);

        var inherited = await compensationService.GetEffectiveCompensationAsync(employee.Id, 2026, 3);
        Assert.NotNull(inherited);
        Assert.Equal(30m, inherited!.Amount);

        var january = await compensationService.GetEffectiveCompensationAsync(employee.Id, 2026, 1);
        Assert.NotNull(january);
        Assert.Equal(25m, january!.Amount);
    }

    [Fact]
    public async Task DailyProduction_UsesOperationMonthRateAndCalculatesAmount()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var employee = await CreateEmployeeAsync(dbContext, "EMP-5001", "Production Worker");
        var service = new EmployeeFinancialService(dbContext, new FixedClock(new DateTime(2026, 2, 10, 9, 0, 0, DateTimeKind.Utc)));

        var contract = await service.SetMonthlyCompensationAsync(employee.Id, 2026, 2, "Piece", 12m, "SAR");
        Assert.True(contract.IsSuccess);

        var production = await service.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id,
            OperationDate = new DateTime(2026, 2, 15),
            Quantity = 12,
            ResolvedUnitRate = 12m,
            CreatedBy = "ops-1",
            Notes = "Late entry test"
        });

        Assert.True(production.IsSuccess);
        Assert.Equal(144m, production.Production!.CalculatedAmount);
        Assert.Equal(2026, production.Production.OperationDate.Year);
        Assert.Equal(2, production.Production.OperationDate.Month);
        Assert.Equal("ops-1", production.Production.CreatedBy);
    }

    [Fact]
    public async Task DailyProduction_UsesOfficialPieceRate500AndPreservesHistoricalValue()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var employee = await CreateEmployeeAsync(dbContext, "EMP-5005", "Official Rate Worker");
        var service = new EmployeeFinancialService(dbContext, new FixedClock(new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc)));

        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 12, "Piece", 500m, "SAR")).IsSuccess);

        var first = await service.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id,
            OperationDate = new DateTime(2026, 12, 7),
            Quantity = 10,
            ResolvedUnitRate = 1m,
            CreatedBy = "admin",
            Notes = "Flutter must not control the unit rate"
        });

        Assert.True(first.IsSuccess);
        Assert.Equal(500m, first.Production!.ResolvedUnitRate);
        Assert.Equal(5000m, first.Production.CalculatedAmount);

        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2027, 1, "Piece", 600m, "SAR")).IsSuccess);

        var reloaded = await dbContext.EmployeeProductionEntries.SingleAsync(x => x.Id == first.Production.Id);
        Assert.Equal(500m, reloaded.ResolvedUnitRate);
        Assert.Equal(5000m, reloaded.CalculatedAmount);
    }

    [Fact]
    public async Task ExistingSettlementDebtRecovery_CorrectionReversesOnlyTheUncoveredRecovery()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        var employee = await CreateEmployeeAsync(dbContext, "EMP-RECOVERY-PROBE", "Recovery probe");
        var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var service = new EmployeeFinancialService(dbContext, new FixedClock(now));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest
        {
            EmployeeId = employee.Id, SettlementDate = now, Amount = 100m, CreatedBy = "manager"
        })).IsSuccess);
        var afterAdvance = await service.GetStatementAsync(employee.Id, 2026, 5);
        Assert.Equal(0m, afterAdvance!.ProductionEarnings);
        Assert.Equal(100m, afterAdvance.DebtCreated);
        Assert.Equal(100m, afterAdvance.OutstandingDebt);
        Assert.Equal(-100m, afterAdvance.DerivedBalance);
        var production = await service.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "manager"
        });
        Assert.True(production.IsSuccess);
        var correction = new CorrectEmployeeProductionRequest
        {
            EmployeeId = employee.Id, ProductionId = production.Production!.Id,
            ExpectedVersion = EmployeeFinancialService.ProductionVersion(production.Production),
            Quantity = 0.5m, ActorUserName = "manager", IdempotencyKey = "correct-recovery"
        };
        var corrected = await service.CorrectProductionAsync(correction);
        Assert.True(corrected.IsSuccess, corrected.Message);
        Assert.Equal("replay", (await service.CorrectProductionAsync(correction)).Message);
        var deniedIncrease = await service.CorrectProductionAsync(correction with
        {
            ExpectedVersion = EmployeeFinancialService.ProductionVersion(corrected.Production!),
            Quantity = 1.5m, IdempotencyKey = "second-recovery-correction"
        });
        Assert.Equal("already-corrected", deniedIncrease.Message);
        Assert.Equal(50m, (await dbContext.EmployeeProductionEntries.SingleAsync()).CalculatedAmount);
        Assert.Equal(100m, (await dbContext.EmployeeDebtRecoveries.SingleAsync()).Amount);
        Assert.Equal(50m, (await dbContext.EmployeeDebtRecoveryReversals.SingleAsync()).Amount);
        Assert.Single(await dbContext.AuditLogs.Where(item => item.EntityName == "employee_production_entries").ToListAsync());
        var statement = await service.GetStatementAsync(employee.Id, 2026, 5);
        Assert.NotNull(statement);
        Assert.Equal(50m, statement.ProductionEarnings);
        Assert.Equal(50m, statement.DebtRecovery);
        Assert.Equal(50m, statement.OutstandingDebt);
        Assert.Equal(-50m, statement.DerivedBalance);
    }

    [Fact]
    public async Task EmployeeStatement_RecoveryOfPriorMonthDebtDoesNotCountEarningsTwice()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        var employee = await CreateEmployeeAsync(dbContext, "EMP-PRIOR-RECOVERY", "Prior debt recovery");
        var may = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var mayService = new EmployeeFinancialService(dbContext, new FixedClock(may));
        Assert.True((await mayService.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        Assert.True((await mayService.CreateSettlementAsync(new CreateEmployeeSettlementRequest
        {
            EmployeeId = employee.Id, SettlementDate = may, Amount = 100m, CreatedBy = "manager"
        })).IsSuccess);
        var june = new DateTime(2026, 6, 10, 8, 0, 0, DateTimeKind.Utc);
        var juneService = new EmployeeFinancialService(dbContext, new FixedClock(june));
        Assert.True((await juneService.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = june, Quantity = 1m, CreatedBy = "worker"
        })).IsSuccess);
        var mayStatement = await juneService.GetStatementAsync(employee.Id, 2026, 5);
        var juneStatement = await juneService.GetStatementAsync(employee.Id, 2026, 6);
        Assert.Equal(-100m, mayStatement!.DerivedBalance);
        Assert.Equal(100m, juneStatement!.ProductionEarnings);
        Assert.Equal(100m, juneStatement.DebtRecovery);
        Assert.Equal(0m, juneStatement.DerivedBalance);
        Assert.Equal(0m, juneStatement.OutstandingDebt);
    }

    [Fact]
    public async Task EmployeeStatement_BackdatedProductionDoesNotMoveRecoveryIntoAnotherMonth()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        var employee = await CreateEmployeeAsync(dbContext, "EMP-BACKDATED-RECOVERY", "Backdated recovery");
        var may = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var mayService = new EmployeeFinancialService(dbContext, new FixedClock(may));
        Assert.True((await mayService.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        Assert.True((await mayService.CreateSettlementAsync(new CreateEmployeeSettlementRequest
        {
            EmployeeId = employee.Id, SettlementDate = may, Amount = 100m, CreatedBy = "manager"
        })).IsSuccess);
        var juneService = new EmployeeFinancialService(dbContext, new FixedClock(may.AddMonths(1)));
        Assert.True((await juneService.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = may, Quantity = 1m, CreatedBy = "worker"
        })).IsSuccess);
        var mayStatement = await juneService.GetStatementAsync(employee.Id, 2026, 5);
        var juneStatement = await juneService.GetStatementAsync(employee.Id, 2026, 6);
        Assert.Equal(0m, mayStatement!.DerivedBalance);
        Assert.Equal(0m, juneStatement!.DerivedBalance);
    }

    [Fact]
    public async Task EmployeeStatement_PartialRecoveryDoesNotCountOpenDebtTwice()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        var employee = await CreateEmployeeAsync(dbContext, "EMP-PARTIAL-RECOVERY", "Partial recovery");
        var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var service = new EmployeeFinancialService(dbContext, new FixedClock(now));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest
        {
            EmployeeId = employee.Id, SettlementDate = now, Amount = 100m, CreatedBy = "manager"
        })).IsSuccess);
        Assert.True((await service.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = now, Quantity = 0.5m, CreatedBy = "worker"
        })).IsSuccess);
        var partial = await service.GetStatementAsync(employee.Id, 2026, 5);
        Assert.Equal(50m, partial!.ProductionEarnings);
        Assert.Equal(50m, partial.DebtRecovery);
        Assert.Equal(50m, partial.OutstandingDebt);
        Assert.Equal(-50m, partial.DerivedBalance);
        Assert.True((await service.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = now, Quantity = 0.5m, CreatedBy = "worker"
        })).IsSuccess);
        var complete = await service.GetStatementAsync(employee.Id, 2026, 5);
        Assert.Equal(0m, complete!.OutstandingDebt);
        Assert.Equal(0m, complete.DerivedBalance);
    }

    [Fact]
    public async Task Settlement_DoesNotReuseProductionConsumedByDebtRecovery()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        var employee = await CreateEmployeeAsync(dbContext, "EMP-REUSE-PROBE", "Reuse probe");
        var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var service = new EmployeeFinancialService(dbContext, new FixedClock(now));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest
        {
            EmployeeId = employee.Id, SettlementDate = now, Amount = 100m, CreatedBy = "manager"
        })).IsSuccess);
        var production = await service.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "worker"
        });
        Assert.True(production.IsSuccess);
        var second = await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest
        {
            EmployeeId = employee.Id, SettlementDate = now, Amount = 100m, CreatedBy = "manager"
        });
        Assert.True(second.IsSuccess);
        Assert.Equal(0m, second.Settlement!.TotalAllocated);
        Assert.Equal("Partial", second.Settlement.Status);
        var recovery = await dbContext.EmployeeDebtRecoveries.SingleAsync();
        Assert.Equal(production.Production!.Id.ToString(), recovery.SourceReference);
        Assert.Equal(100m, recovery.Amount);
        Assert.Empty(await dbContext.EmployeeSettlementAllocations.ToListAsync());
        Assert.Equal(100m, (await dbContext.EmployeeDebts.SingleAsync(item => item.Status == "Open")).OutstandingAmount);
    }

    [Fact]
    public async Task Settlement_AllocatesOnlyProductionRemainingAfterPartialRecovery()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        var employee = await CreateEmployeeAsync(dbContext, "EMP-PARTIAL-ALLOC", "Partial allocation");
        var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var service = new EmployeeFinancialService(dbContext, new FixedClock(now));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest
        {
            EmployeeId = employee.Id, SettlementDate = now, Amount = 40m, CreatedBy = "manager"
        })).IsSuccess);
        var production = await service.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "worker"
        });
        Assert.True(production.IsSuccess);
        var settlement = await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest
        {
            EmployeeId = employee.Id, SettlementDate = now, Amount = 60m, CreatedBy = "manager"
        });
        Assert.True(settlement.IsSuccess);
        Assert.Equal(60m, settlement.Settlement!.TotalAllocated);
        Assert.Equal(40m, (await dbContext.EmployeeDebtRecoveries.SingleAsync()).Amount);
        Assert.Equal(60m, (await dbContext.EmployeeSettlementAllocations.SingleAsync()).Amount);
        Assert.Equal(0m, (await service.GetStatementAsync(employee.Id, 2026, 5))!.DerivedBalance);
    }

    [Fact]
    public async Task Settlement_ReplayDoesNotDuplicateAllocationOrShortfall()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        var employee = await CreateEmployeeAsync(dbContext, "EMP-SETTLE-REPLAY", "Settlement replay");
        var date = new DateTime(2026, 5, 10);
        var service = new EmployeeFinancialService(dbContext, new FixedClock(date));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        Assert.True((await service.CreateProductionAsync(new CreateEmployeeProductionRequest { EmployeeId = employee.Id, OperationDate = date, Quantity = 1m })).IsSuccess);
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = date, Amount = 40m })).IsSuccess);
        var request = new CreateEmployeeSettlementRequest { EmployeeId = employee.Id, SettlementDate = date, Amount = 70m, IdempotencyKey = "settlement-replay" };
        var created = await service.CreateSettlementAsync(request);
        var replay = await service.CreateSettlementAsync(request);
        Assert.True(created.IsSuccess);
        Assert.True(replay.IsSuccess);
        Assert.Equal("replay", replay.Message);
        Assert.Equal(created.Settlement!.Id, replay.Settlement!.Id);
        Assert.False((await service.CreateSettlementAsync(request with { Amount = 71m })).IsSuccess);
        Assert.Equal(2, await dbContext.EmployeeSettlements.CountAsync());
        Assert.Equal(100m, await dbContext.EmployeeSettlementAllocations.SumAsync(item => item.Amount));
        Assert.Equal(10m, (await dbContext.EmployeeDebts.SingleAsync()).Amount);
    }

    [Fact]
    public async Task Settlement_AllocatesRemainingProductionWithoutChangingFirstAllocation()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        var employee = await CreateEmployeeAsync(dbContext, "EMP-ALLOCATION-LIMIT", "Allocation limit");
        var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var service = new EmployeeFinancialService(dbContext, new FixedClock(now));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        Assert.True((await service.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "worker"
        })).IsSuccess);
        Assert.True((await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest
        {
            EmployeeId = employee.Id, SettlementDate = now, Amount = 40m, CreatedBy = "manager"
        })).IsSuccess);
        var originalAllocation = await dbContext.EmployeeSettlementAllocations.SingleAsync();
        var next = await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest
        {
            EmployeeId = employee.Id, SettlementDate = now, Amount = 60m, CreatedBy = "manager"
        });
        Assert.True(next.IsSuccess);
        Assert.Equal(2, await dbContext.EmployeeSettlements.CountAsync());
        var allocation = await dbContext.EmployeeSettlementAllocations.SingleAsync(item => item.Id == originalAllocation.Id);
        Assert.Equal(originalAllocation.Id, allocation.Id);
        Assert.Equal(40m, allocation.Amount);
        Assert.Equal(100m, await dbContext.EmployeeSettlementAllocations.SumAsync(item => item.Amount));
        Assert.Empty(await dbContext.EmployeeDebts.ToListAsync());
        Assert.Equal(0m, (await service.GetStatementAsync(employee.Id, 2026, 5))!.DerivedBalance);
    }

    [Fact]
    public async Task ProductionCorrection_PreservesIdentityAuditWindowAndIdempotency()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        var employee = await CreateEmployeeAsync(dbContext, "EMP-CORRECT-PROBE", "Correction worker");
        var firstSaved = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var creator = new EmployeeFinancialService(dbContext, new FixedClock(firstSaved));
        Assert.True((await creator.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        var created = await creator.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = firstSaved.Date, Quantity = 1m, CreatedBy = "worker"
        });
        var original = created.Production!;
        var request = new CorrectEmployeeProductionRequest
        {
            EmployeeId = employee.Id, ProductionId = original.Id,
            ExpectedVersion = EmployeeFinancialService.ProductionVersion(original), Quantity = 2m,
            Reason = "wrong quantity", ActorUserName = "worker", IdempotencyKey = "production-correction-one"
        };
        var service = new EmployeeFinancialService(dbContext, new FixedClock(firstSaved.AddHours(23)));
        var corrected = await service.CorrectProductionAsync(request);
        Assert.True(corrected.IsSuccess);
        Assert.Equal(original.Id, corrected.Production!.Id);
        Assert.Equal(firstSaved.Date, corrected.Production.OperationDate);
        Assert.Equal(firstSaved, corrected.Production.FirstSavedAt);
        Assert.Equal(200m, corrected.Production.CalculatedAmount);
        var increasedStatement = await service.GetStatementAsync(employee.Id, 2026, 5);
        Assert.Equal(200m, increasedStatement!.ProductionEarnings);
        Assert.Equal(200m, increasedStatement.DerivedBalance);
        Assert.Equal("replay", (await service.CorrectProductionAsync(request)).Message);
        Assert.Equal("conflict", (await service.CorrectProductionAsync(request with { Quantity = 3m })).Message);
        Assert.Equal("already-corrected", (await service.CorrectProductionAsync(request with { IdempotencyKey = "stale" })).Message);
        var boundaryService = new EmployeeFinancialService(dbContext, new FixedClock(firstSaved.AddHours(24)));
        var boundary = await boundaryService.CorrectProductionAsync(request with
        {
            ExpectedVersion = EmployeeFinancialService.ProductionVersion(corrected.Production),
            Quantity = 2.5m, IdempotencyKey = "exact-24-hours"
        });
        Assert.Equal("already-corrected", boundary.Message);
        var afterWindow = new EmployeeFinancialService(dbContext, new FixedClock(firstSaved.AddHours(25)));
        var next = request with { ExpectedVersion = EmployeeFinancialService.ProductionVersion(corrected.Production), Quantity = 0.5m, IdempotencyKey = "second" };
        Assert.Equal("already-corrected", (await afterWindow.CorrectProductionAsync(next with { IsPrivileged = true, ActorUserName = "manager" })).Message);
        Assert.Equal(1, await dbContext.AuditLogs.CountAsync(item => item.EntityName == "employee_production_entries" && item.Action == "correct"));
        var audit = await dbContext.AuditLogs.SingleAsync(item => item.EntityName == "employee_production_entries" && item.ActorUserName == "worker");
        Assert.Contains("100", audit.BeforeJson);
        Assert.Contains("200", audit.AfterJson);
        Assert.Equal("wrong quantity", audit.Reason);
    }

    [Fact]
    public async Task ProductionCorrection_PreservesAllocationAndRejectsInProgressSettlement()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        var employee = await CreateEmployeeAsync(dbContext, "EMP-SETTLE-PROBE", "Settlement probe");
        var now = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var service = new EmployeeFinancialService(dbContext, new FixedClock(now));
        Assert.True((await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR")).IsSuccess);
        var production = await service.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "worker"
        });
        var settlement = await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest
        {
            EmployeeId = employee.Id, SettlementDate = now, Amount = 50m, CreatedBy = "manager"
        });
        Assert.True(settlement.IsSuccess);
        var allocation = await dbContext.EmployeeSettlementAllocations.SingleAsync();
        var request = new CorrectEmployeeProductionRequest
        {
            EmployeeId = employee.Id, ProductionId = production.Production!.Id,
            ExpectedVersion = EmployeeFinancialService.ProductionVersion(production.Production),
            Quantity = 0.25m, ActorUserName = "manager", IdempotencyKey = "settled-correction"
        };
        Assert.True((await service.CorrectProductionAsync(request)).IsSuccess);
        Assert.Equal(50m, (await dbContext.EmployeeSettlementAllocations.SingleAsync()).Amount);
        Assert.Equal(allocation.Id, (await dbContext.EmployeeSettlementAllocations.SingleAsync()).Id);
        Assert.Equal(25m, (await dbContext.EmployeeProductionEntries.SingleAsync()).CalculatedAmount);
        Assert.Single(await dbContext.IdempotencyKeys.Where(item => item.OperationScope == "employee-production-correction").ToListAsync());
        var other = await service.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id, OperationDate = now, Quantity = 1m, CreatedBy = "worker"
        });
        dbContext.EmployeeSettlements.Add(new EmployeeSettlement
        {
            Id = Guid.NewGuid(), EmployeeId = employee.Id, SettlementDate = now, Status = "Created", CreatedAt = now, CreatedBy = "manager"
        });
        await dbContext.SaveChangesAsync();
        Assert.Equal("financial-reconciliation-required", (await service.CorrectProductionAsync(request with
        {
            ProductionId = other.Production!.Id, ExpectedVersion = EmployeeFinancialService.ProductionVersion(other.Production), IdempotencyKey = "pending-settlement"
        })).Message);
    }

    [Fact]
    public async Task ProductionCorrection_PrivilegeRequiresAuthenticatedActiveManagerPermission()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        var user = new User { Id = Guid.NewGuid(), UserName = "manager", DisplayName = "Manager", IsActive = true, CreatedAt = DateTime.UtcNow };
        var role = new Role { Id = Guid.NewGuid(), Name = "Manager", IsActive = true, CreatedAt = DateTime.UtcNow };
        var permission = new Permission { Id = Guid.NewGuid(), Code = "employees.production.correct.after24h", IsActive = true, CreatedAt = DateTime.UtcNow };
        dbContext.Users.Add(user);
        dbContext.Roles.Add(role);
        dbContext.Permissions.Add(permission);
        dbContext.UserRoles.Add(new UserRole { Id = Guid.NewGuid(), UserId = user.Id, RoleId = role.Id });
        dbContext.RolePermissions.Add(new RolePermission { Id = Guid.NewGuid(), RoleId = role.Id, PermissionId = permission.Id });
        dbContext.UserScreenPermissions.Add(new UserScreenPermission { Id = Guid.NewGuid(), UserId = user.Id, ScreenKey = "employees" });
        await dbContext.SaveChangesAsync();
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        var claim = new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, user.Id.ToString());
        context.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(new[] { claim }, "test"));
        var method = typeof(YasinWorkshop.Api.Api.EmployeeOperationalEndpoints).GetMethod("CanOverrideProductionWindowAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        async Task<bool> Authorized() => await (Task<bool>)method.Invoke(null, new object[] { context, dbContext, new UserSecurityService(dbContext), CancellationToken.None })!;
        Assert.True(await Authorized());
        role.IsActive = false;
        await dbContext.SaveChangesAsync();
        Assert.False(await Authorized());
        role.IsActive = true;
        permission.IsActive = false;
        await dbContext.SaveChangesAsync();
        Assert.False(await Authorized());
        context.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(new[] { claim }));
        Assert.False(await Authorized());
    }

    [Fact]
    public async Task Production_RequestWithSameIdempotencyKey_IsReplayedWithoutDuplicateRows()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var employee = await CreateEmployeeAsync(dbContext, "EMP-5002", "Repeat Production Worker");
        var service = new EmployeeFinancialService(dbContext, new FixedClock(new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc)));

        var contract = await service.SetMonthlyCompensationAsync(employee.Id, 2026, 5, "Piece", 100m, "SAR");
        Assert.True(contract.IsSuccess);

        var first = await service.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id,
            OperationDate = new DateTime(2026, 5, 12),
            Quantity = 8,
            ResolvedUnitRate = 15m,
            CreatedBy = "ops-1",
            Notes = "Same payload retry",
            IdempotencyKey = "prod-dup-check"
        });

        Assert.True(first.IsSuccess);
        Assert.Equal(1, await dbContext.EmployeeProductionEntries.CountAsync());

        var replay = await service.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id,
            OperationDate = new DateTime(2026, 5, 12),
            Quantity = 8,
            ResolvedUnitRate = 15m,
            CreatedBy = "ops-1",
            Notes = "Same payload retry",
            IdempotencyKey = "prod-dup-check"
        });

        Assert.True(replay.IsSuccess);
        Assert.Equal("replay", replay.Message, ignoreCase: true);
        Assert.Equal(1, await dbContext.EmployeeProductionEntries.CountAsync());
    }

    [Fact]
    public async Task Expense_RequestWithSameIdempotencyKey_IsReplayedWithoutDuplicateRows()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var employee = await CreateEmployeeAsync(dbContext, "EMP-5003", "Repeat Expense Worker");
        var service = new EmployeeFinancialService(dbContext, new FixedClock(new DateTime(2026, 6, 10, 8, 0, 0, DateTimeKind.Utc)));

        var first = await service.CreateExpenseAsync(new CreateEmployeeExpenseRequest
        {
            EmployeeId = employee.Id,
            OperationDate = new DateTime(2026, 6, 14),
            Amount = 185.75m,
            CreatedBy = "ops-1",
            Notes = "Same payload retry",
            IdempotencyKey = "expense-dup-check"
        });

        Assert.True(first.IsSuccess);
        Assert.Equal(1, await dbContext.EmployeeExpenses.CountAsync());

        var replay = await service.CreateExpenseAsync(new CreateEmployeeExpenseRequest
        {
            EmployeeId = employee.Id,
            OperationDate = new DateTime(2026, 6, 14),
            Amount = 185.75m,
            CreatedBy = "ops-1",
            Notes = "Same payload retry",
            IdempotencyKey = "expense-dup-check"
        });

        Assert.True(replay.IsSuccess);
        Assert.Equal("replay", replay.Message, ignoreCase: true);
        Assert.Equal(1, await dbContext.EmployeeExpenses.CountAsync());
    }

    [Fact]
    public async Task Settlement_AllocatesOldestFirstAndCreatesDebtWhenNeeded()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var employee = await CreateEmployeeAsync(dbContext, "EMP-6001", "Settlement Worker");
        var service = new EmployeeFinancialService(dbContext, new FixedClock(new DateTime(2026, 3, 20, 8, 0, 0, DateTimeKind.Utc)));

        await service.SetMonthlyCompensationAsync(employee.Id, 2026, 3, "Piece", 50m, "SAR");
        await service.CreateProductionAsync(new CreateEmployeeProductionRequest
        {
            EmployeeId = employee.Id,
            OperationDate = new DateTime(2026, 3, 5),
            Quantity = 4,
            ResolvedUnitRate = 20m,
            CreatedBy = "ops-1"
        });

        await service.CreateExpenseAsync(new CreateEmployeeExpenseRequest
        {
            EmployeeId = employee.Id,
            OperationDate = new DateTime(2026, 3, 7),
            Amount = 30m,
            CreatedBy = "ops-1",
            Notes = "Draw"
        });

        var settlement = await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest
        {
            EmployeeId = employee.Id,
            SettlementDate = new DateTime(2026, 3, 20),
            Amount = 100m,
            CreatedBy = "ops-1",
            Notes = "Monthly settlement"
        });

        Assert.True(settlement.IsSuccess);
        Assert.True(settlement.Settlement!.TotalAllocated > 0m);
        Assert.Equal(1, await dbContext.EmployeeSettlementAllocations.CountAsync());
    }

    [Fact]
    public async Task Expense_RecordsAmount_And_FirstSavedAt_Immutable()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var employee = await CreateEmployeeAsync(dbContext, "EMP-7001", "Cash Worker");
        var now = new DateTime(2026, 4, 5, 10, 0, 0, DateTimeKind.Utc);
        var service = new EmployeeFinancialService(dbContext, new FixedClock(now));

        var expense = await service.CreateExpenseAsync(new CreateEmployeeExpenseRequest
        {
            EmployeeId = employee.Id,
            OperationDate = new DateTime(2026, 4, 3),
            Amount = 120m,
            CreatedBy = "ops-1"
        });

        Assert.True(expense.IsSuccess);
        Assert.NotNull(expense.Expense);
        Assert.Equal(120m, expense.Expense!.Amount);
        Assert.Equal(now, expense.Expense.FirstSavedAt);

        var allowedUpdate = await service.UpdateExpenseAsync(new UpdateEmployeeExpenseRequest
        {
            ExpenseId = expense.Expense.Id,
            Amount = 200m,
            CreatedBy = "ops-2",
            Reason = "Within window",
            AcceptedByPrivilege = false
        });

        Assert.True(allowedUpdate.IsSuccess);
        Assert.Equal(200m, allowedUpdate.Expense!.Amount);

        var staleExpense = new EmployeeExpense
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee.Id,
            OperationDate = new DateTime(2026, 4, 1),
            Amount = 50m,
            FirstSavedAt = new DateTime(2026, 4, 1, 8, 0, 0, DateTimeKind.Utc),
            CreatedAt = new DateTime(2026, 4, 1, 8, 0, 0, DateTimeKind.Utc),
            UpdatedAt = new DateTime(2026, 4, 1, 8, 0, 0, DateTimeKind.Utc),
            CreatedBy = "ops-old"
        };

        dbContext.EmployeeExpenses.Add(staleExpense);
        await dbContext.SaveChangesAsync();

        var rejectedUpdate = await service.UpdateExpenseAsync(new UpdateEmployeeExpenseRequest
        {
            ExpenseId = staleExpense.Id,
            Amount = 75m,
            CreatedBy = "ops-3",
            Reason = "Late correction",
            AcceptedByPrivilege = false
        });

        Assert.False(rejectedUpdate.IsSuccess);
        Assert.Contains("24", rejectedUpdate.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EmployeeStatement_SeparatesEmploymentPeriodsWithoutSplittingSalaryOrUnassignedHistory()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        var employee = await CreateEmployeeAsync(dbContext, "EMP-PERIOD-STATEMENT", "Period statement");
        var service = new EmployeeOperationalService(dbContext);
        Assert.True((await service.CreateEmploymentPeriodAsync(employee.Id, Guid.NewGuid(), new DateTime(2026, 5, 1), new DateTime(2026, 5, 10))).IsSuccess);
        Assert.True((await service.CreateEmploymentPeriodAsync(employee.Id, Guid.NewGuid(), new DateTime(2026, 5, 20), null)).IsSuccess);
        dbContext.EmployeeProductionEntries.AddRange(
            new EmployeeProductionEntry { Id = Guid.NewGuid(), EmployeeId = employee.Id, OperationDate = new DateTime(2026, 5, 10), Quantity = 2m, CalculatedAmount = 20m },
            new EmployeeProductionEntry { Id = Guid.NewGuid(), EmployeeId = employee.Id, OperationDate = new DateTime(2026, 5, 15), Quantity = 3m, CalculatedAmount = 30m },
            new EmployeeProductionEntry { Id = Guid.NewGuid(), EmployeeId = employee.Id, OperationDate = new DateTime(2026, 5, 20), Quantity = 4m, CalculatedAmount = 40m });
        dbContext.EmployeeExpenses.AddRange(
            new EmployeeExpense { Id = Guid.NewGuid(), EmployeeId = employee.Id, OperationDate = new DateTime(2026, 5, 1), Amount = 5m },
            new EmployeeExpense { Id = Guid.NewGuid(), EmployeeId = employee.Id, OperationDate = new DateTime(2026, 5, 19), Amount = 7m },
            new EmployeeExpense { Id = Guid.NewGuid(), EmployeeId = employee.Id, OperationDate = new DateTime(2026, 5, 21), Amount = 10m });
        dbContext.EmployeeMonthlyCompensations.Add(new EmployeeMonthlyCompensation { Id = Guid.NewGuid(), EmployeeId = employee.Id, Year = 2026, Month = 5, CompensationType = "Salary", Amount = 100m });
        await dbContext.SaveChangesAsync();

        var statement = (await new EmployeeFinancialService(dbContext).GetStatementAsync(employee.Id, 2026, 5))!;
        Assert.Equal(2, statement.EmploymentPeriods.Count);
        Assert.Equal(15m, statement.EmploymentPeriods[0].ProductionExpenseNet);
        Assert.Equal(30m, statement.EmploymentPeriods[1].ProductionExpenseNet);
        Assert.Single(statement.EmploymentPeriods[0].ProductionEntries);
        Assert.Single(statement.EmploymentPeriods[1].ExpenseEntries);
        Assert.Equal(1, statement.UnassignedProductionCount);
        Assert.Equal(1, statement.UnassignedExpenseCount);
        Assert.Equal(23m, statement.UnassignedProductionExpenseNet);
        Assert.Equal(9m, statement.AccountTotalProductionQuantity);
        Assert.Equal(90m, statement.AccountTotalProductionEarnings);
        Assert.Equal(22m, statement.AccountTotalExpenses);
        Assert.Equal(100m, statement.MonthlySalaryEntitlement);
        Assert.Equal(168m, statement.AccountBalance);
        Assert.Equal(168m, statement.DerivedBalance);
    }

    [Fact]
    public async Task EmployeeStatement_UsesOperationDateForProductionAndExpensePeriods()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var employee = await CreateEmployeeAsync(dbContext, "EMP-STMT-1", "Statement Worker");

        dbContext.EmployeeProductionEntries.AddRange(
            new EmployeeProductionEntry
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.Id,
                OperationDate = new DateTime(2026, 2, 5),
                Quantity = 10,
                ResolvedUnitRate = 12m,
                CalculatedAmount = 120m,
                FirstSavedAt = DateTime.UtcNow,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = "ops-1"
            },
            new EmployeeProductionEntry
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.Id,
                OperationDate = new DateTime(2026, 3, 5),
                Quantity = 20,
                ResolvedUnitRate = 12m,
                CalculatedAmount = 240m,
                FirstSavedAt = DateTime.UtcNow,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = "ops-1"
            });

        dbContext.EmployeeExpenses.AddRange(
            new EmployeeExpense
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.Id,
                OperationDate = new DateTime(2026, 2, 6),
                Amount = 30m,
                FirstSavedAt = DateTime.UtcNow,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = "ops-1"
            },
            new EmployeeExpense
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.Id,
                OperationDate = new DateTime(2026, 3, 6),
                Amount = 90m,
                FirstSavedAt = DateTime.UtcNow,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = "ops-1"
            });
        await dbContext.SaveChangesAsync();

        var service = new EmployeeFinancialService(dbContext);
        var february = await service.GetStatementAsync(employee.Id, 2026, 2);

        Assert.NotNull(february);
        Assert.Equal(120m, february!.ProductionEarnings);
        Assert.Equal(30m, february.ExpenseTotal);
        Assert.Single(february.ProductionEntries);
        Assert.Equal(10m, february.ProductionEntries.Single().Quantity);
        Assert.Equal(120m, february.ProductionEntries.Single().CalculatedAmount);
        Assert.Single(february.ExpenseEntries);
        Assert.Equal(30m, february.ExpenseEntries.Single().Amount);
        var pdfHtml = (string)typeof(StatementPdfService)
            .GetMethod("BuildEmployeeStatementHtml", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, new object[] { "Employee", "EMP-STMT-1", "2026-02", february })!;
        Assert.Contains("عدد قطع الشهر", pdfHtml);
        Assert.Contains("صافي الشهر", pdfHtml);
        Assert.Contains("الرصيد التراكمي حتى نهاية الشهر", pdfHtml);

        employee.StartDate = new DateTime(2026, 3, 1);
        await dbContext.SaveChangesAsync();
        var ongoing = (await service.GetStatementAsync(employee.Id, 2026, 3))!;
        Assert.Equal(20m, ongoing.AccountProductionQuantity);
        Assert.Equal(240m, ongoing.AccountProductionEarnings);
        Assert.Equal(90m, ongoing.AccountExpenseTotal);
        Assert.Equal(0m, ongoing.AccountAdjustments);
        Assert.Equal(90m, ongoing.AccountOutsidePeriodNet);
        Assert.True(ongoing.AccountHasOutsidePeriodMovements);
        Assert.Equal(240m, ongoing.AccountBalance);
        Assert.Equal(150m, ongoing.MonthlyNet);

        employee.EndDate = new DateTime(2026, 3, 5);
        await dbContext.SaveChangesAsync();
        var ended = (await service.GetStatementAsync(employee.Id, 2026, 3))!;
        Assert.Equal(20m, ended.AccountProductionQuantity);
        Assert.Equal(240m, ended.AccountProductionEarnings);
        Assert.Equal(0m, ended.AccountExpenseTotal);
        Assert.Equal(0m, ended.AccountAdjustments);
        Assert.Equal(0m, ended.AccountOutsidePeriodNet);
        Assert.True(ended.AccountHasOutsidePeriodMovements);
        Assert.Equal(240m, ended.AccountBalance);
        Assert.Equal(150m, ended.MonthlyNet);
        Assert.Equal(2, await dbContext.EmployeeProductionEntries.CountAsync(item => item.EmployeeId == employee.Id));
        Assert.Equal(2, await dbContext.EmployeeExpenses.CountAsync(item => item.EmployeeId == employee.Id));

        employee.EndDate = new DateTime(2026, 2, 1);
        await dbContext.SaveChangesAsync();
        var invalidPeriod = (await service.GetStatementAsync(employee.Id, 2026, 3))!;
        Assert.False(invalidPeriod.AccountPeriodValid);
        Assert.Equal(30m, invalidPeriod.AccountProductionQuantity);
        Assert.Equal(240m, invalidPeriod.AccountBalance);
    }

    [Theory]
    [InlineData(100, 80, 20)]
    [InlineData(30, 50, -20)]
    public async Task EmployeeStatement_EmploymentEndPreservesSignedBalanceAndHistory(int productionAmount, int expenseAmount, int expectedBalance)
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var dbContext = new YasinWorkshopDbContext(options);
        var employee = await CreateEmployeeAsync(dbContext, $"EMP-END-{Guid.NewGuid():N}"[..20], "Employment end test");
        employee.StartDate = new DateTime(2026, 5, 1);
        dbContext.EmployeeProductionEntries.Add(new EmployeeProductionEntry
        {
            Id = Guid.NewGuid(), EmployeeId = employee.Id, OperationDate = new DateTime(2026, 5, 1),
            Quantity = 1m, ResolvedUnitRate = productionAmount, CalculatedAmount = productionAmount,
            FirstSavedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, CreatedBy = "test"
        });
        dbContext.EmployeeExpenses.Add(new EmployeeExpense
        {
            Id = Guid.NewGuid(), EmployeeId = employee.Id, OperationDate = new DateTime(2026, 6, 30),
            Amount = expenseAmount, FirstSavedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, CreatedBy = "test"
        });
        await dbContext.SaveChangesAsync();
        var service = new EmployeeFinancialService(dbContext);
        var ongoing = (await service.GetStatementAsync(employee.Id, 2026, 5))!;
        Assert.Null(ongoing.AccountPeriodEnd);
        Assert.Equal(expectedBalance, ongoing.AccountBalance);
        employee.EndDate = new DateTime(2026, 6, 30);
        await dbContext.SaveChangesAsync();
        var may = (await service.GetStatementAsync(employee.Id, 2026, 5))!;
        var june = (await service.GetStatementAsync(employee.Id, 2026, 6))!;
        Assert.Equal(productionAmount, may.MonthlyNet);
        Assert.Equal(-expenseAmount, june.MonthlyNet);
        Assert.Equal(expectedBalance, june.AccountBalance);
        Assert.Equal(productionAmount, june.AccountProductionEarnings);
        Assert.Equal(expenseAmount, june.AccountExpenseTotal);
        Assert.False(june.AccountHasOutsidePeriodMovements);
        Assert.Single(await dbContext.EmployeeProductionEntries.Where(item => item.EmployeeId == employee.Id).ToListAsync());
        Assert.Single(await dbContext.EmployeeExpenses.Where(item => item.EmployeeId == employee.Id).ToListAsync());
        Assert.Empty(await dbContext.EmployeeSettlements.Where(item => item.EmployeeId == employee.Id).ToListAsync());
        Assert.Empty(await dbContext.EmployeeDebts.Where(item => item.EmployeeId == employee.Id).ToListAsync());
    }

    [Fact]
    public async Task SqlServerRetryingStrategy_SavesProductionExpenseDebtAndReplayAtomically()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseSqlServer(SqlServerTestConnection, sql => sql.EnableRetryOnFailure())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        if (!await dbContext.Database.CanConnectAsync())
        {
            return;
        }

        Assert.Contains("Retrying", dbContext.Database.CreateExecutionStrategy().GetType().Name, StringComparison.OrdinalIgnoreCase);

        var strategy = dbContext.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync();
            try
            {
                var suffix = Guid.NewGuid().ToString("N");
                var now = new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc);
                var employee = new Employee
                {
                    Id = Guid.NewGuid(),
                    EmployeeCode = $"EMP-SQL-{suffix[..8]}",
                    Name = "SQL Retry Worker",
                    WhatsApp = "967777123456",
                    EmployeeType = "Piece",
                    Status = "Active",
                    IsArchived = false,
                    CreatedAt = now
                };
                dbContext.Employees.Add(employee);
                await dbContext.SaveChangesAsync();

                dbContext.EmployeeMonthlyCompensations.Add(new EmployeeMonthlyCompensation
                {
                    Id = Guid.NewGuid(),
                    EmployeeId = employee.Id,
                    Year = 2026,
                    Month = 12,
                    CompensationType = "Piece",
                    Amount = 50m,
                    Currency = "SAR",
                    IsCurrent = true,
                    CreatedAt = now
                });

                var debt = new EmployeeDebt
                {
                    Id = Guid.NewGuid(),
                    EmployeeId = employee.Id,
                    Amount = 100m,
                    OutstandingAmount = 100m,
                    DebtType = "Shortfall",
                    Status = "Open",
                    Reason = "SQL retry fixture",
                    CreatedAt = now,
                    CreatedBy = "fixture"
                };
                dbContext.EmployeeDebts.Add(debt);
                await dbContext.SaveChangesAsync();

                var service = new EmployeeFinancialService(dbContext, new FixedClock(now));
                var productionKey = $"sql-prod-{suffix}";
                var production = await service.CreateProductionAsync(new CreateEmployeeProductionRequest
                {
                    EmployeeId = employee.Id,
                    OperationDate = new DateTime(2026, 12, 10),
                    Quantity = 4,
                    ResolvedUnitRate = 1m,
                    CreatedBy = "fixture",
                    IdempotencyKey = productionKey
                });

                Assert.True(production.IsSuccess);
                Assert.NotNull(production.Production);
                Assert.Equal(200m, production.Production!.CalculatedAmount);

                var replay = await service.CreateProductionAsync(new CreateEmployeeProductionRequest
                {
                    EmployeeId = employee.Id,
                    OperationDate = new DateTime(2026, 12, 10),
                    Quantity = 4,
                    ResolvedUnitRate = 1m,
                    CreatedBy = "fixture",
                    IdempotencyKey = productionKey
                });

                Assert.True(replay.IsSuccess);
                Assert.Equal("replay", replay.Message, ignoreCase: true);
                Assert.Equal(production.Production.Id, replay.Production!.Id);
                Assert.Equal(1, await dbContext.EmployeeProductionEntries.CountAsync(x => x.Id == production.Production.Id));
                Assert.Equal(1, await dbContext.IdempotencyKeys.CountAsync(x => x.OperationScope == "employee-production" && x.IdempotencyKeyValue == productionKey));
                Assert.Equal(1, await dbContext.EmployeeDebtRecoveries.CountAsync(x => x.SourceType == "production" && x.SourceReference == production.Production.Id.ToString()));

                var expenseKey = $"sql-expense-{suffix}";
                var expense = await service.CreateExpenseAsync(new CreateEmployeeExpenseRequest
                {
                    EmployeeId = employee.Id,
                    OperationDate = new DateTime(2026, 12, 10),
                    Amount = 35m,
                    CreatedBy = "fixture",
                    IdempotencyKey = expenseKey
                });

                Assert.True(expense.IsSuccess);
                Assert.NotNull(expense.Expense);

                var expenseReplay = await service.CreateExpenseAsync(new CreateEmployeeExpenseRequest
                {
                    EmployeeId = employee.Id,
                    OperationDate = new DateTime(2026, 12, 10),
                    Amount = 35m,
                    CreatedBy = "fixture",
                    IdempotencyKey = expenseKey
                });

                Assert.True(expenseReplay.IsSuccess);
                Assert.Equal("replay", expenseReplay.Message, ignoreCase: true);
                Assert.Equal(expense.Expense.Id, expenseReplay.Expense!.Id);
                Assert.Equal(1, await dbContext.EmployeeExpenses.CountAsync(x => x.Id == expense.Expense.Id));
                Assert.Equal(1, await dbContext.IdempotencyKeys.CountAsync(x => x.OperationScope == "employee-expense" && x.IdempotencyKeyValue == expenseKey));
            }
            finally
            {
                await transaction.RollbackAsync();
            }
        });
    }

    [Fact]
    public async Task SqlServerRetryingStrategy_RollsBackProductionAndDebtRecoveryOnSaveFailure()
    {
        var saveFailureInterceptor = new ThrowOnceSaveChangesInterceptor();
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseSqlServer(SqlServerTestConnection, sql => sql.EnableRetryOnFailure())
            .AddInterceptors(saveFailureInterceptor)
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        if (!await dbContext.Database.CanConnectAsync())
        {
            return;
        }

        var strategy = dbContext.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync();
            try
            {
                var suffix = Guid.NewGuid().ToString("N");
                var now = new DateTime(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc);
                var employee = new Employee
                {
                    Id = Guid.NewGuid(),
                    EmployeeCode = $"EMP-SQL-RB-{suffix[..8]}",
                    Name = "SQL Rollback Worker",
                    EmployeeType = "Piece",
                    Status = "Active",
                    IsArchived = false,
                    CreatedAt = now
                };
                dbContext.Employees.Add(employee);

                dbContext.EmployeeMonthlyCompensations.Add(new EmployeeMonthlyCompensation
                {
                    Id = Guid.NewGuid(),
                    EmployeeId = employee.Id,
                    Year = 2026,
                    Month = 12,
                    CompensationType = "Piece",
                    Amount = 40m,
                    Currency = "SAR",
                    IsCurrent = true,
                    CreatedAt = now
                });

                var debt = new EmployeeDebt
                {
                    Id = Guid.NewGuid(),
                    EmployeeId = employee.Id,
                    Amount = 80m,
                    OutstandingAmount = 80m,
                    DebtType = "Shortfall",
                    Status = "Open",
                    CreatedAt = now,
                    CreatedBy = "fixture"
                };
                dbContext.EmployeeDebts.Add(debt);
                await dbContext.SaveChangesAsync();

                var service = new EmployeeFinancialService(dbContext, new FixedClock(now));
                var productionKey = $"sql-rb-prod-{suffix}";
                saveFailureInterceptor.Enabled = true;

                await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateProductionAsync(new CreateEmployeeProductionRequest
                {
                    EmployeeId = employee.Id,
                    OperationDate = new DateTime(2026, 12, 10),
                    Quantity = 2,
                    ResolvedUnitRate = 1m,
                    CreatedBy = "fixture",
                    IdempotencyKey = productionKey
                }));

                Assert.Equal(0, await dbContext.EmployeeProductionEntries.CountAsync(x => x.EmployeeId == employee.Id));
                Assert.Equal(0, await dbContext.EmployeeDebtRecoveries.CountAsync(x => x.EmployeeId == employee.Id));
                Assert.Equal(0, await dbContext.IdempotencyKeys.CountAsync(x => x.OperationScope == "employee-production" && x.IdempotencyKeyValue == productionKey));
            }
            finally
            {
                await transaction.RollbackAsync();
            }
        });
    }

    private static async Task VerifyIsolatedTask14DatabaseAsync(YasinWorkshopDbContext dbContext)
    {
        await dbContext.Database.OpenConnectionAsync();
        await using var command = dbContext.Database.GetDbConnection().CreateCommand();
        command.CommandText = $"SELECT CASE WHEN {IsolatedTask14IdentityCheck} THEN 1 ELSE 0 END";
        Assert.Equal(1, Convert.ToInt32(await command.ExecuteScalarAsync()));
    }

    public static async Task<Employee> CreateEmployeeAsync(YasinWorkshopDbContext dbContext, string employeeCode, string name)
    {
        var service = new EmployeeOperationalService(dbContext);
        var result = await service.CreateEmployeeAsync(new CreateEmployeeRequest
        {
            EmployeeCode = employeeCode,
            Name = name,
            EmployeeType = "Piece",
            Status = "Active"
        });

        Assert.True(result.IsSuccess, result.Message);
        return result.Employee!;
    }

    private sealed class Task14DebtReadBarrier : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _reads;

        public bool BothReadsObserved => Volatile.Read(ref _reads) >= 2;

        public override async ValueTask<InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(
            System.Data.Common.DbCommand command,
            CommandEventData eventData,
            InterceptionResult<System.Data.Common.DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FROM [employee_debts]", StringComparison.OrdinalIgnoreCase) &&
                command.CommandText.Contains("OutstandingAmount", StringComparison.OrdinalIgnoreCase))
            {
                if (Interlocked.Increment(ref _reads) >= 2) _release.TrySetResult();
                await _release.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            }
            return result;
        }
    }

    private sealed class Task14ProductionReadBarrier : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _reads;

        public bool BothReadsObserved => Volatile.Read(ref _reads) >= 2;

        public override async ValueTask<System.Data.Common.DbDataReader> ReaderExecutedAsync(
            System.Data.Common.DbCommand command,
            CommandExecutedEventData eventData,
            System.Data.Common.DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FROM [employee_production_entries]", StringComparison.OrdinalIgnoreCase))
            {
                if (Interlocked.Increment(ref _reads) >= 2) _release.TrySetResult();
                await _release.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            }
            return result;
        }
    }

    private sealed class ThrowAfterSettlementSqlInterceptor : DbCommandInterceptor
    {
        public bool Enabled { get; set; }
        public bool Executed { get; private set; }
        public string Statement { get; set; } = "INSERT INTO [employee_settlements]";

        public override async ValueTask<System.Data.Common.DbDataReader> ReaderExecutedAsync(
            System.Data.Common.DbCommand command,
            CommandExecutedEventData eventData,
            System.Data.Common.DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            if (Enabled && command.CommandText.Contains(Statement, StringComparison.OrdinalIgnoreCase))
            {
                Enabled = false;
                Executed = true;
                await result.DisposeAsync();
                throw new InvalidOperationException("synthetic failure after settlement SQL execution");
            }
            return result;
        }
    }

    private sealed class ThrowOnceSaveChangesInterceptor : SaveChangesInterceptor
    {
        public bool Enabled { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (Enabled)
            {
                Enabled = false;
                throw new InvalidOperationException("fixture save failure");
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class FixedClock : IEmployeeClock
    {
        private readonly DateTime _now;

        public FixedClock(DateTime now)
        {
            _now = now;
        }

        public DateTime UtcNow => _now;
    }
}
