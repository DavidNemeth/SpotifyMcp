using System.ComponentModel;
using ModelContextProtocol.Server;

namespace SpotifyMcp.Tools;

[McpServerToolType]
public sealed class SearchTools(SpotifyApi api)
{
    [McpServerTool(Name = "get_liked_tracks", ReadOnly = true)]
    [Description("Returns the user's Liked Songs (Spotify library, 'Kedvelt dalok'): uri, name, artists, album, release date. " +
                 "Set namesOnly=true for a compact list. Use it to include or exclude liked songs when building playlists.")]
    public Task<string> GetLikedTracks(
        [Description("Return only 'uri | title | artist' lines (default true, keeps the result small)")] bool namesOnly = true,
        CancellationToken ct = default) =>
        ToolResult.Run(async () =>
        {
            var tracks = await api.GetLikedTracksAsync(ct);
            return namesOnly
                ? new { count = tracks.Count, tracks = (object)tracks.Select(t => $"{t.Uri} | {t.Name} | {string.Join(", ", t.Artists)}").ToList() }
                : new { count = tracks.Count, tracks = (object)tracks };
        });

    [McpServerTool(Name = "search_tracks", ReadOnly = true)]
    [Description("Searches Spotify tracks. Supports Spotify query syntax, e.g. artist:\"Manolín\" or " +
                 "artist:\"Pupy y Los Que Son Son\", track:\"Chan Chan\", year:1995-2005, genre:\"timba\". " +
                 "Returns uri, name, artists, album, release date. Use multiple narrower searches rather than one broad one.")]
    public Task<string> SearchTracks(
        [Description("Search query")] string query,
        [Description("Max results, 1-50 (default 20)")] int limit = 20,
        CancellationToken ct = default) =>
        ToolResult.Run(async () =>
        {
            var tracks = await api.SearchTracksAsync(query, Math.Clamp(limit, 1, 50), ct);
            return new { count = tracks.Count, tracks };
        });
}
