#!/usr/bin/env bash
# Adds the spotify-playlists MCP server to Claude Desktop's config (macOS / Linux).
# Quit Claude Desktop first - it overwrites the config when it exits.
# Usage:  ./setup-claude-desktop.sh
set -eu

ROOT="$(cd "$(dirname "$0")" && pwd)"
EXE="$ROOT/publish/SpotifyMcp"
if [ ! -x "$EXE" ]; then
    echo "Build first: $EXE not found. Run ./build-and-run.sh."
    exit 1
fi

if [ "$(uname)" = "Darwin" ]; then
    DIR="$HOME/Library/Application Support/Claude"
else
    DIR="${XDG_CONFIG_HOME:-$HOME/.config}/Claude"
fi
CFG="$DIR/claude_desktop_config.json"
mkdir -p "$DIR"
echo "Config: $CFG"

if ! command -v python3 >/dev/null 2>&1; then
    echo
    echo "python3 not found, so the file can't be edited automatically."
    echo "Add this as a top-level entry in $CFG:"
    printf '  "mcpServers": { "spotify-playlists": { "command": "%s", "args": [] } }\n' "$EXE"
    exit 1
fi

[ -f "$CFG" ] && cp "$CFG" "$CFG.bak"

python3 - "$CFG" "$EXE" <<'PY'
import json, os, sys
cfg, exe = sys.argv[1], sys.argv[2]
data = {}
if os.path.exists(cfg):
    raw = open(cfg, encoding="utf-8").read().strip()
    if raw:
        data = json.loads(raw)
data.setdefault("mcpServers", {})["spotify-playlists"] = {"command": exe, "args": []}
with open(cfg, "w", encoding="utf-8") as f:
    json.dump(data, f, indent=2)
print(json.dumps(data, indent=2))
PY

echo
echo "Done. Start Claude Desktop again and open a new chat."
