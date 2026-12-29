#!/usr/bin/env bash
# Upload Architecte to Paradox Mods with the game's ModPublisher (native .NET, no Windows needed).
#
#   tools/publish.sh [Publish|NewVersion|Update]     (default: Publish = first upload)
#
# Asks for your Paradox account email and password (the password is not echoed). They go to
# ModPublisher through a temporary file readable only by you, deleted as soon as it exits.
# Run it in your own terminal: it needs to prompt you.
set -euo pipefail

CMD="${1:-Publish}"
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PUB="$HOME/.local/share/Steam/steamapps/common/Cities Skylines II/Cities2_Data/Content/Game/.ModdingToolchain/ModPublisher/ModPublisher.dll"
DOTNET="${DOTNET:-$HOME/.dotnet/dotnet}"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}" DOTNET_ROLL_FORWARD=Major

case "$CMD" in Publish|NewVersion|Update) ;; *) echo "Unknown command '$CMD' (Publish, NewVersion or Update)" >&2; exit 1 ;; esac
[[ -f "$PUB" ]] || { echo "ModPublisher not found. Install the Modding Toolchain from the game (Options > Modding)." >&2; exit 1; }

echo "== Checking the listing"
"$ROOT/tools/sync-listing.sh"
if [[ "$CMD" != "Update" ]]; then
  echo "== Building the release"
  "$ROOT/tools/deploy.sh"
fi

read -r -p "Paradox account email: " EMAIL
read -r -s -p "Paradox account password: " PASS; echo
CRED="$(mktemp)"; chmod 600 "$CRED"
trap 'rm -f "$CRED"' EXIT
printf '%s\n%s\n' "$EMAIL" "$PASS" > "$CRED"
unset PASS

echo "== ModPublisher $CMD"
cd "$ROOT/src/Architecte.Mod"
"$DOTNET" "$PUB" "$CMD" Properties/PublishConfiguration.xml -c ../../artifacts/deploy/Architecte --noAutoLogin -l "$CRED" -v

echo
echo "Done. For a first Publish: copy the printed Id into the ModId block of docs/LISTING.md,"
echo "run tools/sync-listing.sh and commit. Then remove the local copy with tools/deploy.sh --uninstall"
echo "(game closed) before you subscribe to the published mod, so it doesn't load twice."
