#!/bin/sh
# Reports reads of client properties from SimSide, using the game's actual GL compilation.
# While the refactor is in progress these are warnings. Once it is complete, add --strict to
# the CI invocation; it turns SIMCLIENT001 into a build error without suppressing build failures.
#
#   sh tools/build/90-verify-sim-client-boundary.sh [--strict]
set -e
. "$(dirname "$0")/env.sh"
cd "$UW_REPO"

case "${1:-}" in
  '') strict=false ;;
  --strict) strict=true ;;
  *) echo "usage: $0 [--strict]" >&2; exit 2 ;;
esac
[ "$#" -le 1 ] || { echo "usage: $0 [--strict]" >&2; exit 2; }

echo "==> testing the sim/client boundary analyzer"
"$DOTNET" run --project tools/SimClientBoundary.Tests/SimClientBoundary.Tests.csproj -c Release

echo "==> checking client property reads in SimSide ($([ "$strict" = true ] && echo error || echo warning) mode)"
analyzer="$UW_REPO/artifacts/bin/SimClientBoundary/release/SimClientBoundary.dll"
targets="$UW_REPO/tools/SimClientBoundary/SimClientBoundary.targets"
[ -f "$analyzer" ] || { echo "FATAL: analyzer not found: $analyzer" >&2; exit 2; }

# Rebuild ensures the analyzer runs on every invocation, not only after a source file changes.
# Keep the project's warnings-as-errors policy, except for this diagnostic during the refactor.
if [ "$strict" = true ]; then
  severity='-p:WarningsAsErrors=SIMCLIENT001'
else
  severity='-p:WarningsNotAsErrors=SIMCLIENT001'
fi
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
if "$DOTNET" build base_game/UnclaimedWorld/UnclaimedWorld.csproj -c Release -p:UwPlatform=GL \
  -t:Rebuild "$severity" "-p:CustomAfterMicrosoftCommonTargets=$targets" \
  "-p:SimClientAnalyzerPath=$analyzer" > "$WORK/build.log" 2>&1; then
  status=0
else
  status=$?
fi
cat "$WORK/build.log"
if [ "$strict" = false ] && grep -q 'warning SIMCLIENT001:' "$WORK/build.log"; then
  if [ "${GITHUB_ACTIONS:-}" = true ]; then
    echo '::warning::SimSide reads client properties; see SIMCLIENT001 diagnostics in the build log.'
  else
    echo 'WARNING: SimSide reads client properties; see SIMCLIENT001 diagnostics above.'
  fi
fi
exit "$status"
