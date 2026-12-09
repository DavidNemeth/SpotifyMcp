using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SpotifyMcp;

// Usage:
//   SpotifyMcp            -> MCP server (started by Claude Desktop)
//   SpotifyMcp auth       -> one-time Spotify sign-in
//   SpotifyMcp check      -> self-test without Claude

AppLog.Init(Environment.GetEnvironmentVariable("SPOTIFYMCP_LOG_DIR"));
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
    AppLog.Error("Unhandled exception", e.ExceptionObject as Exception);
TaskScheduler.UnobservedTaskException += (_, e) =>
    AppLog.Error("Unobserved task exception", e.Exception);

var mode = args.FirstOrDefault()?.ToLowerInvariant() ?? "server";
AppLog.Info($"SpotifyMcp {typeof(AppLog).Assembly.GetName().Version} starting, mode={mode}, logs={AppLog.Dir}");

try
{
    var config = AppConfig.Load();

    if (mode == "auth")
    {
        await SpotifyAuth.RunInteractiveLoginAsync(config);
        return;
    }

    if (mode == "check")
    {
        await SelfCheck.RunAsync(config);
        return;
    }

    // MCP server mode. stdout is reserved for the protocol; logs go to file + stderr.
    var builder = Host.CreateApplicationBuilder(Array.Empty<string>());
    builder.Logging.ClearProviders();
    builder.Logging.AddProvider(new AppLogProvider());

    builder.Services.AddSingleton(config);
    builder.Services.AddSingleton<SpotifyAuth>();
    builder.Services.AddSingleton<SpotifyApi>();
    builder.Services.AddSingleton<BpmService>();
    builder.Services.AddSingleton<AudioFeatureService>();

    builder.Services
        .AddMcpServer()
        .WithStdioServerTransport()
        .WithToolsFromAssembly();

    await builder.Build().RunAsync();
    AppLog.Info("SpotifyMcp server stopped.");
}
catch (Exception e)
{
    AppLog.Error($"Fatal error in mode={mode}", e);
    Environment.ExitCode = 1;
}
