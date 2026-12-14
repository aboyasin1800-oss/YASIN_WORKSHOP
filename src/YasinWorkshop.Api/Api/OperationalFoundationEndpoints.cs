using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Data;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Api.Api;

public static class OperationalFoundationEndpoints
{
    public static WebApplication MapOperationalFoundationEndpoints(this WebApplication app)
    {
        app.MapPost("/api/auth/login", async (YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, LoginRequest request, CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(request.UserName) || string.IsNullOrWhiteSpace(request.Password))
            {
                return Results.BadRequest(new { message = "Username and password are required." });
            }

            var user = await dbContext.Users.FirstOrDefaultAsync(x => x.UserName == request.UserName.Trim(), cancellationToken);
            if (user is null || !user.IsActive || !await userSecurityService.IsValidLoginAsync(request.UserName, request.Password))
            {
                return Results.Unauthorized();
            }

            user.LastLoginAt = DateTime.UtcNow;
            user.UpdatedAt = DateTime.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);

            var session = await userSecurityService.CreateAuthSessionAsync(user.Id, cancellationToken);
            var allowedScreenKeys = await userSecurityService.GetAllowedScreenKeysAsync(user.Id);

            return Results.Ok(new
            {
                user.Id,
                user.UserName,
                user.DisplayName,
                user.Email,
                user.IsActive,
                user.LastLoginAt,
                SessionToken = session.Token,
                IsOwner = userSecurityService.IsOwnerUser(user),
                AllowedScreenKeys = allowedScreenKeys
            });
        });

        app.MapGet("/api/auth/session", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, CancellationToken cancellationToken) =>
        {
            var identity = httpContext.User.Identity;
            if (identity is null || !identity.IsAuthenticated)
            {
                return Results.Unauthorized();
            }

            var nameIdentifier = httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (!Guid.TryParse(nameIdentifier, out var userId))
            {
                return Results.Unauthorized();
            }

            var user = await dbContext.Users.FirstOrDefaultAsync(x => x.Id == userId, cancellationToken);
            if (user is null || !user.IsActive)
            {
                return Results.Unauthorized();
            }

            var allowedScreenKeys = await userSecurityService.GetAllowedScreenKeysAsync(user.Id);
            return Results.Ok(new
            {
                user.Id,
                user.UserName,
                user.DisplayName,
                user.Email,
                user.IsActive,
                user.LastLoginAt,
                IsOwner = userSecurityService.IsOwnerUser(user),
                AllowedScreenKeys = allowedScreenKeys
            });
        });

        app.MapPost("/api/auth/logout", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, CancellationToken cancellationToken) =>
        {
            if (httpContext.User.Identity?.IsAuthenticated != true)
            {
                return Results.Unauthorized();
            }

            var sessionId = httpContext.User.FindFirst("session_id")?.Value;
            if (Guid.TryParse(sessionId, out var parsedSessionId))
            {
                await userSecurityService.RevokeAuthSessionAsync(parsedSessionId);
            }

            return Results.Ok(new { Message = "Session revoked." });
        });

        app.MapGet("/api/users", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "users.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var users = await dbContext.Users
                .OrderBy(x => x.UserName)
                .Select(x => new
                {
                    x.Id,
                    x.UserName,
                    x.DisplayName,
                    x.Email,
                    x.IsActive,
                    x.CreatedAt,
                    x.LastLoginAt
                })
                .ToListAsync(cancellationToken);

            return Results.Ok(users);
        });

        app.MapPost("/api/users", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, CreateUserRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "users.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var result = await userSecurityService.CreateUserAsync(request);
            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            await userSecurityService.WriteAuditAsync(new WriteAuditRequest
            {
                EntityName = "users",
                EntityId = result.User!.Id.ToString(),
                Action = "create",
                ActorUserName = auth.UserName,
                Reason = "User created via operational foundation endpoint.",
                AfterJson = $"{{\"userName\":\"{result.User.UserName}\"}}"
            });

            return Results.Ok(new
            {
                result.User.Id,
                result.User.UserName,
                result.User.DisplayName,
                result.User.Email,
                result.User.IsActive,
                result.Message
            });
        });

        app.MapPatch("/api/users/{userId:guid}", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid userId, UpdateUserRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "users.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var result = await userSecurityService.UpdateUserAsync(userId, request, auth.UserName);
            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            return Results.Ok(new
            {
                result.User!.Id,
                result.User.UserName,
                result.User.DisplayName,
                result.User.Email,
                result.User.IsActive,
                result.Message
            });
        });

        app.MapPost("/api/users/{userId:guid}/status", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid userId, ToggleUserStatusRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "users.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var result = await userSecurityService.ToggleUserStatusAsync(userId, request.IsActive, auth.UserName);
            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            return Results.Ok(new
            {
                result.User!.Id,
                result.User.UserName,
                result.User.DisplayName,
                result.User.IsActive,
                result.Message
            });
        });

        app.MapPost("/api/users/{userId:guid}/roles", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid userId, AssignRoleRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "users.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            if (!Guid.TryParse(request.RoleId, out var roleId))
            {
                return Results.BadRequest(new { message = "The roleId field must be a valid GUID string." });
            }

            var result = await userSecurityService.AssignRoleToUserAsync(userId, roleId, auth.UserName);
            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            return Results.Ok(result);
        });

        app.MapGet("/api/users/{userId:guid}/screens", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid userId, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "users.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var screenKeys = await userSecurityService.GetAllowedScreenKeysAsync(userId);
            return Results.Ok(new
            {
                userId,
                ScreenKeys = screenKeys
            });
        });

        app.MapPut("/api/users/{userId:guid}/screens", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid userId, SetUserScreensRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "users.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var result = await userSecurityService.SetAllowedScreenKeysAsync(userId, request.ScreenKeys ?? new List<string>(), auth.UserName);
            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            return Results.Ok(new
            {
                result.IsSuccess,
                result.Message,
                result.ScreenKeys
            });
        });

        app.MapGet("/api/roles", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "roles.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var roles = await dbContext.Roles
                .OrderBy(x => x.Name)
                .Select(x => new
                {
                    x.Id,
                    x.Name,
                    x.Description,
                    x.IsActive,
                    x.CreatedAt
                })
                .ToListAsync(cancellationToken);

            return Results.Ok(roles);
        });

        app.MapPost("/api/roles", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, CreateRoleRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "roles.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var role = await userSecurityService.CreateRoleAsync(request);
            await userSecurityService.WriteAuditAsync(new WriteAuditRequest
            {
                EntityName = "roles",
                EntityId = role.Id.ToString(),
                Action = "create",
                ActorUserName = auth.UserName,
                Reason = "Role created via operational foundation endpoint.",
                AfterJson = $"{{\"roleName\":\"{role.Name}\"}}"
            });

            return Results.Ok(new
            {
                role.Id,
                role.Name,
                role.Description,
                role.IsActive,
                role.CreatedAt
            });
        });

        app.MapPost("/api/roles/{roleId:guid}/permissions", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid roleId, AssignPermissionRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "roles.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            if (!Guid.TryParse(request.PermissionId, out var permissionId))
            {
                return Results.BadRequest(new { message = "The permissionId field must be a valid GUID string." });
            }

            var result = await userSecurityService.AssignPermissionToRoleAsync(roleId, permissionId, auth.UserName);
            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            return Results.Ok(result);
        });

        app.MapGet("/api/permissions", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "permissions.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var permissions = await dbContext.Permissions
                .OrderBy(x => x.Code)
                .Select(x => new
                {
                    x.Id,
                    x.Code,
                    x.Description,
                    x.IsActive,
                    x.CreatedAt
                })
                .ToListAsync(cancellationToken);

            return Results.Ok(permissions);
        });

        app.MapPost("/api/permissions", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, CreatePermissionRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "permissions.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var permission = await userSecurityService.CreatePermissionAsync(request);
            await userSecurityService.WriteAuditAsync(new WriteAuditRequest
            {
                EntityName = "permissions",
                EntityId = permission.Id.ToString(),
                Action = "create",
                ActorUserName = auth.UserName,
                Reason = "Permission created via operational foundation endpoint.",
                AfterJson = $"{{\"permissionCode\":\"{permission.Code}\"}}"
            });

            return Results.Ok(new
            {
                permission.Id,
                permission.Code,
                permission.Description,
                permission.IsActive,
                permission.CreatedAt
            });
        });

        app.MapGet("/api/settings", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "settings.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var settings = await dbContext.AppSettings
                .OrderBy(x => x.Key)
                .Select(x => new
                {
                    x.Id,
                    x.Key,
                    x.Value,
                    x.ValueType,
                    x.CreatedAt,
                    x.UpdatedAt
                })
                .ToListAsync(cancellationToken);

            return Results.Ok(settings);
        });

        app.MapPost("/api/settings", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, AppSettingRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "settings.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var key = request.Key.Trim();
            if (string.IsNullOrWhiteSpace(key))
            {
                return Results.BadRequest(new { message = "Setting key is required." });
            }

            if (request.ValueType.Equals("password", StringComparison.OrdinalIgnoreCase) ||
                request.ValueType.Equals("token", StringComparison.OrdinalIgnoreCase) ||
                request.ValueType.Equals("secret", StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest(new { message = "Secret values are not allowed in application settings." });
            }

            var setting = await dbContext.AppSettings.FirstOrDefaultAsync(x => x.Key == key, cancellationToken);
            var beforeValue = setting is null ? null : setting.Value;
            if (setting is null)
            {
                setting = new AppSetting
                {
                    Id = Guid.NewGuid(),
                    Key = key,
                    Value = request.Value ?? string.Empty,
                    ValueType = request.ValueType,
                    CreatedAt = DateTime.UtcNow
                };

                dbContext.AppSettings.Add(setting);
            }
            else
            {
                setting.Value = request.Value ?? string.Empty;
                setting.ValueType = request.ValueType;
                setting.UpdatedAt = DateTime.UtcNow;
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            await userSecurityService.WriteAuditAsync(new WriteAuditRequest
            {
                EntityName = "app_settings",
                EntityId = setting.Id.ToString(),
                Action = "update",
                ActorUserName = auth.UserName,
                CorrelationId = Guid.NewGuid().ToString("N"),
                Reason = "Validated operational setting update.",
                BeforeJson = beforeValue is null ? null : $"{{\"value\":\"{beforeValue}\"}}",
                AfterJson = $"{{\"value\":\"{setting.Value}\"}}"
            });

            return Results.Ok(new
            {
                setting.Id,
                setting.Key,
                setting.Value,
                setting.ValueType,
                setting.CreatedAt,
                setting.UpdatedAt
            });
        });

        app.MapGet("/api/development/reset-operational-data/preview", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, DevelopmentOperationalDataResetEngine resetEngine, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "development.operational_reset", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var preview = await resetEngine.PreviewAsync(cancellationToken: cancellationToken);
            if (!preview.IsAllowed)
            {
                return Results.BadRequest(new { preview.Message, preview.DatabaseName, preview.ServerName, preview.IsAllowed });
            }

            return Results.Ok(preview);
        });

        app.MapPost("/api/development/reset-operational-data", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, DevelopmentOperationalDataResetEngine resetEngine, DevelopmentOperationalResetRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "development.operational_reset", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var result = await resetEngine.ExecuteAsync(request, cancellationToken: cancellationToken);
            if (!result.IsSuccess)
            {
                return Results.BadRequest(new
                {
                    result.Message,
                    result.DatabaseName,
                    result.DeletedRows,
                    result.WasDryRun,
                    result.ConfirmationToken,
                    result.IsSuccess
                });
            }

            return Results.Ok(result);
        });

        app.MapGet("/api/audit", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "audit.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var auditEntries = await dbContext.AuditLogs
                .OrderByDescending(x => x.OperationTime)
                .Take(100)
                .Select(x => new
                {
                    x.Id,
                    x.EntityName,
                    x.EntityId,
                    x.Action,
                    x.ActorUserName,
                    x.CorrelationId,
                    x.Reason,
                    x.BeforeJson,
                    x.AfterJson,
                    x.OperationTime
                })
                .ToListAsync(cancellationToken);

            return Results.Ok(auditEntries);
        });

        app.MapPost("/api/customer-sync/push", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, MessagingAutomationService messagingAutomation, CustomerSyncRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "customers.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            if (string.Equals(request.EntityType, "customer_piece_batch", StringComparison.OrdinalIgnoreCase))
            {
                var actionAuth = await userSecurityService.AuthorizeAsync(httpContext, UserSecurityService.CustomerPieceBatchesCreatePermission, false, cancellationToken);
                if (!actionAuth.IsAuthorized)
                {
                    return Results.Forbid();
                }
            }

            var syncService = new CustomerSyncService(dbContext);
            var result = await syncService.ApplyCustomerSyncAsync(request);

            if (!result.IsSuccess)
            {
                return Results.Conflict(new
                {
                    result.ResultCode,
                    result.Message,
                    result.ServerVersion
                });
            }

            if (result.PieceBatch is not null)
            {
                if (result.ResultCode == "created")
                {
                    try
                    {
                        await messagingAutomation.QueueCustomerPieceBatchNotificationAsync(result.PieceBatch, cancellationToken);
                    }
                    catch
                    {
                    }
                }

                return Results.Ok(new
                {
                    result.IsSuccess,
                    result.ResultCode,
                    result.Message,
                    result.ServerVersion,
                    BatchId = result.PieceBatch.Id,
                    result.PieceBatch.CustomerId,
                    result.PieceBatch.OperationDate,
                    result.PieceBatch.PieceCount,
                    result.PieceBatch.AppliedUnitPrice,
                    result.PieceBatch.TotalAmount,
                    result.PieceBatch.Currency
                });
            }

            return Results.Ok(result);
        });

        app.MapGet("/api/customer-sync/pull", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, [FromQuery] string? fromVersion, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "customers.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var syncService = new CustomerSyncService(dbContext);
            var result = await syncService.PullCustomerChangesAsync(fromVersion);
            return Results.Ok(result);
        });

        return app;
    }

    private static async Task<(bool IsAuthorized, string UserName)> AuthorizeAsync(
        HttpContext httpContext,
        YasinWorkshopDbContext dbContext,
        UserSecurityService userSecurityService,
        string requiredPermission,
        CancellationToken cancellationToken)
    {
        var ownerOnly = requiredPermission is "users.read"
            or "users.write"
            or "roles.read"
            or "roles.write"
            or "permissions.read"
            or "permissions.write"
            or "audit.read"
            or "development.operational_reset";

        var screenKey = requiredPermission switch
        {
            "settings.read" or "settings.write" => "settings",
            "customers.read" or "customers.write" => "customers",
            "employees.read" or "employees.write" => "employees",
            "suppliers.read" or "suppliers.write" or "supplier_invoices.read" or "supplier_invoices.create" or "supplier_payments.read" or "supplier_payments.create" => "suppliers",
            "statements.read" or "messages.read" or "messages.queue" or "messages.retry" or "templates.read" or "templates.update" => "statements_messages",
            _ => null
        };

        return await userSecurityService.AuthorizeAsync(httpContext, screenKey, ownerOnly, cancellationToken);
    }

    private sealed record LoginRequest
    {
        public string UserName { get; init; } = string.Empty;
        public string Password { get; init; } = string.Empty;
    }

    private sealed record AppSettingRequest
    {
        public string Key { get; init; } = string.Empty;
        public string? Value { get; init; }
        public string ValueType { get; init; } = "string";
    }
    public sealed record SetUserScreensRequest
    {
        public List<string>? ScreenKeys { get; init; }
    }
    private sealed record ToggleUserStatusRequest
    {
        public bool IsActive { get; init; }
    }

    private sealed record AssignRoleRequest
    {
        public string RoleId { get; init; } = string.Empty;
    }

    private sealed record AssignPermissionRequest
    {
        public string PermissionId { get; init; } = string.Empty;
    }
}
