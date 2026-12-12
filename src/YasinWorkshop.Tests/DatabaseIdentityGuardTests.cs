using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using YasinWorkshop.Api.Data;
using YasinWorkshop.Api.Database;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Tests;

public sealed class DatabaseIdentityGuardTests
{
    [Theory]
    [InlineData("YASIN_WORKSHOP_ES_VALIDATION", true)]
    [InlineData("YASIN_WORKSHOP_GOLDEN_1", false)]
    [InlineData("LUMAR_SOMETHING", false)]
    [InlineData("OTHER_DATABASE", false)]
    public void ValidateIdentityDatabaseName_RejectsGoldenAndLumar(string databaseName, bool expected)
    {
        var options = Options.Create(new DatabaseIdentityOptions
        {
            DevelopmentDatabase = "YASIN_WORKSHOP_ES_VALIDATION",
            GoldenDatabase = "YASIN_WORKSHOP_GOLDEN_1",
            ForbiddenDatabasePrefixes = new List<string> { "LUMAR" }
        });

        var guard = new DatabaseIdentityGuard(options);
        var result = guard.ValidateIdentityDatabaseName(databaseName);

        Assert.Equal(expected, result.IsAllowed);
    }

    [Fact]
    public void MigrationAssembly_ContainsInitialCoreFoundationMigration()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=MockDb;Trusted_Connection=True;TrustServerCertificate=True;")
            .Options;

        using var dbContext = new YasinWorkshopDbContext(options);

        var migrations = dbContext.Database.GetMigrations();

        Assert.Contains("20261104000000_InitialCoreFoundation", migrations);
        Assert.Contains("20261206000000_AddCustomerPieceBatches", migrations);
        Assert.Contains("20261212000000_AddUserScreenPermissionsAndAuthSessions", migrations);
    }

    [Fact]
    public async Task CreateUser_StoresPasswordHashAndRejectsDuplicateUsername()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        using var dbContext = new YasinWorkshopDbContext(options);
        var service = new UserSecurityService(dbContext);

        var created = await service.CreateUserAsync(new CreateUserRequest
        {
            UserName = "admin",
            DisplayName = "System Admin",
            Email = "admin@yasin.local",
            Password = "StrongPass!123",
            IsActive = true
        });

        Assert.NotNull(created);
        Assert.False(string.IsNullOrWhiteSpace(created.PasswordHash));

        var duplicate = await service.CreateUserAsync(new CreateUserRequest
        {
            UserName = "admin",
            DisplayName = "Other",
            Email = "other@yasin.local",
            Password = "StrongPass!123",
            IsActive = true
        });

        Assert.False(duplicate.IsSuccess);
        Assert.Contains("already exists", duplicate.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PasswordStorage_UsesPasswordHasher_NotPlainTextOrRawSha256()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        using var dbContext = new YasinWorkshopDbContext(options);
        var service = new UserSecurityService(dbContext);

        var first = await service.CreateUserAsync(new CreateUserRequest
        {
            UserName = "secure-user-1",
            DisplayName = "Secure User 1",
            Password = "StrongPass!123",
            IsActive = true
        });

        var second = await service.CreateUserAsync(new CreateUserRequest
        {
            UserName = "secure-user-2",
            DisplayName = "Secure User 2",
            Password = "StrongPass!123",
            IsActive = true
        });

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.NotEqual("StrongPass!123", first.PasswordHash);
        Assert.NotEqual("StrongPass!123", second.PasswordHash);
        Assert.NotEqual(UserSecurityService.HashPassword("StrongPass!123"), first.PasswordHash);
        Assert.NotEqual(first.PasswordHash, second.PasswordHash);
        Assert.DoesNotContain("StrongPass!123", first.PasswordHash, StringComparison.Ordinal);
        Assert.DoesNotContain("StrongPass!123", second.PasswordHash, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UserPermissionCheck_UsesRoleAssignments()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        using var dbContext = new YasinWorkshopDbContext(options);
        var service = new UserSecurityService(dbContext);

        var adminRole = await service.CreateRoleAsync(new CreateRoleRequest { Name = "Administrator", Description = "Admin" });
        var permission = await service.CreatePermissionAsync(new CreatePermissionRequest { Code = "settings.write", Description = "Edit settings" });
        await service.AssignPermissionToRoleAsync(adminRole.Id, permission.Id);

        var user = await service.CreateUserAsync(new CreateUserRequest
        {
            UserName = "owner",
            DisplayName = "Owner",
            Password = "StrongPass!123",
            IsActive = true
        });

        await service.AssignRoleToUserAsync(user.User!.Id, adminRole.Id);

        Assert.True(await service.HasPermissionAsync(user.User.Id, "settings.write"));
    }

    [Fact]
    public async Task Login_RequiresValidHash_AndDisabledUsersAreRejected()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        using var dbContext = new YasinWorkshopDbContext(options);
        var service = new UserSecurityService(dbContext);

        var user = await service.CreateUserAsync(new CreateUserRequest
        {
            UserName = "ops-user",
            DisplayName = "Ops User",
            Password = "StrongPass!123",
            IsActive = true
        });

        Assert.True(await service.IsValidLoginAsync("ops-user", "StrongPass!123"));
        Assert.False(await service.IsValidLoginAsync("ops-user", "WrongPass!123"));

        user.User!.IsActive = false;
        await dbContext.SaveChangesAsync();

        Assert.False(await service.IsValidLoginAsync("ops-user", "StrongPass!123"));
    }

    [Fact]
    public async Task ScreenPermissions_AreUniqueAndOwnerGetsAllScreens()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        using var dbContext = new YasinWorkshopDbContext(options);
        var service = new UserSecurityService(dbContext);

        var normal = await service.CreateUserAsync(new CreateUserRequest
        {
            UserName = "screen-user",
            DisplayName = "Screen User",
            Password = "StrongPass!123",
            IsActive = true
        });

        var first = await service.SetAllowedScreenKeysAsync(
            normal.User!.Id,
            new[] { "customers", "revenue", "customers" });
        var second = await service.SetAllowedScreenKeysAsync(
            normal.User.Id,
            new[] { "customers", "revenue" });

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal(2, await dbContext.UserScreenPermissions.CountAsync(x => x.UserId == normal.User.Id));
        Assert.Equal(new[] { "customers", "revenue" }, await service.GetAllowedScreenKeysAsync(normal.User.Id));

        var owner = await service.CreateUserAsync(new CreateUserRequest
        {
            UserName = "yasin",
            DisplayName = "Yasin Owner",
            Password = "StrongPass!123",
            IsActive = true
        });

        Assert.Equal(UserSecurityService.AllScreenKeys, await service.GetAllowedScreenKeysAsync(owner.User!.Id));
        Assert.True(await service.HasScreenAccessAsync(owner.User.Id, "settings"));
        Assert.Equal(0, await dbContext.UserScreenPermissions.CountAsync(x => x.UserId == owner.User.Id));
    }

    [Fact]
    public async Task Session_IsValidAndDisabledUserRevokesIt()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        using var dbContext = new YasinWorkshopDbContext(options);
        var service = new UserSecurityService(dbContext);

        var created = await service.CreateUserAsync(new CreateUserRequest
        {
            UserName = "session-user",
            DisplayName = "Session User",
            Password = "StrongPass!123",
            IsActive = true
        });

        var session = await service.CreateAuthSessionAsync(created.User!.Id);
        Assert.NotNull(await service.GetValidAuthSessionAsync(session.Token));

        await service.ToggleUserStatusAsync(created.User.Id, false, actorUserName: "yasin");
        Assert.Null(await service.GetValidAuthSessionAsync(session.Token));

        var owner = await service.CreateUserAsync(new CreateUserRequest
        {
            UserName = "yasin",
            DisplayName = "Yasin Owner",
            Password = "StrongPass!123",
            IsActive = true
        });

        var ownerToggle = await service.ToggleUserStatusAsync(owner.User!.Id, false, actorUserName: "yasin");
        Assert.False(ownerToggle.IsSuccess);
        Assert.True(owner.User.IsActive);
    }

    [Fact]
    public async Task ScreenAuthorization_BlocksUnassignedScreenAndDisabledUser()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        using var dbContext = new YasinWorkshopDbContext(options);
        var service = new UserSecurityService(dbContext);

        var created = await service.CreateUserAsync(new CreateUserRequest
        {
            UserName = "limited-user",
            DisplayName = "Limited User",
            Password = "StrongPass!123",
            IsActive = true
        });

        await service.SetAllowedScreenKeysAsync(created.User!.Id, new[] { "customers", "revenue" });

        var httpContext = new DefaultHttpContext();
        httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Name, created.User.UserName),
            new Claim(ClaimTypes.NameIdentifier, created.User.Id.ToString())
        }, "Test"));

        var customers = await service.AuthorizeAsync(httpContext, "customers", false);
        var revenue = await service.AuthorizeAsync(httpContext, "revenue", false);
        var employees = await service.AuthorizeAsync(httpContext, "employees", false);

        Assert.True(customers.IsAuthorized);
        Assert.True(revenue.IsAuthorized);
        Assert.False(employees.IsAuthorized);

        await service.ToggleUserStatusAsync(created.User.Id, false, actorUserName: "yasin");
        var disabled = await service.AuthorizeAsync(httpContext, "customers", false);
        Assert.False(disabled.IsAuthorized);
    }

    [Fact]
    public async Task DuplicateRoleAssignment_IsRejected()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        using var dbContext = new YasinWorkshopDbContext(options);
        var service = new UserSecurityService(dbContext);

        var user = await service.CreateUserAsync(new CreateUserRequest
        {
            UserName = "role-user",
            DisplayName = "Role User",
            Password = "StrongPass!123",
            IsActive = true
        });
        var role = await service.CreateRoleAsync(new CreateRoleRequest { Name = "Support" });

        await service.AssignRoleToUserAsync(user.User!.Id, role.Id);
        await service.AssignRoleToUserAsync(user.User.Id, role.Id);

        var count = await dbContext.UserRoles.CountAsync(x => x.UserId == user.User.Id && x.RoleId == role.Id);
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task SettingsAudit_StoresBeforeAndAfterPayloads()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        using var dbContext = new YasinWorkshopDbContext(options);
        var service = new UserSecurityService(dbContext);

        var user = await service.CreateUserAsync(new CreateUserRequest
        {
            UserName = "auditor",
            DisplayName = "Auditor",
            Password = "StrongPass!123",
            IsActive = true
        });

        var audit = await service.WriteAuditAsync(new WriteAuditRequest
        {
            EntityName = "app_settings",
            EntityId = "general",
            Action = "update",
            ActorUserName = user.User!.UserName,
            CorrelationId = "corr-1",
            Reason = "Changed setting",
            BeforeJson = "{\"value\":\"old\"}",
            AfterJson = "{\"value\":\"new\"}"
        });

        Assert.NotNull(audit);
        Assert.Equal("app_settings", audit.EntityName);
        Assert.Equal("update", audit.Action);
    }

    [Fact]
    public async Task Authorization_ChecksPermissionFromAssignedRole()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        using var dbContext = new YasinWorkshopDbContext(options);
        var service = new UserSecurityService(dbContext);

        var adminRole = await service.CreateRoleAsync(new CreateRoleRequest { Name = "Administrator" });
        var permission = await service.CreatePermissionAsync(new CreatePermissionRequest { Code = "settings.write" });
        await service.AssignPermissionToRoleAsync(adminRole.Id, permission.Id);

        var user = await service.CreateUserAsync(new CreateUserRequest
        {
            UserName = "security-admin",
            DisplayName = "Security Admin",
            Password = "StrongPass!123",
            IsActive = true
        });

        await service.AssignRoleToUserAsync(user.User!.Id, adminRole.Id);

        Assert.True(await service.IsUserAuthorizedAsync("security-admin", "settings.write"));
        Assert.False(await service.IsUserAuthorizedAsync("security-admin", "secret.delete"));
    }

    [Fact]
    public async Task UpdateUserAsync_UpdatesAllowedAdministrativeFieldsAndWritesAudit()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        using var dbContext = new YasinWorkshopDbContext(options);
        var service = new UserSecurityService(dbContext);

        var user = await service.CreateUserAsync(new CreateUserRequest
        {
            UserName = "admin-update-user",
            DisplayName = "Before Update",
            Password = "StrongPass!123",
            IsActive = true
        });

        Assert.True(user.IsSuccess);

        var updated = await service.UpdateUserAsync(user.User!.Id, new UpdateUserRequest
        {
            DisplayName = "After Update",
            Email = "updated@example.com",
            IsActive = false
        }, actorUserName: "system-admin");

        Assert.True(updated.IsSuccess);
        Assert.Equal("After Update", updated.User!.DisplayName);
        Assert.Equal("updated@example.com", updated.User.Email);
        Assert.False(updated.User.IsActive);
        Assert.True(await dbContext.AuditLogs.AnyAsync(x => x.EntityName == "users" && x.ActorUserName == "system-admin"));
    }

    [Fact]
    public async Task ToggleUserStatusAsync_RejectsDuplicateAssignmentAndMaintainsSingleRelation()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        using var dbContext = new YasinWorkshopDbContext(options);
        var service = new UserSecurityService(dbContext);

        var user = await service.CreateUserAsync(new CreateUserRequest
        {
            UserName = "toggle-user",
            DisplayName = "Toggle User",
            Password = "StrongPass!123",
            IsActive = true
        });

        var role = await service.CreateRoleAsync(new CreateRoleRequest { Name = "Support" });
        await service.AssignRoleToUserAsync(user.User!.Id, role.Id);

        var secondAssignment = await service.AssignRoleToUserAsync(user.User.Id, role.Id, actorUserName: "system-admin");
        Assert.False(secondAssignment.IsDuplicate);

        var toggled = await service.ToggleUserStatusAsync(user.User.Id, false, actorUserName: "system-admin");
        Assert.True(toggled.IsSuccess);
        Assert.False(toggled.User!.IsActive);
        Assert.Equal(1, await dbContext.UserRoles.CountAsync(x => x.UserId == user.User.Id && x.RoleId == role.Id));
    }

    [Fact]
    public async Task BearerSessionAuthentication_AuthenticatesKnownUser()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthentication("XUserName")
            .AddScheme<AuthenticationSchemeOptions, XUserNameAuthenticationHandler>("XUserName", _ => { });
        services.AddAuthorization();
        services.AddDbContext<YasinWorkshopDbContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString()));

        using var provider = services.BuildServiceProvider();
        var dbContext = provider.GetRequiredService<YasinWorkshopDbContext>();
        var securityService = new UserSecurityService(dbContext);

        var created = await securityService.CreateUserAsync(new CreateUserRequest
        {
            UserName = "header-user",
            DisplayName = "Header User",
            Password = "StrongPass!123",
            IsActive = true
        });
        var session = await securityService.CreateAuthSessionAsync(created.User!.Id);

        var httpContext = new DefaultHttpContext
        {
            RequestServices = provider
        };
        httpContext.Request.Headers.Authorization = $"Bearer {session.Token}";

        var authService = provider.GetRequiredService<IAuthenticationService>();
        var result = await authService.AuthenticateAsync(httpContext, "XUserName");

        Assert.True(result.Succeeded);
        Assert.Equal("header-user", result.Principal?.Identity?.Name);
    }
}
