#!/bin/sh
# Build the checked-in new assets through the same shell and scripts used by developers.
set -e
. "$(dirname "$0")/env.sh"
cd "$UW_REPO"

WORK=$(mktemp -d "${TMPDIR:-/tmp}/uw-verify-new-assets.XXXXXXXX")
trap 'rm -rf "$WORK"' EXIT
trap 'exit 1' HUP INT TERM

platforms=GL
[ -z "$UW_WINDOWS" ] || platforms='GL DX'
for platform in $platforms; do
  echo "==> verifying new assets for $platform"
  sh tools/build/39-build-new-assets.sh --platform "$platform" --stage "$WORK/$platform"
  sh tools/ModelPipeline/test/verify_dirt_maps.sh "$platform"
  for asset in \
	Models/skimmerNew.xnb \
	Sounds/vehicles/skimmer.xnb \
	Models/engineBarrel_texture_base+grunge_0.xnb \
	Models/propeller_texture_base+grunge_0.xnb \
	Models/skeeter_door_texture_base+grunge_0.xnb \
	Models/skeeter_hull_texture_base+grunge_0.xnb \
	Models/skeeter_wheels_texture_base+grunge_0.xnb \
	landscapeSquare_0.xnb
  do
	[ -s "$WORK/$platform/$asset" ] || { echo "FATAL: missing or empty $platform output: $asset" >&2; exit 1; }
  done
done
echo 'New asset builds passed.'
