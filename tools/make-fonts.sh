#!/usr/bin/env bash
# Dev-only: builds the Latin-subset WOFF2 fonts shipped in the app (Fira Sans / Fira Code, SIL OFL 1.1), the same as TTF
# for the server's PNG export (Skia reads no WOFF2),
# and regenerates the text metrics the layout uses. Needs fonttools (pyftsubset) with brotli,
# and the Fira TTFs installed. Usage: tools/make-fonts.sh [font-dir]
set -euo pipefail
cd "$(dirname "$0")/.."
SRC=${1:-/usr/share/fonts/TTF}
OUT=src/HomelabDiagram.App/wwwroot/fonts
RANGES="U+0020-007E,U+00A0-024F,U+2000-206F,U+20A0-20CF,U+2100-214F,U+2190-21FF,U+2200-22FF,U+2300-23FF,U+25A0-25FF,U+2700-27BF"
for f in FiraSans-Regular FiraSans-Medium FiraSans-SemiBold FiraSans-Bold FiraCode-Regular FiraCode-Medium; do
  pyftsubset "$SRC/$f.ttf" --unicodes="$RANGES" --flavor=woff2 --layout-features='kern,liga,calt' \
    --output-file="$OUT/$f.woff2"
  pyftsubset "$SRC/$f.ttf" --unicodes="$RANGES" --no-hinting --name-IDs='*' --layout-features='kern,liga,calt' \
    --output-file="src/HomelabDiagram.Server/Fonts/$f.ttf"
done
dotnet run --project tools/FontMetricsGen -- "$SRC" src/HomelabDiagram.Core/Text/font-metrics.json "$RANGES"
