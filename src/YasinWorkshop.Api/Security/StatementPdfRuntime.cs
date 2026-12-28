namespace YasinWorkshop.Api.Security;

public sealed record StatementPdfRuntimeDiagnostic(
    bool IsReady,
    string StatementsDirectory,
    string? BrowserExecutable,
    IReadOnlyList<string> Issues);

public static class StatementPdfRuntime
{
    public const string BrowserEnvironmentVariable = "YASIN_WORKSHOP_PDF_BROWSER";
    public const string StatementsDirectoryEnvironmentVariable = "YASIN_WORKSHOP_STATEMENTS_DIRECTORY";

    public static StatementPdfRuntimeDiagnostic Inspect()
    {
        var issues = new List<string>();
        string statementsDirectory;

        try
        {
            statementsDirectory = ResolveStatementsDirectory();
            Directory.CreateDirectory(statementsDirectory);
        }
        catch (Exception exception)
        {
            statementsDirectory = ResolveStatementsDirectoryFallback();
            issues.Add($"Statements directory configuration is invalid: {exception.GetType().Name}");
        }

        var browser = ResolveBrowserExecutable();
        if (OperatingSystem.IsLinux() && string.IsNullOrWhiteSpace(browser))
        {
            issues.Add($"{BrowserEnvironmentVariable} is required and must point to an executable Chromium-compatible browser on Linux.");
        }

        return new StatementPdfRuntimeDiagnostic(
            issues.Count == 0,
            statementsDirectory,
            browser,
            issues);
    }

    public static string ResolveStatementsDirectory()
    {
        var configured = Environment.GetEnvironmentVariable(StatementsDirectoryEnvironmentVariable)?.Trim();
        if (!string.IsNullOrWhiteSpace(configured))
        {
            if (!Path.IsPathRooted(configured))
            {
                throw new InvalidOperationException($"{StatementsDirectoryEnvironmentVariable} must be an absolute path.");
            }

            var fullPath = Path.GetFullPath(configured);
            if (Directory.Exists(fullPath))
            {
                var info = new DirectoryInfo(fullPath);
                if (info.LinkTarget is not null)
                {
                    throw new InvalidOperationException($"{StatementsDirectoryEnvironmentVariable} must not point through a symlink.");
                }
            }

            return fullPath;
        }

        if (OperatingSystem.IsLinux())
        {
            return "/var/lib/yasin-workshop/statements";
        }

        var localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA")?.Trim();
        return string.IsNullOrWhiteSpace(localAppData)
            ? Path.Combine(Path.GetTempPath(), "YASIN_WORKSHOP", "Statements")
            : Path.Combine(localAppData, "YASIN_WORKSHOP", "Statements");
    }

    public static string ResolveStatementsDirectoryFallback()
    {
        if (OperatingSystem.IsLinux())
        {
            return "/var/lib/yasin-workshop/statements";
        }

        var localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA")?.Trim();
        return string.IsNullOrWhiteSpace(localAppData)
            ? Path.Combine(Path.GetTempPath(), "YASIN_WORKSHOP", "Statements")
            : Path.Combine(localAppData, "YASIN_WORKSHOP", "Statements");
    }

    public static string? ResolveBrowserExecutable()
    {
        return ResolveBrowserExecutable(
            OperatingSystem.IsLinux(),
            Environment.GetEnvironmentVariable(BrowserEnvironmentVariable)?.Trim());
    }

    public static string? ResolveBrowserExecutable(bool isLinux, string? configuredBrowser)
    {
        if (isLinux)
        {
            if (string.IsNullOrWhiteSpace(configuredBrowser)
                || !Path.IsPathRooted(configuredBrowser))
            {
                return null;
            }

            var fullPath = Path.GetFullPath(configuredBrowser);
            if (!File.Exists(fullPath))
            {
                return null;
            }

            return fullPath;
        }

        if (!string.IsNullOrWhiteSpace(configuredBrowser) && File.Exists(configuredBrowser))
        {
            return Path.GetFullPath(configuredBrowser);
        }

        var candidates = new[]
        {
            @"C:\Program Files\Google\Chrome\Application\chrome.exe",
            @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
            @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
            @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
        };

        return candidates.FirstOrDefault(File.Exists);
    }
}
