#!/usr/bin/env bash
# Build Architecte (Release) and stage a local-mod folder at ./artifacts/deploy/Architecte.
#
#   tools/deploy.sh             build + stage only (safe any time, touches nothing outside the repo)
#   tools/deploy.sh --no-ui     stage without the Gameface UI files (Architecte.mjs/.css/images)
#   tools/deploy.sh --install   also copy the staged folder into the game's local Mods folder.
#                               Refuses while Cities: Skylines II is running. Ask the player first.
#   tools/deploy.sh --uninstall remove Mods/Architecte again (designs in ModsData/Architecte are kept).
#                               Refuses while the game is running.
#
# Local mod layout (same as RemoveStartingRoads): <Mods>/Architecte/{Architecte.dll, Architecte.Core.dll, 0Harmony.dll,
# THIRD_PARTY_NOTICES.md, [Architecte.mjs, Architecte.css, Architecte.mjs.LICENSE.txt, images/]}.
# The game loads every DLL in the folder (the core and Harmony as references). 0Harmony.dll is Lib.Harmony 2.2.2
# (MIT), the same file Road Builder and most CS2 mods ship. The staged folder is also the content folder that
# gets uploaded to Paradox Mods (docs/PUBLISHING.md).
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DOTNET="${DOTNET:-$HOME/.dotnet/dotnet}"
BUILD_ART="$ROOT/artifacts/build"
STAGE="$ROOT/artifacts/deploy/Architecte"
MODS_DIR="${CS2_MODS_DIR:-$HOME/.local/share/Steam/steamapps/compatdata/949230/pfx/drive_c/users/steamuser/AppData/LocalLow/Colossal Order/Cities Skylines II/Mods}"

INSTALL=0
UNINSTALL=0
WITH_UI=1
for arg in "$@"; do
  case "$arg" in
    --install) INSTALL=1 ;;
    --uninstall) UNINSTALL=1 ;;
    --no-ui) WITH_UI=0 ;;
    -h|--help) sed -n '2,14p' "$0"; exit 0 ;;
    *) echo "Unknown argument: $arg" >&2; exit 2 ;;
  esac
done

game_running() { pgrep -f -i 'Cities2' >/dev/null 2>&1; }

if [[ $UNINSTALL -eq 1 ]]; then
  if game_running; then echo "Cities: Skylines II is running: refusing to uninstall. Close the game first." >&2; exit 1; fi
  TARGET="$MODS_DIR/Architecte"
  if [[ -d "$TARGET" ]]; then rm -rf "$TARGET"; echo "Removed $TARGET (designs in ModsData/Architecte kept)."; else echo "Not installed: $TARGET"; fi
  exit 0
fi

# Check up front too, so an --install run fails before spending time on the build.
if [[ $INSTALL -eq 1 ]] && game_running; then
  echo "Cities: Skylines II is running: refusing to install. Close the game and run again." >&2
  exit 1
fi

echo "== Building Release"
UI_PROP=""
[[ $WITH_UI -eq 0 ]] && UI_PROP="-p:SkipUI=true"
"$DOTNET" build "$ROOT/src/Architecte.Mod" -c Release --artifacts-path "$BUILD_ART" -nologo -v quiet $UI_PROP
BIN="$BUILD_ART/bin/Architecte.Mod/release"
[[ -f "$BIN/Architecte.dll" && -f "$BIN/Architecte.Core.dll" && -f "$BIN/0Harmony.dll" ]] || { echo "Build output missing in $BIN" >&2; exit 1; }

echo "== Staging $STAGE"
rm -rf "$STAGE"
mkdir -p "$STAGE"
cp "$BIN/Architecte.dll" "$BIN/Architecte.Core.dll" "$BIN/0Harmony.dll" "$STAGE/"
# Licence notices travel with the binaries (Harmony and the bundled npm packages are MIT).
cp "$ROOT/THIRD_PARTY_NOTICES.md" "$STAGE/"

UI_BUILD="$ROOT/src/Architecte.Mod/UI/build"
if [[ $WITH_UI -eq 1 && -f "$UI_BUILD/Architecte.mjs" ]]; then
  cp "$UI_BUILD/Architecte.mjs" "$STAGE/"
  [[ -f "$UI_BUILD/Architecte.css" ]] && cp "$UI_BUILD/Architecte.css" "$STAGE/"
  [[ -f "$UI_BUILD/Architecte.mjs.LICENSE.txt" ]] && cp "$UI_BUILD/Architecte.mjs.LICENSE.txt" "$STAGE/"
  [[ -d "$UI_BUILD/images" ]] && cp -r "$UI_BUILD/images" "$STAGE/"
  echo "   UI files included (from $UI_BUILD; rebuild them with 'npm run build' in src/Architecte.Mod/UI)"
else
  echo "   UI files not included"
fi
( cd "$STAGE" && find . -type f -printf '   %P  %s bytes\n' | sort )

if [[ $INSTALL -eq 0 ]]; then
  echo "Staged only. To install: tools/deploy.sh --install (game must be closed)."
  exit 0
fi

# Check again right before touching the Mods folder.
if game_running; then
  echo "Cities: Skylines II is running: refusing to install. Close the game and run again." >&2
  exit 1
fi
[[ -d "$MODS_DIR" ]] || { echo "Mods folder not found: $MODS_DIR" >&2; exit 1; }
TARGET="$MODS_DIR/Architecte"
echo "== Installing to $TARGET"
rm -rf "$TARGET"
mkdir -p "$TARGET"
cp -r "$STAGE/." "$TARGET/"
echo "Installed. Start the game and enable/check Architecte in Options > Architecte."
