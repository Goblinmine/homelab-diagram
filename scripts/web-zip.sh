#!/usr/bin/env bash
# Builds the editor as a static site for any web server, zipped for a release (base href "/").
# Usage: scripts/web-zip.sh <version>      e.g. scripts/web-zip.sh 0.2.1
# Output: dist/homelab-diagram-v<version>-web.zip (a folder homelab-diagram/ with index.html and a README.txt)
set -euo pipefail
cd "$(dirname "$0")/.."
VERSION=${1:?usage: scripts/web-zip.sh <version>, e.g. 0.2.1}
VERSION=$VERSION CHANNEL=release scripts/build-pages.sh /
stage=dist/web-stage
rm -rf "$stage" && mkdir -p "$stage"
mv dist/pages "$stage/homelab-diagram"
cp LICENSE "$stage/homelab-diagram/"
cat > "$stage/homelab-diagram/README.txt" <<TXT
Homelab Diagram v$VERSION: the editor as a static web site

Everything runs in the visitor's browser, so any static web server can host
these files (nginx, Apache, Caddy, a NAS web station, GitHub Pages ...).
Diagrams are stored in each visitor's browser; the server stores nothing.

At the root of a site (https://diagram.example.com/):
  copy the contents of this folder to the web root. Nothing else to change.

Under a sub-path (https://example.com/tools/diagram/):
  copy the contents there, then change one line in index.html and 404.html
      <base href="/" />    to    <base href="/tools/diagram/" />
  The path starts and ends with "/".

Unknown paths: let the server answer them with index.html (404.html is the
same file, for hosts such as GitHub Pages that serve it).
Files ending in .wasm need the type application/wasm (most servers know it).

To try it on your computer, in this folder:
  python3 -m http.server 8080      then open http://127.0.0.1:8080/
(it does not run from file://).

Source, issues and the license: https://github.com/Goblinmine/homelab-diagram
TXT
zipfile="dist/homelab-diagram-v$VERSION-web.zip"
rm -f "$zipfile"
if command -v zip >/dev/null; then
  (cd "$stage" && zip -qr "../../$zipfile" homelab-diagram)
else
  (cd "$stage" && python3 -m zipfile -c "../../$zipfile" homelab-diagram)
fi
rm -rf "$stage"
echo "$zipfile ($(du -h "$zipfile" | cut -f1))"
