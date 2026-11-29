#!/usr/bin/env bash
# Builds the editor as a static site (no server needed), e.g. for GitHub Pages.
# Usage: scripts/build-pages.sh [base-path]     base-path default: /homelab-diagram/
# Output: dist/pages/
set -euo pipefail
cd "$(dirname "$0")/.."
BASE=${1:-/homelab-diagram/}
rm -rf dist/pages dist/pages-build
dotnet publish src/HomelabDiagram.App -c Release -o dist/pages-build --nologo -v quiet
mv dist/pages-build/wwwroot dist/pages
rm -rf dist/pages-build
# the site lives under a sub-path; Jekyll would hide _framework; unknown paths serve the app
sed -i "s|<base href=\"/\" />|<base href=\"$BASE\" />|" dist/pages/index.html
grep -q "<base href=\"$BASE\"" dist/pages/index.html || { echo "base href not set"; exit 1; }
rm -f dist/pages/index.html.br dist/pages/index.html.gz   # stale: compressed before the base path was set
touch dist/pages/.nojekyll
cp dist/pages/index.html dist/pages/404.html
echo "static site in dist/pages ($(du -sh dist/pages | cut -f1)), base $BASE"
