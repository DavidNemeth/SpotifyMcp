#!/usr/bin/env bash
# ============================================================
#  SpotifyMcp (macOS / Linux): build, sign in (first time only), self-test.
#  Everything is logged to ./logs so Claude can read it.
#  Usage:  ./build-and-run.sh      (first time: chmod +x build-and-run.sh)
# ============================================================
set -u

ROOT="$(cd "$(dirname "$0")" && pwd)"
PROJ="$ROOT/SpotifyMcp/SpotifyMcp.csproj"
OUT="$ROOT/publish"
LOGS="$ROOT/logs"
EXE="$OUT/SpotifyMcp"

# Same folder .NET uses for Environment.SpecialFolder.ApplicationData
if [ "$(uname)" = "Darwin" ]; then
    DATA="$HOME/Library/Application Support/SpotifyMcp"
else
    DATA="${XDG_CONFIG_HOME:-$HOME/.config}/SpotifyMcp"
fi
CFG="$DATA/config.json"
TOKEN="$DATA/token.json"

mkdir -p "$LOGS"

pause_exit() { echo; read -r -p "Press Enter to close..." _; exit "$1"; }

if ! command -v dotnet >/dev/null 2>&1; then
    echo "dotnet not found. Install the .NET 10 SDK: https://dotnet.microsoft.com/download"
    pause_exit 1
fi

echo "[0/4] Getting latest code from GitHub..."
if [ -d "$ROOT/.git" ]; then
    if git -C "$ROOT" pull --ff-only > "$LOGS/git.log" 2>&1; then
        echo "      Up to date."
    else
        echo "      git pull failed - see logs/git.log. Continuing with local code."
    fi
else
    echo "      Not a git clone, skipping."
fi

echo "[1/4] Stopping running SpotifyMcp (Claude Desktop may be using it)..."
pkill -f "$EXE" >/dev/null 2>&1 || true

echo "[2/4] Building..."
if ! dotnet publish "$PROJ" -c Release -o "$OUT" > "$LOGS/build.log" 2>&1; then
    echo
    echo "BUILD FAILED. Full output: logs/build.log"
    grep -i " error " "$LOGS/build.log" | head -20
    echo
    echo 'Tell Claude: "build failed, check the log"'
    pause_exit 1
fi
chmod +x "$EXE" 2>/dev/null || true
echo "      Build OK."

echo "[3/4] Spotify sign-in..."
if [ -f "$TOKEN" ]; then
    echo "      Already signed in. Delete \"$TOKEN\" to sign in again."
else
    "$EXE" auth
    if [ ! -f "$TOKEN" ]; then
        echo
        echo "Not signed in yet. Opening config.json - paste your Spotify Client ID,"
        echo "save, then run this script again."
        if [ -f "$CFG" ]; then
            if [ "$(uname)" = "Darwin" ]; then open -t "$CFG"
            elif command -v xdg-open >/dev/null 2>&1; then xdg-open "$CFG" >/dev/null 2>&1 &
            else echo "      Edit: $CFG"; fi
        fi
        pause_exit 1
    fi
fi

echo "[4/4] Self-test..."
if ! "$EXE" check; then
    echo
    echo 'SELF-TEST FAILED. Tell Claude: "check failed, check the log"'
    pause_exit 1
fi

echo
echo "============================================================"
echo " All good. Claude Desktop config command:"
echo "   $EXE"
echo " Run ./setup-claude-desktop.sh, then restart Claude Desktop."
echo "============================================================"
