using System.ComponentModel;
using ModelContextProtocol.Server;

namespace SpotifyMcp.Tools;

[McpServerToolType]
public sealed class BpmTools(SpotifyApi api, AudioFeatureService features, BpmService getSongBpm)
{
    const string Guide =
        "Data comes from ReccoBeats (Spotify-style audio features). tempo = BPM; danceability, energy, valence = 0.0-1.0. " +
        "Tempo can be off by a factor of 2: Cuban son/salsa/timba is usually ~150-210 BPM in full time, so if a salsa " +
        "track shows under ~110, treat it as half-time and double it. Rough guide for dancing casino: slow < 165, " +
        "medium 165-190, fast > 190. Danceability is a generic measure and tends to underrate clave-based music; use it " +
        "to rank songs within a list, not as an absolute cut-off. When data is missing, fall back to your own knowledge " +
        "of the song and say so.";

    [McpServerTool(Name = "get_audio_features", ReadOnly = true)]
    [Description("Gets tempo (BPM), danceability, energy and valence for tracks by Spotify URI/id/link " +
                 "(get URIs from search_tracks or get_playlist_tracks). Max 200 per call. " + Guide)]
    public Task<string> GetAudioFeatures(
        [Description("Track URIs, ids or links")] string[] trackUris,
        CancellationToken ct = default) =>
        ToolResult.Run(async () =>
        {
            var results = await features.GetAsync(trackUris.Take(200), ct);
            return new { results };
        });

    [McpServerTool(Name = "get_playlist_bpm", ReadOnly = true)]
    [Description("Returns a playlist's tracks with tempo, danceability and energy. Cached after the first run. " + Guide)]
    public Task<string> GetPlaylistBpm(
        [Description("Playlist id, URI or link")] string playlistId,
        [Description("Max tracks (default 300)")] int maxTracks = 300,
        CancellationToken ct = default) =>
        ToolResult.Run(async () =>
        {
            var tracks = (await api.GetPlaylistTracksAsync(SpotifyIds.Playlist(playlistId), ct))
                .Where(t => !t.IsLocal).Take(Math.Max(1, maxTracks)).ToList();
            var feats = (await features.GetAsync(tracks.Select(t => t.Uri), ct)).ToDictionary(f => f.Uri);

            var rows = new List<object>();
            foreach (var t in tracks)
            {
                feats.TryGetValue(t.Uri, out var f);
                double? tempo = f?.Tempo;
                string? note = f?.Note;

                // Optional fallback: GetSongBPM by title/artist, only if a key is configured.
                if (tempo is null && getSongBpm.IsConfigured)
                {
                    var b = await getSongBpm.LookupAsync(t.Name, t.Artists.FirstOrDefault() ?? "", ct);
                    if (b.Bpm is not null) { tempo = b.Bpm; note = "tempo from GetSongBPM"; }
                }

                rows.Add(new
                {
                    t.Position, t.Name, artists = string.Join(", ", t.Artists), t.Uri,
                    tempo, danceability = f?.Danceability, energy = f?.Energy, note,
                });
            }
            return new { totalTracks = tracks.Count, tracks = rows };
        });
}
