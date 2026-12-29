#!/usr/bin/env bash
# Rebuild src/Architecte.Mod/Properties/Thumbnail.png (512 x 512) for Paradox Mods:
# a square crop of a hero screenshot, a dark band at the bottom, the plan-grid logo
# (src/Architecte.Mod/UI/src/images/ModIcon.svg) on a blue tile, and the name.
#
#   tools/make-thumbnail.sh [screenshot.jpg] [cropWxH+X+Y]
#
# Defaults: docs/screenshots/12_hero_courtyard_blocks_dusk.jpg, crop 820x820+560+250.
# Needs ImageMagick (magick) and rsvg-convert (librsvg). Uses the first installed font of
# "Adwaita Sans, Cantarell, DejaVu Sans".
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
SRC="${1:-$ROOT/docs/screenshots/12_hero_courtyard_blocks_dusk.jpg}"
CROP="${2:-820x820+560+250}"
OUT="$ROOT/src/Architecte.Mod/Properties/Thumbnail.png"
TAGLINE="${TAGLINE:-DESIGN YOUR OWN BUILDINGS}"

command -v magick >/dev/null || { echo "ImageMagick (magick) not found" >&2; exit 1; }
command -v rsvg-convert >/dev/null || { echo "rsvg-convert not found" >&2; exit 1; }
[[ -f "$SRC" ]] || { echo "Screenshot not found: $SRC" >&2; exit 1; }

TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT

magick "$SRC" -crop "$CROP" +repage -resize 512x512^ -gravity center -extent 512x512 -modulate 100,108 "$TMP/bg.png"

# The logo's inner elements (drop the outer <svg> tag); its viewBox is 32 x 32.
LOGO="$(sed -e 's/<svg[^>]*>//' -e 's#</svg>##' "$ROOT/src/Architecte.Mod/UI/src/images/ModIcon.svg")"

cat > "$TMP/overlay.svg" <<EOF
<svg xmlns="http://www.w3.org/2000/svg" width="512" height="512" viewBox="0 0 512 512">
  <defs>
    <linearGradient id="band" x1="0" y1="0" x2="0" y2="1">
      <stop offset="0" stop-color="#0b1622" stop-opacity="0"/>
      <stop offset="0.45" stop-color="#0b1622" stop-opacity="0.72"/>
      <stop offset="1" stop-color="#0b1622" stop-opacity="0.92"/>
    </linearGradient>
    <linearGradient id="tile" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0" stop-color="#2f8fd8"/>
      <stop offset="1" stop-color="#16609e"/>
    </linearGradient>
  </defs>
  <rect x="0" y="300" width="512" height="212" fill="url(#band)"/>
  <rect x="26" y="380" width="106" height="106" rx="20" fill="url(#tile)" stroke="#ffffff" stroke-opacity="0.35" stroke-width="2"/>
  <g transform="translate(32,386) scale(2.94)" fill="#ffffff">$LOGO</g>
  <text x="150" y="448" font-family="Adwaita Sans, Cantarell, DejaVu Sans" font-weight="700" font-size="56" fill="#ffffff" letter-spacing="0.5">Architecte</text>
  <text x="152" y="478" font-family="Adwaita Sans, Cantarell, DejaVu Sans" font-weight="500" font-size="19" fill="#cfe3f5" letter-spacing="1.5">$TAGLINE</text>
</svg>
EOF

rsvg-convert -w 512 -h 512 "$TMP/overlay.svg" -o "$TMP/overlay.png"
mkdir -p "$(dirname "$OUT")"
magick "$TMP/bg.png" "$TMP/overlay.png" -composite -strip "$OUT"
echo "Wrote $OUT"
