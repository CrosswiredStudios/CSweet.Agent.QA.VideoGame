using System.Net.Http.Json;
using System.Text.Json;

namespace CSweet.Agent.QA.VideoGame.Tests;

// Only synthetic fixtures are eligible. The production agent builds the
// conversation and tools. The harness scripts setup and final reporting around the live recovery turns.
public sealed class LiveImageFactAttribute : FactAttribute
{
    public LiveImageFactAttribute() : this(false) { }

    public LiveImageFactAttribute(bool requiresBrowser)
    {
        if (requiresBrowser && (!File.Exists(Environment.GetEnvironmentVariable("CHROMIUM_PATH")) ||
                                !Directory.Exists(Environment.GetEnvironmentVariable("CSWEET_QA_PLAYWRIGHT"))))
            Skip = "Set CHROMIUM_PATH and CSWEET_QA_PLAYWRIGHT to use real Chromium for the synthetic QA fixture.";
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CSWEET_QA_IMAGE_LIVE_URL")))
            Skip = "Set CSWEET_QA_IMAGE_LIVE_URL and CSWEET_QA_IMAGE_LIVE_MODEL for synthetic live inference.";
    }

    internal static void AssertOneRepair(IEnumerable<JsonElement> turns)
    {
        var call = Assert.Single(turns.SelectMany(turn => turn.GetProperty("contents").EnumerateArray()),
            part => part.GetProperty("name").GetString() == "repair_missing_test_image");
        Assert.Empty(call.GetProperty("arguments").EnumerateObject());
    }

    internal static async Task<JsonElement> SelectAsync(JsonElement request, string prefix, CancellationToken token,
        string? capture = null)
    {
        var messages = new List<object>();
        if (request.TryGetProperty("instructions", out var instructions) && instructions.ValueKind == JsonValueKind.String)
            messages.Add(new { role = "system", content = instructions.GetString() });
        foreach (var message in request.GetProperty("messages").EnumerateArray())
        {
            var role = message.GetProperty("role").GetString();
            var content = message.TryGetProperty("text", out var t) ? t.GetString() : null;
            var calls = new List<object>();
            foreach (var part in message.GetProperty("contents").EnumerateArray())
            {
                switch (part.GetProperty("kind").GetString())
                {
                    case "function_call":
                        calls.Add(new { id = part.GetProperty("callId"), type = "function", function = new {
                            name = part.GetProperty("name"), arguments = part.GetProperty("arguments").GetRawText() } });
                        break;
                    case "function_result":
                        messages.Add(new { role = "tool", tool_call_id = part.GetProperty("callId"),
                            content = part.GetProperty("result").ToString() });
                        break;
                }
            }
            if (calls.Count > 0) messages.Add(new { role, content, tool_calls = calls });
            else if (role != "tool") messages.Add(new { role, content = content ?? "" });
        }
        var tools = request.GetProperty("tools").EnumerateArray().Select(t => new { type = "function",
            function = new { name = t.GetProperty("name"), description = t.GetProperty("description"),
                parameters = t.GetProperty("jsonSchema") } }).ToArray();
        using var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect=false }) { Timeout = TimeSpan.FromMinutes(5) };
        var url = Environment.GetEnvironmentVariable(prefix + "_URL")!.TrimEnd('/') + "/chat/completions";
        var model = Environment.GetEnvironmentVariable(prefix + "_MODEL") ?? throw new InvalidOperationException("Live model ID required.");
        var body = JsonSerializer.SerializeToUtf8Bytes(new { model, messages, tools, tool_choice = "auto" },JsonSerializerOptions.Web);
        if (capture != null) await SaveAsync(".request.json",body);
        using var contentBody = new ByteArrayContent(body);
        contentBody.Headers.ContentType = new("application/json") { CharSet = "utf-8" };
        using var response = await client.PostAsync(url,contentBody,token);
        var bytes = await response.Content.ReadAsByteArrayAsync(token);
        if (capture != null) await SaveAsync(".response.json",bytes);
        response.EnsureSuccessStatusCode();
        var reply = JsonSerializer.Deserialize<JsonElement>(bytes);
        Assert.Equal(model,reply.GetProperty("model").GetString());
        var selected = reply.GetProperty("choices")[0].GetProperty("message").GetProperty("tool_calls").EnumerateArray();
        var contents = selected.Select(call =>
        {
            var function = call.GetProperty("function");
            var name = function.GetProperty("name").GetString();
            var arguments = JsonSerializer.Deserialize<JsonElement>(function.GetProperty("arguments").GetString()!);
            Console.WriteLine($"Synthetic QA model selected {name}.");
            return new { kind = "function_call", callId = call.GetProperty("id"), name, arguments };
        }).ToArray();
        Assert.NotEmpty(contents);
        return JsonSerializer.SerializeToElement(new { role = "assistant", contents });

        async Task SaveAsync(string suffix, byte[] payload)
        {
            await using var file = new FileStream(capture+suffix,FileMode.CreateNew,FileAccess.Write);
            await file.WriteAsync(payload,token);
        }
    }
}
