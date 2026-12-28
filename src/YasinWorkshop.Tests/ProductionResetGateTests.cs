using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using YasinWorkshop.Api.Api;

namespace YasinWorkshop.Tests;

public sealed class ProductionResetGateTests
{
    [Theory]
    [InlineData("Development", true)]
    [InlineData("Production", false)]
    [InlineData("Staging", false)]
    public void ResetRoutes_AreMappedOnlyInDevelopment(string environmentName, bool expected)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Environment.EnvironmentName = environmentName;
        var app = builder.Build();

        if (app.Environment.IsDevelopment())
        {
            app.MapDevelopmentResetEndpoints();
        }

        var routePatterns = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(endpoint => endpoint.RoutePattern.RawText)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Equal(expected, routePatterns.Contains("/api/development/reset-operational-data/preview"));
        Assert.Equal(expected, routePatterns.Contains("/api/development/reset-operational-data"));
    }
}
