#!/usr/bin/env bash
# Builds the download zips: a self-contained single-file server + the editor files, per OS.
# Usage: [VERSION=0.2.1] scripts/publish.sh [rid ...]     (default: linux-x64 linux-arm64 win-x64 osx-arm64 osx-x64)
#   VERSION  default: from git describe (v0.2.0-3-gabc1234 → 0.2.0-3-gabc1234), else 0.0.0-dev
# Output: dist/homelab-diagram-v<version>-<rid>.zip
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
  rm -f "$out"/*.pdb "$out"/appsettings.Development.json
  case "$rid" in
    win-*)
      printf '@echo off\r\ncd /d "%%~dp0"\r\nstart "" /b HomelabDiagram.Server.exe %%*\r\n' > "$out/start.bat"
      ;;
    osx-*)
      cat > "$out/start.command" <<'SH'
#!/bin/sh
# Double-click in Finder. First time: right-click → Open (the app is not signed).
cd "$(dirname "$0")"
xattr -d com.apple.quarantine HomelabDiagram.Server 2>/dev/null
exec ./HomelabDiagram.Server "$@"
SH
      chmod +x "$out/start.command" "$out/HomelabDiagram.Server"
      ;;
    *)
      cat > "$out/start.sh" <<'SH'
#!/bin/sh
cd "$(dirname "$0")"
exec ./HomelabDiagram.Server "$@"
SH
      chmod +x "$out/start.sh" "$out/HomelabDiagram.Server"
      ;;
  esac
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
