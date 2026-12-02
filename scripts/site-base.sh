#!/usr/bin/env bash
# Points a built editor site at the path it is served under, and makes it ready for GitHub Pages.
# Usage: scripts/site-base.sh <site-folder> <base-path>     e.g. scripts/site-base.sh dist/pages /homelab-diagram/
# Sets <base href> in index.html, removes its stale compressed copies, writes .nojekyll (Jekyll would hide
# _framework) and copies index.html to 404.html (unknown paths serve the app).
set -euo pipefail
DIR=${1:?usage: scripts/site-base.sh <site-folder> <base-path>}
BASE=${2:?usage: scripts/site-base.sh <site-folder> <base-path>}
[[ $BASE == / || $BASE == /*/ ]] || { echo "the base path must start and end with /, not '$BASE'" >&2; exit 1; }
[[ -f $DIR/index.html ]] || { echo "no index.html in $DIR" >&2; exit 1; }
sed -i -E "s|<base href=\"[^\"]*\" ?/?>|<base href=\"$BASE\" />|" "$DIR/index.html"
grep -q "<base href=\"$BASE\" />" "$DIR/index.html" || { echo "base href not set in $DIR/index.html" >&2; exit 1; }
rm -f "$DIR/index.html.br" "$DIR/index.html.gz"   # stale: compressed before the base path was set
touch "$DIR/.nojekyll"
cp "$DIR/index.html" "$DIR/404.html"
