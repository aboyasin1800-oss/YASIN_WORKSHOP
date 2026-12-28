using Microsoft.Extensions.Diagnostics.HealthChecks;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Api.Database;

public sealed class StatementPdfHealthCheck : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var diagnostic = StatementPdfRuntime.Inspect();
        if (!diagnostic.IsReady)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy(
                string.Join("; ", diagnostic.Issues)));
        }

        return Task.FromResult(HealthCheckResult.Healthy("Statement PDF runtime verified."));
    }
}
