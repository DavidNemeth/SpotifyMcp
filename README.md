# SpotifyMcp

Manage your Spotify playlists by talking to Claude: find and remove duplicates, build playlists by mood or tempo, add and remove songs, rename or delete playlists.

SpotifyMcp is a small local [MCP](https://modelcontextprotocol.io) server written in .NET. Claude Desktop starts it on your computer, and Claude calls its tools when you ask for something.

Runs on **Windows, macOS and Linux**.

Tempo and audio features provided by [ReccoBeats](https://reccobeats.com) (optional fallback: [GetSongBPM](https://getsongbpm.com)).

---

## What you can ask

| You say | What happens |
|---|---|
| "Find duplicates in Casino nuevo" | Lists songs that appear twice, including remasters, live versions and the same song on a compilation. Changes nothing. |
| "Check all my playlists for duplicates" | Scans every playlist you own and gives a count per playlist. |
| "Remove them, keep the original album versions" | Removes duplicates after you confirm, keeping the oldest release. |
| "Make a playlist of the most danceable Manolín and Pupy songs" | Searches, ranks by danceability, creates the playlist. |
| "Slow-to-medium tempo son cubano playlist, Cuban artists only" | Uses real BPM data to filter, then creates it. |
| "How fast are the songs in Casino slow tempo?" | Tempo, danceability and energy for every song. |
| "Rename Casinoo to Casino 2026 and make it private" | Updates the playlist. |
| "Delete the playlist My Playlist #10" | Asks you to confirm, then deletes it. |

Claude always shows you what it's about to remove or delete and waits for your yes.

## Tools

| Tool | Changes anything? | What it does |
|---|---|---|
| `list_playlists` | no | Your playlists with song counts and whether you own them |
| `get_playlist_tracks` | no | Every song in a playlist |
| `get_liked_tracks` | no | Your Liked Songs (Kedvelt dalok) |
| `search_tracks` | no | Spotify search; supports `artist:"Manolín"`, `year:1995-2005`, `genre:"timba"` |
| `find_duplicates` | no | Duplicates in one playlist |
| `find_duplicates_all` | no | Duplicates across all playlists you own |
| `get_audio_features` | no | Tempo (BPM), danceability, energy, valence for any songs |
| `get_playlist_bpm` | no | The same for a whole playlist |
| `create_playlist` | yes | New playlist, optionally filled with songs |
| `add_tracks` | yes | Adds songs and skips ones already in the playlist |
| `remove_tracks` | yes | Removes songs (every copy of each) |
| `dedupe_playlist` | yes | Removes duplicates. Only reports unless `dryRun=false`. |
| `update_playlist` | yes | Rename, change description, public/private |
| `delete_playlist` | yes | Deletes (unfollows) a playlist |

### How duplicates are detected
Two tracks are the same song when their titles match after removing version tags and their main artist matches:
- **Counted as duplicates:** `(Remastered)`, `- Remasterizado`, `- Live`, `(En Vivo)`, `feat. …`, the same song on an album, a single or a compilation, and different spellings or accents (`No Lo Comentes` / `No lo comentes`).
- **Kept apart, because they're different recordings:** remix, instrumental, acoustic/acústico, karaoke, a cappella, cover, and duo versions (`YA TU NO ERES - Version Duo`).

Which copy is kept is your choice. `keep=first` keeps the earliest one in the playlist and is the default. `keep=oldest` keeps the original release, and `keep=newest` keeps the latest one. To leave a specific pair alone, tell Claude ("keep both versions of X") and it passes those songs as `skipUris`.

Spotify can't remove just one copy of a track that's in a playlist twice. In that case all copies are removed and one is added back at its original position, so that song's "date added" resets.

### Tempo notes
- Spotify no longer gives tempo data to new apps, so it comes from ReccoBeats: free, no key, looked up by Spotify ID.
- Salsa is often listed at **half** its real BPM. For example, Chan Chan shows as 88, which is about 176 in full time. Claude is told to double values under about 110 for salsa.
- Rough guide for dancing casino: **slow < 165 · medium 165–190 · fast > 190**.
- Danceability is a general measure and tends to underrate clave-based music, so use it to rank songs, not as a hard cut-off.

---

## Setup (one time, about 15 minutes)

The steps are the same on every system. Where they differ, there's a **Windows** and a **macOS / Linux** version.

### 1. Prerequisites
- **.NET 10 SDK**: https://dotnet.microsoft.com/download. Check with `dotnet --list-sdks`.
- **Git**: https://git-scm.com.
- **Claude Desktop**: https://claude.com/download.
- A Spotify account. Developer Mode apps may require the app owner to have **Premium**.

### 2. Get the code
Windows (PowerShell):
```powershell
cd $HOME\Documents
git clone https://github.com/DavidNemeth/SpotifyMcp.git
cd SpotifyMcp
```
macOS / Linux (Terminal):
```bash
cd ~/Documents
git clone https://github.com/DavidNemeth/SpotifyMcp.git
cd SpotifyMcp
chmod +x build-and-run.sh setup-claude-desktop.sh
```

### 3. Create a Spotify developer app
1. Go to https://developer.spotify.com/dashboard and click **Create app**.
2. Name and description: anything.
3. **Redirect URI:** exactly `http://127.0.0.1:8888/callback`, then click **Add**.
4. APIs used: tick **Web API**. Save.
5. Open **Settings** and copy the **Client ID**. You don't need the secret.

### 4. Build, sign in and self-test
- **Windows:** double-click **`build-and-run.bat`**.
- **macOS / Linux:** run **`./build-and-run.sh`** in Terminal.

The script:
1. pulls the latest code from GitHub,
2. builds into `publish/`,
3. creates `config.json` (see [Files and logs](#files-and-logs) for where) and opens it in a text editor on the first run. Paste your Client ID, save, and run the script again.
4. opens Spotify sign-in in your browser, where you click **Agree**,
5. runs a self-test (sign-in, playlists, search, tempo).

`config.json`:
```json
{
  "clientId": "YOUR_SPOTIFY_CLIENT_ID",
  "redirectUri": "http://127.0.0.1:8888/callback",
  "getSongBpmApiKey": "",
  "bpmApiBase": "https://api.getsong.co"
}
```
`getSongBpmApiKey` is optional. Leave it empty.

### 5. Connect it to Claude Desktop
1. **Quit Claude Desktop completely.** If the app is running, it overwrites the config file when it exits.
   - Windows: close the window, then end any remaining `Claude` process in Task Manager.
   - macOS: press **Cmd+Q** in Claude (closing the window isn't enough).
2. **macOS / Linux:** run `./setup-claude-desktop.sh`. It edits `~/Library/Application Support/Claude/claude_desktop_config.json` (macOS) or `~/.config/Claude/claude_desktop_config.json` (Linux), makes a `.bak` backup and adds the `spotify-playlists` entry pointing at `publish/SpotifyMcp`. It needs `python3`; without it, the script prints the block to paste in by hand.

   **Windows:** run:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\setup-claude-desktop.ps1
   ```
   It finds the config file (also for the Microsoft Store install, under `%LOCALAPPDATA%\Packages\Claude_*\LocalCache\Roaming\Claude\`), makes a backup and adds:
   ```json
   "mcpServers": {
     "spotify-playlists": {
       "command": "C:\\Users\\YOU\\Documents\\SpotifyMcp\\publish\\SpotifyMcp.exe",
       "args": []
     }
   }
   ```
   On macOS / Linux the `command` is the full path to `publish/SpotifyMcp` (no `.exe`), for example `/Users/you/Documents/SpotifyMcp/publish/SpotifyMcp`.

   To do it by hand, add that block as a top-level entry in `claude_desktop_config.json`, next to `"preferences"`.
3. Start Claude Desktop and open a **new chat**.
4. Test it: *"Find duplicates in <one of your playlists>"*.

The official Spotify connector can stay connected too. If Claude picks the wrong one, mention "spotify-playlists" in your request.

---

## Updating
When there's new code on GitHub:
1. Quit Claude Desktop, because the script has to replace the running server.
2. Run `build-and-run.bat` (Windows) or `./build-and-run.sh` (macOS / Linux). It pulls, builds and self-tests.
3. Start Claude Desktop.

## Files and logs
| Where | What |
|---|---|
| `logs\build.log` | Output of the last build |
| `logs\git.log` | Output of the last `git pull` |
| `logs\spotifymcp-YYYY-MM-DD.log` | Startup, sign-in, self-test, every tool call with timing, every Spotify/ReccoBeats error with the full response |
| `<data>/config.json` | Your settings |
| `<data>/token.json` | Spotify sign-in, refreshed automatically. **Keep it private.** |
| `<data>/audio-features-cache.json` | Saved tempo data |

`<data>` is:
- Windows: `%APPDATA%\SpotifyMcp`
- macOS: `~/Library/Application Support/SpotifyMcp`
- Linux: `~/.config/SpotifyMcp`

To get help with a problem, ask Claude to "check the SpotifyMcp log".

## Troubleshooting
| Problem | Fix |
|---|---|
| Build fails | See `logs/build.log`. Check that `dotnet --list-sdks` shows 10.x. |
| "Not signed in" | Delete `<data>/token.json` and run the build script again. |
| 403 errors from Spotify | In your developer app, add your Spotify email under **User Management**. |
| Tools don't appear in Claude | Check that `mcpServers` is still in the config after restarting. If it's gone, quit Claude fully and re-run step 5. Open a new chat. |
| Build says the exe is in use | Quit Claude Desktop first. |
| macOS: "permission denied" running a script | `chmod +x build-and-run.sh setup-claude-desktop.sh` |
| macOS: browser doesn't open for sign-in | Copy the link the script prints into your browser. |
| Linux: no Claude Desktop for your distro | The server works with any MCP client that can start a local command (e.g. Claude Code: `claude mcp add spotify-playlists /path/to/publish/SpotifyMcp`). |
| Tempo missing for a song | ReccoBeats doesn't know it. Claude falls back to its own knowledge and says so. |

## Project layout
```
SpotifyMcp/
├─ build-and-run.bat / .sh          pull → build → sign in → self-test
├─ setup-claude-desktop.ps1 / .sh  registers the server in Claude Desktop
└─ SpotifyMcp/                .NET 10 project
   ├─ Program.cs              modes: server (default) · auth · check
   ├─ SpotifyAuth.cs          PKCE sign-in, token refresh
   ├─ SpotifyApi.cs           Spotify Web API (2026 /items endpoints)
   ├─ AudioFeatureService.cs  ReccoBeats tempo/danceability
   ├─ BpmService.cs           optional GetSongBPM fallback
   ├─ TrackKey.cs             "same song" matching
   ├─ AppLog.cs, SelfCheck.cs
   └─ Tools/                  MCP tools (playlists, search, BPM)
```

Run modes (`SpotifyMcp` on macOS / Linux): `SpotifyMcp.exe` runs the MCP server (Claude Desktop starts it this way), `SpotifyMcp.exe auth` signs in to Spotify, and `SpotifyMcp.exe check` runs the self-test.
