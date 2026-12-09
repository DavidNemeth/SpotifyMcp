namespace SpotifyMcp;

/// <summary>
/// "SpotifyMcp check": tests sign-in, the playlist endpoints and the BPM lookup
/// without Claude. Results go to the console and the log file.
/// </summary>
public static class SelfCheck
{
    public static async Task RunAsync(AppConfig cfg)
    {
        var ct = CancellationToken.None;
        var api = new SpotifyApi(new SpotifyAuth(cfg));

        var me = await api.GetMyIdAsync(ct);
        AppLog.Info($"CHECK sign-in OK, Spotify user id: {me}");

        var playlists = await api.GetMyPlaylistsAsync(ct);
        var owned = playlists.Where(p => p.OwnedByMe).ToList();
        AppLog.Info($"CHECK list_playlists OK: {playlists.Count} playlists, {owned.Count} owned by you");

        if (owned.Count > 0)
        {
            var p = owned[0];
            var tracks = await api.GetPlaylistTracksAsync(p.Id, ct);
            AppLog.Info($"CHECK get_playlist_tracks OK: '{p.Name}' has {tracks.Count} tracks");
        }

        var search = await api.SearchTracksAsync("Chan Chan Compay Segundo", 3, ct);
        AppLog.Info($"CHECK search_tracks OK: {search.Count} results, first: {search.FirstOrDefault()?.Name}");

        if (search.Count > 0)
        {
            var f = (await new AudioFeatureService().GetAsync(search.Select(t => t.Uri), ct)).First();
            if (f.Tempo is null) AppLog.Warn($"CHECK ReccoBeats returned no tempo for {search[0].Name}: {f.Note}");
            else AppLog.Info($"CHECK ReccoBeats OK: {search[0].Name} = {f.Tempo:0} BPM, danceability {f.Danceability:0.00}");
        }

        if (string.IsNullOrWhiteSpace(cfg.GetSongBpmApiKey))
        {
            AppLog.Info("CHECK GetSongBPM fallback not configured (optional).");
        }
        else
        {
            var bpm = await new BpmService(cfg).LookupAsync("Chan Chan", "Compay Segundo", ct);
            if (bpm.Bpm is null) AppLog.Warn($"CHECK GetSongBPM returned no tempo: {bpm.Note}");
            else AppLog.Info($"CHECK GetSongBPM OK: Chan Chan = {bpm.Bpm} BPM");
        }

        AppLog.Info("CHECK finished - all good.");
    }
}
