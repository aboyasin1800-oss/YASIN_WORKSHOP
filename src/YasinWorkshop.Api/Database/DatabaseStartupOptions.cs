using Microsoft.Extensions.Hosting;

namespace YasinWorkshop.Api.Database;

public sealed class DatabaseStartupOptions
{
    public const string SectionName = "DatabaseStartup";

    public bool? ApplyMigrations { get; set; }

    public bool? EnsureMessageTemplates { get; set; }

    public bool ResolveApplyMigrations(IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        return ApplyMigrations ?? environment.IsDevelopment();
    }

    public bool ResolveEnsureMessageTemplates(IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        return EnsureMessageTemplates ?? environment.IsDevelopment();
    }
}
