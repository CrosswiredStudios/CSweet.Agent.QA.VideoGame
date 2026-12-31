using System.Text.Json;
namespace CSweet.Agent.QA.VideoGame.Tests;

public sealed class BrowserScriptTests
{
    [Fact]
    public void Legacy_recovery_extracts_draft_text_without_executing_shell()
    {
        var request=JsonSerializer.Serialize(new{command="cd /old/path && cat > qa/audio.mjs <<'EOF'\nconst shutdown='shutdown';\nEOF\nrm /something"});
        Assert.True(GameQaBrowserScripts.TryReadLegacyDraft(request,out var draft));
        Assert.Equal("qa/audio.mjs",draft.Path);Assert.Equal("const shutdown='shutdown';",draft.Script);
        Assert.False(GameQaBrowserScripts.TryReadLegacyDraft(JsonSerializer.Serialize(new{command="cat > ../../escape.js <<'EOF'\nx\nEOF"}),out _));
        Assert.False(GameQaBrowserScripts.TryReadLegacyDraft(JsonSerializer.Serialize(new{command="echo cat > qa/a.js"}),out _));
        Assert.False(GameQaBrowserScripts.TryReadLegacyDraft("not JSON",out _));
    }
    [Fact]
    public void Only_bounded_content_addressed_drafts_can_be_resumed()
    {
        const string body = "await page.goto(origin);";
        var path = GameQaBrowserScripts.DraftPath(body);
        var record = new GameQaJournal.Entry("source", Guid.NewGuid(), DateTimeOffset.UtcNow,
            "browser-test-script", path, JsonSerializer.SerializeToElement(new { path, script = body }));
        Assert.Equal(body, GameQaBrowserScripts.ReadDraft(record).Script);
        Assert.Throws<InvalidOperationException>(() => GameQaBrowserScripts.ReadDraft(record with { Request = "../script.js" }));
        Assert.Throws<InvalidOperationException>(() => GameQaBrowserScripts.ReadDraft(record with
            { Result = JsonSerializer.SerializeToElement(new { path, script = body + "changed" }) }));
        Assert.Throws<ArgumentException>(() => GameQaBrowserScripts.DraftPath(new string('x', 12001)));
        Assert.Throws<ArgumentException>(() => GameQaBrowserScripts.DraftPath(""));
    }
}
