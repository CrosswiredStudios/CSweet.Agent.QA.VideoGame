using CSweet.Agent.SDK;
using CrosswiredStudios.VideoGame.AgentKit;

namespace CSweet.Agent.QA.VideoGame.Tests;

public sealed class ManifestTests
{
    [Fact]
    public async Task Manifest_IsValidAndMatchesAgent()
    {
        var root = RepositoryRoot();
        var path = Path.Combine(root, "csweet-plugin.json");

        var manifest = await AgentManifestLoader.LoadAsync(path, CancellationToken.None);
        var agent = new SpecialistAgent();

        using var tokenManifest = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(path));
        var tokenFields = tokenManifest.RootElement.GetProperty("configuration").EnumerateArray()
            .Where(field => field.GetProperty("key").GetString() is
                "maxContextWindowTokens" or "maxOutputTokens");
        Assert.All(tokenFields, field => Assert.False(field.TryGetProperty("maximum", out _)));

        using var json = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(path));
        var required = json.RootElement.GetProperty("requires").EnumerateArray().Select(x => x.GetProperty("name").GetString()).ToArray();
        Assert.Contains(PlatformCapabilities.DecisionRead, required);
        Assert.Contains(GitWorkspaceCapabilities.Prepare, required);
        Assert.Contains("compute.provision.v1", required);
        Assert.Contains("compute.read.v1", required);
        Assert.Contains("compute.execute.v1", required);
        Assert.Contains(RuntimePermissions.PublicInternet, required);
        Assert.Contains(json.RootElement.GetProperty("webAccess").GetProperty("rules").EnumerateArray(),
            rule => rule.GetProperty("host").GetString() == "registry.npmjs.org");
        Assert.Contains(GitWorkspaceCapabilities.History, required);
        Assert.Contains(GitWorkspaceCapabilities.Inspect, required);
        Assert.Contains(PlatformGitWorkspaceClient.SyncCapability, required);
        Assert.False(json.RootElement.GetProperty("requires").EnumerateArray().Single(x => x.GetProperty("name").GetString() == PlatformGitWorkspaceClient.SyncCapability).GetProperty("modelVisible").GetBoolean());
        Assert.Contains(GitWorkspaceCapabilities.Cleanup, required);
        Assert.DoesNotContain(GitWorkspaceCapabilities.Publish, required);
        Assert.DoesNotContain(GitMergeCapabilities.Authorize, required);
        Assert.Equal(agent.AgentId, manifest.Id);
        Assert.Equal("5.19.0", agent.Version);
        Assert.Equal(agent.Version, manifest.Version);
        Assert.Contains(agent.PrimaryCapability, manifest.Capabilities);
        Assert.Empty(VideoGameSpecialistConformance.ValidateManifest(
            path, agent.AgentId, agent.DeclaredRoleKey, agent.PrimaryCapability));
        Assert.True(VideoGameSpecialistConformance.StateKeysAreIsolated(
            agent.DeclaredRoleKey, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));
        Assert.True(File.Exists(Path.Combine(
            root,
            manifest.Runtime.ProjectPath!.Replace('/', Path.DirectorySeparatorChar))));
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null &&
               (!File.Exists(Path.Combine(directory.FullName, "csweet-plugin.json")) ||
                !Directory.Exists(Path.Combine(directory.FullName, "src"))))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root was not found.");
    }
}
