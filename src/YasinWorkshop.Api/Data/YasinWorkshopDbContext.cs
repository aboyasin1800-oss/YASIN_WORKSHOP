using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Api.Data;

public sealed class YasinWorkshopDbContext : DbContext
{
    public DbSet<AppSetting> AppSettings => Set<AppSetting>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserScreenPermission> UserScreenPermissions => Set<UserScreenPermission>();
    public DbSet<AuthSession> AuthSessions => Set<AuthSession>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<IdempotencyKey> IdempotencyKeys => Set<IdempotencyKey>();
    public DbSet<FinancialPosting> FinancialPostings => Set<FinancialPosting>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<EmployeeEmploymentPeriod> EmployeeEmploymentPeriods => Set<EmployeeEmploymentPeriod>();
    public DbSet<EmployeeMonthlyCompensation> EmployeeMonthlyCompensations => Set<EmployeeMonthlyCompensation>();
    public DbSet<EmployeeProductionEntry> EmployeeProductionEntries => Set<EmployeeProductionEntry>();
    public DbSet<EmployeeExpense> EmployeeExpenses => Set<EmployeeExpense>();
    public DbSet<EmployeeSettlement> EmployeeSettlements => Set<EmployeeSettlement>();
    public DbSet<EmployeeSettlementAllocation> EmployeeSettlementAllocations => Set<EmployeeSettlementAllocation>();
    public DbSet<EmployeeDebt> EmployeeDebts => Set<EmployeeDebt>();
    public DbSet<EmployeeDebtRecovery> EmployeeDebtRecoveries => Set<EmployeeDebtRecovery>();
    public DbSet<EmployeeDebtRecoveryReversal> EmployeeDebtRecoveryReversals => Set<EmployeeDebtRecoveryReversal>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<SupplierInvoice> SupplierInvoices => Set<SupplierInvoice>();
    public DbSet<SupplierInvoiceLine> SupplierInvoiceLines => Set<SupplierInvoiceLine>();
    public DbSet<SupplierPayment> SupplierPayments => Set<SupplierPayment>();
    public DbSet<SupplierPaymentAllocation> SupplierPaymentAllocations => Set<SupplierPaymentAllocation>();
    public DbSet<CustomerMonthlyPrice> CustomerMonthlyPrices => Set<CustomerMonthlyPrice>();
    public DbSet<CustomerPieceBatch> CustomerPieceBatches => Set<CustomerPieceBatch>();
    public DbSet<CustomerPiece> CustomerPieces => Set<CustomerPiece>();
    public DbSet<MessageTemplate> MessageTemplates => Set<MessageTemplate>();
    public DbSet<MessageOutboxEntry> MessageOutbox => Set<MessageOutboxEntry>();
    public DbSet<MessageAttempt> MessageAttempts => Set<MessageAttempt>();

    public YasinWorkshopDbContext(DbContextOptions<YasinWorkshopDbContext> options)
        : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<AppSetting>(entity =>
        {
            entity.ToTable("app_settings");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Key).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Value).IsRequired();
            entity.Property(x => x.ValueType).HasMaxLength(64).IsRequired();
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.UpdatedAt).HasColumnType("datetime2");
            entity.HasIndex(x => x.Key).IsUnique();
        });

        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("users");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.UserName).HasMaxLength(128).IsRequired();
            entity.Property(x => x.DisplayName).HasMaxLength(256).IsRequired();
            entity.Property(x => x.Email).HasMaxLength(256);
            entity.Property(x => x.PasswordHash).HasColumnType("nvarchar(512)").IsRequired();
            entity.Property(x => x.SecurityStamp).HasMaxLength(128);
            entity.Property(x => x.IsActive).IsRequired();
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.UpdatedAt).HasColumnType("datetime2");
            entity.Property(x => x.LastLoginAt).HasColumnType("datetime2");
            entity.HasIndex(x => x.UserName).IsUnique();
            entity.HasIndex(x => x.Email).IsUnique();
        });

        modelBuilder.Entity<Role>(entity =>
        {
            entity.ToTable("roles");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(512);
            entity.Property(x => x.IsActive).IsRequired();
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.UpdatedAt).HasColumnType("datetime2");
            entity.HasIndex(x => x.Name).IsUnique();
        });

        modelBuilder.Entity<Permission>(entity =>
        {
            entity.ToTable("permissions");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Code).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(512);
            entity.Property(x => x.IsActive).IsRequired();
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.UpdatedAt).HasColumnType("datetime2");
            entity.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<UserRole>(entity =>
        {
            entity.ToTable("user_roles");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.HasIndex(x => new { x.UserId, x.RoleId }).IsUnique();
            entity.HasOne(x => x.User)
                .WithMany(x => x.UserRoles)
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Role)
                .WithMany(x => x.UserRoles)
                .HasForeignKey(x => x.RoleId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RolePermission>(entity =>
        {
            entity.ToTable("role_permissions");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.HasIndex(x => new { x.RoleId, x.PermissionId }).IsUnique();
            entity.HasOne(x => x.Role)
                .WithMany(x => x.RolePermissions)
                .HasForeignKey(x => x.RoleId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Permission)
                .WithMany(x => x.RolePermissions)
                .HasForeignKey(x => x.PermissionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserScreenPermission>(entity =>
        {
            entity.ToTable("user_screen_permissions");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ScreenKey).HasMaxLength(64).IsRequired();
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.HasIndex(x => new { x.UserId, x.ScreenKey }).IsUnique();
            entity.HasOne(x => x.User)
                .WithMany(x => x.ScreenPermissions)
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AuthSession>(entity =>
        {
            entity.ToTable("auth_sessions");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.ExpiresAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.RevokedAt).HasColumnType("datetime2");
            entity.HasIndex(x => x.TokenHash).IsUnique();
            entity.HasIndex(x => new { x.UserId, x.ExpiresAt });
            entity.HasOne(x => x.User)
                .WithMany(x => x.AuthSessions)
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.ToTable("audit_log");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.EntityName).HasMaxLength(256).IsRequired();
            entity.Property(x => x.Action).HasMaxLength(64).IsRequired();
            entity.Property(x => x.EntityId).HasMaxLength(128);
            entity.Property(x => x.ActorUserName).HasMaxLength(128);
            entity.Property(x => x.CorrelationId).HasMaxLength(128);
            entity.Property(x => x.Reason).HasMaxLength(512);
            entity.Property(x => x.OperationTime).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.BeforeJson).HasColumnType("nvarchar(max)");
            entity.Property(x => x.AfterJson).HasColumnType("nvarchar(max)");
            entity.HasIndex(x => x.OperationTime);
            entity.HasIndex(x => new { x.EntityName, x.EntityId, x.OperationTime });
        });

        modelBuilder.Entity<IdempotencyKey>(entity =>
        {
            entity.ToTable("idempotency_keys");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OperationScope).HasMaxLength(128).IsRequired();
            entity.Property(x => x.IdempotencyKeyValue).HasMaxLength(256).IsRequired();
            entity.Property(x => x.RequestHash).HasMaxLength(512);
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.Property(x => x.ResponsePayload).HasColumnType("nvarchar(max)");
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.HasIndex(x => new { x.OperationScope, x.IdempotencyKeyValue }).IsUnique();
        });

        modelBuilder.Entity<FinancialPosting>(entity =>
        {
            entity.ToTable("financial_postings");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.PostingType).HasMaxLength(64).IsRequired();
            entity.Property(x => x.SourceType).HasMaxLength(64).IsRequired();
            entity.Property(x => x.SourceReference).HasMaxLength(128);
            entity.Property(x => x.OperationDate).HasColumnType("date").IsRequired();
            entity.Property(x => x.Year).IsRequired();
            entity.Property(x => x.Month).IsRequired();
            entity.Property(x => x.Amount).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(x => x.Direction).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.Property(x => x.ReversalReference).HasMaxLength(128);
            entity.Property(x => x.PaymentMethod).HasMaxLength(64);
            entity.Property(x => x.Reference).HasMaxLength(128);
            entity.Property(x => x.Notes).HasColumnType("nvarchar(max)");
            entity.Property(x => x.CreatedBy).HasMaxLength(128);
            entity.Property(x => x.IdempotencyKey).HasMaxLength(256);
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.HasIndex(x => x.SourceType);
            entity.HasIndex(x => new { x.SourceType, x.SourceReference, x.OperationDate });
        });

        modelBuilder.Entity<Customer>(entity =>
        {
            entity.ToTable("customers");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(256).IsRequired();
            entity.Property(x => x.ContactName).HasMaxLength(128);
            entity.Property(x => x.Phone).HasMaxLength(64);
            entity.Property(x => x.WhatsApp).HasMaxLength(64);
            entity.Property(x => x.Email).HasMaxLength(256);
            entity.Property(x => x.RelationshipType).HasMaxLength(64).IsRequired();
            entity.Property(x => x.DeliveryLocation).HasMaxLength(512);
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Notes).HasColumnType("nvarchar(max)");
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.UpdatedAt).HasColumnType("datetime2");
            entity.HasIndex(x => x.Name).IsUnique();
            entity.HasIndex(x => x.Status);
        });

        modelBuilder.Entity<Employee>(entity =>
        {
            entity.ToTable("employees");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.EmployeeCode).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(256).IsRequired();
            entity.Property(x => x.Phone).HasMaxLength(64);
            entity.Property(x => x.WhatsApp).HasMaxLength(64);
            entity.Property(x => x.Email).HasMaxLength(256);
            entity.Property(x => x.EmployeeType).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.Property(x => x.IsArchived).IsRequired();
            entity.Property(x => x.StartDate).HasColumnType("date");
            entity.Property(x => x.EndDate).HasColumnType("date");
            entity.Property(x => x.Notes).HasColumnType("nvarchar(max)");
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.UpdatedAt).HasColumnType("datetime2");
            entity.HasIndex(x => x.EmployeeCode).IsUnique();
            entity.HasIndex(x => x.Status);
            entity.HasIndex(x => x.EmployeeType);
        });

        modelBuilder.Entity<EmployeeEmploymentPeriod>(entity =>
        {
            entity.ToTable("employee_employment_periods", table =>
            {
                table.HasCheckConstraint("CK_employee_employment_periods_Dates", "[EndDate] IS NULL OR [EndDate] >= [StartDate]");
                table.UseSqlOutputClause(false);
            });
            entity.HasKey(x => x.Id);
            entity.Property(x => x.StartDate).HasColumnType("date").IsRequired();
            entity.Property(x => x.EndDate).HasColumnType("date");
            entity.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(x => new { x.EmployeeId, x.StartDate }).IsUnique();
            entity.HasIndex(x => x.EmployeeId).IsUnique().HasFilter("[EndDate] IS NULL");
        });

        modelBuilder.Entity<EmployeeMonthlyCompensation>(entity =>
        {
            entity.ToTable("employee_monthly_compensations");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Year).IsRequired();
            entity.Property(x => x.Month).IsRequired();
            entity.Property(x => x.CompensationType).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Amount).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(x => x.Currency).HasMaxLength(16).IsRequired();
            entity.Property(x => x.IsCurrent).IsRequired();
            entity.Property(x => x.Notes).HasColumnType("nvarchar(max)");
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.UpdatedAt).HasColumnType("datetime2");
            entity.HasIndex(x => new { x.EmployeeId, x.Year, x.Month }).IsUnique();
            entity.HasOne(x => x.Employee)
                .WithMany(x => x.MonthlyCompensations)
                .HasForeignKey(x => x.EmployeeId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EmployeeProductionEntry>(entity =>
        {
            entity.ToTable("employee_production_entries");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OperationDate).HasColumnType("date").IsRequired();
            entity.Property(x => x.Quantity).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(x => x.ResolvedUnitRate).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(x => x.CalculatedAmount).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(x => x.FirstSavedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.UpdatedAt).HasColumnType("datetime2");
            entity.Property(x => x.CreatedBy).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Notes).HasColumnType("nvarchar(max)");
            entity.HasIndex(x => new { x.EmployeeId, x.OperationDate });
            entity.HasOne(x => x.Employee)
                .WithMany(x => x.ProductionEntries)
                .HasForeignKey(x => x.EmployeeId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EmployeeExpense>(entity =>
        {
            entity.ToTable("employee_expenses");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OperationDate).HasColumnType("date").IsRequired();
            entity.Property(x => x.Amount).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(x => x.FirstSavedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.UpdatedAt).HasColumnType("datetime2");
            entity.Property(x => x.CreatedBy).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Notes).HasColumnType("nvarchar(max)");
            entity.HasIndex(x => new { x.EmployeeId, x.OperationDate });
            entity.HasOne(x => x.Employee)
                .WithMany(x => x.Expenses)
                .HasForeignKey(x => x.EmployeeId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EmployeeSettlement>(entity =>
        {
            entity.ToTable("employee_settlements");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.SettlementDate).HasColumnType("date").IsRequired();
            entity.Property(x => x.TotalAmount).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(x => x.TotalAllocated).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(x => x.Currency).HasMaxLength(16).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.UpdatedAt).HasColumnType("datetime2");
            entity.Property(x => x.CreatedBy).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Notes).HasColumnType("nvarchar(max)");
            entity.HasIndex(x => new { x.EmployeeId, x.SettlementDate });
            entity.HasOne(x => x.Employee)
                .WithMany(x => x.Settlements)
                .HasForeignKey(x => x.EmployeeId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EmployeeSettlementAllocation>(entity =>
        {
            entity.ToTable("employee_settlement_allocations");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.SourceType).HasMaxLength(32).IsRequired();
            entity.Property(x => x.SourceReference).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Amount).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(x => x.AllocationDate).HasColumnType("date").IsRequired();
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.CreatedBy).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Notes).HasColumnType("nvarchar(max)");
            entity.HasIndex(x => x.SettlementId);
            entity.HasIndex(x => new { x.EmployeeId, x.SourceType, x.SourceReference, x.SettlementId }).IsUnique();
            entity.HasOne(x => x.Settlement)
                .WithMany(x => x.Allocations)
                .HasForeignKey(x => x.SettlementId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Employee)
                .WithMany(x => x.SettlementAllocations)
                .HasForeignKey(x => x.EmployeeId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<EmployeeDebt>(entity =>
        {
            entity.ToTable("employee_debts");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Amount).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(x => x.OutstandingAmount).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(x => x.DebtType).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Reason).HasColumnType("nvarchar(max)");
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.UpdatedAt).HasColumnType("datetime2");
            entity.Property(x => x.CreatedBy).HasMaxLength(128).IsRequired();
            entity.HasIndex(x => new { x.EmployeeId, x.Status });
            entity.HasOne(x => x.Employee)
                .WithMany(x => x.Debts)
                .HasForeignKey(x => x.EmployeeId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EmployeeDebtRecovery>(entity =>
        {
            entity.ToTable("employee_debt_recoveries");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.SourceType).HasMaxLength(32).IsRequired();
            entity.Property(x => x.SourceReference).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Amount).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(x => x.RecoveryDate).HasColumnType("date").IsRequired();
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.CreatedBy).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Notes).HasColumnType("nvarchar(max)");
            entity.HasIndex(x => new { x.EmployeeId, x.DebtId, x.SourceType, x.SourceReference }).IsUnique();
            entity.HasOne(x => x.Debt)
                .WithMany(x => x.Recoveries)
                .HasForeignKey(x => x.DebtId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Employee)
                .WithMany(x => x.DebtRecoveries)
                .HasForeignKey(x => x.EmployeeId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<EmployeeDebtRecoveryReversal>(entity =>
        {
            entity.ToTable("employee_debt_recovery_reversals", table => table.HasCheckConstraint("CK_employee_debt_recovery_reversals_Amount", "[Amount] > 0"));
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Amount).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(x => x.Reason).HasMaxLength(512).IsRequired();
            entity.Property(x => x.CreatedBy).HasMaxLength(128).IsRequired();
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.HasIndex(x => x.RecoveryId).IsUnique();
            entity.HasOne(x => x.Recovery).WithMany().HasForeignKey(x => x.RecoveryId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<Supplier>(entity =>
        {
            entity.ToTable("suppliers");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.SupplierCode).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(256).IsRequired();
            entity.Property(x => x.ContactName).HasMaxLength(128);
            entity.Property(x => x.Phone).HasMaxLength(64);
            entity.Property(x => x.WhatsApp).HasMaxLength(64);
            entity.Property(x => x.Email).HasMaxLength(256);
            entity.Property(x => x.SupplierType).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.Property(x => x.IsArchived).IsRequired();
            entity.Property(x => x.Notes).HasColumnType("nvarchar(max)");
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.UpdatedAt).HasColumnType("datetime2");
            entity.HasIndex(x => x.SupplierCode).IsUnique();
            entity.HasIndex(x => x.Name);
            entity.HasIndex(x => x.Status);
            entity.HasIndex(x => x.SupplierType);
        });

        modelBuilder.Entity<SupplierInvoice>(entity =>
        {
            entity.ToTable("supplier_invoices");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.InvoiceNumber).HasMaxLength(64).IsRequired();
            entity.Property(x => x.OperationDate).HasColumnType("date").IsRequired();
            entity.Property(x => x.Currency).HasMaxLength(16).IsRequired();
            entity.Property(x => x.TotalAmount).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.UpdatedAt).HasColumnType("datetime2");
            entity.Property(x => x.CreatedBy).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Reference).HasMaxLength(128);
            entity.Property(x => x.Notes).HasColumnType("nvarchar(max)");
            entity.Property(x => x.ReversalReference).HasMaxLength(128);
            entity.Property(x => x.ReversedAt).HasColumnType("datetime2");
            entity.Property(x => x.ReversalReason).HasMaxLength(512);
            entity.HasIndex(x => new { x.SupplierId, x.InvoiceNumber }).IsUnique();
            entity.HasIndex(x => new { x.SupplierId, x.OperationDate });
            entity.HasIndex(x => x.Status);
            entity.HasOne(x => x.Supplier)
                .WithMany(x => x.Invoices)
                .HasForeignKey(x => x.SupplierId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SupplierInvoiceLine>(entity =>
        {
            entity.ToTable("supplier_invoice_lines");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Description).HasMaxLength(512).IsRequired();
            entity.Property(x => x.Quantity).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(x => x.UnitPrice).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(x => x.LineTotal).HasColumnType("decimal(18,4)").IsRequired();
            entity.HasIndex(x => new { x.InvoiceId, x.LineNumber }).IsUnique();
            entity.HasOne(x => x.Invoice)
                .WithMany(x => x.Lines)
                .HasForeignKey(x => x.InvoiceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SupplierPayment>(entity =>
        {
            entity.ToTable("supplier_payments");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OperationDate).HasColumnType("date").IsRequired();
            entity.Property(x => x.Currency).HasMaxLength(16).IsRequired();
            entity.Property(x => x.Amount).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.UpdatedAt).HasColumnType("datetime2");
            entity.Property(x => x.CreatedBy).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Reference).HasMaxLength(128);
            entity.Property(x => x.Notes).HasColumnType("nvarchar(max)");
            entity.Property(x => x.ReversalReference).HasMaxLength(128);
            entity.Property(x => x.ReversedAt).HasColumnType("datetime2");
            entity.Property(x => x.ReversalReason).HasMaxLength(512);
            entity.HasIndex(x => new { x.SupplierId, x.OperationDate });
            entity.HasIndex(x => x.Status);
            entity.HasOne(x => x.Supplier)
                .WithMany(x => x.Payments)
                .HasForeignKey(x => x.SupplierId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SupplierPaymentAllocation>(entity =>
        {
            entity.ToTable("supplier_payment_allocations");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Amount).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(x => x.AllocationDate).HasColumnType("date").IsRequired();
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.CreatedBy).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Notes).HasColumnType("nvarchar(max)");
            entity.HasIndex(x => new { x.PaymentId, x.InvoiceId }).IsUnique();
            entity.HasIndex(x => new { x.InvoiceId, x.Status });
            entity.HasOne(x => x.Payment)
                .WithMany(x => x.Allocations)
                .HasForeignKey(x => x.PaymentId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Invoice)
                .WithMany(x => x.Allocations)
                .HasForeignKey(x => x.InvoiceId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<CustomerMonthlyPrice>(entity =>
        {
            entity.ToTable("customer_monthly_prices");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Year).IsRequired();
            entity.Property(x => x.Month).IsRequired();
            entity.Property(x => x.MonthlyRate).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(x => x.Currency).HasMaxLength(16).IsRequired();
            entity.Property(x => x.IsCurrent).IsRequired();
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.UpdatedAt).HasColumnType("datetime2");
            entity.HasIndex(x => new { x.CustomerId, x.Year, x.Month }).IsUnique();
            entity.HasOne(x => x.Customer)
                .WithMany(x => x.MonthlyPrices)
                .HasForeignKey(x => x.CustomerId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CustomerPieceBatch>(entity =>
        {
            entity.ToTable("customer_piece_batches");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OperationDate).HasColumnType("date").IsRequired();
            entity.Property(x => x.Year).IsRequired();
            entity.Property(x => x.Month).IsRequired();
            entity.Property(x => x.AppliedUnitPrice).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(x => x.Currency).HasMaxLength(16).IsRequired();
            entity.Property(x => x.PieceCount).IsRequired();
            entity.Property(x => x.TotalAmount).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.Property(x => x.IdempotencyKey).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Notes).HasColumnType("nvarchar(max)");
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.UpdatedAt).HasColumnType("datetime2");
            entity.Property(x => x.CreatedBy).HasMaxLength(128).IsRequired();
            entity.HasIndex(x => x.IdempotencyKey).IsUnique();
            entity.HasIndex(x => new { x.CustomerId, x.OperationDate });
            entity.HasIndex(x => new { x.CustomerId, x.Year, x.Month });
            entity.HasOne(x => x.Customer)
                .WithMany(x => x.PieceBatches)
                .HasForeignKey(x => x.CustomerId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.MonthlyPrice)
                .WithMany()
                .HasForeignKey(x => x.MonthlyPriceId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<CustomerPiece>(entity =>
        {
            entity.ToTable("customer_pieces");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OperationDate).HasColumnType("date").IsRequired();
            entity.Property(x => x.PieceName).HasMaxLength(512).IsRequired();
            entity.Property(x => x.PageNumber).HasMaxLength(128).IsRequired();
            entity.Property(x => x.AppliedUnitPrice).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(x => x.Currency).HasMaxLength(16).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.Property(x => x.IsDelivered).IsRequired();
            entity.Property(x => x.DeliveredAt).HasColumnType("datetime2");
            entity.Property(x => x.DeliveredBy).HasMaxLength(128);
            entity.Property(x => x.DeliveryIdempotencyKey).HasMaxLength(256);
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.HasIndex(x => x.BatchId);
            entity.HasIndex(x => new { x.CustomerId, x.OperationDate });
            entity.HasIndex(x => new { x.CustomerId, x.IsDelivered });
            entity.HasIndex(x => x.DeliveryIdempotencyKey).IsUnique();
            entity.HasOne(x => x.Batch)
                .WithMany(x => x.Pieces)
                .HasForeignKey(x => x.BatchId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Customer)
                .WithMany()
                .HasForeignKey(x => x.CustomerId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<MessageTemplate>(entity =>
        {
            entity.ToTable("message_templates");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.TemplateCode).HasMaxLength(128).IsRequired();
            entity.Property(x => x.TemplateName).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Subject).HasMaxLength(256);
            entity.Property(x => x.Channel).HasMaxLength(32).HasDefaultValue("WhatsApp").IsRequired();
            entity.Property(x => x.BodyTemplate).HasColumnType("nvarchar(max)").IsRequired();
            entity.Property(x => x.IsActive).IsRequired();
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.UpdatedAt).HasColumnType("datetime2");
            entity.HasIndex(x => x.TemplateCode).IsUnique();
            entity.HasIndex(x => new { x.Channel, x.IsActive });
        });

        modelBuilder.Entity<MessageOutboxEntry>(entity =>
        {
            entity.ToTable("message_outbox");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.MessageKey).HasMaxLength(128).IsRequired();
            entity.Property(x => x.IdempotencyKey).HasMaxLength(128).IsRequired();
            entity.Property(x => x.TemplateCode).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Provider).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Channel).HasMaxLength(32).HasDefaultValue("WhatsApp").IsRequired();
            entity.Property(x => x.RecipientType).HasMaxLength(64).IsRequired();
            entity.Property(x => x.RecipientReference).HasMaxLength(128).IsRequired();
            entity.Property(x => x.MessageType).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.Property(x => x.MessagePayload).HasColumnType("nvarchar(max)").IsRequired();
            entity.Property(x => x.RenderedContent).HasColumnType("nvarchar(max)").IsRequired();
            entity.Property(x => x.RequestHash).HasMaxLength(512);
            entity.Property(x => x.FailureMessage).HasMaxLength(1024);
            entity.Property(x => x.ClaimToken).HasMaxLength(64);
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.UpdatedAt).HasColumnType("datetime2");
            entity.Property(x => x.AvailableAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()").IsRequired();
            entity.Property(x => x.NextAttemptAt).HasColumnType("datetime2");
            entity.Property(x => x.LastAttemptAt).HasColumnType("datetime2");
            entity.Property(x => x.ClaimedAt).HasColumnType("datetime2");
            entity.Property(x => x.CompletedAt).HasColumnType("datetime2");
            entity.Property(x => x.SentAt).HasColumnType("datetime2");
            entity.Property(x => x.MaxAttempts).HasDefaultValue(5).IsRequired();
            entity.HasIndex(x => x.MessageKey).IsUnique();
            entity.HasIndex(x => x.IdempotencyKey).IsUnique();
            entity.HasIndex(x => x.Status);
            entity.HasIndex(x => new { x.Status, x.AvailableAt });
            entity.HasIndex(x => x.ClaimToken).IsUnique().HasFilter("[ClaimToken] IS NOT NULL");
        });

        modelBuilder.Entity<MessageAttempt>(entity =>
        {
            entity.ToTable("message_attempts");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.AttemptNumber).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.Property(x => x.ProviderReference).HasMaxLength(256);
            entity.Property(x => x.ErrorMessage).HasMaxLength(1024);
            entity.Property(x => x.StartedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.CompletedAt).HasColumnType("datetime2").IsRequired();
            entity.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();
            entity.HasIndex(x => new { x.MessageOutboxId, x.AttemptNumber }).IsUnique();
            entity.HasOne(x => x.MessageOutboxEntry)
                .WithMany(x => x.Attempts)
                .HasForeignKey(x => x.MessageOutboxId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}

public sealed class AppSetting
{
    public Guid Id { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string ValueType { get; set; } = "string";
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public sealed class User
{
    public Guid Id { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    public string? SecurityStamp { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public ICollection<UserRole> UserRoles { get; set; } = new List<UserRole>();
    public ICollection<UserScreenPermission> ScreenPermissions { get; set; } = new List<UserScreenPermission>();
    public ICollection<AuthSession> AuthSessions { get; set; } = new List<AuthSession>();
}

public sealed class Role
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public ICollection<UserRole> UserRoles { get; set; } = new List<UserRole>();
    public ICollection<RolePermission> RolePermissions { get; set; } = new List<RolePermission>();
}

public sealed class Permission
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public ICollection<RolePermission> RolePermissions { get; set; } = new List<RolePermission>();
}

public sealed class UserRole
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid RoleId { get; set; }
    public DateTime CreatedAt { get; set; }
    public User User { get; set; } = null!;
    public Role Role { get; set; } = null!;
}

public sealed class RolePermission
{
    public Guid Id { get; set; }
    public Guid RoleId { get; set; }
    public Guid PermissionId { get; set; }
    public DateTime CreatedAt { get; set; }
    public Role Role { get; set; } = null!;
    public Permission Permission { get; set; } = null!;
}

public sealed class UserScreenPermission
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string ScreenKey { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public User User { get; set; } = null!;
}

public sealed class AuthSession
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public User User { get; set; } = null!;
}

public sealed class AuditLog
{
    public Guid Id { get; set; }
    public string EntityName { get; set; } = string.Empty;
    public string? EntityId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? ActorUserName { get; set; }
    public string? CorrelationId { get; set; }
    public string? Reason { get; set; }
    public string? BeforeJson { get; set; }
    public string? AfterJson { get; set; }
    public DateTime OperationTime { get; set; }
}

public sealed class IdempotencyKey
{
    public Guid Id { get; set; }
    public string OperationScope { get; set; } = string.Empty;
    public string IdempotencyKeyValue { get; set; } = string.Empty;
    public string Status { get; set; } = "Pending";
    public string? RequestHash { get; set; }
    public string? ResponsePayload { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class FinancialPosting
{
    public Guid Id { get; set; }
    public string PostingType { get; set; } = string.Empty;
    public string SourceType { get; set; } = string.Empty;
    public string? SourceReference { get; set; }
    public DateTime OperationDate { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public decimal Amount { get; set; }
    public string Direction { get; set; } = "Debit";
    public string Status { get; set; } = "Pending";
    public string? ReversalReference { get; set; }
    public string? PaymentMethod { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public string? CreatedBy { get; set; }
    public string? IdempotencyKey { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class Customer
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ContactName { get; set; }
    public string? Phone { get; set; }
    public string? WhatsApp { get; set; }
    public string? Email { get; set; }
    public string RelationshipType { get; set; } = "Wholesale";
    public string? DeliveryLocation { get; set; }
    public string Status { get; set; } = "Active";
    public bool IsArchived { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public ICollection<CustomerMonthlyPrice> MonthlyPrices { get; set; } = new List<CustomerMonthlyPrice>();
    public ICollection<CustomerPieceBatch> PieceBatches { get; set; } = new List<CustomerPieceBatch>();
}

public sealed class Employee
{
    public Guid Id { get; set; }
    public string EmployeeCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? WhatsApp { get; set; }
    public string? Email { get; set; }
    public string EmployeeType { get; set; } = "Piece";
    public string Status { get; set; } = "Active";
    public bool IsArchived { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public ICollection<EmployeeMonthlyCompensation> MonthlyCompensations { get; set; } = new List<EmployeeMonthlyCompensation>();
    public ICollection<EmployeeProductionEntry> ProductionEntries { get; set; } = new List<EmployeeProductionEntry>();
    public ICollection<EmployeeExpense> Expenses { get; set; } = new List<EmployeeExpense>();
    public ICollection<EmployeeSettlement> Settlements { get; set; } = new List<EmployeeSettlement>();
    public ICollection<EmployeeSettlementAllocation> SettlementAllocations { get; set; } = new List<EmployeeSettlementAllocation>();
    public ICollection<EmployeeDebt> Debts { get; set; } = new List<EmployeeDebt>();
    public ICollection<EmployeeDebtRecovery> DebtRecoveries { get; set; } = new List<EmployeeDebtRecovery>();
}

public sealed class EmployeeEmploymentPeriod
{
    public Guid Id { get; set; }
    public Guid EmployeeId { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public Employee Employee { get; set; } = null!;
}

public sealed class EmployeeMonthlyCompensation
{
    public Guid Id { get; set; }
    public Guid EmployeeId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public string CompensationType { get; set; } = "Piece";
    public decimal Amount { get; set; }
    public string Currency { get; set; } = YasinWorkshopCurrency.Code;
    public bool IsCurrent { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public Employee Employee { get; set; } = null!;
}

public sealed class EmployeeProductionEntry
{
    public Guid Id { get; set; }
    public Guid EmployeeId { get; set; }
    public DateTime OperationDate { get; set; }
    public decimal Quantity { get; set; }
    public decimal ResolvedUnitRate { get; set; }
    public decimal CalculatedAmount { get; set; }
    public DateTime FirstSavedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public Employee Employee { get; set; } = null!;
}

public sealed class EmployeeExpense
{
    public Guid Id { get; set; }
    public Guid EmployeeId { get; set; }
    public DateTime OperationDate { get; set; }
    public decimal Amount { get; set; }
    public DateTime FirstSavedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public Employee Employee { get; set; } = null!;
}

public sealed class EmployeeSettlement
{
    public Guid Id { get; set; }
    public Guid EmployeeId { get; set; }
    public DateTime SettlementDate { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal TotalAllocated { get; set; }
    public string Currency { get; set; } = YasinWorkshopCurrency.Code;
    public string Status { get; set; } = "Created";
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public Employee Employee { get; set; } = null!;
    public ICollection<EmployeeSettlementAllocation> Allocations { get; set; } = new List<EmployeeSettlementAllocation>();
}

public sealed class EmployeeSettlementAllocation
{
    public Guid Id { get; set; }
    public Guid SettlementId { get; set; }
    public Guid EmployeeId { get; set; }
    public string SourceType { get; set; } = string.Empty;
    public string SourceReference { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateTime AllocationDate { get; set; }
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public EmployeeSettlement Settlement { get; set; } = null!;
    public Employee Employee { get; set; } = null!;
}

public sealed class EmployeeDebt
{
    public Guid Id { get; set; }
    public Guid EmployeeId { get; set; }
    public decimal Amount { get; set; }
    public decimal OutstandingAmount { get; set; }
    public string DebtType { get; set; } = "Shortfall";
    public string Status { get; set; } = "Open";
    public string? Reason { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public Employee Employee { get; set; } = null!;
    public ICollection<EmployeeDebtRecovery> Recoveries { get; set; } = new List<EmployeeDebtRecovery>();
}

public sealed class EmployeeDebtRecovery
{
    public Guid Id { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid DebtId { get; set; }
    public string SourceType { get; set; } = string.Empty;
    public string SourceReference { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateTime RecoveryDate { get; set; }
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public Employee Employee { get; set; } = null!;
    public EmployeeDebt Debt { get; set; } = null!;
}

public sealed class EmployeeDebtRecoveryReversal
{
    public Guid Id { get; set; }
    public Guid RecoveryId { get; set; }
    public decimal Amount { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string CreatedBy { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public EmployeeDebtRecovery Recovery { get; set; } = null!;
}

public sealed class Supplier
{
    public Guid Id { get; set; }
    public string SupplierCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? ContactName { get; set; }
    public string? Phone { get; set; }
    public string? WhatsApp { get; set; }
    public string? Email { get; set; }
    public string SupplierType { get; set; } = "General";
    public string Status { get; set; } = "Active";
    public bool IsArchived { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public ICollection<SupplierInvoice> Invoices { get; set; } = new List<SupplierInvoice>();
    public ICollection<SupplierPayment> Payments { get; set; } = new List<SupplierPayment>();
}

public sealed class SupplierInvoice
{
    public Guid Id { get; set; }
    public Guid SupplierId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public DateTime OperationDate { get; set; }
    public string Currency { get; set; } = YasinWorkshopCurrency.Code;
    public decimal TotalAmount { get; set; }
    public string Status { get; set; } = "Posted";
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public string? ReversalReference { get; set; }
    public DateTime? ReversedAt { get; set; }
    public string? ReversalReason { get; set; }
    public Supplier Supplier { get; set; } = null!;
    public ICollection<SupplierInvoiceLine> Lines { get; set; } = new List<SupplierInvoiceLine>();
    public ICollection<SupplierPaymentAllocation> Allocations { get; set; } = new List<SupplierPaymentAllocation>();
}

public sealed class SupplierInvoiceLine
{
    public Guid Id { get; set; }
    public Guid InvoiceId { get; set; }
    public int LineNumber { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineTotal { get; set; }
    public SupplierInvoice Invoice { get; set; } = null!;
}

public sealed class SupplierPayment
{
    public Guid Id { get; set; }
    public Guid SupplierId { get; set; }
    public DateTime OperationDate { get; set; }
    public string Currency { get; set; } = YasinWorkshopCurrency.Code;
    public decimal Amount { get; set; }
    public string Status { get; set; } = "Posted";
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public string? ReversalReference { get; set; }
    public DateTime? ReversedAt { get; set; }
    public string? ReversalReason { get; set; }
    public Supplier Supplier { get; set; } = null!;
    public ICollection<SupplierPaymentAllocation> Allocations { get; set; } = new List<SupplierPaymentAllocation>();
}

public sealed class SupplierPaymentAllocation
{
    public Guid Id { get; set; }
    public Guid PaymentId { get; set; }
    public Guid InvoiceId { get; set; }
    public decimal Amount { get; set; }
    public DateTime AllocationDate { get; set; }
    public string Status { get; set; } = "Allocated";
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public SupplierPayment Payment { get; set; } = null!;
    public SupplierInvoice Invoice { get; set; } = null!;
}

public sealed class CustomerMonthlyPrice
{
    public Guid Id { get; set; }
    public Guid CustomerId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public decimal MonthlyRate { get; set; }
    public string Currency { get; set; } = YasinWorkshopCurrency.Code;
    public bool IsCurrent { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public Customer Customer { get; set; } = null!;
}

public sealed class CustomerPieceBatch
{
    public Guid Id { get; set; }
    public Guid CustomerId { get; set; }
    public DateTime OperationDate { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public Guid? MonthlyPriceId { get; set; }
    public decimal AppliedUnitPrice { get; set; }
    public string Currency { get; set; } = YasinWorkshopCurrency.Code;
    public int PieceCount { get; set; }
    public decimal TotalAmount { get; set; }
    public string Status { get; set; } = "Posted";
    public string IdempotencyKey { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public Customer Customer { get; set; } = null!;
    public CustomerMonthlyPrice? MonthlyPrice { get; set; }
    public ICollection<CustomerPiece> Pieces { get; set; } = new List<CustomerPiece>();
}

public sealed class CustomerPiece
{
    public Guid Id { get; set; }
    public Guid BatchId { get; set; }
    public Guid CustomerId { get; set; }
    public DateTime OperationDate { get; set; }
    public string PieceName { get; set; } = string.Empty;
    public string PageNumber { get; set; } = string.Empty;
    public decimal AppliedUnitPrice { get; set; }
    public string Currency { get; set; } = YasinWorkshopCurrency.Code;
    public string Status { get; set; } = "Posted";
    public bool IsDelivered { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public string? DeliveredBy { get; set; }
    public string? DeliveryIdempotencyKey { get; set; }
    public DateTime CreatedAt { get; set; }
    public CustomerPieceBatch Batch { get; set; } = null!;
    public Customer Customer { get; set; } = null!;
}

public sealed class MessageTemplate
{
    public Guid Id { get; set; }
    public string TemplateCode { get; set; } = string.Empty;
    public string TemplateName { get; set; } = string.Empty;
    public string? Subject { get; set; }
    public string Channel { get; set; } = "WhatsApp";
    public string BodyTemplate { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public sealed class MessageOutboxEntry
{
    public Guid Id { get; set; }
    public string MessageKey { get; set; } = string.Empty;
    public string IdempotencyKey { get; set; } = string.Empty;
    public string TemplateCode { get; set; } = string.Empty;
    public string Provider { get; set; } = "WhatsApp";
    public string Channel { get; set; } = "WhatsApp";
    public string RecipientType { get; set; } = "Customer";
    public string RecipientReference { get; set; } = string.Empty;
    public string MessageType { get; set; } = "Notification";
    public string Status { get; set; } = "Queued";
    public int AttemptCount { get; set; }
    public int MaxAttempts { get; set; } = 5;
    public DateTime AvailableAt { get; set; } = DateTime.UtcNow;
    public DateTime? NextAttemptAt { get; set; }
    public string? ClaimToken { get; set; }
    public DateTime? ClaimedAt { get; set; }
    public DateTime? LastAttemptAt { get; set; }
    public DateTime? SentAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? FailureMessage { get; set; }
    public string MessagePayload { get; set; } = string.Empty;
    public string RenderedContent { get; set; } = string.Empty;
    public string? RequestHash { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public ICollection<MessageAttempt> Attempts { get; set; } = new List<MessageAttempt>();
}

public sealed class MessageAttempt
{
    public Guid Id { get; set; }
    public Guid MessageOutboxId { get; set; }
    public int AttemptNumber { get; set; } = 1;
    public string Status { get; set; } = "Pending";
    public string? ProviderReference { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime CompletedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public MessageOutboxEntry MessageOutboxEntry { get; set; } = null!;
}
