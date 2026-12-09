using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace SpotifyMcp.Tools;

/// <summary>
/// Runs a tool body, logs start/finish/errors, and returns compact JSON.
/// Errors come back as {"error": "..."} so Claude sees the reason too.
/// </summary>
static class ToolResult
{
    public static async Task<string> Run(Func<Task<object>> body, [CallerMemberName] string tool = "")
    {
        var sw = Stopwatch.StartNew();
        AppLog.Info($"tool {tool} started");
        try
        {
            var json = JsonSerializer.Serialize(await body(), Json.Options);
            AppLog.Info($"tool {tool} OK in {sw.ElapsedMilliseconds} ms ({json.Length} chars)");
            return json;
        }
        catch (Exception e)
        {
            AppLog.Error($"tool {tool} FAILED after {sw.ElapsedMilliseconds} ms", e);
            return JsonSerializer.Serialize(new { error = e.Message }, Json.Options);
        }
    }
}
