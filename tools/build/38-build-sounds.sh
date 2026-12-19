#!/bin/sh
# Build WAV and MP3 sound effects from Content.mgcb, optionally filtered by source path.
# Usage: sh tools/build/38-build-sounds.sh [--platform GL|DX] [OUT] [--filter FILE]
# OUT defaults to artifacts/content/sounds.
set -e
. "$(dirname "$0")/env.sh"
cd "$UW_REPO"

PLATFORM=GL
if [ "${1:-}" = --asset-build ]; then
  [ "$#" -eq 5 ] && [ "$4" = --filter ] || { echo 'FATAL: --asset-build needs PLATFORM OUT --filter FILE' >&2; exit 1; }
  exec sh tools/build/_build-selected-assets.sh --platform "$2" --sounds-only --allow-empty --stage "$3" --filter "$5"
fi
if [ "${1:-}" = --platform ]; then
  [ "$#" -ge 2 ] || { echo 'FATAL: --platform needs GL or DX' >&2; exit 1; }
  PLATFORM=$2
  shift 2
fi
OUT=artifacts/content/sounds
if [ "$#" -gt 0 ] && [ "$1" != --filter ]; then OUT=$1; shift; fi
case "$OUT" in -*) echo "FATAL: unknown option $OUT" >&2; exit 1 ;; esac
if [ "$#" -gt 0 ]; then
  [ "$#" -eq 2 ] && [ "$1" = --filter ] && [ -n "$2" ] || { echo 'FATAL: expected --filter FILE' >&2; exit 1; }
  exec sh tools/build/_build-selected-assets.sh --platform "$PLATFORM" --sounds-only --stage "$OUT" --filter "$2"
fi
exec sh tools/build/_build-selected-assets.sh --platform "$PLATFORM" --sounds-only --stage "$OUT"
