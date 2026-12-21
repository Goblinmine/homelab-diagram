#!/usr/bin/env bash
# Builds the download zips: a self-contained single-file server + the editor files, per OS.
# Usage: [VERSION=0.2.1] scripts/publish.sh [rid ...]     (default: linux-x64 linux-arm64 win-x64 osx-arm64 osx-x64)
#   VERSION  default: from git describe (v0.2.0-3-gabc1234 → 0.2.0-3-gabc1234), else 0.0.0-dev
# Output: dist/homelab-diagram-v<version>-<rid>.zip (a folder homelab-diagram/ with a start script and a README.txt)
set -euo pipefail
cd "$(dirname "$0")/.."
VERSION=${VERSION:-$(git describe --tags --match 'v[0-9]*' 2>/dev/null || echo 0.0.0-dev)}
VERSION=${VERSION#v}
# Version = the numbers only (assembly and file version); the server and the editor show InformationalVersion
NUMERIC=${VERSION%%[-+]*}
[[ $NUMERIC =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "VERSION must start with three numbers (0.2.1), not '$VERSION'" >&2; exit 1; }
RIDS=("$@")
[ ${#RIDS[@]} -eq 0 ] && RIDS=(linux-x64 linux-arm64 win-x64 osx-arm64 osx-x64)
rm -rf dist/stage && mkdir -p dist/stage

for rid in "${RIDS[@]}"; do
  out="dist/stage/$rid/homelab-diagram"
  echo "==> $rid"
  dotnet publish src/HomelabDiagram.Server -c Release -r "$rid" -p:DebugType=none \
    -p:Version="$NUMERIC" -p:InformationalVersion="$VERSION" -p:IncludeSourceRevisionInInformationalVersion=false \
    -o "$out" --nologo -v quiet
  rm -f "$out"/*.pdb "$out"/appsettings.Development.json "$out"/web.config   # web.config: for IIS only
  # README.txt: what differs per OS (plain ASCII, so every text editor shows it right)
  case "$rid" in
    win-*)
      printf '@echo off\r\ncd /d "%%~dp0"\r\nstart "" /b HomelabDiagram.Server.exe %%*\r\n' > "$out/start.bat"
      os="Windows (x64)"
      script="start.bat"
      start="  Double-click start.bat. A console window shows the server; closing it stops
  the server at once."
      first="  Windows may warn that it doesn't know the app (it is not signed): in \"Windows
  protected your PC\" click More info, then Run anyway. To skip the warnings,
  right-click the downloaded zip -> Properties -> tick Unblock -> OK, then extract it.
  With --hosted, allow the server in the Windows firewall prompt, so other devices
  reach it."
      ;;
    osx-*)
      cat > "$out/start.command" <<'SH'
#!/bin/sh
# Double-click in Finder. First time: see "First start" in README.txt (the app is not notarized).
cd "$(dirname "$0")"
xattr -d com.apple.quarantine HomelabDiagram.Server 2>/dev/null
exec ./HomelabDiagram.Server "$@"
SH
      chmod +x "$out/start.command" "$out/HomelabDiagram.Server"
      [ "$rid" = osx-arm64 ] && os="macOS (Apple silicon: M1 and later)" || os="macOS (Intel)"
      script="./start.command"
      start="  Double-click start.command. A Terminal window shows the server; Ctrl+C there
  stops it at once."
      first="  macOS refuses to open start.command the first time, because the app is not
  notarized by Apple:
  - macOS 15 and later: click Done, open System Settings -> Privacy & Security,
    scroll down to \"start.command\" was blocked, click Open Anyway and confirm.
  - macOS 14 and earlier: right-click (Control-click) start.command -> Open -> Open.
  - Or in Terminal, in this folder:  xattr -dr com.apple.quarantine .
  After that a double-click is enough."
      ;;
    *)
      cat > "$out/start.sh" <<'SH'
#!/bin/sh
cd "$(dirname "$0")"
exec ./HomelabDiagram.Server "$@"
SH
      chmod +x "$out/start.sh" "$out/HomelabDiagram.Server"
      [ "$rid" = linux-arm64 ] && os="Linux (ARM 64-bit: Raspberry Pi OS 64-bit, ARM servers)" || os="Linux (x64)"
      script="./start.sh"
      start="  In a terminal, in this folder:  ./start.sh
  Ctrl+C there stops it at once."
      first="  If your unzip tool lost the exec bits:  chmod +x start.sh HomelabDiagram.Server
  On a machine without a desktop (over SSH): start it with --no-browser, connect with
  ssh -L 4780:127.0.0.1:4780 <machine> and open http://127.0.0.1:4780/ on your computer."
      ;;
  esac
  cat > "$out/README.txt" <<TXT
Homelab Diagram v$VERSION for $os

The editor for homelab network diagrams, with a small server of its own.
Nothing to install; no .NET needed.

Start
$start

  The server starts on http://127.0.0.1:4780/ (or a free port when that one is
  taken) and opens the editor in your browser. It stops by itself about 10 seconds
  after you close the last editor tab.

Your diagrams
  By default they are autosaved in the browser, not in this folder. The browser keeps
  them per address: start it on the same port again (also a newer version) and they
  are there. Save a .homelab.json file for a manual backup or export.

Options, after the start script
  --port 5000      use this port
  --no-browser     don't open the browser

On a home server, for every device in your LAN
  $script --hosted --port 8080
  It listens on all of the server's addresses, opens no browser and keeps running
  when tabs close. Other devices open http://<server>:8080/. Over plain http the
  browser doesn't let the editor read the clipboard (Open project from clipboard) or
  show a save dialog (Chrome and Edge download the file instead); behind your reverse
  proxy with a certificate (Caddy, Traefik, nginx ...) both work. Each address has
  its own autosave: save your diagram as a file before you switch addresses.
  By default each browser keeps its own diagrams and the server is stateless.

Optional shared project
  Set HOMELAB_SHARED_PROJECT=/path/to/project.homelab.json to load and save exactly
  one project for every browser. The parent directory must already exist and be
  writable; the server creates a missing project file. Browsers save edits, poll for
  changes from other devices and keep a separate recovery copy for offline edits.
  Concurrent local and remote edits show a conflict; there is no automatic merge.
  Back up the shared .homelab.json and run one server instance for this version.

Hosted security
  There are no application accounts or authorization for the editor or project API.
  Run it only on a trusted LAN or Tailscale network, or behind an authenticating HTTPS
  reverse proxy. HOMELAB_MCP_TOKEN protects MCP only, not the editor or project API.
  The APIs are same-origin only; CORS is not enabled. To keep the server running,
  start it as a service with the same options.

Connect an AI assistant (MCP)
  While the editor runs, an assistant such as Claude Code can read and change the
  diagram in your tab: claude mcp add --transport http homelab-diagram
  http://127.0.0.1:4780/mcp  (Connect an assistant in the editor's status bar shows
  the exact command, and the entry for Claude Desktop). The tab asks before the
  assistant may use it, and every change it makes is one undo step.

First start
$first

Using the editor: https://github.com/Goblinmine/homelab-diagram/blob/main/docs/usage.md
Source, issues and the license: https://github.com/Goblinmine/homelab-diagram
TXT
  [[ $rid == win-* ]] && sed -i 's/$/\r/' "$out/README.txt"   # Notepad
  cp LICENSE "$out/"
  zipfile="dist/homelab-diagram-v$VERSION-$rid.zip"
  rm -f "$zipfile"
  if command -v zip >/dev/null; then
    (cd "dist/stage/$rid" && zip -qr "../../../$zipfile" homelab-diagram)
  else   # python's zipfile keeps the unix permissions (exec bits)
    (cd "dist/stage/$rid" && python3 -m zipfile -c "../../../$zipfile" homelab-diagram)
  fi
  echo "    $zipfile ($(du -h "$zipfile" | cut -f1))"
done
