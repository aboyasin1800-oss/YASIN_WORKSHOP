using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Data;

namespace YasinWorkshop.Api.Security;

public sealed record CreateUserRequest
{
    public string UserName { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string? Email { get; init; }
    public string Password { get; init; } = string.Empty;
    public bool IsActive { get; init; } = true;
}

public sealed record CreateUserResult
{
    public bool IsSuccess { get; init; }
    public string Message { get; init; } = string.Empty;
    public User? User { get; init; }
    public string? PasswordHash { get; init; }
}

public sealed record CreateRoleRequest
{
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public bool IsActive { get; init; } = true;
}

public sealed record CreatePermissionRequest
{
    public string Code { get; init; } = string.Empty;
    public string? Description { get; init; }
    public bool IsActive { get; init; } = true;
}

public sealed record WriteAuditRequest
{
    public string EntityName { get; init; } = string.Empty;
    public string? EntityId { get; init; }
    public string Action { get; init; } = string.Empty;
    public string? ActorUserName { get; init; }
    public string? CorrelationId { get; init; }
    public string? Reason { get; init; }
    public string? BeforeJson { get; init; }
    public string? AfterJson { get; init; }
}

public sealed record UpdateUserRequest
{
    public string? UserName { get; init; }
    public string? DisplayName { get; init; }
    public string? Email { get; init; }
    public string? Password { get; init; }
    public bool? IsActive { get; init; }
}

public sealed record UpdateUserResult
{
    public bool IsSuccess { get; init; }
    public string Message { get; init; } = string.Empty;
    public User? User { get; init; }
}

public sealed record AssignRoleToUserResult
{
    public bool IsSuccess { get; init; }
    public bool IsDuplicate { get; init; }
    public string Message { get; init; } = string.Empty;
    public UserRole? UserRole { get; init; }
}

public sealed record ToggleUserStatusResult
{
    public bool IsSuccess { get; init; }
    public string Message { get; init; } = string.Empty;
    public User? User { get; init; }
}

public sealed record AssignPermissionToRoleResult
{
    public bool IsSuccess { get; init; }
    public bool IsDuplicate { get; init; }
    public string Message { get; init; } = string.Empty;
    public RolePermission? RolePermission { get; init; }
}

public sealed record SetUserScreenPermissionsResult
{
    public bool IsSuccess { get; init; }
    public string Message { get; init; } = string.Empty;
    public IReadOnlyList<string> ScreenKeys { get; init; } = Array.Empty<string>();
}

public sealed record CreateAuthSessionResult
{
    public required string Token { get; init; }
    public required AuthSession Session { get; init; }
}

public sealed class UserSecurityService
{
    public const string CustomerPieceBatchesCreatePermission = "customer_piece_batches.create";
    public const string CustomerPaymentsCreatePermission = "customer_payments.create";
    public const string CustomerFinancialsReadPermission = "customer_financials.read";

    public static readonly IReadOnlyList<string> AllScreenKeys = Array.AsReadOnly(new[]
    {
        "customers",
        "employees",
        "suppliers",
        "statements_messages",
        "revenue",
        "settings"
    });

    private readonly YasinWorkshopDbContext _dbContext;
    private readonly PasswordHasher<string> _passwordHasher = new();

    public UserSecurityService(YasinWorkshopDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<CreateUserResult> CreateUserAsync(CreateUserRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.UserName))
        {
            return new CreateUserResult { IsSuccess = false, Message = "Username is required." };
        }

        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 8)
        {
            return new CreateUserResult { IsSuccess = false, Message = "Password must be at least 8 characters." };
        }

        var normalizedUserName = request.UserName.Trim();
        if (await _dbContext.Users.AnyAsync(x => x.UserName == normalizedUserName))
        {
            return new CreateUserResult { IsSuccess = false, Message = $"User '{normalizedUserName}' already exists." };
        }

        var user = new User
        {
            Id = Guid.NewGuid(),
            UserName = normalizedUserName,
            DisplayName = string.IsNullOrWhiteSpace(request.DisplayName) ? normalizedUserName : request.DisplayName.Trim(),
            Email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim(),
            PasswordHash = HashPassword(request.Password),
            SecurityStamp = Guid.NewGuid().ToString("N"),
            IsActive = request.IsActive,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _dbContext.Users.Add(user);
        await _dbContext.SaveChangesAsync();

        return new CreateUserResult
        {
            IsSuccess = true,
            Message = "User created successfully.",
            User = user,
            PasswordHash = user.PasswordHash
        };
    }

    public async Task<Role> CreateRoleAsync(CreateRoleRequest request)
    {
        var normalized = (request.Name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            throw new InvalidOperationException("Role name is required.");
        }

        var existing = await _dbContext.Roles.FirstOrDefaultAsync(x => x.Name == normalized);
        if (existing is not null)
        {
            return existing;
        }

        var role = new Role
        {
            Id = Guid.NewGuid(),
            Name = normalized,
            Description = request.Description,
            IsActive = request.IsActive,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _dbContext.Roles.Add(role);
        await _dbContext.SaveChangesAsync();
        return role;
    }

    public async Task<Permission> CreatePermissionAsync(CreatePermissionRequest request)
    {
        var normalized = (request.Code ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            throw new InvalidOperationException("Permission code is required.");
        }

        var existing = await _dbContext.Permissions.FirstOrDefaultAsync(x => x.Code == normalized);
        if (existing is not null)
        {
            return existing;
        }

        var permission = new Permission
        {
            Id = Guid.NewGuid(),
            Code = normalized,
            Description = request.Description,
            IsActive = request.IsActive,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _dbContext.Permissions.Add(permission);
        await _dbContext.SaveChangesAsync();
        return permission;
    }

    public async Task<AssignRoleToUserResult> AssignRoleToUserAsync(Guid userId, Guid roleId, string? actorUserName = null)
    {
        var user = await _dbContext.Users.FirstOrDefaultAsync(x => x.Id == userId);
        if (user is null)
        {
            return new AssignRoleToUserResult { IsSuccess = false, IsDuplicate = false, Message = "User was not found." };
        }

        var role = await _dbContext.Roles.FirstOrDefaultAsync(x => x.Id == roleId);
        if (role is null)
        {
            return new AssignRoleToUserResult { IsSuccess = false, IsDuplicate = false, Message = "Role was not found." };
        }

        var existing = await _dbContext.UserRoles.FirstOrDefaultAsync(x => x.UserId == userId && x.RoleId == roleId);
        if (existing is not null)
        {
            return new AssignRoleToUserResult
            {
                IsSuccess = true,
                IsDuplicate = false,
                Message = "Role assignment already exists.",
                UserRole = existing
            };
        }

        var userRole = new UserRole
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            RoleId = roleId,
            CreatedAt = DateTime.UtcNow
        };

        _dbContext.UserRoles.Add(userRole);
        await _dbContext.SaveChangesAsync();

        await WriteAuditAsync(new WriteAuditRequest
        {
            EntityName = "user_roles",
            EntityId = userRole.Id.ToString(),
            Action = "assign",
            ActorUserName = actorUserName,
            Reason = "Assigned role to user.",
            AfterJson = $"{{\"userId\":\"{userId}\",\"roleId\":\"{roleId}\"}}"
        });

        return new AssignRoleToUserResult
        {
            IsSuccess = true,
            IsDuplicate = false,
            Message = "Role assigned successfully.",
            UserRole = userRole
        };
    }

    public async Task<UpdateUserResult> UpdateUserAsync(Guid userId, UpdateUserRequest request, string? actorUserName = null)
    {
        if (request is null)
        {
            return new UpdateUserResult { IsSuccess = false, Message = "Update request is required." };
        }

        var user = await _dbContext.Users.FirstOrDefaultAsync(x => x.Id == userId);
        if (user is null)
        {
            return new UpdateUserResult { IsSuccess = false, Message = "User was not found." };
        }

        var beforeJson = $"{{\"displayName\":\"{user.DisplayName}\",\"email\":\"{user.Email ?? string.Empty}\",\"isActive\":{user.IsActive.ToString().ToLowerInvariant()}}}";

        if (IsOwnerUser(user) && request.IsActive.HasValue && !request.IsActive.Value)
        {
            return new UpdateUserResult { IsSuccess = false, Message = "The primary owner account cannot be disabled." };
        }

        if (IsOwnerUser(user) && !string.IsNullOrWhiteSpace(request.UserName) && !string.Equals(user.UserName, request.UserName.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return new UpdateUserResult { IsSuccess = false, Message = "The primary owner username cannot be changed." };
        }

        if (!string.IsNullOrWhiteSpace(request.UserName) && !string.Equals(user.UserName, request.UserName.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            var duplicateUserName = await _dbContext.Users.AnyAsync(x => x.UserName == request.UserName.Trim() && x.Id != userId);
            if (duplicateUserName)
            {
                return new UpdateUserResult { IsSuccess = false, Message = "User name is already in use." };
            }

            user.UserName = request.UserName.Trim();
        }

        if (!string.IsNullOrWhiteSpace(request.DisplayName))
        {
            user.DisplayName = request.DisplayName.Trim();
        }

        if (request.Email is not null)
        {
            user.Email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();
        }

        if (request.IsActive.HasValue)
        {
            user.IsActive = request.IsActive.Value;
        }

        if (!string.IsNullOrWhiteSpace(request.Password))
        {
            if (request.Password.Length < 8)
            {
                return new UpdateUserResult { IsSuccess = false, Message = "Password must be at least 8 characters." };
            }

            user.PasswordHash = HashPassword(request.Password);
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            await RevokeAllAuthSessionsAsync(user.Id);
        }

        user.UpdatedAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync();

        await WriteAuditAsync(new WriteAuditRequest
        {
            EntityName = "users",
            EntityId = user.Id.ToString(),
            Action = "update",
            ActorUserName = actorUserName,
            Reason = "Updated user administrative record.",
            BeforeJson = beforeJson,
            AfterJson = $"{{\"displayName\":\"{user.DisplayName}\",\"email\":\"{user.Email ?? string.Empty}\",\"isActive\":{user.IsActive.ToString().ToLowerInvariant()}}}"
        });

        return new UpdateUserResult
        {
            IsSuccess = true,
            Message = "User updated successfully.",
            User = user
        };
    }

    public async Task<ToggleUserStatusResult> ToggleUserStatusAsync(Guid userId, bool isActive, string? actorUserName = null)
    {
        var user = await _dbContext.Users.FirstOrDefaultAsync(x => x.Id == userId);
        if (user is null)
        {
            return new ToggleUserStatusResult { IsSuccess = false, Message = "User was not found." };
        }

        if (IsOwnerUser(user) && !isActive)
        {
            return new ToggleUserStatusResult { IsSuccess = false, Message = "The primary owner account cannot be disabled." };
        }

        var beforeJson = $"{{\"isActive\":{user.IsActive.ToString().ToLowerInvariant()}}}";
        user.IsActive = isActive;
        user.UpdatedAt = DateTime.UtcNow;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await _dbContext.SaveChangesAsync();

        if (!isActive)
        {
            await RevokeAllAuthSessionsAsync(user.Id);
        }

        await WriteAuditAsync(new WriteAuditRequest
        {
            EntityName = "users",
            EntityId = user.Id.ToString(),
            Action = "toggle_status",
            ActorUserName = actorUserName,
            Reason = "Toggled user active status.",
            BeforeJson = beforeJson,
            AfterJson = $"{{\"isActive\":{user.IsActive.ToString().ToLowerInvariant()}}}"
        });

        return new ToggleUserStatusResult
        {
            IsSuccess = true,
            Message = isActive ? "User enabled successfully." : "User disabled successfully.",
            User = user
        };
    }

    public async Task<AssignPermissionToRoleResult> AssignPermissionToRoleAsync(Guid roleId, Guid permissionId, string? actorUserName = null)
    {
        var existing = await _dbContext.RolePermissions.FirstOrDefaultAsync(x => x.RoleId == roleId && x.PermissionId == permissionId);
        if (existing is not null)
        {
            return new AssignPermissionToRoleResult
            {
                IsSuccess = true,
                IsDuplicate = false,
                Message = "Permission assignment already exists.",
                RolePermission = existing
            };
        }

        var rolePermission = new RolePermission
        {
            Id = Guid.NewGuid(),
            RoleId = roleId,
            PermissionId = permissionId,
            CreatedAt = DateTime.UtcNow
        };

        _dbContext.RolePermissions.Add(rolePermission);
        await _dbContext.SaveChangesAsync();

        await WriteAuditAsync(new WriteAuditRequest
        {
            EntityName = "role_permissions",
            EntityId = rolePermission.Id.ToString(),
            Action = "assign",
            ActorUserName = actorUserName,
            Reason = "Assigned permission to role.",
            AfterJson = $"{{\"roleId\":\"{roleId}\",\"permissionId\":\"{permissionId}\"}}"
        });

        return new AssignPermissionToRoleResult
        {
            IsSuccess = true,
            IsDuplicate = false,
            Message = "Permission assigned successfully.",
            RolePermission = rolePermission
        };
    }

    public bool IsOwnerUser(User user)
    {
        return string.Equals(user.UserName, "yasin", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<bool> IsOwnerAsync(Guid userId)
    {
        var user = await _dbContext.Users.FirstOrDefaultAsync(x => x.Id == userId);
        return user is not null && user.IsActive && IsOwnerUser(user);
    }

    public async Task<IReadOnlyList<string>> GetAllowedScreenKeysAsync(Guid userId)
    {
        var user = await _dbContext.Users.FirstOrDefaultAsync(x => x.Id == userId);
        if (user is null || !user.IsActive)
        {
            return Array.Empty<string>();
        }

        if (IsOwnerUser(user))
        {
            return AllScreenKeys;
        }

        var keys = await _dbContext.UserScreenPermissions
            .AsNoTracking()
            .Where(x => x.UserId == userId)
            .Select(x => x.ScreenKey)
            .ToListAsync();

        return keys
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(IsValidScreenKey)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<bool> HasScreenAccessAsync(Guid userId, string screenKey)
    {
        if (!IsValidScreenKey(screenKey))
        {
            return false;
        }

        var user = await _dbContext.Users.FirstOrDefaultAsync(x => x.Id == userId);
        if (user is null || !user.IsActive)
        {
            return false;
        }

        if (IsOwnerUser(user))
        {
            return true;
        }

        return await _dbContext.UserScreenPermissions
            .AsNoTracking()
            .AnyAsync(x => x.UserId == userId && x.ScreenKey == screenKey);
    }

    public async Task<SetUserScreenPermissionsResult> SetAllowedScreenKeysAsync(
        Guid userId,
        IEnumerable<string> screenKeys,
        string? actorUserName = null)
    {
        var user = await _dbContext.Users.FirstOrDefaultAsync(x => x.Id == userId);
        if (user is null)
        {
            return new SetUserScreenPermissionsResult { IsSuccess = false, Message = "User was not found." };
        }

        if (IsOwnerUser(user))
        {
            return new SetUserScreenPermissionsResult
            {
                IsSuccess = true,
                Message = "The primary owner has all screens.",
                ScreenKeys = AllScreenKeys
            };
        }

        var normalizedKeys = screenKeys
            .Where(IsValidScreenKey)
            .Select(x => x.Trim().ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToArray();

        var existing = await _dbContext.UserScreenPermissions
            .Where(x => x.UserId == userId)
            .ToListAsync();

        foreach (var row in existing.Where(x => !normalizedKeys.Contains(x.ScreenKey, StringComparer.OrdinalIgnoreCase)).ToArray())
        {
            _dbContext.UserScreenPermissions.Remove(row);
        }

        foreach (var screenKey in normalizedKeys.Where(key => !existing.Any(x => string.Equals(x.ScreenKey, key, StringComparison.OrdinalIgnoreCase))))
        {
            _dbContext.UserScreenPermissions.Add(new UserScreenPermission
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ScreenKey = screenKey,
                CreatedAt = DateTime.UtcNow
            });
        }

        await _dbContext.SaveChangesAsync();

        await WriteAuditAsync(new WriteAuditRequest
        {
            EntityName = "user_screen_permissions",
            EntityId = user.Id.ToString(),
            Action = "replace",
            ActorUserName = actorUserName,
            Reason = "Replaced the user's allowed screen list.",
            AfterJson = $"{{\"screenKeys\":[{string.Join(",", normalizedKeys.Select(key => $"\"{key}\""))}]}}"
        });

        return new SetUserScreenPermissionsResult
        {
            IsSuccess = true,
            Message = "Screen permissions updated successfully.",
            ScreenKeys = normalizedKeys
        };
    }

    public async Task<CreateAuthSessionResult> CreateAuthSessionAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var user = await _dbContext.Users.FirstOrDefaultAsync(x => x.Id == userId && x.IsActive, cancellationToken)
            ?? throw new InvalidOperationException("The user is not active.");

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var session = new AuthSession
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = HashSessionToken(token),
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddDays(30)
        };

        _dbContext.AuthSessions.Add(session);
        await _dbContext.SaveChangesAsync(cancellationToken);
        session.User = user;

        return new CreateAuthSessionResult
        {
            Token = token,
            Session = session
        };
    }

    public async Task<AuthSession?> GetValidAuthSessionAsync(string token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var tokenHash = HashSessionToken(token.Trim());
        var now = DateTime.UtcNow;
        var session = await _dbContext.AuthSessions
            .Include(x => x.User)
            .FirstOrDefaultAsync(x => x.TokenHash == tokenHash, cancellationToken);

        if (session is null || session.RevokedAt.HasValue || session.ExpiresAt <= now || !session.User.IsActive)
        {
            return null;
        }

        return session;
    }

    public async Task RevokeAuthSessionAsync(Guid sessionId)
    {
        var session = await _dbContext.AuthSessions.FirstOrDefaultAsync(x => x.Id == sessionId);
        if (session is null || session.RevokedAt.HasValue)
        {
            return;
        }

        session.RevokedAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync();
    }

    public async Task RevokeAllAuthSessionsAsync(Guid userId)
    {
        var now = DateTime.UtcNow;
        var sessions = await _dbContext.AuthSessions
            .Where(x => x.UserId == userId && x.RevokedAt == null)
            .ToListAsync();

        foreach (var session in sessions)
        {
            session.RevokedAt = now;
        }

        if (sessions.Count > 0)
        {
            await _dbContext.SaveChangesAsync();
        }
    }

    public async Task<(bool IsAuthorized, string UserName)> AuthorizeAsync(
        HttpContext httpContext,
        string? screenKey,
        bool ownerOnly,
        CancellationToken cancellationToken = default)
    {
        var identity = httpContext.User.Identity;
        if (identity is null || !identity.IsAuthenticated)
        {
            return (false, string.Empty);
        }

        var nameIdentifier = httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(nameIdentifier, out var userId))
        {
            return (false, string.Empty);
        }

        var user = await _dbContext.Users.FirstOrDefaultAsync(x => x.Id == userId, cancellationToken);
        if (user is null || !user.IsActive)
        {
            return (false, string.Empty);
        }

        if (ownerOnly)
        {
            return IsOwnerUser(user) ? (true, user.UserName) : (false, string.Empty);
        }

        if (IsOwnerUser(user))
        {
            return (true, user.UserName);
        }

        if (string.IsNullOrWhiteSpace(screenKey))
        {
            return (false, string.Empty);
        }

        var hasScreen = await HasScreenAccessAsync(user.Id, screenKey);
        return hasScreen ? (true, user.UserName) : (false, string.Empty);
    }

    public static bool IsValidScreenKey(string? screenKey)
    {
        if (string.IsNullOrWhiteSpace(screenKey))
        {
            return false;
        }

        var normalized = screenKey.Trim();
        return AllScreenKeys.Contains(normalized, StringComparer.OrdinalIgnoreCase)
            || string.Equals(normalized, CustomerPieceBatchesCreatePermission, StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, CustomerPaymentsCreatePermission, StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, CustomerFinancialsReadPermission, StringComparison.OrdinalIgnoreCase);
    }

    public static string HashSessionToken(string token)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
    }

    public async Task<bool> HasPermissionAsync(Guid userId, string permissionCode)
    {
        var userPermissions = await _dbContext.UserRoles
            .Where(x => x.UserId == userId)
            .Join(_dbContext.RolePermissions,
                userRole => userRole.RoleId,
                rolePermission => rolePermission.RoleId,
                (userRole, rolePermission) => rolePermission.PermissionId)
            .Join(_dbContext.Permissions,
                permissionId => permissionId,
                permission => permission.Id,
                (_, permission) => permission.Code)
            .ToListAsync();

        return userPermissions.Contains(permissionCode, StringComparer.OrdinalIgnoreCase);
    }

    public async Task<bool> IsUserAuthorizedAsync(string userName, string permissionCode)
    {
        var normalizedUserName = userName.Trim();
        var user = await _dbContext.Users
            .FirstOrDefaultAsync(x => x.UserName == normalizedUserName);

        if (user is null || !user.IsActive)
        {
            return false;
        }

        return await HasPermissionAsync(user.Id, permissionCode);
    }

    public async Task<bool> IsValidLoginAsync(string userName, string password)
    {
        var normalizedUserName = userName.Trim();
        var user = await _dbContext.Users.FirstOrDefaultAsync(x => x.UserName == normalizedUserName);
        if (user is null || !user.IsActive)
        {
            return false;
        }

        var verification = _passwordHasher.VerifyHashedPassword(user.UserName, user.PasswordHash, password);
        return verification == PasswordVerificationResult.Success || verification == PasswordVerificationResult.SuccessRehashNeeded;
    }

    public async Task<AuditLog> WriteAuditAsync(WriteAuditRequest request)
    {
        var audit = new AuditLog
        {
            Id = Guid.NewGuid(),
            EntityName = string.IsNullOrWhiteSpace(request.EntityName) ? "unknown" : request.EntityName.Trim(),
            EntityId = request.EntityId,
            Action = string.IsNullOrWhiteSpace(request.Action) ? "unknown" : request.Action.Trim(),
            ActorUserName = request.ActorUserName,
            CorrelationId = request.CorrelationId,
            Reason = request.Reason,
            BeforeJson = request.BeforeJson,
            AfterJson = request.AfterJson,
            OperationTime = DateTime.UtcNow
        };

        _dbContext.AuditLogs.Add(audit);
        await _dbContext.SaveChangesAsync();
        return audit;
    }

    public static string HashPassword(string input)
    {
        var passwordHasher = new PasswordHasher<string>();
        return passwordHasher.HashPassword(Guid.NewGuid().ToString(), input);
    }
}
