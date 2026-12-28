using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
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

var proxyTrustOptions = builder.Configuration
    .GetSection(ProxyTrustOptions.SectionName)
    .Get<ProxyTrustOptions>() ?? new ProxyTrustOptions();
var trustedProxies = proxyTrustOptions.ResolveKnownProxies();
var trustedNetworks = proxyTrustOptions.ResolveKnownNetworks();

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();

    foreach (var proxy in trustedProxies)
    {
        options.KnownProxies.Add(proxy);
    }

    foreach (var network in trustedNetworks)
    {
        options.KnownIPNetworks.Add(new System.Net.IPNetwork(network.Address, network.PrefixLength));
    }
});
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
    .AddCheck<DatabaseHealthCheck>("database-identity")
    .AddCheck<StatementPdfHealthCheck>("statement-pdf");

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

var dataProtectionKeysDirectory = Path.Combine(geminiSecretDirectory, "DataProtection-Keys");
var dataProtectionBuilder = builder.Services.AddDataProtection()
    .SetApplicationName("YasinWorkshop")
    .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeysDirectory));

var dataProtectionCertificateOptions = builder.Configuration
    .GetSection(DataProtectionCertificateOptions.SectionName)
    .Get<DataProtectionCertificateOptions>() ?? new DataProtectionCertificateOptions();
var dataProtectionCertificate = dataProtectionCertificateOptions.ResolveCertificate();

DataProtectionKeyRingMigrationResult? dataProtectionKeyMigrationResult = null;
if (dataProtectionCertificate is not null)
{
    dataProtectionKeyMigrationResult = DataProtectionKeyRingEncryption.EncryptLegacyKeys(
        dataProtectionKeysDirectory,
        dataProtectionCertificate);
    dataProtectionBuilder.ProtectKeysWithCertificate(dataProtectionCertificate);
}
else if (OperatingSystem.IsLinux() && builder.Environment.IsProduction())
{
    throw new InvalidOperationException(
        "Production on Linux requires DataProtectionCertificate:CertificatePath and a private X.509 key-certificate.");
}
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
var localWhatsAppOptions = builder.Configuration
    .GetSection(LocalWhatsAppGatewayOptions.SectionName)
    .Get<LocalWhatsAppGatewayOptions>() ?? new LocalWhatsAppGatewayOptions();
var localWhatsAppMode = localWhatsAppOptions.ResolveMode();

if (localWhatsAppMode == LocalWhatsAppGatewayMode.Embedded)
{
    builder.Services.AddSingleton<LocalWhatsAppGatewayProcessHost>();
    builder.Services.AddSingleton<IHostedService>(serviceProvider =>
        serviceProvider.GetRequiredService<LocalWhatsAppGatewayProcessHost>());
}

builder.Services.AddSingleton<LocalWhatsAppGatewayClient>(serviceProvider =>
{
    var processHost = localWhatsAppMode == LocalWhatsAppGatewayMode.Embedded
        ? serviceProvider.GetService<LocalWhatsAppGatewayProcessHost>()
        : null;
    return new LocalWhatsAppGatewayClient(
        serviceProvider.GetRequiredService<IHttpClientFactory>(),
        builder.Configuration,
        processHost);
});

if (localWhatsAppMode != LocalWhatsAppGatewayMode.Disabled
    && localWhatsAppOptions.Enabled)
{
    builder.Services.AddSingleton<IMessageTransport, LocalWhatsAppTransport>();
}
else
{
    builder.Services.AddSingleton<IMessageTransport, NoExternalWhatsAppTransport>();
}

var app = builder.Build();

app.Logger.LogInformation(
    "DataProtectionKeyRing CertificateConfigured={CertificateConfigured} KeysScanned={KeysScanned} KeysEncrypted={KeysEncrypted} KeysAlreadyEncrypted={KeysAlreadyEncrypted}",
    dataProtectionCertificate is not null,
    dataProtectionKeyMigrationResult?.KeyFilesScanned ?? 0,
    dataProtectionKeyMigrationResult?.KeysEncrypted ?? 0,
    dataProtectionKeyMigrationResult?.KeysAlreadyEncrypted ?? 0);

if (app.Environment.IsDevelopment())
{
    app.MapDevelopmentResetEndpoints();
}

using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<YasinWorkshopDbContext>();
    var databaseStartupOptions = app.Configuration
        .GetSection(DatabaseStartupOptions.SectionName)
        .Get<DatabaseStartupOptions>() ?? new DatabaseStartupOptions();
    var applyMigrations = databaseStartupOptions.ResolveApplyMigrations(app.Environment);
    var ensureMessageTemplates = databaseStartupOptions.ResolveEnsureMessageTemplates(app.Environment);
    var startupLogger = scope.ServiceProvider
        .GetRequiredService<ILoggerFactory>()
        .CreateLogger("DatabaseStartup");

    startupLogger.LogInformation(
        "DatabaseStartup ApplyMigrations={ApplyMigrations} EnsureMessageTemplates={EnsureMessageTemplates}",
        applyMigrations,
        ensureMessageTemplates);

    if (applyMigrations)
    {
        await dbContext.Database.MigrateAsync();
    }
    else
    {
        startupLogger.LogInformation("Database startup migration is disabled.");
    }

    if (ensureMessageTemplates)
    {
        var automation = scope.ServiceProvider.GetRequiredService<MessagingAutomationService>();
        await automation.EnsureRequiredTemplatesAsync();
    }
    else
    {
        startupLogger.LogInformation("Startup message-template action is disabled.");
    }
}

app.UseForwardedHeaders();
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
    Environment = app.Environment.EnvironmentName,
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
