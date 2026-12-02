#!/usr/bin/env bash
# Builds the editor as a static site (no server needed), e.g. for GitHub Pages.
# Usage: [VERSION=0.2.1] [CHANNEL=release|next] scripts/build-pages.sh [base-path]
#   base-path  default /homelab-diagram/
#   VERSION    shown in the editor; default 0.0.0-dev. The preview uses e.g. 0.2.0-next+abc1234.
#   CHANNEL    release (default) or next: the preview of main under next/. It shares the release's origin on
#              GitHub Pages, so it keeps its diagrams and settings under its own names (set in index.html).
# Output: dist/pages/
set -euo pipefail
cd "$(dirname "$0")/.."
BASE=${1:-/homelab-diagram/}
VERSION=${VERSION:-0.0.0-dev}
CHANNEL=${CHANNEL:-release}
case "$CHANNEL" in release | next) ;; *) echo "CHANNEL must be release or next, not '$CHANNEL'" >&2; exit 1 ;; esac
[[ $VERSION =~ ^[0-9]+\.[0-9]+\.[0-9]+([-+][0-9A-Za-z.+-]+)?$ ]] ||
  { echo "VERSION must look like 0.2.1 or 0.2.0-next+abc1234, not '$VERSION'" >&2; exit 1; }
rm -rf dist/pages dist/pages-build
# Version = the numbers only (assembly and file version); the editor shows InformationalVersion
dotnet publish src/HomelabDiagram.App -c Release -o dist/pages-build --nologo -v quiet \
  -p:Version="${VERSION%%[-+]*}" -p:InformationalVersion="$VERSION" -p:IncludeSourceRevisionInInformationalVersion=false
mv dist/pages-build/wwwroot dist/pages
rm -rf dist/pages-build
sed -i "s|<meta name=\"hd-channel\" content=\"[^\"]*\" />|<meta name=\"hd-channel\" content=\"$CHANNEL\" />|" dist/pages/index.html
grep -q "<meta name=\"hd-channel\" content=\"$CHANNEL\" />" dist/pages/index.html || { echo "channel not set in index.html" >&2; exit 1; }
scripts/site-base.sh dist/pages "$BASE"
echo "static site in dist/pages ($(du -sh dist/pages | cut -f1)), base $BASE, version $VERSION, channel $CHANNEL"
