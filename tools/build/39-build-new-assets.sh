#!/bin/sh
# Build assets listed in assets/Content/newAssets.txt using their Content.mgcb entries.
# Usage: sh tools/build/39-build-new-assets.sh [--platform GL|DX] [--content DIR | --stage DIR]
set -e
. "$(dirname "$0")/env.sh"
cd "$UW_REPO"

PLATFORM=GL
DEST=
MODE=content
while [ "$#" -gt 0 ]; do
  case "$1" in
	--platform) [ "$#" -ge 2 ] || { echo 'FATAL: --platform needs GL or DX' >&2; exit 1; }; PLATFORM=$2; shift 2 ;;
	--content|--stage)
	  [ "$#" -ge 2 ] && [ -z "$DEST" ] && [ -n "$2" ] || { echo 'FATAL: specify one nonempty destination' >&2; exit 1; }
	  [ "$1" = --stage ] && MODE=stage
	  DEST=$2; shift 2 ;;
	*) echo "FATAL: unknown option $1" >&2; exit 1 ;;
  esac
done
case "$PLATFORM" in
  GL) DEFAULT_DEST=artifacts/bin/UnclaimedWorld/debug_gl/Content ;;
  DX) [ -n "$UW_WINDOWS" ] || { echo 'FATAL: the DX build requires Windows' >&2; exit 1; }
	  DEFAULT_DEST=artifacts/bin/UnclaimedWorld/debug_dx/Content ;;
  *) echo "FATAL: platform must be GL or DX, not $PLATFORM" >&2; exit 1 ;;
esac
DEST=${DEST:-$DEFAULT_DEST}
case "$DEST" in /*|?:*) ;; *) DEST="$UW_REPO/$DEST" ;; esac
if [ "$MODE" = content ] && [ ! -d "$DEST" ]; then
  echo "FATAL: $DEST does not exist; populate the working game's Content first, or use --stage DIR" >&2
  exit 1
fi

WORK=$(mktemp -d "${TMPDIR:-/tmp}/uw-build-new-assets.XXXXXXXX")
trap 'rm -rf "$WORK"' EXIT
trap 'exit 1' HUP INT TERM
mkdir -p "$WORK/models" "$WORK/sounds"
LIST="$UW_REPO/assets/Content/newAssets.txt"
[ -f "$LIST" ] || { echo "FATAL: missing $LIST" >&2; exit 1; }
: > "$WORK/models.txt"
: > "$WORK/sounds.txt"
awk -v models="$WORK/models.txt" -v sounds="$WORK/sounds.txt" '
  { sub(/\r$/, "") }
  /^[[:space:]]*(#|$)/ { next }
  {
    if (seen[$0]++) { print "FATAL: duplicate asset: " $0 > "/dev/stderr"; exit 1 }
    if (tolower($0) ~ /\.fbx$/) print > models
    else if (tolower($0) ~ /\.(wav|mp3)$/) print > sounds
    else { print "FATAL: unsupported asset type: " $0 > "/dev/stderr"; exit 1 }
  }
' "$LIST"
sh tools/build/38-build-models.sh --asset-build "$PLATFORM" "$WORK/models" --filter "$WORK/models.txt"
sh tools/build/38-build-sounds.sh --asset-build "$PLATFORM" "$WORK/sounds" --filter "$WORK/sounds.txt"

# Refuse cross-category collisions before writing anything to the destination.
find "$WORK/models" -type f -name '*.xnb' -print | while IFS= read -r file; do
  rel=${file#"$WORK/models/"}
  [ ! -f "$WORK/sounds/$rel" ] || { echo "FATAL: model and sound outputs collide: $rel" >&2; exit 1; }
done
if [ -z "$(find "$WORK/models" "$WORK/sounds" -type f -name '*.xnb' -print -quit)" ]; then
  echo 'FATAL: no selected assets in newAssets.txt' >&2; exit 1
fi
if [ "$MODE" = content ] && [ -f "$WORK/models/landscapeSquare_0.xnb" ] && [ ! -f "$DEST/landscapeSquare_0.xnb" ]; then
  echo "FATAL: required shared game asset $DEST/landscapeSquare_0.xnb is missing" >&2; exit 1
fi
mkdir -p "$DEST"
for category in models sounds; do
  find "$WORK/$category" -type f -name '*.xnb' -print | while IFS= read -r file; do
	rel=${file#"$WORK/$category/"}
	if [ "$MODE" = content ] && [ "$rel" = landscapeSquare_0.xnb ]; then continue; fi
	mkdir -p "$DEST/$(dirname "$rel")"
	cp "$file" "$DEST/$rel"
	echo "    $rel -> $DEST/$rel"
  done
done
