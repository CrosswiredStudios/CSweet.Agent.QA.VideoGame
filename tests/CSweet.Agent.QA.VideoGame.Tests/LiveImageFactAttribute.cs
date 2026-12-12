using System.Net.Http.Json;
using System.Text.Json;

namespace CSweet.Agent.QA.VideoGame.Tests;

// Only the invented local-image-live case is eligible. The production agent builds the
// conversation and tools. The harness scripts setup and final reporting around one live decision.
public sealed class LiveImageFactAttribute : FactAttribute
{
    public LiveImageFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CSWEET_QA_IMAGE_LIVE_URL")))
            Skip = "Set CSWEET_QA_IMAGE_LIVE_URL and CSWEET_QA_IMAGE_LIVE_MODEL for synthetic live inference.";
    }

    internal static async Task<JsonElement> DecideAsync(JsonElement request, CancellationToken token)
    {
        var decision = await SelectAsync(request, "CSWEET_QA_IMAGE_LIVE", token);
        var call = Assert.Single(decision.GetProperty("contents").EnumerateArray());
        Assert.Equal("repair_missing_test_image", call.GetProperty("name").GetString());
        Assert.Empty(call.GetProperty("arguments").EnumerateObject());
        return decision;
    }

    internal static async Task<JsonElement> SelectAsync(JsonElement request, string prefix, CancellationToken token)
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
        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        var url = Environment.GetEnvironmentVariable(prefix + "_URL")!.TrimEnd('/') + "/chat/completions";
        var model = Environment.GetEnvironmentVariable(prefix + "_MODEL") ?? throw new InvalidOperationException("Live model ID required.");
        using var response = await client.PostAsJsonAsync(url, new { model, messages, tools, tool_choice = "auto" }, token);
        response.EnsureSuccessStatusCode();
        var reply = await response.Content.ReadFromJsonAsync<JsonElement>(token);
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
    }
}
