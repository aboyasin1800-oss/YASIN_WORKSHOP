using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using YasinWorkshop.Api.Database;

namespace YasinWorkshop.Tests;

public sealed class DatabaseStartupOptionsTests
{
    [Theory]
    [InlineData("Production", true, true, true)]
    [InlineData("Staging", false, false, false)]
    [InlineData("Development", null, true, true)]
    [InlineData("Production", false, false, false)]
    public void StartupActions_ResolveSafePerEnvironment(
        string environmentName,
        bool? explicitValue,
        bool expectedMigrations,
        bool expectedTemplates)
    {
        var options = explicitValue is null
            ? new DatabaseStartupOptions()
            : new DatabaseStartupOptions
            {
                ApplyMigrations = explicitValue,
                EnsureMessageTemplates = explicitValue
            };

        var environment = new TestHostEnvironment { EnvironmentName = environmentName };

        Assert.Equal(expectedMigrations, options.ResolveApplyMigrations(environment));
        Assert.Equal(expectedTemplates, options.ResolveEnsureMessageTemplates(environment));
    }

    [Fact]
    public void StartupActions_CanBeEnabledIndependently()
    {
        var options = new DatabaseStartupOptions
        {
            ApplyMigrations = true,
            EnsureMessageTemplates = false
        };

        var environment = new TestHostEnvironment { EnvironmentName = "Production" };

        Assert.True(options.ResolveApplyMigrations(environment));
        Assert.False(options.ResolveEnsureMessageTemplates(environment));
    }

    [Fact]
    public void StartupActions_CanBeDisabledIndependently()
    {
        var options = new DatabaseStartupOptions
        {
            ApplyMigrations = false,
            EnsureMessageTemplates = true
        };

        var environment = new TestHostEnvironment { EnvironmentName = "Development" };

        Assert.False(options.ResolveApplyMigrations(environment));
        Assert.True(options.ResolveEnsureMessageTemplates(environment));
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "YasinWorkshop.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
