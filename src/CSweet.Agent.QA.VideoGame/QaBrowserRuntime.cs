namespace CSweet.Agent.QA.VideoGame;

internal sealed record QaBrowserRuntime(string? Executable, string? BrowserCache)
{
    internal static QaBrowserRuntime ForWorker() => Discover(LocalQaBrowser.ImageRoot,
        Environment.GetEnvironmentVariable("CHROMIUM_PATH"), Environment.GetEnvironmentVariable("CHROME_BIN"));

    internal static QaBrowserRuntime Discover(string imageRoot, params string?[] configured)
    {
        var executable = configured.FirstOrDefault(Usable);
        var cache = Path.Combine(imageRoot, "browsers");
        try
        {
            if (!File.Exists(Path.Combine(imageRoot, "versions.json")) || !Directory.Exists(cache) ||
                Linked(imageRoot) || Linked(cache)) return new(executable, null);
            if (executable is not null) return new(executable, cache);
            foreach (var revision in Directory.EnumerateDirectories(cache, "chromium*").Order(StringComparer.Ordinal).Take(32))
            {
                if (Linked(revision)) continue;
                foreach (var relative in new[] { "chrome-linux64/chrome", "chrome-linux/chrome",
                    "chrome-headless-shell-linux64/chrome-headless-shell", "chrome-linux/headless_shell" })
                {
                    var path = Path.Combine(revision, relative.Replace('/', Path.DirectorySeparatorChar));
                    if (Usable(path) && !Linked(Path.GetDirectoryName(path)!) && !Linked(path))
                        return new(path, cache);
                }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return new(executable, null);
    }

    private static bool Linked(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private static bool Usable(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || !File.Exists(path)) return false;
        try
        {
            return OperatingSystem.IsWindows() || (File.GetUnixFileMode(path) &
                (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    internal void Apply(Dictionary<string, string?> environment)
    {
        if (Executable is not null) environment["CHROMIUM_PATH"] = environment["CHROME_BIN"] = Executable;
        if (BrowserCache is not null) environment["PLAYWRIGHT_BROWSERS_PATH"] = BrowserCache;
    }

    internal void RequireForLocalCheck(bool required)
    {
        if (required && Executable is null)
            throw new InvalidOperationException("The assigned QA VM has no provisioned Chromium executable for candidate commands. Repair the Office browser image or its configured executable path and retry QA.");
    }
}
