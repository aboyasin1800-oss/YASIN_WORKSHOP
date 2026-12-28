namespace YasinWorkshop.Tests;

[CollectionDefinition("Statement PDF Runtime", DisableParallelization = true)]
public sealed class StatementPdfRuntimeCollection
{
}

[Collection("Statement PDF Runtime")]
public sealed class StatementPdfRuntimeTests
{
    [Fact]
    public void StatementsDirectory_UsesConfiguredAbsolutePath()
    {
        var previous = Environment.GetEnvironmentVariable("YASIN_WORKSHOP_STATEMENTS_DIRECTORY");
        var directory = Path.Combine(Path.GetTempPath(), "yasin-workshop-statement-runtime-" + Guid.NewGuid().ToString("N"));

        try
        {
            Environment.SetEnvironmentVariable("YASIN_WORKSHOP_STATEMENTS_DIRECTORY", directory);

            var resolved = YasinWorkshop.Api.Security.StatementPdfRuntime.ResolveStatementsDirectory();

            Assert.Equal(Path.GetFullPath(directory), resolved);
        }
        finally
        {
            Environment.SetEnvironmentVariable(
                "YASIN_WORKSHOP_STATEMENTS_DIRECTORY",
                string.IsNullOrEmpty(previous) ? null : previous);
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Fact]
    public void StatementsDirectory_RejectsRelativePath()
    {
        var previous = Environment.GetEnvironmentVariable("YASIN_WORKSHOP_STATEMENTS_DIRECTORY");

        try
        {
            Environment.SetEnvironmentVariable("YASIN_WORKSHOP_STATEMENTS_DIRECTORY", "relative/statements");

            Assert.Throws<InvalidOperationException>(() =>
                YasinWorkshop.Api.Security.StatementPdfRuntime.ResolveStatementsDirectory());
        }
        finally
        {
            Environment.SetEnvironmentVariable(
                "YASIN_WORKSHOP_STATEMENTS_DIRECTORY",
                string.IsNullOrEmpty(previous) ? null : previous);
        }
    }

    [Fact]
    public void LinuxBrowser_RequiresAbsoluteExistingExecutable()
    {
        var missing = YasinWorkshop.Api.Security.StatementPdfRuntime.ResolveBrowserExecutable(true, null);
        Assert.Null(missing);

        var relative = YasinWorkshop.Api.Security.StatementPdfRuntime.ResolveBrowserExecutable(true, "usr/bin/chromium");
        Assert.Null(relative);

        var path = Path.Combine(Path.GetTempPath(), "yasin-workshop-chromium-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllText(path, "test executable placeholder");
            var resolved = YasinWorkshop.Api.Security.StatementPdfRuntime.ResolveBrowserExecutable(true, path);
            Assert.Equal(path, resolved);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
