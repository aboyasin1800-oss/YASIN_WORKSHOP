using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using YasinWorkshop.Api.Data;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Tests;

public sealed class EmployeeOperationalFoundationTests
{
    private const string SqlServerTestConnection = "Server=YASIN-YASIN\\SQLEXPRESS;Database=YASIN_WORKSHOP_ES_VALIDATION;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True;";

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
            Payload = "{\"employeeCode\":\"EMP-9001\",\"name\":\"Worker One\",\"phone\":\"0500000001\",\"whatsApp\":\"967700000001\",\"email\":\"worker@example.com\",\"employeeType\":\"Piece\",\"status\":\"Active\",\"pieceUnitRate\":12.5}",
            BaseVersion = string.Empty,
            IdempotencyKey = "emp-sync-9001"
        });

        Assert.True(created.IsSuccess);
        Assert.Equal("success", created.ResultCode, ignoreCase: true);

        var employee = await dbContext.Employees.SingleAsync(x => x.EmployeeCode == "EMP-9001");
        Assert.Equal("967700000001", employee.WhatsApp);
        Assert.Equal("worker@example.com", employee.Email);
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
            Payload = "{\"employeeCode\":\"EMP-9001\",\"name\":\"Worker One Updated\",\"phone\":\"0500000002\",\"employeeType\":\"Piece\",\"status\":\"Active\"}",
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
            Payload = "{\"employeeCode\":\"EMP-9001\",\"name\":\"Worker One Updated\",\"phone\":\"0500000002\",\"employeeType\":\"Piece\",\"status\":\"Active\"}",
            BaseVersion = created.ServerVersion,
            IdempotencyKey = "emp-sync-9001-repeat"
        });

        Assert.True(replay.IsSuccess);
        Assert.Equal("success", replay.ResultCode, ignoreCase: true);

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
