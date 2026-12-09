using System.Text.Json;

namespace SpotifyMcp;

/// <summary>
/// Settings live in %APPDATA%\SpotifyMcp\config.json (Windows), ~/Library/Application Support/SpotifyMcp/config.json (macOS)
/// or ~/.config/SpotifyMcp/config.json (Linux).
/// Environment variables override the file.
/// </summary>
public sealed class AppConfig
{
    public string ClientId { get; set; } = "";
    public string RedirectUri { get; set; } = "http://127.0.0.1:8888/callback";
    public string? GetSongBpmApiKey { get; set; }
    public string BpmApiBase { get; set; } = "https://api.getsong.co";

    public static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpotifyMcp");
    public static string ConfigPath => Path.Combine(Dir, "config.json");
    public static string TokenPath => Path.Combine(Dir, "token.json");
    public static string BpmCachePath => Path.Combine(Dir, "bpm-cache.json");

    public static AppConfig Load()
    {
        Directory.CreateDirectory(Dir);
        var cfg = File.Exists(ConfigPath)
            ? JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(ConfigPath), Json.Options) ?? new AppConfig()
            : new AppConfig();

        cfg.ClientId = Env("SPOTIFY_CLIENT_ID") ?? cfg.ClientId;
        cfg.RedirectUri = Env("SPOTIFY_REDIRECT_URI") ?? cfg.RedirectUri;
        cfg.GetSongBpmApiKey = Env("GETSONGBPM_API_KEY") ?? cfg.GetSongBpmApiKey;
        cfg.BpmApiBase = (Env("GETSONGBPM_API_BASE") ?? cfg.BpmApiBase).TrimEnd('/');

        if (!File.Exists(ConfigPath))
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(cfg, Json.Indented));

        return cfg;
    }

    static string? Env(string name)
    {
        var v = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(v) ? null : v;
    }
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public static readonly JsonSerializerOptions Indented = new(Options) { WriteIndented = true };
}
