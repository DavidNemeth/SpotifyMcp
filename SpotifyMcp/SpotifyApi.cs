using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SpotifyMcp;

public sealed record PlaylistInfo(string Id, string Name, string Owner, bool OwnedByMe, int? TrackCount, bool? Public);

public sealed record TrackInfo(
    string Uri, string Name, IReadOnlyList<string> Artists, string Album,
    string? ReleaseDate, int DurationMs, int? Popularity);

public sealed record PlaylistTrack(
    int Position, string Uri, string Name, IReadOnlyList<string> Artists, string Album,
    string? ReleaseDate, int DurationMs, string? AddedAt, bool IsLocal);

public sealed class SpotifyApiException(int status, string body, string request)
    : Exception($"Spotify API {request} failed ({status}): {body}")
{
    public int Status { get; } = status;
}

/// <summary>
/// Thin wrapper over the Spotify Web API using the 2026 endpoints
/// (/playlists/{id}/items etc.). Parsing is deliberately tolerant of
/// field renames ("item" vs "track", "items" vs "tracks").
/// </summary>
public sealed class SpotifyApi(SpotifyAuth auth)
{
    readonly HttpClient _http = new() { BaseAddress = new Uri("https://api.spotify.com/v1/") };
    string? _myId;

    // ---------- low level ----------

    async Task<JsonNode?> CallAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var req = new HttpRequestMessage(method, path);
            req.Headers.Authorization = new("Bearer", await auth.GetAccessTokenAsync(ct));
            if (body is not null)
                req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

            using var resp = await _http.SendAsync(req, ct);
            if ((int)resp.StatusCode == 429 && attempt < 5)
            {
                AppLog.Warn($"Spotify rate limit on {method} {path}, retrying");
                await Task.Delay(resp.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2), ct);
                continue;
            }

            var text = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                // Some failures are expected (the code retries with an older endpoint form), so WARN, not ERROR.
                AppLog.Warn($"Spotify {method} {path} -> {(int)resp.StatusCode}: {text}");
                throw new SpotifyApiException((int)resp.StatusCode, text, $"{method} {path}");
            }

            return string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text);
        }
    }

    async IAsyncEnumerable<JsonNode?> PageAsync(string path, int pageSize,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var sep = path.Contains('?') ? "&" : "?";
        for (var offset = 0; ; offset += pageSize)
        {
            var page = await CallAsync(HttpMethod.Get, $"{path}{sep}limit={pageSize}&offset={offset}", null, ct);
            var items = page?["items"]?.AsArray();
            if (items is null || items.Count == 0) yield break;
            foreach (var it in items) yield return it;
            if (page?["next"] is null || items.Count < pageSize) yield break;
        }
    }

    public async Task<string> GetMyIdAsync(CancellationToken ct) =>
        _myId ??= (string)(await CallAsync(HttpMethod.Get, "me", null, ct))!["id"]!;

    // ---------- playlists ----------

    public async Task<List<PlaylistInfo>> GetMyPlaylistsAsync(CancellationToken ct)
    {
        var me = await GetMyIdAsync(ct);
        var list = new List<PlaylistInfo>();
        await foreach (var p in PageAsync("me/playlists", 50, ct))
        {
            if (p is null) continue;
            var ownerId = (string?)p["owner"]?["id"] ?? "";
            var count = Int(p["items"]?["total"]) ?? Int(p["tracks"]?["total"]);
            list.Add(new PlaylistInfo(
                (string)p["id"]!, (string?)p["name"] ?? "",
                (string?)p["owner"]?["display_name"] ?? ownerId,
                ownerId == me, count, Bool(p["public"])));
        }
        return list;
    }

    public async Task<List<PlaylistTrack>> GetPlaylistTracksAsync(string playlistId, CancellationToken ct)
    {
        var result = new List<PlaylistTrack>();
        var position = 0;
        await foreach (var el in PageAsync($"playlists/{playlistId}/items", 50, ct))
        {
            var pos = position++;
            var t = el?["item"] ?? el?["track"];
            var info = ParseTrack(t);
            if (info is null) continue;
            result.Add(new PlaylistTrack(pos, info.Uri, info.Name, info.Artists, info.Album,
                info.ReleaseDate, info.DurationMs, (string?)el?["added_at"],
                Bool(el?["is_local"]) == true || info.Uri.StartsWith("spotify:local:")));
        }
        return result;
    }

    public async Task<PlaylistInfo> CreatePlaylistAsync(string name, string? description, bool isPublic, CancellationToken ct)
    {
        var body = new Dictionary<string, object> { ["name"] = name, ["description"] = description ?? "", ["public"] = isPublic };
        JsonNode? created;
        try
        {
            created = await CallAsync(HttpMethod.Post, "me/playlists", body, ct);
        }
        catch (SpotifyApiException e) when (e.Status is 403 or 404 or 405)
        {
            var me = await GetMyIdAsync(ct);
            created = await CallAsync(HttpMethod.Post, $"users/{Uri.EscapeDataString(me)}/playlists", body, ct);
        }
        return new PlaylistInfo((string)created!["id"]!, name, (string?)created["owner"]?["display_name"] ?? "", true, 0, isPublic);
    }

    public async Task UpdatePlaylistAsync(string playlistId, string? name, string? description, bool? isPublic, CancellationToken ct)
    {
        var body = new Dictionary<string, object>();
        if (name is not null) body["name"] = name;
        if (description is not null) body["description"] = description;
        if (isPublic is not null) body["public"] = isPublic.Value;
        if (body.Count == 0) return;
        await CallAsync(HttpMethod.Put, $"playlists/{playlistId}", body, ct);
    }

    public async Task AddTracksAsync(string playlistId, IReadOnlyList<string> uris, int? position, CancellationToken ct)
    {
        foreach (var chunk in uris.Chunk(100))
        {
            var body = new Dictionary<string, object> { ["uris"] = chunk };
            if (position is not null) body["position"] = position.Value;
            await CallAsync(HttpMethod.Post, $"playlists/{playlistId}/items", body, ct);
            if (position is not null) position += chunk.Length;
        }
    }

    /// <summary>Removes EVERY occurrence of each URI (Spotify no longer supports removing by position).</summary>
    public async Task RemoveTracksAsync(string playlistId, IEnumerable<string> uris, CancellationToken ct)
    {
        foreach (var chunk in uris.Distinct().Chunk(100))
        {
            var objs = chunk.Select(u => new Dictionary<string, string> { ["uri"] = u }).ToArray();
            try
            {
                await CallAsync(HttpMethod.Delete, $"playlists/{playlistId}/items",
                    new Dictionary<string, object> { ["items"] = objs }, ct);
            }
            catch (SpotifyApiException e) when (e.Status == 400)
            {
                await CallAsync(HttpMethod.Delete, $"playlists/{playlistId}/items",
                    new Dictionary<string, object> { ["tracks"] = objs }, ct);
            }
        }
    }

    /// <summary>"Deleting" a playlist on Spotify = removing it from your library (unfollowing).</summary>
    public async Task DeletePlaylistAsync(string playlistId, CancellationToken ct)
    {
        try
        {
            await CallAsync(HttpMethod.Delete,
                $"me/library?uris={Uri.EscapeDataString("spotify:playlist:" + playlistId)}", null, ct);
        }
        catch (SpotifyApiException e) when (e.Status is 400 or 403 or 404 or 405)
        {
            await CallAsync(HttpMethod.Delete, $"playlists/{playlistId}/followers", null, ct);
        }
    }

    // ---------- liked songs ----------

    /// <summary>The user's Liked Songs ("Kedvelt dalok"). Tries GET /me/tracks, falls back to /me/library?type=track.</summary>
    public async Task<List<TrackInfo>> GetLikedTracksAsync(CancellationToken ct)
    {
        foreach (var path in new[] { "me/tracks", "me/library?types=track" })
        {
            try
            {
                var list = new List<TrackInfo>();
                await foreach (var el in PageAsync(path, 50, ct))
                {
                    var t = ParseTrack(el?["track"] ?? el?["item"]);
                    if (t is not null) list.Add(t);
                }
                return list;
            }
            catch (SpotifyApiException e) when (e.Status is 400 or 403 or 404 or 405 && path == "me/tracks")
            {
                AppLog.Warn("GET me/tracks failed, trying me/library");
            }
        }
        return new();
    }

    // ---------- search ----------

    public async Task<List<TrackInfo>> SearchTracksAsync(string query, int limit, CancellationToken ct)
    {
        const int pageSize = 10; // dev-mode apps may be capped at 10 per page
        var result = new List<TrackInfo>();
        for (var offset = 0; result.Count < limit && offset < 1000; offset += pageSize)
        {
            var page = await CallAsync(HttpMethod.Get,
                $"search?q={Uri.EscapeDataString(query)}&type=track&limit={pageSize}&offset={offset}", null, ct);
            var items = page?["tracks"]?["items"]?.AsArray();
            if (items is null || items.Count == 0) break;
            result.AddRange(items.Select(ParseTrack).OfType<TrackInfo>());
            if (page?["tracks"]?["next"] is null) break;
        }
        return result.DistinctBy(t => t.Uri).Take(limit).ToList();
    }

    // ---------- helpers ----------

    static TrackInfo? ParseTrack(JsonNode? t)
    {
        if (t is null) return null;
        var type = Str(t["type"]);
        if (type is not null && type != "track") return null; // skip podcast episodes
        var uri = Str(t["uri"]);
        if (uri is null) return null;
        var artists = t["artists"] is JsonArray arr
            ? arr.Select(a => Str(a?["name"]) ?? "").Where(s => s.Length > 0).ToList()
            : new List<string>();
        return new TrackInfo(uri, Str(t["name"]) ?? "", artists, Str(t["album"]?["name"]) ?? "",
            Str(t["album"]?["release_date"]), Int(t["duration_ms"]) ?? 0, Int(t["popularity"]));
    }

    static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static int? Int(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;
    static bool? Bool(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
}

public static class SpotifyIds
{
    public static string Playlist(string input)
    {
        input = input.Trim();
        if (input.StartsWith("spotify:playlist:")) return input["spotify:playlist:".Length..];
        var m = Regex.Match(input, @"playlist/([A-Za-z0-9]+)");
        return m.Success ? m.Groups[1].Value : input;
    }

    public static string TrackUri(string input)
    {
        input = input.Trim();
        if (input.StartsWith("spotify:")) return input;
        var m = Regex.Match(input, @"track/([A-Za-z0-9]+)");
        return "spotify:track:" + (m.Success ? m.Groups[1].Value : input);
    }
}
