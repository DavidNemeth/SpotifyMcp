using System.Text.Json;
using System.Text.Json.Nodes;

namespace SpotifyMcp;

public sealed record BpmResult(
    string Title, string Artist, double? Bpm,
    string? MatchedTitle = null, string? MatchedArtist = null, string? Note = null);

/// <summary>
/// Tempo lookup via the GetSongBPM API (free key at https://getsongbpm.com/api,
/// requires a backlink to getsongbpm.com from a page you own).
/// Results are cached in %APPDATA%\SpotifyMcp\bpm-cache.json.
/// </summary>
public sealed class BpmService
{
    readonly AppConfig _cfg;
    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly Dictionary<string, BpmResult> _cache;

    public BpmService(AppConfig cfg)
    {
        _cfg = cfg;
        _cache = File.Exists(AppConfig.BpmCachePath)
            ? JsonSerializer.Deserialize<Dictionary<string, BpmResult>>(File.ReadAllText(AppConfig.BpmCachePath), Json.Options) ?? new()
            : new();
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_cfg.GetSongBpmApiKey);

    public async Task<BpmResult> LookupAsync(string title, string artist, CancellationToken ct)
    {
        var key = TrackKey.Of(title, artist);

        await _gate.WaitAsync(ct);
        try
        {
            if (_cache.TryGetValue(key, out var cached)) return cached;

            if (string.IsNullOrWhiteSpace(_cfg.GetSongBpmApiKey))
                return new BpmResult(title, artist, null, Note: "No GetSongBPM API key configured (getSongBpmApiKey in config.json).");

            var clean = TrackKey.CleanTitle(title);
            var lookup = $"song:{clean} artist:{artist}";
            var url = $"{_cfg.BpmApiBase}/search/?api_key={Uri.EscapeDataString(_cfg.GetSongBpmApiKey)}" +
                      $"&type=both&lookup={Uri.EscapeDataString(lookup)}";

            BpmResult result;
            try
            {
                var text = await _http.GetStringAsync(url, ct);
                result = Pick(JsonNode.Parse(text)?["search"], title, artist);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
            {
                AppLog.Warn($"BPM lookup failed for '{title}' / '{artist}': {e.Message}");
                return new BpmResult(title, artist, null, Note: $"Lookup failed: {e.Message}"); // not cached
            }

            _cache[key] = result;
            await File.WriteAllTextAsync(AppConfig.BpmCachePath, JsonSerializer.Serialize(_cache, Json.Indented), ct);
            await Task.Delay(250, ct); // stay well under the API rate limit
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    static BpmResult Pick(JsonNode? search, string title, string artist)
    {
        if (search is not JsonArray arr || arr.Count == 0)
            return new BpmResult(title, artist, null, Note: "Not found in GetSongBPM.");

        var wantTitle = TrackKey.Normalize(TrackKey.CleanTitle(title));
        var wantArtist = TrackKey.Normalize(artist);

        JsonNode? best = null;
        var bestScore = -1;
        foreach (var s in arr)
        {
            if (s is null) continue;
            var t = TrackKey.Normalize(TrackKey.CleanTitle((string?)s["title"] ?? ""));
            var a = TrackKey.Normalize((string?)s["artist"]?["name"] ?? "");
            var score = (t == wantTitle ? 2 : t.Contains(wantTitle) || wantTitle.Contains(t) ? 1 : 0)
                      + (a == wantArtist ? 2 : a.Contains(wantArtist) || wantArtist.Contains(a) ? 1 : 0);
            if (score > bestScore) { best = s; bestScore = score; }
        }

        if (best is null || bestScore < 2)
            return new BpmResult(title, artist, null, Note: "No confident match in GetSongBPM.");

        var tempoNode = best["tempo"];
        var tempoText = tempoNode is JsonValue jv && jv.TryGetValue<string>(out var ts) ? ts : tempoNode?.ToString();
        double? bpm = double.TryParse(tempoText,
            System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;

        return new BpmResult(title, artist, bpm,
            (string?)best["title"], (string?)best["artist"]?["name"],
            bestScore < 4 ? "Partial match - double-check." : null);
    }
}
