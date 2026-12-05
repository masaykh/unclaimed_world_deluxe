#!/bin/sh
# Starts Unclaimed World Deluxe on Linux with the Steam overlay: Shift+Tab, the FPS counter and
# F12 screenshots.
#
# Steam loads its overlay (gameoverlayrenderer.so) only into games it launches itself, by
# LD_PRELOAD. This build runs from its own folder, so ./UnclaimedWorld gets achievements but never
# the overlay. This script preloads it the same way. Kastuk, "dev_chat_with_claude", 2026-11-27:
# with it, "FPS counter and screenshoting is works".
#
# Without Steam, or without the overlay library, the game starts as it would from
# ./UnclaimedWorld. Arguments are passed on, so `sh UnclaimedWorld.sh -nomods` works.
cd "$(dirname "$0")" || exit 1

# Already preloaded: Steam launched us, or the player did it by hand.
case "${LD_PRELOAD:-}" in
  *gameoverlayrenderer.so*) ;;
  *)
    # .deb / distro Steam, Steam's own data folder, and the Snap package, in that order.
    for steam in "$HOME/.steam/steam" "$HOME/.steam/root" "$HOME/.local/share/Steam" \
                 "$HOME/snap/steam/common/.local/share/Steam"; do
      overlay="$steam/ubuntu12_64/gameoverlayrenderer.so"
      if [ -f "$overlay" ]; then
        LD_PRELOAD="$overlay${LD_PRELOAD:+:$LD_PRELOAD}"
        export LD_PRELOAD
        break
      fi
    done
    ;;
esac

# The overlay reads these to know which game it is in; steam_appid.txt alone is not enough for it.
SteamAppId=284100
SteamGameId=284100
export SteamAppId SteamGameId

# An archive extracted without permissions leaves the game not executable.
[ -x ./UnclaimedWorld ] || chmod +x ./UnclaimedWorld 2>/dev/null
exec ./UnclaimedWorld "$@"
