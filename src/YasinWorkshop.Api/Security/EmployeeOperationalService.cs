using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Data;

namespace YasinWorkshop.Api.Security;

public sealed record CreateEmployeeRequest
{
    public string EmployeeCode { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? Phone { get; init; }
    public string? WhatsApp { get; init; }
    public string? Email { get; init; }
    public string EmployeeType { get; init; } = "Piece";
    public string Status { get; init; } = "Active";
    public bool IsArchived { get; init; }
    public DateTime? StartDate { get; init; }
    public DateTime? EndDate { get; init; }
    public string? Notes { get; init; }
    public decimal? PieceUnitRate { get; init; }
}

public sealed record CreateEmployeeResult
{
    public bool IsSuccess { get; init; }
    public string Message { get; init; } = string.Empty;
    public Employee? Employee { get; init; }
}

public sealed record EmployeeEmploymentPeriodResult
{
    public bool IsSuccess { get; init; }
    public string Message { get; init; } = string.Empty;
    public EmployeeEmploymentPeriod? Period { get; init; }
}

public sealed class EmployeeOperationalService
{
    private readonly YasinWorkshopDbContext _dbContext;

    public EmployeeOperationalService(YasinWorkshopDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<EmployeeEmploymentPeriodResult> CreateEmploymentPeriodAsync(Guid employeeId, Guid periodId, DateTime startDate, DateTime? endDate)
    {
        return _dbContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = _dbContext.Database.IsRelational() && _dbContext.Database.CurrentTransaction is null
                ? await _dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable)
                : null;
            var employee = _dbContext.Database.IsSqlServer()
                ? await _dbContext.Employees.FromSqlInterpolated($"SELECT * FROM [employees] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {employeeId}").SingleOrDefaultAsync()
                : await _dbContext.Employees.SingleOrDefaultAsync(item => item.Id == employeeId);
            if (employee is null || periodId == Guid.Empty)
                return new EmployeeEmploymentPeriodResult { Message = "Employee or period identifier is invalid." };

            var start = startDate.Date;
            var end = endDate?.Date;
            if (end.HasValue && end.Value < start)
                return new EmployeeEmploymentPeriodResult { Message = "Employment end date cannot precede start date." };

            var existing = await _dbContext.EmployeeEmploymentPeriods.SingleOrDefaultAsync(item => item.Id == periodId);
            if (existing is not null)
                return existing.EmployeeId == employeeId && existing.StartDate == start && existing.EndDate == end
                    ? new EmployeeEmploymentPeriodResult { IsSuccess = true, Message = "replay", Period = existing }
                    : new EmployeeEmploymentPeriodResult { Message = "Employment period identifier already exists." };

            var periods = await _dbContext.EmployeeEmploymentPeriods.Where(item => item.EmployeeId == employeeId).ToListAsync();
            if (periods.Any(item => (!end.HasValue || item.StartDate <= end.Value) && (!item.EndDate.HasValue || item.EndDate.Value >= start)))
                return new EmployeeEmploymentPeriodResult { Message = "Employment periods cannot overlap." };

            var period = new EmployeeEmploymentPeriod { Id = periodId, EmployeeId = employeeId, StartDate = start, EndDate = end };
            _dbContext.EmployeeEmploymentPeriods.Add(period);
            if (periods.Count == 0 || periods.All(item => item.StartDate < start))
            {
                employee.StartDate = start;
                employee.EndDate = end;
                employee.UpdatedAt = DateTime.UtcNow;
            }
            await _dbContext.SaveChangesAsync();
            if (transaction is not null)
                await transaction.CommitAsync();
            return new EmployeeEmploymentPeriodResult { IsSuccess = true, Message = "created", Period = period };
        });
    }

    public Task<EmployeeEmploymentPeriodResult> EndEmploymentPeriodAsync(Guid employeeId, Guid periodId, DateTime endDate)
    {
        return _dbContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = _dbContext.Database.IsRelational() && _dbContext.Database.CurrentTransaction is null
                ? await _dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable)
                : null;
            var employee = _dbContext.Database.IsSqlServer()
                ? await _dbContext.Employees.FromSqlInterpolated($"SELECT * FROM [employees] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {employeeId}").SingleOrDefaultAsync()
                : await _dbContext.Employees.SingleOrDefaultAsync(item => item.Id == employeeId);
            var period = await _dbContext.EmployeeEmploymentPeriods.SingleOrDefaultAsync(item => item.EmployeeId == employeeId && item.Id == periodId);
            if (employee is null || period is null)
                return new EmployeeEmploymentPeriodResult { Message = "Employment period not found." };
            var end = endDate.Date;
            if (period.EndDate.HasValue)
                return period.EndDate.Value == end
                    ? new EmployeeEmploymentPeriodResult { IsSuccess = true, Message = "replay", Period = period }
                    : new EmployeeEmploymentPeriodResult { Message = "Employment period is already closed." };
            if (end < period.StartDate || await _dbContext.EmployeeEmploymentPeriods.AnyAsync(item => item.EmployeeId == employeeId && item.Id != periodId && item.StartDate <= end && (!item.EndDate.HasValue || item.EndDate.Value >= period.StartDate)))
                return new EmployeeEmploymentPeriodResult { Message = "Employment period end date is invalid or overlaps another period." };

            period.EndDate = end;
            if (employee.StartDate?.Date == period.StartDate)
            {
                employee.EndDate = end;
                employee.UpdatedAt = DateTime.UtcNow;
            }
            await _dbContext.SaveChangesAsync();
            if (transaction is not null)
                await transaction.CommitAsync();
            return new EmployeeEmploymentPeriodResult { IsSuccess = true, Message = "closed", Period = period };
        });
    }

    public async Task<EmployeeEmploymentPeriodResult> ApplyEmploymentDatesAsync(Employee employee, DateTime? startDate, DateTime? endDate)
    {
        var start = startDate?.Date;
        var end = endDate?.Date;
        if (start.HasValue && start != employee.StartDate?.Date)
        {
            if (employee.StartDate.HasValue && (!employee.EndDate.HasValue || start.Value <= employee.EndDate.Value.Date))
                return new EmployeeEmploymentPeriodResult { Message = "A new employment period must start after the previous period ends." };
            return await CreateEmploymentPeriodAsync(employee.Id, Guid.NewGuid(), start.Value, end);
        }

        if (end.HasValue && end != employee.EndDate?.Date)
        {
            if (!employee.StartDate.HasValue || employee.EndDate.HasValue)
                return new EmployeeEmploymentPeriodResult { Message = "A closed or unknown employment period cannot be changed." };
            var periodId = await _dbContext.EmployeeEmploymentPeriods.AsNoTracking()
                .Where(item => item.EmployeeId == employee.Id && item.StartDate == employee.StartDate.Value.Date && item.EndDate == null)
                .Select(item => (Guid?)item.Id).SingleOrDefaultAsync();
            if (!periodId.HasValue)
                return new EmployeeEmploymentPeriodResult { Message = "The open employment period was not found." };
            return await EndEmploymentPeriodAsync(employee.Id, periodId.Value, end.Value);
        }

        return new EmployeeEmploymentPeriodResult { IsSuccess = true, Message = "unchanged" };
    }

    public async Task<CreateEmployeeResult> CreateEmployeeAsync(CreateEmployeeRequest request)
    {
        var normalizedCode = request.EmployeeCode?.Trim();
        var normalizedName = request.Name?.Trim();

        if (string.IsNullOrWhiteSpace(normalizedCode))
        {
            return new CreateEmployeeResult { IsSuccess = false, Message = "Employee code is required." };
        }

        if (string.IsNullOrWhiteSpace(normalizedName))
        {
            return new CreateEmployeeResult { IsSuccess = false, Message = "Employee name is required." };
        }

        if (request.StartDate.HasValue && request.EndDate.HasValue && request.EndDate.Value.Date < request.StartDate.Value.Date)
        {
            return new CreateEmployeeResult { IsSuccess = false, Message = "Employment end date cannot precede start date." };
        }

        if (await _dbContext.Employees.AnyAsync(x => x.EmployeeCode == normalizedCode))
        {
            return new CreateEmployeeResult { IsSuccess = false, Message = $"Employee code '{normalizedCode}' already exists." };
        }

        var employee = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = normalizedCode,
            Name = normalizedName,
            Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim(),
            WhatsApp = string.IsNullOrWhiteSpace(request.WhatsApp) ? null : request.WhatsApp.Trim(),
            Email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim(),
            EmployeeType = string.IsNullOrWhiteSpace(request.EmployeeType) ? "Piece" : request.EmployeeType.Trim(),
            Status = string.IsNullOrWhiteSpace(request.Status) ? "Active" : request.Status.Trim(),
            IsArchived = request.IsArchived,
            StartDate = request.StartDate,
            EndDate = request.EndDate,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _dbContext.Employees.Add(employee);
        if (employee.StartDate.HasValue)
        {
            _dbContext.EmployeeEmploymentPeriods.Add(new EmployeeEmploymentPeriod
            {
                Id = Guid.NewGuid(), EmployeeId = employee.Id,
                StartDate = employee.StartDate.Value.Date, EndDate = employee.EndDate?.Date
            });
        }
        await _dbContext.SaveChangesAsync();

        return new CreateEmployeeResult
        {
            IsSuccess = true,
            Message = "Employee created successfully.",
            Employee = employee
        };
    }

    public async Task<Employee?> GetEmployeeAsync(Guid employeeId)
    {
        return await _dbContext.Employees
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == employeeId);
    }

    public async Task<List<Employee>> ListEmployeesAsync(string? search = null, string? status = null, string? type = null)
    {
        var query = _dbContext.Employees.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.EmployeeCode.Contains(term)
                || x.Name.Contains(term)
                || (x.Phone != null && x.Phone.Contains(term))
                || (x.WhatsApp != null && x.WhatsApp.Contains(term))
                || (x.Email != null && x.Email.Contains(term)));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(x => x.Status == status.Trim());
        }

        if (!string.IsNullOrWhiteSpace(type))
        {
            query = query.Where(x => x.EmployeeType == type.Trim());
        }

        return await query
            .OrderBy(x => x.Name)
            .ToListAsync();
    }
}
