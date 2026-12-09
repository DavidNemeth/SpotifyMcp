using System.ComponentModel;
using ModelContextProtocol.Server;

namespace SpotifyMcp.Tools;

[McpServerToolType]
public sealed class PlaylistTools(SpotifyApi api)
{
    sealed record DupGroup(PlaylistTrack Keep, List<PlaylistTrack> Duplicates);

    [McpServerTool(Name = "list_playlists", ReadOnly = true)]
    [Description("Lists all playlists in the user's Spotify library with id, owner, whether the user owns it, and track count.")]
    public Task<string> ListPlaylists(CancellationToken ct) =>
        ToolResult.Run(async () => await api.GetMyPlaylistsAsync(ct));

    [McpServerTool(Name = "get_playlist_tracks", ReadOnly = true)]
    [Description("Returns every track in a playlist (position, uri, name, artists, album, release date, added date). " +
                 "Only works for playlists the user owns or collaborates on.")]
    public Task<string> GetPlaylistTracks(
        [Description("Playlist id, spotify:playlist: URI, or open.spotify.com link")] string playlistId,
        CancellationToken ct) =>
        ToolResult.Run(async () =>
        {
            var tracks = await api.GetPlaylistTracksAsync(SpotifyIds.Playlist(playlistId), ct);
            return new { count = tracks.Count, tracks };
        });

    [McpServerTool(Name = "find_duplicates", ReadOnly = true)]
    [Description("Finds duplicate songs in a playlist without changing anything. Treats remasters, live versions, edits, " +
                 "compilation and single releases of the same song by the same main artist as duplicates. " +
                 "Genuinely different versions (remix, instrumental, acoustic, duo...) are NOT duplicates. " +
                 "Show the result to the user before calling dedupe_playlist.")]
    public Task<string> FindDuplicates(
        [Description("Playlist id, URI or link")] string playlistId,
        [Description(KeepHelp)] string keep = "first",
        CancellationToken ct = default) =>
        ToolResult.Run(async () =>
        {
            var tracks = await api.GetPlaylistTracksAsync(SpotifyIds.Playlist(playlistId), ct);
            var groups = FindDups(tracks, keep);
            return new
            {
                totalTracks = tracks.Count,
                duplicateGroups = groups.Count,
                tracksToRemove = groups.Sum(g => g.Duplicates.Count),
                groups = groups.Select(Describe),
            };
        });

    [McpServerTool(Name = "find_duplicates_all", ReadOnly = true)]
    [Description("Scans every playlist the user owns for duplicates (same logic as find_duplicates) and returns a " +
                 "per-playlist summary. Set details=true to include every group. Changes nothing.")]
    public Task<string> FindDuplicatesAll(
        [Description(KeepHelp)] string keep = "first",
        [Description("Include every duplicate group, not just counts (default false)")] bool details = false,
        CancellationToken ct = default) =>
        ToolResult.Run(async () =>
        {
            var owned = (await api.GetMyPlaylistsAsync(ct)).Where(p => p.OwnedByMe && (p.TrackCount ?? 2) > 1).ToList();
            var rows = new List<object>();
            var total = 0;
            foreach (var p in owned)
            {
                var groups = FindDups(await api.GetPlaylistTracksAsync(p.Id, ct), keep);
                var n = groups.Sum(g => g.Duplicates.Count);
                total += n;
                if (n == 0) continue;
                rows.Add(details
                    ? new { playlistId = p.Id, p.Name, p.TrackCount, tracksToRemove = n, groups = (object?)groups.Select(Describe).ToList() }
                    : new { playlistId = p.Id, p.Name, p.TrackCount, tracksToRemove = n, groups = (object?)null });
            }
            return new { playlistsScanned = owned.Count, playlistsWithDuplicates = rows.Count, tracksToRemove = total, playlists = rows };
        });

    [McpServerTool(Name = "dedupe_playlist", Destructive = true)]
    [Description("Removes duplicate songs from a playlist (same logic as find_duplicates, first occurrence kept). " +
                 "dryRun defaults to true and only reports. Set dryRun=false ONLY after the user has seen the list " +
                 "and explicitly confirmed. Exact copies of the same track are removed and re-added once at the " +
                 "original position, so that song's 'date added' resets.")]
    public Task<string> DedupePlaylist(
        [Description("Playlist id, URI or link")] string playlistId,
        [Description("true = only report (default); false = actually remove")] bool dryRun = true,
        [Description(KeepHelp)] string keep = "first",
        [Description("Optional track URIs: any duplicate group containing one of these is left alone (user wants to keep both)")]
        string[]? skipUris = null,
        CancellationToken ct = default) =>
        ToolResult.Run(async () =>
        {
            var id = SpotifyIds.Playlist(playlistId);
            var tracks = await api.GetPlaylistTracksAsync(id, ct);
            var skip = (skipUris ?? Array.Empty<string>()).Select(SpotifyIds.TrackUri).ToHashSet();
            var groups = FindDups(tracks, keep)
                .Where(g => !skip.Contains(g.Keep.Uri) && !g.Duplicates.Any(d => skip.Contains(d.Uri)))
                .ToList();

            var otherReleaseUris = groups
                .SelectMany(g => g.Duplicates.Where(d => d.Uri != g.Keep.Uri).Select(d => d.Uri))
                .Distinct().ToList();
            var exactCopyUris = groups
                .Where(g => g.Duplicates.Any(d => d.Uri == g.Keep.Uri))
                .Select(g => g.Keep.Uri).Distinct().ToList();

            if (dryRun || groups.Count == 0)
                return new
                {
                    dryRun = true,
                    totalTracks = tracks.Count,
                    tracksToRemove = groups.Sum(g => g.Duplicates.Count),
                    groups = groups.Select(Describe),
                };

            await api.RemoveTracksAsync(id, otherReleaseUris, ct);

            foreach (var uri in exactCopyUris)
            {
                var current = await api.GetPlaylistTracksAsync(id, ct);
                var first = current.FirstOrDefault(t => t.Uri == uri);
                if (first is null) continue;
                await api.RemoveTracksAsync(id, new[] { uri }, ct);
                await api.AddTracksAsync(id, new[] { uri }, first.Position, ct);
            }

            var after = await api.GetPlaylistTracksAsync(id, ct);
            return new
            {
                dryRun = false,
                tracksBefore = tracks.Count,
                tracksAfter = after.Count,
                removed = groups.Select(Describe),
            };
        });

    [McpServerTool(Name = "create_playlist")]
    [Description("Creates a new playlist in the user's account, optionally filled with tracks (spotify:track: URIs). " +
                 "Use search_tracks to find the URIs first. Private by default.")]
    public Task<string> CreatePlaylist(
        [Description("Playlist name")] string name,
        [Description("Optional description")] string? description = null,
        [Description("Make it public (default false)")] bool isPublic = false,
        [Description("Optional track URIs/ids/links to add, in order")] string[]? trackUris = null,
        CancellationToken ct = default) =>
        ToolResult.Run(async () =>
        {
            var created = await api.CreatePlaylistAsync(name, description, isPublic, ct);
            var uris = (trackUris ?? Array.Empty<string>()).Select(SpotifyIds.TrackUri).Distinct().ToList();
            if (uris.Count > 0) await api.AddTracksAsync(created.Id, uris, null, ct);
            return new
            {
                created.Id,
                created.Name,
                url = $"https://open.spotify.com/playlist/{created.Id}",
                tracksAdded = uris.Count,
            };
        });

    [McpServerTool(Name = "add_tracks")]
    [Description("Adds tracks to a playlist the user owns. By default skips songs already in the playlist " +
                 "(including other releases of the same song).")]
    public Task<string> AddTracks(
        [Description("Playlist id, URI or link")] string playlistId,
        [Description("Track URIs/ids/links, in order")] string[] trackUris,
        [Description("Optional 0-based insert position (default: end)")] int? position = null,
        [Description("Skip songs already in the playlist (default true)")] bool skipExisting = true,
        CancellationToken ct = default) =>
        ToolResult.Run(async () =>
        {
            var id = SpotifyIds.Playlist(playlistId);
            var uris = trackUris.Select(SpotifyIds.TrackUri).Distinct().ToList();
            var skipped = new List<string>();

            if (skipExisting)
            {
                var existing = await api.GetPlaylistTracksAsync(id, ct);
                var existingUris = existing.Select(t => t.Uri).ToHashSet();
                // Without metadata for the new URIs we can only skip exact URI matches here;
                // Claude should call find_duplicates afterwards for release-level checks.
                skipped = uris.Where(existingUris.Contains).ToList();
                uris = uris.Where(u => !existingUris.Contains(u)).ToList();
            }

            if (uris.Count > 0) await api.AddTracksAsync(id, uris, position, ct);
            return new { added = uris.Count, skippedAlreadyPresent = skipped };
        });

    [McpServerTool(Name = "remove_tracks", Destructive = true)]
    [Description("Removes tracks from a playlist. Spotify removes EVERY copy of each given URI. " +
                 "Confirm with the user before calling. For duplicates use dedupe_playlist instead.")]
    public Task<string> RemoveTracks(
        [Description("Playlist id, URI or link")] string playlistId,
        [Description("Track URIs/ids/links to remove")] string[] trackUris,
        CancellationToken ct = default) =>
        ToolResult.Run(async () =>
        {
            var uris = trackUris.Select(SpotifyIds.TrackUri).Distinct().ToList();
            await api.RemoveTracksAsync(SpotifyIds.Playlist(playlistId), uris, ct);
            return new { removed = uris };
        });

    [McpServerTool(Name = "update_playlist", Idempotent = true)]
    [Description("Renames a playlist and/or changes its description or public/private setting.")]
    public Task<string> UpdatePlaylist(
        [Description("Playlist id, URI or link")] string playlistId,
        [Description("New name")] string? name = null,
        [Description("New description")] string? description = null,
        [Description("true = public, false = private")] bool? isPublic = null,
        CancellationToken ct = default) =>
        ToolResult.Run(async () =>
        {
            await api.UpdatePlaylistAsync(SpotifyIds.Playlist(playlistId), name, description, isPublic, ct);
            return new { updated = true };
        });

    [McpServerTool(Name = "delete_playlist", Destructive = true)]
    [Description("Deletes a playlist from the user's library (Spotify's 'unfollow'; for the owner this is delete). " +
                 "Always confirm the exact playlist name with the user before calling.")]
    public Task<string> DeletePlaylist(
        [Description("Playlist id, URI or link")] string playlistId,
        CancellationToken ct = default) =>
        ToolResult.Run(async () =>
        {
            await api.DeletePlaylistAsync(SpotifyIds.Playlist(playlistId), ct);
            return new { deleted = true };
        });

    // ---------- helpers ----------

    const string KeepHelp =
        "Which copy to keep: 'first' (earliest in the playlist, default), 'oldest' (earliest release date, " +
        "usually the original album) or 'newest' (latest release).";

    static List<DupGroup> FindDups(List<PlaylistTrack> tracks, string? keep = "first") =>
        tracks.Where(t => !t.IsLocal)
              .GroupBy(t => TrackKey.Of(t.Name, t.Artists))
              .Where(g => g.Count() > 1)
              .Select(g =>
              {
                  var byPosition = g.OrderBy(t => t.Position).ToList();
                  var keeper = (keep ?? "first").ToLowerInvariant() switch
                  {
                      "oldest" => g.OrderBy(t => t.ReleaseDate ?? "9999").ThenBy(t => t.Position).First(),
                      "newest" => g.OrderByDescending(t => t.ReleaseDate ?? "").ThenBy(t => t.Position).First(),
                      _ => byPosition[0],
                  };
                  return new DupGroup(keeper, byPosition.Where(t => !ReferenceEquals(t, keeper)).ToList());
              })
              .OrderBy(g => g.Keep.Position)
              .ToList();

    static object Describe(DupGroup g) => new
    {
        keep = Brief(g.Keep),
        remove = g.Duplicates.Select(d => new
        {
            track = Brief(d),
            kind = d.Uri == g.Keep.Uri ? "exact copy" : "other release",
        }),
    };

    static object Brief(PlaylistTrack t) => new
    {
        t.Position,
        t.Name,
        artists = string.Join(", ", t.Artists),
        t.Album,
        t.ReleaseDate,
        t.Uri,
    };
}
