using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Web;

namespace SpotifyMcp;

/// <summary>
/// Authorization Code + PKCE flow (no client secret needed).
/// Tokens are stored in %APPDATA%\SpotifyMcp\token.json and refreshed automatically.
/// </summary>
public sealed class SpotifyAuth
{
    const string Scopes =
        "playlist-read-private playlist-read-collaborative " +
        "playlist-modify-private playlist-modify-public " +
        "user-library-read user-library-modify";

    readonly AppConfig _cfg;
    readonly HttpClient _http = new();
    readonly SemaphoreSlim _lock = new(1, 1);
    TokenSet? _tokens;

    public SpotifyAuth(AppConfig cfg) => _cfg = cfg;

    public async Task<string> GetAccessTokenAsync(CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            _tokens ??= TokenSet.Load()
                ?? throw new InvalidOperationException(
                    "Not signed in to Spotify. Run 'SpotifyMcp auth' once on this PC.");

            if (_tokens.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(1))
                return _tokens.AccessToken;

            var refreshed = await RequestTokenAsync(_http, new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = _tokens.RefreshToken,
                ["client_id"] = _cfg.ClientId,
            }, ct);

            if (string.IsNullOrEmpty(refreshed.RefreshToken))
                refreshed.RefreshToken = _tokens.RefreshToken;

            refreshed.Save();
            _tokens = refreshed;
            AppLog.Info("Spotify access token refreshed");
            return refreshed.AccessToken;
        }
        finally
        {
            _lock.Release();
        }
    }

    static async Task<TokenSet> RequestTokenAsync(HttpClient http, Dictionary<string, string> form, CancellationToken ct)
    {
        using var resp = await http.PostAsync("https://accounts.spotify.com/api/token",
            new FormUrlEncodedContent(form), ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Spotify token request failed ({(int)resp.StatusCode}): {body}");

        var node = JsonNode.Parse(body)!;
        return new TokenSet
        {
            AccessToken = (string)node["access_token"]!,
            RefreshToken = (string?)node["refresh_token"] ?? "",
            ExpiresAt = DateTimeOffset.UtcNow.AddSeconds((int?)node["expires_in"] ?? 3600),
        };
    }

    public static async Task RunInteractiveLoginAsync(AppConfig cfg)
    {
        if (string.IsNullOrWhiteSpace(cfg.ClientId))
        {
            AppLog.Error($"No Client ID. Put your Spotify app's Client ID into {AppConfig.ConfigPath} (\"clientId\") and run auth again.");
            Environment.ExitCode = 2;
            return;
        }

        var verifier = Base64Url(RandomNumberGenerator.GetBytes(64));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Base64Url(RandomNumberGenerator.GetBytes(16));

        var query = new Dictionary<string, string>
        {
            ["client_id"] = cfg.ClientId,
            ["response_type"] = "code",
            ["redirect_uri"] = cfg.RedirectUri,
            ["code_challenge_method"] = "S256",
            ["code_challenge"] = challenge,
            ["scope"] = Scopes,
            ["state"] = state,
        };
        var url = "https://accounts.spotify.com/authorize?" +
                  string.Join("&", query.Select(kv => $"{kv.Key}={Uri.EscapeDataString(kv.Value)}"));

        var redirect = new Uri(cfg.RedirectUri);
        // Raw TCP listener on loopback: no admin rights / URL ACL needed on Windows.
        var listener = new TcpListener(IPAddress.Loopback, redirect.Port);
        listener.Start();

        Console.WriteLine("Opening your browser to sign in to Spotify. If it doesn't open, visit:");
        Console.WriteLine(url);
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { /* user opens manually */ }

        string? code = null, error = null;
        try
        {
            while (code is null && error is null)
            {
                using var client = await listener.AcceptTcpClientAsync();
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);

                var requestLine = await reader.ReadLineAsync() ?? "";
                var parts = requestLine.Split(' ');
                var target = parts.Length > 1 ? parts[1] : "/";
                var path = target.Split('?')[0];

                string message;
                if (!path.TrimEnd('/').Equals(redirect.AbsolutePath.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
                {
                    message = "";
                    await WriteHttpAsync(stream, 404, message);
                    continue;
                }

                var q = HttpUtility.ParseQueryString(target.Contains('?') ? target[(target.IndexOf('?') + 1)..] : "");
                if (q["state"] != state) error = "state mismatch";
                else if (q["error"] is { } e) error = e;
                else code = q["code"];

                message = code is not null ? "Signed in to Spotify. You can close this tab." : $"Sign-in failed: {error}";
                await WriteHttpAsync(stream, 200, message);
            }
        }
        finally
        {
            listener.Stop();
        }

        if (code is null)
        {
            AppLog.Error($"Spotify sign-in failed: {error}");
            Environment.ExitCode = 1;
            return;
        }

        using var http = new HttpClient();
        var tokens = await RequestTokenAsync(http, new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = cfg.RedirectUri,
            ["client_id"] = cfg.ClientId,
            ["code_verifier"] = verifier,
        }, CancellationToken.None);
        tokens.Save();
        AppLog.Info($"Signed in to Spotify. Tokens saved to {AppConfig.TokenPath}");
    }

    static async Task WriteHttpAsync(Stream stream, int status, string message)
    {
        var html = Encoding.UTF8.GetBytes(
            $"<html><body style='font-family:sans-serif;padding:2em'>{WebUtility.HtmlEncode(message)}</body></html>");
        var header = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status} {(status == 200 ? "OK" : "Not Found")}\r\n" +
            "Content-Type: text/html; charset=utf-8\r\n" +
            $"Content-Length: {html.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(header);
        await stream.WriteAsync(html);
        await stream.FlushAsync();
    }

    static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

public sealed class TokenSet
{
    public string AccessToken { get; set; } = "";
    public string RefreshToken { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }

    public static TokenSet? Load() =>
        File.Exists(AppConfig.TokenPath)
            ? JsonSerializer.Deserialize<TokenSet>(File.ReadAllText(AppConfig.TokenPath), Json.Options)
            : null;

    public void Save() => File.WriteAllText(AppConfig.TokenPath, JsonSerializer.Serialize(this, Json.Indented));
}
