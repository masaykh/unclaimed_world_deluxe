#!/bin/sh
# Exercise per-texture dirt with the real skimmer, importer and material processor.
set -e
ROOT=$(CDPATH= cd -- "$(dirname "$0")/../../.." && pwd)
cd "$ROOT"
# env.sh derives UW_REPO from $0, so restore the root for this nested script.
. tools/build/env.sh
UW_REPO=$ROOT
set -u

PLATFORM=${1:-GL}
case "$PLATFORM" in GL) MG_PLATFORM=DesktopGL ;; DX) MG_PLATFORM=Windows ;; *) echo "Unknown platform: $PLATFORM" >&2; exit 1 ;; esac
VERSION=$(sed -n 's:.*<MonoGameVersion>\([^<]*\)</MonoGameVersion>.*:\1:p' Directory.Packages.props | head -1)
MGCB="$ROOT/artifacts/tools/mgcb-$VERSION/mgcb$UW_EXE"
if [ ! -f "$MGCB" ] && [ -d "$ROOT/artifacts/tools/mgcb-$VERSION" ]; then
  HOST=$(uname -sm | tr ' /' '--')
  MGCB="$ROOT/artifacts/tools/mgcb-$VERSION-$HOST/mgcb$UW_EXE"
fi
PIPELINE="$ROOT/artifacts/bin/ModelPipeline/release/UwModelPipeline.dll"
[ -f "$MGCB" ] && [ -f "$PIPELINE" ] || { echo 'Build the new assets first to install MGCB and build the model pipeline.' >&2; exit 1; }
WORK=$(mktemp -d "${TMPDIR:-/tmp}/uw-dirt-maps.XXXXXXXX")
trap 'rm -rf "$WORK"' EXIT
trap 'exit 1' HUP INT TERM
mkdir -p "$WORK/src/Models"
cp assets/Content/landscapeSquare.png "$WORK/src/"
for name in skimmerNew.fbx skimmerNewanimation.xml skeeter_hull_texture_base.tga skeeter_door_texture_base.tga \
  engineBarrel_texture_base+grunge.tga skeeter_propeller_texture_base.tga skeeter_wheels_texture_base+grunge.tga; do
  cp "assets/Content/Models/$name" "$WORK/src/Models/"
done
# A 4x4 RGBA TGA, deliberately half transparent: the compiled bytes must remain straight alpha.
for name in hull_dirt door_dirt; do
  {
	printf '\000\000\002\000\000\000\000\000\000\000\000\000\004\000\004\000\040\050'
	i=0; while [ "$i" -lt 16 ]; do printf '\062\144\310\200'; i=$((i + 1)); done
  } > "$WORK/src/Models/$name.tga"
done
winpath() {
  if [ -z "$UW_WINDOWS" ]; then printf '%s\n' "$1"; return; fi
  parent=$(CDPATH= cd -- "$(dirname "$1")" && pwd -W)
  printf '%s/%s\n' "$parent" "$(basename "$1")"
}
PIPELINE_PATH=$(winpath "$PIPELINE")
export MSYS2_ARG_CONV_EXCL='*'
case_number=0
build_case() {
  case_number=$((case_number + 1))
  mkdir -p "$WORK/out$case_number" "$WORK/obj$case_number"
  {
	printf '/platform:%s\n/profile:HiDef\n/compress:False\n' "$MG_PLATFORM"
	printf '/outputDir:%s\n/intermediateDir:%s\n/reference:%s\n' "$(winpath "$WORK/out$case_number")" "$(winpath "$WORK/obj$case_number")" "$PIPELINE_PATH"
	printf '#begin Models/skimmerNew.fbx\n/importer:FbxImporter\n/processor:AnimatedVehicleProcessor\n/processorParam:TextureFormat=Color\n'
	printf '%s\n' "$1"
	printf '/build:Models/skimmerNew.fbx\n'
  } > "$WORK/src/test.mgcb"
  (cd "$WORK/src" && "$MGCB" "/@:$(winpath "$WORK/src/test.mgcb")") > "$WORK/log" 2>&1 || :
}
require_success() {
  grep -q ' 0 failed' "$WORK/log" || { cat "$WORK/log" >&2; echo "FAIL: $1" >&2; exit 1; }
}
require_failure() {
  if grep -q ' 0 failed' "$WORK/log" || ! grep -Fq "$2" "$WORK/log"; then
	cat "$WORK/log" >&2; echo "FAIL: $1" >&2; exit 1
  fi
}

build_case '/processorParam:DirtMaps=skeeter_hull_texture_base.tga,Models/hull_dirt.tga|skeeter_door_texture_base.tga,Models/door_dirt.tga'
require_success 'per-texture build'
for association in 'skeeter_hull_texture_base.tga: Models/hull_dirt.tga' 'skeeter_door_texture_base.tga: Models/door_dirt.tga'; do
  grep -Fq "Dirt map for $association" "$WORK/log" || { cat "$WORK/log" >&2; echo "FAIL: missing association $association" >&2; exit 1; }
done
[ "$(grep -c 'Dirt map for ' "$WORK/log")" -eq 2 ] || { echo 'FAIL: unexpected material received a dirt map' >&2; exit 1; }
for name in hull_dirt door_dirt; do
  texture="$WORK/out1/Models/${name}_0.xnb"
  [ -s "$texture" ] || { echo "FAIL: missing $name texture" >&2; exit 1; }
  # Color format stores RGBA bytes; premultiplication would change 200,100,50 to 100,50,25.
  LC_ALL=C grep -aFq "$(printf '\310\144\062\200\310\144\062\200')" "$texture" || { echo "FAIL: $name did not retain straight RGBA" >&2; exit 1; }
done
model="$WORK/out1/Models/skimmerNew.xnb"
grep -aFq 'hull_dirt_0' "$model" && grep -aFq 'door_dirt_0' "$model" || { echo 'FAIL: model lacks dirt texture references' >&2; exit 1; }

build_case '/processorParam:DirtMap=Models/hull_dirt.tga'
require_success 'legacy shared map'
grep -aFq 'hull_dirt_0' "$WORK/out2/Models/skimmerNew.xnb" || { echo 'FAIL: shared dirt texture not referenced' >&2; exit 1; }

build_case '/processorParam:DirtMaps=typo.tga,Models/hull_dirt.tga'
require_failure 'unmatched base texture' 'DirtMaps base texture was not used by the model: typo.tga'
build_case '/processorParam:DirtMaps=skeeter_hull_texture_base.tga,Models/missing.tga'
require_failure 'missing dirt texture' 'DirtMaps file not found: Models/missing.tga'
build_case '/processorParam:DirtMaps=skeeter_hull_texture_base.tga,Models/hull_dirt.tga|skeeter_hull_texture_base.tga,Models/door_dirt.tga'
require_failure 'duplicate base texture' 'Duplicate DirtMaps base texture:'
build_case '/processorParam:DirtMaps=malformed'
require_failure 'malformed mapping' 'DirtMaps entries must be'
build_case '/processorParam:DirtMap=Models/hull_dirt.tga
/processorParam:DirtMaps=skeeter_hull_texture_base.tga,Models/hull_dirt.tga'
require_failure 'conflicting modes' 'DirtMap and DirtMaps cannot both be set.'

# MGCB drops parameters with extra = or : before the processor sees them. Verify the selected
# asset builder rejects those spellings instead of reporting a successful, clean model.
fake="$WORK/fake"
mkdir -p "$fake/tools/build" "$fake/assets/Content/Models"
cp tools/build/_build-selected-assets.sh tools/build/env.sh "$fake/tools/build/"
cp tools/ModelPipeline/test/cart_test.fbx "$fake/assets/Content/Models/cart.fbx"
printf 'Models/cart.fbx\n' > "$fake/filter"
for invalid in '/processorParam:DirtMaps=base.tga=Models/dirt.tga' '/processorParam:DirtMaps=base.tga:Models/dirt.tga' '/processorParam:DirtMaps=base.tga,Models/dirt.tga
/processorParam:DirtMaps=other.tga,Models/other.tga'; do
  {
    printf '#begin Models/cart.fbx\n/importer:FbxImporter\n/processor:AnimatedVehicleProcessor\n'
    printf '%s\n/build:Models/cart.fbx\n' "$invalid"
  } > "$fake/assets/Content/Content.mgcb"
  if sh "$fake/tools/build/_build-selected-assets.sh" --platform GL --models-only --stage "$fake/out" --filter "$fake/filter" > "$WORK/log" 2>&1; then
    echo 'FAIL: selected asset builder accepted invalid DirtMaps syntax' >&2; exit 1
  fi
  grep -Fq 'FATAL: DirtMaps must appear once' "$WORK/log" || { cat "$WORK/log" >&2; echo 'FAIL: wrong builder error' >&2; exit 1; }
done
echo "Per-texture dirt-map tests passed ($PLATFORM)."
