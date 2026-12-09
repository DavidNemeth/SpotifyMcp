using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SpotifyMcp;

public sealed record AudioFeatures(
    string Uri, double? Tempo, double? Danceability, double? Energy, double? Valence, string? Note = null);

/// <summary>
/// Spotify-style audio features (tempo, danceability, energy, valence) from ReccoBeats:
/// free, no API key, looked up by Spotify track id. https://reccobeats.com
/// Results are cached in %APPDATA%\SpotifyMcp\audio-features-cache.json.
/// </summary>
public sealed class AudioFeatureService
{
    readonly HttpClient _http = new() { BaseAddress = new Uri("https://api.reccobeats.com/v1/"), Timeout = TimeSpan.FromSeconds(20) };
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly Dictionary<string, AudioFeatures> _cache;
    static string CachePath => Path.Combine(AppConfig.Dir, "audio-features-cache.json");
    static readonly Regex TrackIdInUrl = new(@"track[/:]([A-Za-z0-9]{22})", RegexOptions.Compiled);

    public AudioFeatureService()
    {
        _cache = File.Exists(CachePath)
            ? JsonSerializer.Deserialize<Dictionary<string, AudioFeatures>>(File.ReadAllText(CachePath), Json.Options) ?? new()
            : new();
    }

    public async Task<List<AudioFeatures>> GetAsync(IEnumerable<string> trackUris, CancellationToken ct)
    {
        var ids = trackUris.Select(u => SpotifyIds.TrackUri(u)["spotify:track:".Length..]).Distinct().ToList();

        await _gate.WaitAsync(ct);
        try
        {
            var missing = ids.Where(id => !_cache.ContainsKey(id)).ToList();
            var failed = new HashSet<string>();

            foreach (var chunk in missing.Chunk(40))
            {
                string text;
                try
                {
                    text = await _http.GetStringAsync($"audio-features?ids={string.Join(",", chunk)}", ct);
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
                {
                    AppLog.Warn($"ReccoBeats request failed for {chunk.Length} tracks: {e.Message}");
                    failed.UnionWith(chunk);
                    continue;
                }

                JsonArray? items = null;
                try
                {
                    var root = JsonNode.Parse(text);
                    items = (root?["content"] ?? root?["audio_features"] ?? root) as JsonArray;
                }
                catch (JsonException) { }

                if (items is null)
                {
                    AppLog.Warn($"ReccoBeats: unexpected response shape: {Truncate(text, 600)}");
                    failed.UnionWith(chunk);
                    continue;
                }

                foreach (var item in items)
                {
                    if (item is null) continue;
                    var spotifyId = FindSpotifyId(item);
                    if (spotifyId is null)
                    {
                        AppLog.Warn($"ReccoBeats: item without Spotify id: {Truncate(item.ToJsonString(), 300)}");
                        continue;
                    }
                    _cache[spotifyId] = new AudioFeatures("spotify:track:" + spotifyId,
                        Num(item["tempo"]), Num(item["danceability"]), Num(item["energy"]), Num(item["valence"]));
                }

                // Answered successfully but without these tracks -> not in their catalog. Cache the miss.
                foreach (var id in chunk.Where(id => !_cache.ContainsKey(id)))
                    _cache[id] = new AudioFeatures("spotify:track:" + id, null, null, null, null, "Not in ReccoBeats catalog.");

                await Task.Delay(300, ct); // be polite
            }

            if (missing.Count > 0)
                await File.WriteAllTextAsync(CachePath, JsonSerializer.Serialize(_cache, Json.Indented), ct);

            return ids.Select(id => _cache.TryGetValue(id, out var f)
                    ? f
                    : new AudioFeatures("spotify:track:" + id, null, null, null, null,
                        failed.Contains(id) ? "ReccoBeats lookup failed (see log)." : "Unknown."))
                .ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    static string? FindSpotifyId(JsonNode item)
    {
        foreach (var key in new[] { "href", "spotifyId", "spotify_id", "uri" })
        {
            var s = item[key] is JsonValue v && v.TryGetValue<string>(out var str) ? str : null;
            if (s is null) continue;
            var m = TrackIdInUrl.Match(s);
            if (m.Success) return m.Groups[1].Value;
            if (key.StartsWith("spotify") && s.Length == 22) return s;
        }
        return null;
    }

    static double? Num(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;
    static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "...";
}
