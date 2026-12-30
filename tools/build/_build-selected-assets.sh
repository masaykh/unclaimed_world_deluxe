#!/bin/sh
# Shared MGCB builder for 38-build-models.sh and 38-build-sounds.sh.
set -e
. "$(dirname "$0")/env.sh"
cd "$UW_REPO"

PLATFORM=GL
DEST=
MODE=content
KIND=all
ALLOW_EMPTY=0
FILTER=
while [ "$#" -gt 0 ]; do
  case "$1" in
	--platform) [ "$#" -ge 2 ] || { echo 'FATAL: --platform needs GL or DX' >&2; exit 1; }; PLATFORM=$2; shift 2 ;;
	--content|--stage)
	  [ "$#" -ge 2 ] && [ -z "$DEST" ] || { echo 'FATAL: specify one destination' >&2; exit 1; }
	  [ "$1" = --stage ] && MODE=stage
	  DEST=$2; shift 2 ;;
	--models-only) KIND=models; shift ;;
	--sounds-only) KIND=sounds; shift ;;
	--allow-empty) ALLOW_EMPTY=1; shift ;;
	--filter) [ "$#" -ge 2 ] && [ -n "$2" ] && [ -z "$FILTER" ] || { echo 'FATAL: --filter needs one file' >&2; exit 1; }; FILTER=$2; shift 2 ;;
	*) echo "FATAL: unknown option $1" >&2; exit 1 ;;
  esac
done
case "$PLATFORM" in
  GL) MG_PLATFORM=DesktopGL; DEFAULT_DEST=artifacts/bin/UnclaimedWorld/debug_gl/Content ;;
  DX) [ -n "$UW_WINDOWS" ] || { echo 'FATAL: the DX build requires Windows' >&2; exit 1; }
	  MG_PLATFORM=Windows; DEFAULT_DEST=artifacts/bin/UnclaimedWorld/debug_dx/Content ;;
  *) echo "FATAL: platform must be GL or DX, not $PLATFORM" >&2; exit 1 ;;
esac
DEST=${DEST:-$DEFAULT_DEST}
case "$DEST" in /*|?:*) ;; *) DEST="$UW_REPO/$DEST" ;; esac
if [ "$MODE" = content ] && [ ! -d "$DEST" ]; then
  echo "FATAL: $DEST does not exist; populate the working game's Content first, or use --stage DIR" >&2
  exit 1
fi

SOURCE="$UW_REPO/assets/Content"
[ -z "$FILTER" ] || [ -f "$FILTER" ] || { echo "FATAL: missing filter $FILTER" >&2; exit 1; }
# Use a unique response file in the source root: MGCB resolves source paths relative to it.
WORK=$(mktemp -d "${TMPDIR:-/tmp}/uw-new-assets.XXXXXXXX")
RESPONSE=$(mktemp "$SOURCE/.new-assets.XXXXXXXX") || { rmdir "$WORK"; exit 1; }
trap 'rm -f "$RESPONSE"; rm -rf "$WORK"' EXIT
trap 'exit 1' HUP INT TERM

# Filters contain literal source paths, one per line. Without one, select every entry of
# this category from the content project. Do not silently skip old or unbuildable entries.
if [ -n "$FILTER" ]; then
  awk '{ sub(/\r$/, ""); if ($0 !~ /^[[:space:]]*(#|$)/) print }' "$FILTER" > "$WORK/candidates"
else
  awk -v kind="$KIND" '
	function emit() {
	  if ((kind == "models" && tolower(path) ~ /\.fbx$/) ||
		  (kind == "sounds" && tolower(path) ~ /\.(wav|mp3)$/ && processor == "SoundEffectProcessor")) print path
	}
	{ sub(/\r$/, "") }
	/^#begin / { emit(); path=substr($0, 8); processor=""; next }
	/^\/processor:/ { processor=substr($0, 12) }
	END { emit() }
  ' "$SOURCE/Content.mgcb" > "$WORK/candidates"
fi
awk -v kind="$KIND" '
  {
	path=$0
	if (path ~ /^\// || path ~ /(^|\/)\.\.?(\/|$)/ || path ~ /\/\// || path ~ /[;\\[:cntrl:]]/ || path ~ /[[:space:]]$/) {
	  print "FATAL: invalid asset path: " path > "/dev/stderr"; exit 1
	}
	if (seen[path]++) { print "FATAL: duplicate asset: " path > "/dev/stderr"; exit 1 }
	if ((kind == "models" && tolower(path) !~ /\.fbx$/) || (kind == "sounds" && tolower(path) !~ /\.(wav|mp3)$/)) {
	  print "FATAL: asset has wrong type for " kind ": " path > "/dev/stderr"; exit 1
	}
	print path
  }
' "$WORK/candidates" > "$WORK/list"
if [ ! -s "$WORK/list" ]; then
  [ "$ALLOW_EMPTY" = 1 ] || { echo "FATAL: no $KIND selected" >&2; exit 1; }
  echo "==> no $KIND selected"
  exit 0
fi

while IFS= read -r asset; do
  [ -f "$SOURCE/$asset" ] || { echo "FATAL: missing source $SOURCE/$asset" >&2; exit 1; }
  if [ "$asset" = Models/skimmerNew.fbx ] && [ ! -f "$SOURCE/Models/skimmerNewanimation.xml" ]; then
	echo 'FATAL: missing Models/skimmerNewanimation.xml' >&2; exit 1
  fi
  awk -v asset="$asset" -v kind="$KIND" -v output="$WORK/outputs" '
	{ sub(/\r$/, "") }
	/^#begin / {
	  if (inentry) inentry=0
	  if ($0 == "#begin " asset) { count++; inentry=1 }
	}
	inentry {
	  print
	  if ($0 == "/processor:SoundEffectProcessor") soundprocessor++
	  # MGCB silently ignores processor parameters containing extra = or : characters.
	  if ($0 ~ /^\/processorParam:DirtMaps[=:]/) {
		dirtmaps++; value=substr($0, length("/processorParam:DirtMaps=") + 1)
		if (value ~ /[=:]/) badDirtMaps=1
	  }
	  if (index($0, "/build:") == 1) {
		build=substr($0, 8); n=split(build, parts, ";")
		if (n > 2 || parts[1] != asset || (n == 2 && parts[2] == "")) bad=1
		target=(n == 2 ? parts[2] : parts[1]); builds++
	  }
	}
	END {
	  if (badDirtMaps || dirtmaps > 1) {
		print "FATAL: DirtMaps must appear once and use filename,path pairs separated by | (no extra = or :): " asset > "/dev/stderr"; exit 1
	  }
	  if (count != 1 || builds != 1 || bad || (kind == "sounds" && soundprocessor != 1) || target ~ /^\// || target ~ /(^|\/)\.\.?(\/|$)/ || target ~ /\/\// || target ~ /[;\\[:cntrl:]]/ || target ~ /[[:space:]]$/ || target !~ /\.[^.\/]+$/) {
		print "FATAL: invalid or non-unique Content.mgcb entry for " asset > "/dev/stderr"; exit 1
	  }
	  sub(/\.[^.\/]+$/, ".xnb", target); print target >> output
	}
  ' "$SOURCE/Content.mgcb" >> "$WORK/entries"
done < "$WORK/list"
if [ -n "$(sort "$WORK/outputs" | uniq -d)" ]; then
  echo 'FATAL: multiple selected assets resolve to the same XNB output' >&2; exit 1
fi

MG_VERSION=$(sed -n 's:.*<MonoGameVersion>\([^<]*\)</MonoGameVersion>.*:\1:p' Directory.Packages.props | head -1)
[ -n "$MG_VERSION" ] || { echo 'FATAL: MonoGameVersion not found' >&2; exit 1; }
MGCB_DIR="$UW_REPO/artifacts/tools/mgcb-$MG_VERSION"
MGCB="$MGCB_DIR/mgcb$UW_EXE"
if [ ! -f "$MGCB" ] && [ -d "$MGCB_DIR" ]; then
  HOST=$(uname -sm | tr ' /' '--')
  MGCB_DIR="$UW_REPO/artifacts/tools/mgcb-$MG_VERSION-$HOST"
  MGCB="$MGCB_DIR/mgcb$UW_EXE"
fi
if [ ! -f "$MGCB" ]; then
  [ ! -d "$MGCB_DIR" ] || { echo "FATAL: $MGCB missing; repair the existing tool installation" >&2; exit 1; }
  echo "==> installing dotnet-mgcb $MG_VERSION"
  "$DOTNET" tool install dotnet-mgcb --version "$MG_VERSION" --tool-path "$MGCB_DIR"
fi
"$DOTNET" build tools/ModelPipeline/ModelPipeline.csproj -c Release -v q --nologo
PIPELINE="$UW_REPO/artifacts/bin/ModelPipeline/release/UwModelPipeline.dll"
[ -f "$PIPELINE" ] || { echo "FATAL: missing $PIPELINE" >&2; exit 1; }
# Visual Studio's embedded Git sh has no cygpath, but its pwd -W converts an existing directory.
winpath() {
  if [ -z "$UW_WINDOWS" ]; then printf '%s\n' "$1"; return; fi
  if command -v cygpath >/dev/null 2>&1; then cygpath -m "$1"; return; fi
  parent=$(CDPATH= cd -- "$(dirname -- "$1")" && pwd -W) || {
    echo "FATAL: cannot convert path for Windows: $1 (install cygpath or use Git Bash)" >&2; return 1;
  }
  printf '%s/%s\n' "$parent" "$(basename -- "$1")"
}
OUTPUT_PATH=$(winpath "$WORK/bin")
INTERMEDIATE_PATH=$(winpath "$WORK/obj")
PIPELINE_PATH=$(winpath "$PIPELINE")
RESPONSE_PATH=$(winpath "$RESPONSE")
{
  echo "/platform:$MG_PLATFORM"
  echo '/profile:HiDef'
  echo '/compress:True'
  echo "/outputDir:$OUTPUT_PATH"
  echo "/intermediateDir:$INTERMEDIATE_PATH"
  echo "/reference:$PIPELINE_PATH"
  cat "$WORK/entries"
} > "$RESPONSE"
echo "==> building selected assets for $PLATFORM"
# MSYS must not rewrite MGCB's /@: argument as a Unix path list.
export MSYS2_ARG_CONV_EXCL='*'
if ( cd "$SOURCE" && "$MGCB" "/@:$RESPONSE_PATH" ) > "$WORK/mgcb.log" 2>&1; then
  cat "$WORK/mgcb.log"
else
  cat "$WORK/mgcb.log" >&2
  echo 'FATAL: MGCB failed' >&2; exit 1
fi
grep -q ' 0 failed' "$WORK/mgcb.log" || { echo 'FATAL: MGCB did not report a successful build' >&2; exit 1; }
while IFS= read -r output; do
  [ -f "$WORK/bin/$output" ] || { echo "FATAL: missing output $output" >&2; exit 1; }
done < "$WORK/outputs"
if [ "$MODE" = content ] && [ -f "$WORK/bin/landscapeSquare_0.xnb" ] && [ ! -f "$DEST/landscapeSquare_0.xnb" ]; then
  echo "FATAL: required shared game asset $DEST/landscapeSquare_0.xnb is missing" >&2; exit 1
fi
mkdir -p "$DEST"
# Preserve the game's shared environment map when copying to an existing content directory.
find "$WORK/bin" -type f -name '*.xnb' -print | while IFS= read -r file; do
  rel=${file#"$WORK/bin/"}
  if [ "$MODE" = content ] && [ "$rel" = landscapeSquare_0.xnb ]; then continue; fi
  mkdir -p "$DEST/$(dirname "$rel")"
  cp "$file" "$DEST/$rel"
  echo "    $rel -> $DEST/$rel"
done
