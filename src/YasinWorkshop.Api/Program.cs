using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Api;
using YasinWorkshop.Api.Data;
using YasinWorkshop.Api.Database;
using YasinWorkshop.Api.Security;

var builder = WebApplication.CreateBuilder(args);
const string xUserNameAuthenticationScheme = "XUserName";

var geminiModel = Environment.GetEnvironmentVariable("GEMINI_MODEL");
if (!string.IsNullOrWhiteSpace(geminiModel))
{
    builder.Configuration["Gemini:Model"] = geminiModel.Trim();
}

builder.Services.Configure<DatabaseIdentityOptions>(
    builder.Configuration.GetSection(DatabaseIdentityOptions.SectionName));
builder.Services.Configure<GeminiPieceAnalysisOptions>(
    builder.Configuration.GetSection(GeminiPieceAnalysisOptions.SectionName));

builder.Services.AddSingleton<DatabaseIdentityGuard>();
builder.Services.AddDbContext<YasinWorkshopDbContext>((serviceProvider, options) =>
{
    var connectionString = builder.Configuration.GetConnectionString("DevelopmentDatabase");
    options.UseSqlServer(connectionString, sql =>
    {
        sql.MigrationsAssembly(typeof(YasinWorkshopDbContext).Assembly.FullName);
        sql.EnableRetryOnFailure();
    });
});

builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database-identity");

builder.Services.AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = xUserNameAuthenticationScheme;
        options.DefaultChallengeScheme = xUserNameAuthenticationScheme;
        options.DefaultScheme = xUserNameAuthenticationScheme;
    })
    .AddScheme<AuthenticationSchemeOptions, XUserNameAuthenticationHandler>(xUserNameAuthenticationScheme, _ => { });

builder.Services.AddAuthorization();

builder.Services.AddScoped<UserSecurityService>();
builder.Services.AddScoped<DevelopmentOperationalDataResetEngine>();
builder.Services.AddScoped<EmployeeFinancialService>();
builder.Services.AddScoped<SupplierFinancialService>();
builder.Services.AddScoped<MessageOperationalService>();
builder.Services.AddScoped<StatementOperationalService>();
builder.Services.AddScoped<StatementPdfService>();
builder.Services.AddScoped<MessagingAutomationService>();
var geminiSecretDirectory = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "YasinWorkshop",
    "Gemini");
Directory.CreateDirectory(geminiSecretDirectory);

builder.Services.AddDataProtection()
    .SetApplicationName("YasinWorkshop")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(geminiSecretDirectory, "DataProtection-Keys")));
builder.Services.AddSingleton<IGeminiApiKeyStore>(serviceProvider =>
    new GeminiApiKeyStore(
        serviceProvider.GetRequiredService<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(),
        geminiSecretDirectory));

builder.Services.AddScoped<CustomerPiecePageAnalysisService>();
builder.Services.AddSingleton<IPiecePageImageProvider, GeminiPiecePageImageProvider>();
builder.Services.AddHostedService<MessagingBackgroundScheduler>();
builder.Services.AddHostedService<MessagingOutboxWorker>();
builder.Services.AddHttpClient("YasinWorkshop.LocalWhatsApp", (serviceProvider, client) =>
{
    var configuration = serviceProvider.GetRequiredService<IConfiguration>();
    var timeoutSeconds = configuration.GetValue<int>("Messaging:LocalWhatsApp:TimeoutSeconds");
    client.Timeout = TimeSpan.FromSeconds(timeoutSeconds is > 0 and <= 120 ? timeoutSeconds : 30);
});
builder.Services.AddHttpClient("YasinWorkshop.Gemini", (serviceProvider, client) =>
{
    var configuration = serviceProvider.GetRequiredService<IConfiguration>();
    var timeoutSeconds = configuration.GetValue<int>("Gemini:TimeoutSeconds");
    client.Timeout = TimeSpan.FromSeconds(timeoutSeconds is > 0 and <= 120 ? timeoutSeconds : 60);
});
builder.Services.AddSingleton<LocalWhatsAppGatewayProcessHost>();
builder.Services.AddSingleton<IHostedService>(serviceProvider =>
    serviceProvider.GetRequiredService<LocalWhatsAppGatewayProcessHost>());
builder.Services.AddSingleton<LocalWhatsAppGatewayClient>();
if (builder.Configuration.GetValue<bool>("Messaging:LocalWhatsApp:Enabled"))
{
    builder.Services.AddSingleton<IMessageTransport, LocalWhatsAppTransport>();
}
else
{
    builder.Services.AddSingleton<IMessageTransport, NoExternalWhatsAppTransport>();
}

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<YasinWorkshopDbContext>();
    await dbContext.Database.MigrateAsync();

    var automation = scope.ServiceProvider.GetRequiredService<MessagingAutomationService>();
    await automation.EnsureRequiredTemplatesAsync();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health");

app.MapGet("/api/identity", async (DatabaseIdentityGuard guard, IConfiguration config, CancellationToken cancellationToken) =>
{
    var connectionString = config.GetConnectionString("DevelopmentDatabase");
    var result = await guard.ValidateDevelopmentDatabaseAsync(connectionString, cancellationToken);

    if (!result.IsAllowed)
    {
        return Results.BadRequest(new
        {
            result.IsAllowed,
            result.Message,
            result.ServerName,
            result.DatabaseName
        });
    }

    return Results.Ok(new
    {
        result.IsAllowed,
        result.Message,
        result.ServerName,
        result.DatabaseName,
        result.DatabaseIdentity
    });
});

app.MapGet("/api/db-foundation", async (YasinWorkshopDbContext dbContext, CancellationToken cancellationToken) =>
{
    var appSettingsCount = await dbContext.AppSettings.CountAsync(cancellationToken);
    var userCount = await dbContext.Users.CountAsync(cancellationToken);
    var auditCount = await dbContext.AuditLogs.CountAsync(cancellationToken);

    return Results.Ok(new
    {
        Database = "YASIN_WORKSHOP_ES_VALIDATION",
        AppSettingsCount = appSettingsCount,
        UserCount = userCount,
        AuditCount = auditCount,
        Status = "Core foundation active"
    });
});

app.MapGet("/api/status", () => new
{
    Environment = "Development",
    Database = "YASIN_WORKSHOP_ES_VALIDATION",
    Guarded = true,
    GoldenBaselineProtected = true,
    LumarProtected = true,
    CoreFoundation = true,
    OperationalFoundation = true
});

app.MapOperationalFoundationEndpoints();
app.MapCustomerOperationalEndpoints();
app.MapEmployeeOperationalEndpoints();
app.MapSupplierOperationalEndpoints();
app.MapMessagingOperationalEndpoints();
app.MapCustomerPiecePageAnalysisEndpoints();
app.MapGeminiOwnerSettingsEndpoints();

await app.RunAsync();
