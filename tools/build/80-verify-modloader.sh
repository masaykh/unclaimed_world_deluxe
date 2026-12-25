#!/bin/sh
# Verifies the Harmony mod loader end to end, with no game launch.
#
# Builds samples/FasterCharcoalMod against the published game DLLs - the same reference layout a
# third-party modder uses - drops it into a throwaway installation's user/Mods, runs the game's
# own data loader headlessly through tools/DataExport, and asserts the patch actually changed the
# data the game would run with.
#
# Eighteen cases, and most of them are failure behaviour, because a modding framework is judged on
# that more than on its happy path:
#
#   1. the mod loads and its patch takes effect
#   2. -nomods suppresses it completely
#   3. a corrupt DLL is skipped, is named in the report, and does NOT stop later mods
#   4. a stray 0Harmony.dll in user/Mods is refused with an actionable message
#   5. user/ModSettings.xml is read, and a switch in it changes the tables that get built
#   6. a malformed ModSettings.xml is reported and ignored rather than stopping the game
#   7. the removed peat charcoal item and its recipe are gone from every configuration
#   9. the peat-fuelled build variants are cloned from the studio's recipes, and switchable
#  10. a fishing net can be made from vines; plant fibre string is made from vines and canes, and is a tool
#      wherever rawhide string is, less productively
#  11. the five per-request mods register their switches, and the diet one changes the tables
#  12. disassembly recipes are generated from the production recipes, linked, and switchable
#  13. a seeded random stream resumes where it left off - the save/load assumption
#  14. every dangerous-fauna species exists, and a multiplier reaches only its own species
#  15. fish traps get a stock only when the fish stock mod is on
#  16. preserved food and alcohol get the balanced diet mod's profiles, and still validate
#  17. every wood the regrowth mod slows is a real resource, and its curve is smooth
#  18. exposed food is classified for the pest mod as meant, and its bonus is bounded
#  19. a reserve is kept in the expedition's saved fields, its command survives a replay, and a mealtime keeps it
#  20. the safe sleep mod counts swarmer and whipjaw nests as dangerous, and quadite nests not
#  21. the swarmer becomes human prey only with the hunting mod's switch on
#  22. a save's type names resolve whatever assembly version they carry
#  23. tool care protects weapons and items above the survival tier, and not cheap tools
#  24. the household cooking planner finds real meal recipes, in a fixed order
#  29. a raiding predator targets only buildings it has seen and not forgotten
#  30. a dog drops vermin for a real threat only with the self-preservation switch on
#  31. a trade run's sale is paid on loading, for what is aboard, with the trade mod's switch on
#  32. a save with a delivered dog loads headlessly (only when UW_DOG_SAVE names one)
#  32b. a save with colonists jammed at a creek runs a minute headlessly and they walk on, and
#      collisions still keep colonists apart at 30 to 144 updates a second (only when UW_STUCK_SAVE
#      names a save)
#  32d. the same save reaches the same state, to the bit, at 30, 60, 120 and 144 frames a second
#      with the fixed simulation step on, and at four times speed or with pauses in between; with it
#      off it does not; a frame never runs more than 8 steps (only when UW_STUCK_SAVE names a save)
#  32e. SCOUT and EXAMINE end: each zone is swept once for its order, across interruptions and a second
#      colonist, an unreachable point is dropped, the order ends, and a save written mid-sweep resumes
#      it (only when UW_STUCK_SAVE names a save)
#  33. a Map Editor terrain height edit away from the map's corner completes, and keeps the coast
#  40. hide gear, backpack and cart capacity, weapons at hand, and the fighter kit - only when switched on
#  41. the woodpile keeps the firewood it dried
#  42. weather: seasons follow their names, a subtropical year, spoilage follows the air; rain and wind;
#      a cold, wet night out costs comfort and may bring a cold; rain sets drying back, wind speeds it
#  43. emergency eating: raw food when starving, its comfort cost and a bad stomach
#  44. interface: a resize edge left onto a higher sibling gives the cursor back; SELECT MODS' switch
#      sits left of its bar, and MOD OPTIONS is built by OPTIONS' own rows
#
# What this pins down: that HarmonyLib patches work at all on .NET 8, that the loader finds and
# applies mods, that the documented .csproj reference layout still compiles, and that one bad mod
# cannot take out a player's session.
#
# RUN IT LOCALLY, NOT IN CI, and for the same structural reason as tools/build/70-make-release.sh:
# it needs the game's compiled Content/. Every case builds a throwaway installation, and the data
# loader resolves content paths against it - with no Content/ the tables do not load and there is
# nothing to assert about. A runner has no copy of the game. publish.yml checks what it can from
# source alone (every feature combination, base_game with mods/ deleted, the documents); this is
# the half that needs your install.
#
#   sh tools/build/80-verify-modloader.sh        # nothing to set up first
set -e
. "$(dirname "$0")/env.sh"
cd "$UW_REPO"

# Said here rather than discovered forty lines in as "cp: cannot stat".
[ -d "$UW_STEAM/Content" ] || {
  echo "FATAL: no Content/ under UW_STEAM=$UW_STEAM" >&2
  echo "       This runs against YOUR copy of the game's compiled content - see license.md." >&2
  echo "       export UW_STEAM=\"/path/to/Unclaimed World\"" >&2
  exit 2
}

STOCK=0.033333335
PATCHED=0.016666668
WORK="${TMPDIR:-/tmp}/uw-modloader-verify"
FAILURES=0

say()  { printf '%s\n' "$*"; }
fail() { printf '  FAIL  %s\n' "$*"; FAILURES=$((FAILURES + 1)); }
pass() { printf '  ok    %s\n' "$*"; }

# makeCharcoal's DaysNeeded, read out of the exported table.
charcoal_days() {
  perl -0777 -ne '
    if (m{(<ProcessType>(?:(?!</ProcessType>).)*?<KeyName>makeCharcoal</KeyName>(?:(?!</ProcessType>).)*?</ProcessType>)}s) {
      my $b = $1; my ($d) = $b =~ m{<DaysNeeded>([^<]+)</DaysNeeded>}; print $d;
    }' "$1/data/BaseData/processTypes.xml"
}

say "==> building the game, the export tool and the example mod"
"$DOTNET" publish base_game/UnclaimedWorld/UnclaimedWorld.csproj -c Release -p:UwPlatform=DX -v q --nologo
"$DOTNET" build tools/DataExport/DataExport.csproj -c Release -v q --nologo
# Built against the PUBLISHED DLLs on purpose - a ProjectReference would keep compiling even if
# the layout a modder has to use broke.
"$DOTNET" build samples/FasterCharcoalMod/FasterCharcoalMod.csproj -c Release -v q --nologo

EXPORT="$UW_REPO/$(find artifacts/bin/DataExport -name 'dataexport.exe' -path '*release*' | head -1)"
MOD="$UW_REPO/$(find artifacts/bin/FasterCharcoalMod -name 'FasterCharcoalMod.dll' | head -1)"
HARMONY="$UW_REPO/artifacts/publish/UnclaimedWorld/release_dx/0Harmony.dll"
GAMEDLL="$UW_REPO/artifacts/publish/UnclaimedWorld/release_dx/UnclaimedWorld.dll"
[ -f "$EXPORT" ]  || { echo "FATAL: dataexport.exe not found" >&2; exit 1; }
[ -f "$MOD" ]     || { echo "FATAL: FasterCharcoalMod.dll not found" >&2; exit 1; }
[ -f "$HARMONY" ] || { echo "FATAL: 0Harmony.dll is not in the publish output - is Lib.Harmony still referenced?" >&2; exit 1; }
[ -f "$GAMEDLL" ] || { echo "FATAL: UnclaimedWorld.dll not found in the publish output" >&2; exit 1; }

# The example mod must not carry its own Harmony; that is the packaging rule the loader enforces.
if [ -f "$(dirname "$MOD")/0Harmony.dll" ]; then
  fail "the example mod's output contains 0Harmony.dll; references must be Private=false"
fi

# A throwaway installation, assembled the same way tools/build/70-make-release.sh assembles a
# release: data/ from this repository - scenarios/ IS data/Maps and translations/ IS
# data/BaseData/Strings - and Content/ from your own copy of the game, which is the one part
# nobody can put in a repository.
#
# Built from the sources rather than copied out of game/ on purpose: game/ is a deployed
# installation that something else has to create first, and a check with a setup step ahead of it
# is a check people skip. This needs only UW_STEAM, which env.sh finds by itself.
#
# Content/ cannot be left out: the data loader resolves content paths against the installation,
# and without it the tables do not load and there is nothing to assert about.
#
# It is hard-linked, not copied, where the filesystem allows: 45 installs of a 317 MB Content/
# are ~19 GB, and a full copy filled the disk at case 11. Nothing here writes into Content/, and
# removing a link never touches the game's file. Across volumes it falls back to a copy.
new_install() {
  d="$WORK/$1"; rm -rf "$d"; mkdir -p "$d/user/Mods" "$d/data/Maps" "$d/data/BaseData/Strings"
  cp -rp scenarios/. "$d/data/Maps/"
  cp -p  translations/*.xml "$d/data/BaseData/Strings/"
  cp -rpl "$UW_STEAM/Content" "$d/Content" 2>/dev/null \
    || { rm -rf "$d/Content"; cp -rp "$UW_STEAM/Content" "$d/Content"; }
  printf '%s' "$d"
}

# Whether a process key is present in the exported table. The mod settings decide this, so it is
# the whole observable difference between a switch being on and off.
has_process() {
  grep -q "<KeyName>$2</KeyName>" "$1/data/BaseData/processTypes.xml"
}

# A recipe's DaysNeeded, read out of the exported table.
days_needed() {
  UW_KEY="$2" perl -0777 -ne '
    my $key = $ENV{UW_KEY};
    if (m{(<ProcessType>(?:(?!</ProcessType>).)*?<KeyName>\Q$key\E</KeyName>(?:(?!</ProcessType>).)*?</ProcessType>)}s) {
      my ($d) = $1 =~ m{<DaysNeeded>([0-9.eE+-]+)</DaysNeeded>}s;
      print $d if defined $d;
    }' "$1/data/BaseData/processTypes.xml"
}

# What one recipe consumes of one item, read out of the exported table. Two arguments beyond the
# install: the recipe key and the item key.
input_amount() {
  UW_KEY="$2" UW_ITEM="$3" perl -0777 -ne '
    my ($key, $item) = ($ENV{UW_KEY}, $ENV{UW_ITEM});
    if (m{(<ProcessType>(?:(?!</ProcessType>).)*?<KeyName>\Q$key\E</KeyName>(?:(?!</ProcessType>).)*?</ProcessType>)}s) {
      my $b = $1;
      my ($n) = $b =~ m{<Entity>\Q$item\E</Entity>.*?<NoOfItems>(\d+)</NoOfItems>}s;
      print $n if defined $n;
    }' "$1/data/BaseData/processTypes.xml"
}

# The dry peat a batch of charcoal costs, read out of the exported table. Pinned because it is a
# balance number somebody asked for by name: 2 rather than 1, since a peat bank does not run out
# the way a forest does.
peat_per_charcoal() {
  perl -0777 -ne '
    if (m{(<ProcessType>(?:(?!</ProcessType>).)*?<KeyName>makeCharcoalFromPeat</KeyName>(?:(?!</ProcessType>).)*?</ProcessType>)}s) {
      my $b = $1; my ($n) = $b =~ m{<Entity>item:dryPeat</Entity>.*?<NoOfItems>(\d+)</NoOfItems>}s; print $n;
    }' "$1/data/BaseData/processTypes.xml"
}
# Whether a string literal is present in a compiled assembly.
#
# entityTypes.xml is one of the 13 tables that do NOT export (see docs/modding.md), so an item cannot be
# asserted absent from an export - the file is not there, and a grep against a missing file
# "passes" while proving nothing. The assembly is where the item WOULD be if it still existed: a
# C# string literal lands in the #US heap as UTF-16, so the check is for the literal encoded that
# way. This is the difference between testing that something is gone and testing that a file we
# never wrote does not mention it.
assembly_has_literal() {
  perl -e '
    my ($file, $needle) = @ARGV;
    open my $fh, "<:raw", $file or die "cannot open $file: $!";
    local $/; my $bytes = <$fh>;
    my $utf16 = join("", map { $_ . chr(0) } split //, $needle);
    exit(index($bytes, $utf16) >= 0 ? 0 : 1);
  ' "$1" "$2"
}

write_setting() {
  mkdir -p "$1/user"
  cat > "$1/user/ModSettings.xml" <<XML
<?xml version="1.0" encoding="utf-8"?>
<ModSettings>
  <Setting id="$2" value="$3" />
  <Setting id="somemod.notInstalled" value="keepme" />
</ModSettings>
XML
}

rm -rf "$WORK"; mkdir -p "$WORK"

# ---------------------------------------------------------------- 1. the patch takes effect
say "==> 1. mod loads and patches"
d=$(new_install case1); cp -p "$MOD" "$d/user/Mods/"
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
echo "$out" | grep -q 'Loaded mod: FasterCharcoalMod' \
  && pass "loader reported the mod" || fail "loader did not report the mod: $(echo "$out" | grep -i mod)"
got=$(charcoal_days "$d")
[ "$got" = "$PATCHED" ] && pass "makeCharcoal DaysNeeded $STOCK -> $got" \
  || fail "expected DaysNeeded $PATCHED, got '$got' (patch did not apply)"

# ---------------------------------------------------------------- 2. -nomods suppresses it
say "==> 2. -nomods suppresses mods"
d=$(new_install case2); cp -p "$MOD" "$d/user/Mods/"
out=$( cd "$d" && "$EXPORT" . --nomods 2>&1 ) || true
echo "$out" | grep -q 'Loaded mod:' && fail "a mod loaded despite --nomods" || pass "no mod loaded"
got=$(charcoal_days "$d")
[ "$got" = "$STOCK" ] && pass "makeCharcoal DaysNeeded is stock ($got)" \
  || fail "expected stock $STOCK, got '$got'"

# ---------------------------------------------------------------- 3. a broken mod is survivable
say "==> 3. a corrupt mod is skipped and does not stop the others"
d=$(new_install case3); cp -p "$MOD" "$d/user/Mods/"
# Named to sort BEFORE the good mod, so this also proves the scan continues past a failure.
printf 'this is not a valid assembly' > "$d/user/Mods/AAABrokenMod.dll"
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero on a broken mod"; }
echo "$out" | grep -q 'AAABrokenMod.dll' \
  && pass "the failing mod is named in the report" || fail "the report does not name the failing mod"
echo "$out" | grep -q 'Loaded mod: FasterCharcoalMod' \
  && pass "the later mod still loaded" || fail "a broken mod stopped the scan"
got=$(charcoal_days "$d")
[ "$got" = "$PATCHED" ] && pass "the good mod's patch still applied" \
  || fail "expected $PATCHED, got '$got'"

# ---------------------------------------------------------------- 4. stray Harmony is refused
say "==> 4. a stray 0Harmony.dll in user/Mods is refused"
d=$(new_install case4); cp -p "$MOD" "$d/user/Mods/"; cp -p "$HARMONY" "$d/user/Mods/"
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || true
echo "$out" | grep -q 'Skipped 0Harmony.dll' \
  && pass "refused with an actionable message" || fail "0Harmony.dll in user/Mods was not refused"
got=$(charcoal_days "$d")
[ "$got" = "$PATCHED" ] && pass "the real mod still loaded" || fail "expected $PATCHED, got '$got'"

# ------------------------------------------------- 5. a switch in ModSettings.xml is honoured
#
# The point of the config store, in one assertion: a value in a file in the game folder decides
# what is in the data tables. Both directions are checked, because "the switch did nothing" and
# "the switch is stuck off" look identical if you only test one of them.
say "==> 5. user/ModSettings.xml decides what is built"
d=$(new_install case5)
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
has_process "$d" makeCharcoalFromPeat   && pass "default: the peat recipe is in the tables"   || fail "default: makeCharcoalFromPeat is missing with no settings file"
got=$(peat_per_charcoal "$d")
[ "$got" = "2" ] && pass "makeCharcoalFromPeat costs 2 dry peat"   || fail "expected 2 dry peat per charcoal, got '$got'"


d=$(new_install case5b); write_setting "$d" peat.charcoalFromPeat false
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
echo "$out" | grep -q 'peat.charcoalFromPeat = false'   && pass "the setting is read and reported"   || fail "dataexport did not report the setting: $(echo "$out" | grep -i setting)"
has_process "$d" makeCharcoalFromPeat   && fail "the recipe is still in the tables with the switch off"   || pass "switch off: the peat recipe is gone from the tables"
has_process "$d" makeCharcoal   && pass "switch off: the stock charcoal recipe is untouched"   || fail "switch off: the STOCK recipe disappeared too"

# The Unhidden Mod was split (Kastuk, 2026-10-11) and its settings renamed. A file written before
# names them by the old ids, and the player's choice must survive the rename
# (ModSettings.LegacyIds).
d=$(new_install case5c); write_setting "$d" unhidden.charcoalFromPeat false
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
echo "$out" | grep -q 'peat.charcoalFromPeat = false'   && pass "an old file's unhidden.charcoalFromPeat is read as peat.charcoalFromPeat"   || fail "the old id was not carried over: $(echo "$out" | grep -i setting)"
has_process "$d" makeCharcoalFromPeat   && fail "the old id's choice was lost: the recipe is back"   || pass "  and still keeps the peat recipe out"

# The Unhidden Mod switched off in SELECT MODS: every mod it became is off.
d=$(new_install case5d); mkdir -p "$d/user"
printf '<ModSettings>\n  <DisabledMod id="unhidden" />\n</ModSettings>\n' > "$d/user/ModSettings.xml"
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
if has_process "$d" makeCharcoalFromPeat || has_process "$d" makeFishingNetFromPlantFibreString; then
  fail "an old file's switched-off Unhidden Mod left its recipes in"
else
  pass "an old file's switched-off Unhidden Mod switches off the peat and rawhide string mods"
fi

# ------------------------------------------------- 6. a bad settings file is survivable
#
# This file is the one thing in an installation a player edits by hand, so a stray character in it
# has to cost them their settings and not their game.
say "==> 6. a malformed ModSettings.xml is ignored, not fatal"
d=$(new_install case6); mkdir -p "$d/user"
printf '<ModSettings><Setting id="peat.charcoalFromPeat" value="false"' > "$d/user/ModSettings.xml"
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "a malformed settings file stopped the data load"; }
echo "$out" | grep -qi 'ModSettings.xml could not be read'   && pass "reported, and named the file" || fail "the malformed file was not reported"
has_process "$d" makeCharcoalFromPeat   && pass "fell back to the defaults" || fail "a malformed file was partly applied"

# ------------------------------------------------- 7. the peat charcoal item is gone for good
#
# The mod used to add item:peatCharcoal and makePeatCharcoal - a new EntityType key, which a save
# names and a build without the mod cannot resolve. Removing it is only done if it is gone from
# every configuration, so this asserts absence rather than trusting the edit.
say "==> 7. item:peatCharcoal and makePeatCharcoal are gone"
d=$(new_install case7)
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
has_process "$d" makePeatCharcoal   && fail "makePeatCharcoal is still in the tables" || pass "makePeatCharcoal is gone from the tables"
# Sanity check on the check itself: a key that IS there must be found, or the two assertions below
# prove nothing at all.
assembly_has_literal "$GAMEDLL" "item:charcoal"   && pass "the literal search works (item:charcoal found)"   || fail "the literal search found nothing at all - the assertions below are meaningless"
assembly_has_literal "$GAMEDLL" "item:peatCharcoal"   && fail "item:peatCharcoal is still compiled in" || pass "item:peatCharcoal is gone from the assembly"
assembly_has_literal "$GAMEDLL" "makePeatCharcoal"   && fail "makePeatCharcoal is still compiled in" || pass "makePeatCharcoal is gone from the assembly"

# ------------------------------------------------- 9. peat-fuelled builds
#
# Three recipes CLONED from the studio's, with dry peat in the fuel slot. Cloning is the point:
# the tools, skill, work time and animations have to be the studio's current ones, so the checks
# below compare the variant against the original rather than against numbers written down here.
say "==> 9. the peat build variants are clones of the stock recipes, and switchable"
d=$(new_install case9)
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
for r in constructCampfire constructImprovisedKitchen constructMudbrickKitchen; do
  has_process "$d" "${r}WithPeat" \
    && pass "${r}WithPeat is in the tables" || fail "${r}WithPeat is missing"
  peat=$(input_amount "$d" "${r}WithPeat" item:dryPeat)
  wood=$(input_amount "$d" "$r" item:firewood)
  [ -n "$wood" ] && [ "$peat" = "$wood" ] \
    && pass "  it wants $peat dry peat where the original wants $wood firewood" \
    || fail "  peat '$peat' does not match the stock firewood amount '$wood'"
  # The fuel is the ONLY thing that changed: a stock input that is not firewood must survive.
  input_amount "$d" "${r}WithPeat" item:firewood | grep -q . \
    && fail "  the variant still names firewood" || pass "  and no firewood is left in it"
done
# The rest of the recipe came along: a clone that dropped the non-fuel inputs would still pass
# every check above, and would build a campfire out of nothing but a peat.
stones=$(input_amount "$d" constructCampfireWithPeat item:stones)
[ "$stones" = "$(input_amount "$d" constructCampfire item:stones)" ] && [ -n "$stones" ]   && pass "the variant kept the stock recipe's other inputs ($stones stones)"   || fail "the variant lost the non-fuel inputs (stones '$stones')"

# The stock recipes are untouched - a variant that quietly replaced the original would pass every
# check above.
has_process "$d" constructCampfire \
  && pass "the stock constructCampfire is still there" || fail "the stock recipe was replaced"

d=$(new_install case9b); write_setting "$d" peat.peatBuilding false
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
has_process "$d" constructCampfireWithPeat \
  && fail "the variant is still there with the switch off" || pass "switch off: the variants are gone"
has_process "$d" makeCharcoalFromPeat \
  && pass "switch off: the charcoal recipe is unaffected - the two switches are independent" \
  || fail "switching off peat building also removed the charcoal recipe"

# ------------------------------------------------ 10. the plant fibre fishing net
#
# makeFishingNet names cotton string by key. The variant (Kastuk, 2026-10-17: rawhide string is
# useless in water; 2026-10-18: "made with plant fiber string, not vines") takes 2 plant fibre
# strings and half as long again.
say "==> 10. a fishing net can be made from plant fibre string: 2 of them, half as long again"
d=$(new_install case10)
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
has_process "$d" makeFishingNetFromPlantFibreString   && pass "makeFishingNetFromPlantFibreString is in the tables" || fail "the plant fibre net is missing"
has_process "$d" makeFishingNetFromRawhide   && fail "the old rawhide variant is still there" || pass "  and the old rawhide variant is gone"
has_process "$d" makeFishingNetFromVine   && fail "the old vine variant is still there" || pass "  and the old vine variant is gone"
fibre=$(input_amount "$d" makeFishingNetFromPlantFibreString item:plantFibreString)
cotton=$(input_amount "$d" makeFishingNet item:cottonString)
[ "$fibre" = "2" ] && [ -n "$cotton" ]   && pass "  it wants 2 plant fibre strings where the original wants $cotton cotton string"   || fail "  strings '$fibre', expected 2 (stock cotton '$cotton')"
input_amount "$d" makeFishingNetFromPlantFibreString item:cottonString | grep -q .   && fail "  the variant still names cotton string" || pass "  and no cotton string is left in it"
vdays=$(days_needed "$d" makeFishingNetFromPlantFibreString); sdays=$(days_needed "$d" makeFishingNet)
perl -e 'exit(($ARGV[0] > 0 && abs($ARGV[1] - 1.5 * $ARGV[0]) < 1e-6) ? 0 : 1)' "${sdays:-0}" "${vdays:-0}" \
  && pass "  and takes half as long again ($vdays days, stock $sdays)" || fail "  time '$vdays', expected 1.5 x the stock '$sdays'"
has_process "$d" makeFishingNet   && pass "the stock recipe is untouched" || fail "the stock recipe was replaced"

d=$(new_install case10b); write_setting "$d" rawhidestring.stringAlternatives false
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
has_process "$d" makeFishingNetFromPlantFibreString   && fail "the variant is still there with the switch off" || pass "switch off: the variant is gone"
has_process "$d" makePlantFibreStringFromVine   && pass "  and the plant fibre string recipes are not tied to it" || fail "switching off the net removed the plant fibre string recipes"

# PLANT FIBRE STRING (Kastuk, the same thread: string from bark fibres, "Can be created from vines
# and also from elastic shadeleaf canes ... lowest tier tool under rawhide strings"). Inside the
# self-test, after GameData.PostDataCompleteInitialize: item:plantFibreString is rawhide string's
# tool with lower durability; makePlantFibreStringFromVine (2 vines) and
# makePlantFibreStringFromShadeleafCanes (1 cane) are makeRawhideString's, 1.5 times as long; every
# list of tool alternatives taking rawhide string takes it at 0.8 of rawhide's productivity. Off:
# the recipes and alternatives go, the item stays so a save holding one loads.
for mode in on off; do
  flag=--fibre-string-selftest; [ "$mode" = off ] && flag=--fibre-string-selftest=off
  out=$( cd "$(new_install case10f$mode)" && "$EXPORT" . $flag 2>&1 ) || true
  if echo "$out" | grep -q "plant fibre string self-test OK" && echo "$out" | grep -q "^  ok    "; then
    pass "plant fibre string ($mode): $(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
  else
    echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
    echo "$out" | grep -A3 'Unhandled exception\|FATAL\|validation' | head -8
    fail "the plant fibre string self-test ($mode) reported failures"
  fi
done
d=$(new_install case10c); write_setting "$d" rawhidestring.plantFibreString false
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
has_process "$d" makePlantFibreStringFromShadeleafCanes   && fail "a plant fibre string recipe is still there with its switch off" || pass "plant fibre string off in ModSettings.xml: its recipes are gone"
has_process "$d" makeFishingNetFromPlantFibreString   && fail "the net from plant fibre string is still there, with nothing to make the string" || pass "  and the net from it goes too: nothing makes the string"

# ------------------------------------------------ 11. the five task mods register
#
# Each of these lives in its own file and answers one request from the tasks forum. They are not
# build-time features like the bundled mod, so the only evidence that one is wired up at all is
# that its settings appear - which is exactly what dataexport prints. A mod whose RegisterSettings
# was never called is invisible in every other way until somebody notices the behaviour missing.
say "==> 11. the per-request mods are registered and switchable"
d=$(new_install case11)
for id in mapedge.stopAtEdge healing.fullRecovery healing.needsDrivenRate magnification.allowBelowOne magnification.warnWhenTooSmall diet.specialiseRawFood diet.preservedLosesVitamins diet.alcoholHasEnergy diet.monotony; do
  write_setting "$d" "$id" false
  out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
  echo "$out" | grep -q "$id = false"     && pass "$id is registered and reads from the file"     || fail "$id did not reach the registry (dataexport did not report it)"
done

# agent.enabled is checked in the ON direction, and that is not fussiness. It defaults to false,
# so writing false and looking for it proves only that the default is the default - the same trap
# the debug overlay toggles fell into. Switching it ON is the only way to see the file reach the
# registry.
d=$(new_install case11e); write_setting "$d" agent.enabled true
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
echo "$out" | grep -q "agent.enabled = true"   && pass "agent.enabled is registered and reads from the file"   || { echo "$out" | grep -i "agent" | sed 's/^/      /';        fail "agent.enabled did not reach the registry"; }

# hud.markersOnAlt defaults to false too, so it is checked ON for the same reason.
d=$(new_install case11h); write_setting "$d" hud.markersOnAlt true
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
echo "$out" | grep -q "hud.markersOnAlt = true"   && pass "hud.markersOnAlt is registered and reads from the file"   || { echo "$out" | grep -i "hud" | sed 's/^/      /';        fail "hud.markersOnAlt did not reach the registry"; }

# The nature mods default to off as well - checked ON.
# So is self-preservation: it changes the studio's AI rather than fixing it, so it is opt-in.
for id in birdhop.enabled pests.enabled regrowth.woodOverharvest fishstock.enabled homeraid.enabled reserve.enabled safesleep.avoidNests gatherondemand.enabled hunting.swarmersInZones preyfear.preyFlees preyfear.closeInReach toolcare.enabled ownership.enabled selfpreservation.injuredStayOut selfpreservation.unarmedStayOut selfpreservation.animalsNeedCompany selfpreservation.animalsDropVermin; do
  d=$(new_install "case11-$id"); write_setting "$d" "$id" true
  out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
  echo "$out" | grep -q "$id = true"   && pass "$id is registered and reads from the file"   || fail "$id did not reach the registry"
done

# agent.turnSeconds is a CHOICE, like unorderedThreats below, so it needs its own two lines. It
# is the only control on how much game time passes between an agent's moves, and a mod whose turn
# length silently fell back to the default would look like the agent being ignored.
d=$(new_install case11d); write_setting "$d" agent.turnSeconds 300
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
echo "$out" | grep -q "agent.turnSeconds = 300"   && pass "agent.turnSeconds is registered and reads a choice from the file"   || { echo "$out" | grep -i turnSeconds | sed 's/^/      /';        fail "agent.turnSeconds did not reach the registry"; }

# selfpreservation.unorderedThreats is a CHOICE, not a toggle, so the loop above cannot carry it -
# "false" is not one of its values. Worth its own two lines rather than leaving the mod's main
# switch unchecked: it is the one that replaced the stance gate, and the stance gate is the bug.
d=$(new_install case11c); write_setting "$d" selfpreservation.unorderedThreats "very reluctant"
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
echo "$out" | grep -q "selfpreservation.unorderedThreats = very reluctant"   && pass "selfpreservation.unorderedThreats is registered and reads a choice from the file"   || { echo "$out" | grep -i unorderedThreats | sed 's/^/      /';        fail "selfpreservation.unorderedThreats did not reach the registry"; }

# And that an unknown value falls back rather than being taken literally - a hand-edited file is
# the normal way this setting gets changed, and "Reluctant" with a capital is the obvious typo.
d=$(new_install case11d); write_setting "$d" selfpreservation.unorderedThreats nonsense
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "a bad choice value stopped the data load"; }
pass "an unrecognised choice value does not stop the load"

# The debug overlays are the only switches here that default to OFF, so the loop above cannot
# test them: it writes false, which IS their default, and dataexport prints only what differs
# from default. Written true instead - which is also the direction that matters, since an overlay
# nobody can turn ON is the whole failure mode.
for id in debug.overlayJobs debug.overlayRanges debug.recordGame statedump.enabled debugmonitor.enabled; do
  d=$(new_install "case11${id#debug.}"); write_setting "$d" "$id" true
  out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
  if echo "$out" | grep -q "$id = true"; then
    pass "$id is registered and reads from the file"
  else
    fail "$id did not reach the registry (dataexport did not report it)"
  fi
done

# The debug mod's test-scenario picker is a TEXT setting, so the toggle loop above cannot carry
# it. Two things worth pinning, and the second is the whole reason the setting exists: a name the
# game knows is kept, and one it does not must not stop the load.
d=$(new_install case11e); write_setting "$d" debug.testScenario FightTest
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
if echo "$out" | grep -q "debug.testScenario = FightTest"; then
  pass "debug.testScenario carries a real scenario name through"
else
  echo "$out" | grep -i testScenario | sed 's/^/      /'
  fail "debug.testScenario did not reach the registry"
fi

d=$(new_install case11f); write_setting "$d" debug.testScenario NoSuchScenario
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "a bad scenario name stopped the data load"; }
pass "an unknown scenario name does not stop the load"

# The diet mod is the only one of the five whose effect is in the exported tables, so it is the
# only one that can be checked offline rather than merely observed to exist.
d=$(new_install case11b)
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
modded=$(perl -0777 -ne 'if (m{<KeyName>richMeat</KeyName>(?:(?!</FoodNutrientProfile>).)*?</FoodNutrientProfile>}s) { print $& }' "$d/data/BaseData/foodNutrientProfiles.xml" 2>/dev/null | grep -c .)
d2=$(new_install case11c); write_setting "$d2" diet.specialiseRawFood false
out=$( cd "$d2" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
if [ -f "$d/data/BaseData/foodNutrientProfiles.xml" ] && [ -f "$d2/data/BaseData/foodNutrientProfiles.xml" ]; then
  if cmp -s "$d/data/BaseData/foodNutrientProfiles.xml" "$d2/data/BaseData/foodNutrientProfiles.xml"; then
    fail "the diet mod changed nothing in foodNutrientProfiles.xml"
  else
    pass "the diet mod changes foodNutrientProfiles.xml, and switching it off restores it"
  fi
else
  fail "foodNutrientProfiles.xml was not exported - cannot check the diet mod"
fi

# ------------------------------------------------ 12. disassembly generated from the recipes
#
# UWGame.Mods.DisassemblyMod writes no recipe down: it reads the recipe that PRODUCES an item and
# turns it round, so the only way to know what it produces is to load the tables and ask. That is
# what `dataexport --disassembly` is for - it loads the way the GAME loads (NoSerialize) and
# prints one line per generated recipe, because the entity table it computes from is one of the 13
# that cannot serialize and so is not in the exported XML at all.
#
# Everything asserted here is compared against the studio's own recipe where it can be, in the
# same spirit as case 9: what a hammer gives back is not a number in this script, it is whatever
# makeHammer currently consumes.
say "==> 12. disassembly is generated from the production recipes, and switchable"
d=$(new_install case12)
# A normal export first, for the stock recipes this case compares against.
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
report=$( cd "$d" && "$EXPORT" . --disassembly 2>&1 ) || { echo "$report"; fail "the disassembly report returned nonzero"; }

# FIRST, that a game carrying these recipes can start at all. Building the tables and surviving
# them are different things: the first version of this mod built 21 correct recipes and then took
# the game down on the next screen, inside ProcessType.PostDataCompleteValidate, which walks the
# salvaged item's Parts list and found null. Kastuk found that in a day; this line is why he will
# not have to again. Validation errors throw too (DataLoader.DisplayErrors), so this covers both.
echo "$report" | grep -q "ok - the tables survive the game's own validation" \
  && pass "the tables survive the validation pass Sim.QueueGameDataAndSimInit runs" \
  || { echo "$report" | sed -n '/==> validating/,/^$/p' | sed 's/^/      /'; \
       fail "the game's own validation pass rejects or crashes on the generated tables"; }

# The studio's own rule for salvage recipes, which the port had to relax to load at all:
# ProcessType.PostDataCompleteValidate requires every output to be one of the salvaged item's
# declared Parts. DisassemblyMod returns the production MATERIALS instead, so it refuses to
# generate for an item that declares parts (their rule wins there) and checks its own equivalent
# invariant - never hand back more than making one consumed - on everything else. Both refusals
# are reported rather than silent, and no stock item in scope trips either.
echo "$report" | grep -q "recipe(s) generated, 0 refused" \
  && pass "no stock item is refused: the parts rule and the materials rule agree on this table" \
  || { echo "$report" | grep -E "refused" | sed 's/^/      /'; \
       fail "a stock item was refused - the generator and the studio's salvage rule disagree"; }
for parted in item:ironArrow item:wheel item:spikeTrap; do
  echo "$report" | grep -q "${parted}_disassemble" \
    && fail "$parted declares its parts and got a generated recipe anyway" \
    || pass "$parted declares PartKeys, so the studio's salvage rule governs it, not this mod"
done

count=$(echo "$report" | sed -n 's/^==> disassembly: \([0-9]*\) recipe.*/\1/p')
[ -n "$count" ] && [ "$count" -ge 15 ] \
  && pass "$count disassembly recipes were generated" \
  || fail "the report says '$count' recipes - the generator produced nothing to check"

# One line per recipe, and every one of them reachable: a recipe the item does not point at is a
# recipe no player can ever order.
echo "$report" | grep -q "link=BROKEN" \
  && fail "a generated recipe is not hung on its item's NonLivingType.SalvageProcess" \
  || pass "every generated recipe is linked from the item it takes apart"
echo "$report" | grep -q "salvage=NO" \
  && fail "a generated recipe is not marked IsSalvageProcess - it would count as PRODUCING its outputs" \
  || pass "every generated recipe is marked as salvage"

# What a tool gives back is what its own recipe consumed. Read both ends rather than asserting a
# number: if the studio reprices makeHammer, this case follows.
line=$(echo "$report" | grep "item:hammer_disassemble")
iron=$(input_amount "$d" makeHammer item:wroughtIron)
sticks=$(input_amount "$d" makeHammer item:sticks)
echo "$line" | grep -q "out=item:wroughtIron x$iron, item:sticks x$sticks" \
  && pass "a hammer comes apart into the $iron wrought iron and $sticks sticks makeHammer consumed" \
  || { echo "      $line"; fail "the hammer's recovery does not match makeHammer"; }

# Kastuk asked for these three by name.
echo "$report" | grep -q "item:ironSpear_disassemble" \
  && pass "complex spears can be taken apart (item:ironSpear)" || fail "no spear was generated"
echo "$report" | grep -q "item:steelMachete_disassemble" \
  && pass "metal tools can be taken apart (item:steelMachete)" || fail "no metal tool was generated"
echo "$report" | grep -q "item:textile_disassemble.*out=item:cottonString x1" \
  && pass "textile comes apart into cotton string, not back into cotton" \
  || fail "the textile exception did not produce cotton string"

# The three exclusions, each for a different reason - and each one a way the generator could have
# been wrong without any of the checks above noticing.
echo "$report" | grep -q "item:advancedKnifeSpear_disassemble" \
  && fail "an item the studio already gave a disassembly was overridden" \
  || pass "an item with the studio's own salvage recipe keeps it (item:advancedKnifeSpear)"
echo "$report" | grep -q "item:file_disassemble" \
  && fail "a tool forged from a single piece of iron was 'disassembled' into it" \
  || pass "a one-material forging is left alone (item:file)"
echo "$report" | grep -q "item:clayJar_disassemble" \
  && fail "a fired clay jar came apart into its unfired self" \
  || pass "a fired item is left alone (item:clayJar)"

# THAT THE RECIPE ACTUALLY GIVES ANYTHING BACK. This is the one line here that is about the sim
# and not the table, and it earned its place: every recipe this mod generated shipped for weeks
# destroying the item and producing nothing at all. A salvage process hands back the PARTS of the
# entity it destroys rather than manufacturing its outputs (SimProcess.CreateOutputsFromInputs),
# and this mod's items declare no parts - the studio's validator forbade that combination, the
# port relaxed it to let these recipes load, and the half that got missed was the sim. Kastuk
# ordered a flint-tipped spear disassembled and watched it vanish leaving no materials, with the
# task still red on "Not in inventory" because the order it was placed against was never filled.
#
# ProcessType.SalvageOutputWillBeCreated is the sim's own predicate; dataexport asks it per output.
if echo "$report" | grep -q "creates=NOTHING"; then
  echo "$report" | grep 'creates=NOTHING' | sed 's/^/      /'
  fail "a generated recipe destroys the item and produces none of its outputs"
else
  pass "every generated recipe actually yields what it promises"
fi

# Half the per-item production time, and never zero: a recipe that takes no time is a job that
# finishes the instant it starts.
echo "$report" | grep -q "days=0 " \
  && fail "a generated recipe takes no time at all" || pass "every generated recipe takes time"

# The display culture is the studio's, unless somebody asks for the other one. Their source sets
# Config.Culture = InvariantCulture in a static constructor and pushes it onto the thread, so it is
# a deliberate default rather than an unconsidered one; the contributed patch used to overwrite it
# with en-GB for every player.
d=$(new_install case12c); write_setting "$d" port.culture en-GB
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
echo "$out" | grep -q "port.culture = en-GB (default invariant)" \
  && pass "the display culture is a choice, and its default is the studio's invariant" \
  || { echo "$out" | grep -i culture | sed 's/^/      /'; \
       fail "port.culture is not registered, or does not default to invariant"; }

d=$(new_install case12b); write_setting "$d" disassembly.generate false
report=$( cd "$d" && "$EXPORT" . --disassembly 2>&1 ) || { echo "$report"; fail "dataexport returned nonzero"; }
echo "$report" | grep -q "^==> disassembly: 0 recipe" \
  && pass "switch off: nothing is generated and the tables are the studio's" \
  || { echo "$report" | grep '^==> disassembly'; fail "the switch did not suppress the generator"; }

# ------------------------------------------------ 13. the random stream can be resumed
#
# Not about the mod loader, and here because this is the only gate that runs dataexport. It
# checks an assumption about the RUNTIME that RandomGenerator's save/load resume is built on: a
# seeded System.Random stream can be fast-forwarded by drawing and discarding, and the count to
# draw is of VALUES, not of method calls - NextBytes consumes one per byte, and the game asks it
# for 512 at a time once per colonist.
#
# If .NET ever changes that, every save written afterwards resumes in the wrong place and nothing
# else would notice: a desynchronised random stream does not throw, it just quietly stops being
# the same game.
say "==> 13. a seeded random stream resumes where it left off"
out=$( cd "$(new_install case13)" && "$EXPORT" . --random-selftest 2>&1 ) || true
if echo "$out" | grep -q "the resume mechanism holds on this runtime"; then
  pass "$(echo "$out" | grep -c "^  ok") assumption(s) hold"
else
  echo "$out" | sed "s/^/      /"
  fail "the save/load random resume cannot work on this runtime"
fi

# The dangerous fauna mod scales species by KEY where combat numbers are used, so the failure it
# cannot report for itself is a key that no longer matches a creature - a menu row that changes
# nothing. The self-test loads the real table and checks each key, and that a setting reaches its
# species and not the domesticated twinkler that shares the swarmer's attacks and body. Then that
# a multiplier written to the file reaches the registry, because it is a CHOICE and "false" is not
# one of its values.
say "==> 14. every dangerous-fauna species exists, and a multiplier reaches only its own species"
d=$(new_install case14)
out=$( cd "$d" && "$EXPORT" . --fauna-selftest 2>&1 ) || true
if echo "$out" | grep -q "dangerous fauna self-test OK"; then
  pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  fail "the dangerous fauna self-test reported failures"
fi
write_setting "$d" fauna.swarmer.damage x2
out=$( cd "$d" && "$EXPORT" . 2>&1 ) || { echo "$out"; fail "dataexport returned nonzero"; }
echo "$out" | grep -q "fauna.swarmer.damage = x2"   && pass "fauna.swarmer.damage is registered and reads a choice from the file"   || { echo "$out" | grep -i fauna | sed 's/^/      /';        fail "fauna.swarmer.damage did not reach the registry"; }

# The fish stock mod EXTENDS the studio's fishTrapSpawningLoop at load, and leaves an event it no
# longer recognises alone - so the failure it cannot report for itself is quietly doing nothing.
# On: the stock condition and action are there, the studio's conditions are still there, every
# trap has a fishing place and a best rate. Off (the default): the event is exactly the studio's.
say "==> 15. fish traps get a stock only when the fish stock mod is on"
for mode in on off; do
  flag=--fish-selftest; [ "$mode" = off ] && flag=--fish-selftest=off
  out=$( cd "$(new_install case15$mode)" && "$EXPORT" . "$flag" 2>&1 ) || true
  if echo "$out" | grep -q "fish stock self-test OK"; then
    pass "mod $mode: $(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
  else
    echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
    fail "the fish stock self-test (mod $mode) reported failures"
  fi
done

# Preserved food and alcohol are moved onto the diet mod's own profiles at load - copies, because
# profiles are shared - and new profiles are new data, so the self-test ends with the validation
# pass. Smoked/dried on 40% micronutrients, wine and brandy on a third of the berries' energy with
# the studio's stimulant, pickled food untouched.
say "==> 16. preserved food and alcohol get the balanced diet mod's profiles, and still validate"
out=$( cd "$(new_install case16)" && "$EXPORT" . --diet-selftest 2>&1 ) || true
if echo "$out" | grep -q "balanced diet self-test OK"; then
  pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test, and validation passes"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p; s/^    FAIL/      FAIL/p'
  fail "the balanced diet self-test reported failures"
fi

# The regrowth mod names its woods by resource key and slows their respawn by a curve - so a key
# that no longer matches silently exempts that wood, and a curve with a step or a dip would be felt
# in play. Keys in the table; x0.5 with nothing left, x1 from 40%, never falling.
say "==> 17. every wood the regrowth mod slows is a real resource, and its curve is smooth"
out=$( cd "$(new_install case17)" && "$EXPORT" . --regrowth-selftest 2>&1 ) || true
if echo "$out" | grep -q "regrowth self-test OK"; then
  pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  fail "the regrowth self-test reported failures"
fi

# The pest mod reads what kind of food is lying about from its nutrient profile, and swells rat or
# field-quadite populations by name - so a renamed profile or creature would silently stop drawing
# pests. Both pests exist; real meat, fruit and berries classify as meant; the bonus is 0 below the
# threshold and stops at its cap.
say "==> 18. exposed food is classified for the pest mod as meant, and its bonus is bounded"
out=$( cd "$(new_install case18)" && "$EXPORT" . --pest-selftest 2>&1 ) || true
if echo "$out" | grep -q "pest self-test OK"; then
  pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  fail "the pest self-test reported failures"
fi

# The reserve mod keeps its amounts in the expedition's custom fields rather than a new saved field,
# and changes them through a SetReserve command - which the replay serializer can only write if
# Command's XmlInclude list names it. Both are checked, and a mealtime is played through the count
# colonists eat by (four eating at once each counted the same spare fish). The mod is on for it.
say "==> 19. a reserve is kept in the expedition's saved fields, its command survives a replay, and a mealtime keeps it"
d=$(new_install case19); write_setting "$d" reserve.enabled true
out=$( cd "$d" && "$EXPORT" . --reserve-selftest 2>&1 ) || true
if echo "$out" | grep -q "reserve self-test OK" && echo "$out" | grep -q "^  ok    "; then
  pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  fail "the reserve self-test reported failures"
fi

# The safe sleep mod decides from a creature's own AI data which wild groups' nests are worth
# avoiding. Too wide a rule keeps colonists out of every quadite field; too narrow misses the
# swarmers the report was about. Checked against the real creatures.
say "==> 20. the safe sleep mod counts swarmer and whipjaw nests as dangerous, and quadite nests not"
out=$( cd "$(new_install case20)" && "$EXPORT" . --safesleep-selftest 2>&1 ) || true
if echo "$out" | grep -q "safe sleep self-test OK"; then
  pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  fail "the safe sleep self-test reported failures"
fi

# The hunting mod edits the human prey list while the tables are built. Checked both ways: on, the
# swarmer is prey; off, the list is exactly the studio's - a switch that leaked would change every
# hunting zone in every game.
say "==> 21. the swarmer becomes human prey only with the hunting mod's switch on"
d=$(new_install case21); write_setting "$d" hunting.swarmersInZones true
out=$( cd "$d" && "$EXPORT" . --hunting-selftest 2>&1 ) || true
if echo "$out" | grep -q "hunting self-test OK" && echo "$out" | grep -q "switch on: the swarmer is human prey"; then
  pass "switch on: $(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  fail "the hunting self-test reported failures with the switch on"
fi
out=$( cd "$(new_install case21b)" && "$EXPORT" . --hunting-selftest 2>&1 ) || true
if echo "$out" | grep -q "hunting self-test OK" && echo "$out" | grep -q "switch off: the swarmer is not human prey"; then
  pass "switch off: $(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  fail "the hunting self-test reported failures with the switch off"
fi
# The autoclaim policy: a kill outside a hunt is claimed only with the AUTOCLAIM SWITCH setting on,
# the expedition's box ticked AND the carcass inside the camp's hunting radius. Kastuk's report
# after c2db39e was every kill by the colony claimed, anywhere, box or no box - the core gave
# such carcasses to the killer's side before the policy was ever asked. Runs 21 and 21b above
# check the same with the setting off.
say "==> 21c. the autoclaim box claims a kill only in camp, and only when ticked"
d=$(new_install case21c); write_setting "$d" hunting.autoclaimSwitch true
out=$( cd "$d" && "$EXPORT" . --hunting-selftest 2>&1 ) || true
if echo "$out" | grep -q "hunting self-test OK" && echo "$out" | grep -q "AUTOCLAIM SWITCH on: a kill in camp, box ticked, is claimed"; then
  pass "autoclaim on: $(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  fail "the hunting self-test reported failures with the autoclaim switch on"
fi

# Why vanilla saves did not load in Deluxe 1.0 to 1.3: a save names generic types with their
# arguments assembly-qualified, version included, and .NET will not bind a newer version than the
# one loaded. Snapshotter.ResolveSavedType matches by simple name instead; checked with the
# studio's 1.0.4.8, a future version and an older one.
say "==> 22. a save's type names resolve whatever assembly version they carry"
out=$( cd "$(new_install case22)" && "$EXPORT" . --savetype-selftest 2>&1 ) || true
if echo "$out" | grep -q "save type-name self-test OK"; then
  pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  fail "the save type-name self-test reported failures"
fi

# ToolCareMod decides what a colonist looks after from the tier tables: an item's own tier, else
# the lowest tier of whatever makes it. A broken link there would protect nothing, or everything.
# And when it drops one where it stands instead of putting it back: a fight, wounds, hunger.
say "==> 23. tool care looks after weapons and good tools, and drops them in place only when it should"
out=$( cd "$(new_install case23)" && "$EXPORT" . --toolcare-selftest 2>&1 ) || true
if echo "$out" | grep -q "tool care self-test OK"; then
  pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  fail "the tool care self-test reported failures"
fi

# OwnershipMod's planner picks a household's meal from the recipe table. A recipe that yields no
# meal, or an order that differs between runs, would break cooking or replays.
say "==> 24. the household cooking planner finds real meal recipes, in a fixed order"
out=$( cd "$(new_install case24)" && "$EXPORT" . --ownership-selftest 2>&1 ) || true
if echo "$out" | grep -q "ownership self-test OK"; then
  pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  fail "the ownership self-test reported failures"
fi

# The HUD mod's LeftAlt gesture: held shows the markers, a quick double press latches them so a
# Steam overlay screenshot can be taken with them on. Key presses are played through
# HudMod.MarkersShown with made-up times; no keyboard. Then the item layers against the validated
# tables: every item a process uses as a tool is in TOOLS (the spade was not - Kastuk), every item
# the studio files under "weapons" in WEAPONS.
say "==> 25. LeftAlt shows markers while held, a quick double press latches them; item layers"
out=$( cd "$(new_install case25)" && "$EXPORT" . --hud-selftest 2>&1 ) || true
if echo "$out" | grep -q "hud self-test OK" && echo "$out" | grep -q "^  ok    "; then
  pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  fail "the hud self-test reported failures"
fi

# Procedural maps (MapGenMod): four maps generated at fixed seeds, learning from the shipped maps,
# and each read back through the studio's own MapData type and checked against the loaded tables -
# keys, tree elements, positions, soils, water share, a dry and connected TEST MAP start - then the
# same seed twice for identical bytes. A generated folder is what EDIT and TEST MAP open.
say "==> 26. generated maps read as the game reads a map, with only keys the game defines"
out=$( cd "$(new_install case26)" && "$EXPORT" . --mapgen-selftest "--maps-from=$UW_STEAM/data/Maps" 2>&1 ) || true
if echo "$out" | grep -q "mapgen self-test OK" && echo "$out" | grep -q "^  ok    "; then
  pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  fail "the mapgen self-test reported failures"
fi

# FreshFoodMod (EAT PERISHABLES FIRST): urgency over a 20-day horizon and the eat weights, on
# Kastuk's case - soup that spoils in 3 days beats nearer pickled fish, but not at any distance -
# with the studio's own weights shown to pick the fish, which was the complaint.
say "==> 27. perishable food is preferred over food that keeps, within reason"
out=$( cd "$(new_install case27)" && "$EXPORT" . --freshfood-selftest 2>&1 ) || true
if echo "$out" | grep -q "freshfood self-test OK" && echo "$out" | grep -q "^  ok    "; then
  pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  fail "the freshfood self-test reported failures"
fi

# GatherOnDemandMod's padlock at 0. The Gather Resources window used to send "disable" for a
# padlocked slider at 0, so the zone dropped the resource and, with no orders left, destroyed
# itself - the mod's "only on demand" setting could not be made. Off, the studio's rule must hold.
# Then the demand itself (Kastuk, 2026-10-02): a production order the studio makes no job for,
# because its input is not in stock, must move the input's gather order at 0 - clams for clamwich
# soup, spoak branches for trimmed branches, by direct order too, and through a chain (bed frame ->
# trimmed branches -> spoak branches). Before the fix those four checks read 0.
say "==> 28. a padlocked gather order at 0 is kept, and gathers what production orders are waiting for"
out=$( cd "$(new_install case28)" && "$EXPORT" . --gatherondemand-selftest 2>&1 ) || true
if echo "$out" | grep -q "gatherondemand self-test OK" && echo "$out" | grep -q "^  ok    "; then
  pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  fail "the gatherondemand self-test reported failures"
fi

# HomeRaidMod raids only what the predator knows. tripleacoder: "RaidableBuildings should probably
# scan known entities, otherwise the predators become omniscient." A building is a target only once
# it is in the predator kind's SharedKnowledge.AllKnownEntities - put there by the game's own seeing
# step, taken out by its own forgetting - and the raiders remember buildings only with the mod on.
say "==> 29. a raiding predator targets only buildings it has seen and not forgotten"
out=$( cd "$(new_install case29)" && "$EXPORT" . --homeraid-selftest 2>&1 ) || true
if echo "$out" | grep -q "home raid self-test OK" && echo "$out" | grep -q "^  ok    "; then
  pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  fail "the home raid self-test reported failures"
fi

# Kastuk: a dog "so focused on vermin" it did not see a whipjaw coming. With the switch on, a colony
# animal leaves vermin while the colony knows of a real threat; off, it keeps it (the studio's
# game). Checked both ways, and the creatures it relies on are checked as vermin / not vermin. The
# last check is the gate testing itself: the switch-on expectation against a switch that is off
# must not be met, or the first run proves nothing.
say "==> 30. a dog drops vermin for a real threat only with the self-preservation switch on"
d=$(new_install case30); write_setting "$d" selfpreservation.animalsDropVermin true
out=$( cd "$d" && "$EXPORT" . --selfpreservation-selftest 2>&1 ) || true
if echo "$out" | grep -q "self-preservation self-test OK" && echo "$out" | grep -q "switch on: a dog chasing vermin leaves it"; then
  pass "switch on: $(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  fail "the self-preservation self-test reported failures with the switch on"
fi
out=$( cd "$(new_install case30b)" && "$EXPORT" . --selfpreservation-selftest 2>&1 ) || true
if echo "$out" | grep -q "self-preservation self-test OK" && echo "$out" | grep -q "switch off: a dog chasing vermin keeps it"; then
  pass "switch off: $(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  fail "the self-preservation self-test reported failures with the switch off"
fi
if echo "$out" | grep -q "switch on: a dog chasing vermin leaves it"; then
  fail "with the switch off the self-test still claims the dog leaves its vermin - the check cannot go red"
else
  pass "with the switch off, the switch-on expectation is not met (the studio's behaviour, as reported)"
fi

# The trade mod defers a sale's credits to the moment the barge loads, keeping the agreed prices in
# the selling expedition's custom fields. Checked: the switch is read from the settings file both
# ways, the prices survive the field exactly whatever the locale, and loading pays for what is
# aboard and nothing for what is left behind.
say "==> 31. a trade run's sale is paid on loading, for what is aboard, with the trade mod's switch on"
d=$(new_install case31); write_setting "$d" trade.payOnPickup true
out=$( cd "$d" && "$EXPORT" . --trade-selftest 2>&1 ) || true
if echo "$out" | grep -q "trade self-test OK" && echo "$out" | grep -q "switch on: sales are paid when the barge loads"; then
  pass "switch on: $(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  fail "the trade self-test reported failures with the switch on"
fi
out=$( cd "$(new_install case31b)" && "$EXPORT" . --trade-selftest 2>&1 ) || true
if echo "$out" | grep -q "trade self-test OK" && echo "$out" | grep -q "switch off: sales are paid when the run starts"; then
  pass "switch off: $(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  fail "the trade self-test reported failures with the switch off"
fi

# A save, read with no window. Bought dogs stood at the dock "mindlessly" through two fixes that
# each built clean; the save the tester sent showed why in one read - the dog was the colony's,
# and its only goal was a passenger wait with nothing to ride. That save is a player's file, not
# this repository's, so point UW_DOG_SAVE at it (or any save with a dog or robot on the map).
say "==> 32. a save with a delivered dog loads headlessly, and nothing waits as a passenger aboard nothing"
if [ -n "$UW_DOG_SAVE" ] && [ -f "$UW_DOG_SAVE" ]; then
  out=$( cd "$(new_install case32)" && "$EXPORT" . "--save-selftest=$UW_DOG_SAVE" 2>&1 ) || true
  if echo "$out" | grep -q "save self-test OK" && echo "$out" | grep -q "^  ok    "; then
    pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
  else
    echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
    echo "$out" | grep -A3 'Unhandled exception' | head -4
    fail "the save self-test reported failures"
  fi
else
  say "  SKIP  UW_DOG_SAVE is not set to a save file - this case did not run"
fi

# Four colonists stood at one shallow-water subtile of a creek for good (save 11, 2026-10-18): each
# walked the 16 px/s rough-ground floor into the same waypoint and was pushed back 0.3 px an update
# by the others - more than it walked, at 60 updates a second. Locomotor.ApplyPushVector now pushes
# by the update's length (0.3 px an update at 30 a second), and AgentCollisionResponder's dislodge
# counters count time the same way. The save is a player's file, so point UW_STUCK_SAVE at it:
# --save-stuck runs it for a minute with no window and fails any colonist still walking to the
# waypoint it was walking to when saved; --save-collisions then checks, at 30 to 144 updates a
# second on the save's open ground, that walkers still get past each other and past a colleague at
# a worksite without shoving him away, and that two standing colonists are eased apart.
say "==> 32b. a save with colonists jammed at a creek runs a minute headlessly, and every walker gets past its waypoint"
if [ -n "$UW_STUCK_SAVE" ] && [ -f "$UW_STUCK_SAVE" ]; then
  out=$( cd "$(new_install case32b)" && "$EXPORT" . "--save-stuck=$UW_STUCK_SAVE" 2>&1 ) || true
  if echo "$out" | grep -q "save stuck-test OK"; then
    pass "$(echo "$out" | grep -c "^  ok    ") walker(s) got past their waypoint"
  else
    echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
    echo "$out" | grep -A3 'Unhandled exception' | head -4
    fail "the save stuck-test reported colonists still stuck"
  fi
  out=$( cd "$(new_install case32c)" && "$EXPORT" . "--save-collisions=$UW_STUCK_SAVE" 2>&1 ) || true
  if echo "$out" | grep -q "save collision-test OK"; then
    pass "$(echo "$out" | grep -c "^  ok    ") collision check(s) at 30 to 144 updates a second"
  else
    echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
    echo "$out" | grep -A3 'Unhandled exception' | head -4
    fail "the save collision-test reported failures"
  fi
else
  say "  SKIP  UW_STUCK_SAVE is not set to a save file - this case did not run"
fi

# PORT DEVIATION 22 (UWGame.Port.FixedSimStep). The simulation runs in fixed steps of game time, so
# what happens in a game cannot depend on the monitor. --save-steprate prints a digest of every
# entity's position, facing, health, morale and goals after 20 s of game time; with the fixed step
# on, every frame rate, game speed and pause pattern must give the same one. With it off (the
# studio's one update a frame) two frame rates must NOT - that is the dependence the step removes,
# and the proof that the digest can tell runs apart at all.
say "==> 32d. the same game at any frame rate: fixed simulation step"
if [ -n "$UW_STUCK_SAVE" ] && [ -f "$UW_STUCK_SAVE" ]; then
  d=$(new_install case32d)
  steprate() { ( cd "$d" && env "$@" "$EXPORT" . "--save-steprate=$UW_STUCK_SAVE" 2>&1 ) || true; }
  digest() { echo "$1" | sed -n 's/^save step-rate state //p'; }
  ref=""; same=1
  for fps in 30 60 120 144; do
    out=$(steprate UW_SIM_RATE=60 UW_STUCK_FPS=$fps)
    got=$(digest "$out")
    [ -n "$got" ] || { echo "$out" | grep -A3 'Unhandled exception' | head -4; got="none at $fps"; }
    [ -z "$ref" ] && ref=$got
    [ "$got" = "$ref" ] || { same=0; say "      $fps frames a second: $got, 30: $ref"; }
  done
  [ $same = 1 ] && pass "fixed step 60: one state ($ref) at 30, 60, 120 and 144 frames a second"                 || fail "fixed step 60: the state depends on the frame rate"
  four=$(digest "$(steprate UW_SIM_RATE=60 UW_STUCK_FPS=60 UW_SIM_SPEED=4)")
  paused=$(digest "$(steprate UW_SIM_RATE=60 UW_STUCK_FPS=144 UW_PAUSE_FRAMES=7)")
  [ "$four" = "$ref" ] && [ "$paused" = "$ref" ]     && pass "four times speed, and pauses every 7 frames, reach the same state"     || fail "game speed or pausing changed the state: x4 $four, paused $paused, reference $ref"
  off30=$(digest "$(steprate UW_SIM_RATE=OFF UW_STUCK_FPS=30)")
  off144=$(digest "$(steprate UW_SIM_RATE=OFF UW_STUCK_FPS=144)")
  [ -n "$off30" ] && [ -n "$off144" ] && [ "$off30" != "$off144" ]     && pass "with the fixed step off, 30 and 144 frames a second differ ($off30, $off144): the check sees the dependence"     || fail "with the fixed step off, 30 and 144 frames a second gave '$off30' and '$off144' - the check cannot tell runs apart"
  out=$(steprate UW_SIM_RATE=60 UW_STUCK_FPS=5 UW_SIM_SPEED=4)
  if echo "$out" | grep -q "at most 8 in one"; then
    pass "at 5 frames a second and four times speed a frame runs 8 steps and the game slows"
  else
    echo "$out" | grep "simulation update" | sed 's/^/      /'
    fail "the step cap did not hold at 5 frames a second"
  fi
else
  say "  SKIP  UW_STUCK_SAVE is not set to a save file - this case did not run"
fi

# "Currently SCOUT and EXAMINE commands are endless" (2026-10-19). The studio kept a sweep's points on
# GoalSearchArea, so every interruption - a meal, sleep, nightfall, a better job - threw the sweep away and
# the next GoalSearchArea sampled the zone again from nothing; a zone bigger than one stretch of work never
# finished. The sweep is now the order's (ScoutingJob.SweepPointsLeft). --save-scout orders a SCOUT and an
# EXAMINE zone on the save through the game's own commands, interrupts each sweeper twice, puts a second
# colonist on each order and adds a point nobody can reach, and fails unless each zone is sampled once,
# no point is held by two sweeps, the unreachable point is dropped and both orders end. Then the same
# run is saved mid-sweep (Sim.DoSave, ScoutingJob at Snapshotter.Version.ScoutingSweep) and the save is
# run again: it must read back exactly the points left and visited, sample nothing, and end. Save 11 also
# holds a SCOUT order written by the studio's format, which must load with no sweep of its own.
say "==> 32e. SCOUT and EXAMINE end: one sweep per order, across interruptions, colonists and a save"
if [ -n "$UW_STUCK_SAVE" ] && [ -f "$UW_STUCK_SAVE" ]; then
  d=$(new_install case32e)
  out=$( cd "$d" && "$EXPORT" . "--save-scout=$UW_STUCK_SAVE" 2>&1 ) || true
  if echo "$out" | grep -q "save scout-test OK"; then
    pass "$(echo "$out" | grep -c "^  ok    ") check(s); SCOUT and EXAMINE ended after $(echo "$out" | grep -o "the order ended[^,]*, after [0-9]* s" | sed 's/.*after //' | tr '
' ' ' | sed 's/ s / s and /; s/ $//') of game time"
  else
    echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
    echo "$out" | grep -A3 'Unhandled exception' | head -4
    fail "the save scout-test reported failures"
  fi
  echo "$out" | grep -q "order on zone [0-9]*: no sweep of its own"     && pass "an order in the studio's save format loads with no sweep of its own"     || fail "the save's own SCOUT order did not read back as one with no sweep"
  mid="$d/midsweep.sav"
  saved=$( ( cd "$d" && UW_SCOUT_SAVE_OUT="$mid" "$EXPORT" . "--save-scout=$UW_STUCK_SAVE" 2>&1 ) | sed -n 's/^saved //p' | sort ) || true
  out=$( cd "$d" && "$EXPORT" . "--save-scout=$mid" 2>&1 ) || true
  read=$(echo "$out" | sed -n 's/^resumed //p' | sort)
  if [ -n "$saved" ] && [ "$saved" = "$read" ] && echo "$out" | grep -q "save scout-test OK"; then
    pass "saved mid-sweep and loaded: $(echo "$read" | tr '
' ';' | sed 's/;$//'), and both orders end"
  else
    say "      saved: $saved"; say "      read:  $read"
    echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
    echo "$out" | grep -A3 'Unhandled exception' | head -4
    fail "a sweep saved mid-way did not load as it was saved, or did not end"
  fi
else
  say "  SKIP  UW_STUCK_SAVE is not set to a save file - this case did not run"
fi

# The data export round-trips: every table is written to XML, read back from the XML alone, and the
# result passes the game's own validation - the --data-from-xml workflow, and the only way to see a
# change in entityTypes.xml. Seven tables could not, for years: ResourceTypes (no Sim), BodyTypes
# (an IXmlSerializable subtype), BodyLayerTypes (dictionaries), EntityTypes (four container
# subtypes missing from [XmlInclude]), Particles (a BlendState), and two knock-ons. A new subtype or
# field of the wrong shape breaks a table silently in the game; here it fails by name.
say "==> 35. every data table exports to XML, reads back from it alone, and validates"
out=$( cd "$(new_install case35)" && "$EXPORT" . --read-back 2>&1 ) || true
if [ "$(echo "$out" | grep -c " 0 table(s) failed")" = "2" ] && echo "$out" | grep -q "ok - the tables survive the game's own validation"; then
  pass "$(echo "$out" | grep -m1 "XML file(s)" | sed 's/^ *//'), written and read back"
else
  echo "$out" | sed -n 's/^    FAIL/      FAIL/p'
  echo "$out" | grep -A20 "Tables that cannot be exported" | head -12
  fail "the data export does not round-trip"
fi

# DiscomfortMod names its filth and its loud workplaces by category and key (Kastuk, "Discomfort",
# 2026-10-05), so a key that stops matching silently exempts it. Each against the validated tables,
# then the 3%-per-5, 40%-cap arithmetic and the once-a-day measurement. And WASTE ON THE DISCOMFORT
# MAP (2026-10-17): the studio's DiscomfortMap.DoCycle run through the mod's three hooks on a small
# map - stink drawn and capped, read back for the sleeper, cleared, and nothing at all while off.
# The STINK overlay (2026-10-18): the waste map shown, the same values drawn on demand without it,
# nothing looked for while off, and its colours.
say "==> 34. what the discomfort mod finds filthy or loud is in the tables, and its comfort cost adds up"
out=$( cd "$(new_install case34)" && "$EXPORT" . --discomfort-selftest 2>&1 ) || true
if echo "$out" | grep -q "discomfort self-test OK" && echo "$out" | grep -q "^  ok    "    && echo "$out" | grep -q "^  ok    on: the threat gone, only the stink stays"    && echo "$out" | grep -q "^  ok    stink overlay, waste map off: the on-demand values match"; then
  pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  echo "$out" | grep -A3 'Unhandled exception' | head -4
  fail "the discomfort self-test reported failures"
fi

# The Map Editor's terrain height Pencil and Brush crashed on the first click (Kastuk,
# 2026-10-03) in MapLoader.ReduceSubdivisionScanVertically: RecomputeSubdivision was a whole-map
# pass made into an area pass, and two limits kept the area's size where they needed its far edge.
# Right only at the map's corner, which is where the loader's area sits - so the same edit, on a
# map built in memory, at the corner and at four places away from it. The same self-test covers the
# editor's later fixes: heights clamped and saved, pictures copied on SAVE, the Brush's and Eraser's
# soft edge (MapTool.SoftDisc), and painted soil and vegetation written as the loader reads them.
say "==> 33. a terrain height edit away from the map's corner completes and keeps the coast's subtiles"
out=$( cd "$(new_install case33)" && "$EXPORT" . --mapedit-selftest 2>&1 ) || true
if echo "$out" | grep -q "mapedit self-test OK" && echo "$out" | grep -q "^  ok    "; then
  pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  echo "$out" | grep -A3 'Unhandled exception' | head -4
  fail "the mapedit self-test reported failures"
fi

# Translation (Kastuk, 2026-10-09): the menus, the options and the item names go through Locale.
# A language file a translator writes must change what they show, and leave alone what it does
# not mention - and a broken one must not stop the game.
say "==> 36. a language file translates the menus, a setting and an item; English fills the gaps"
out=$( cd "$(new_install case36)" && "$EXPORT" . --locale-selftest 2>&1 ) || true
if echo "$out" | grep -q "locale self-test OK" && echo "$out" | grep -q "^  ok    "; then
  pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  echo "$out" | grep -A3 'Unhandled exception' | head -4
  fail "the locale self-test reported failures"
fi

# The template translators copy must hold every string the game asks Locale for. A menu string
# added without regenerating it is one nobody can translate.
say "==> 37. translations/English (US).xml has every string the game asks for"
if out=$(bash tools/build/37-make-strings.sh --check 2>&1); then
  pass "$(echo "$out" | sed -n 's/^ok    //p')"
else
  echo "$out" | sed 's/^/      /' | head -12
  fail "the translation template is out of date"
fi

# StockpilePriorityMod (Kastuk, "Stockpile improvements", 2026-10-10): HIGH stockpiles fill and are
# hauled to first, LOW ones last. The tiers must not overlap the studio's score for a pair, a pair
# the stockpile refuses must stay out, and the priority a Stockpile now saves must load back.
# Kastuk, 2026-10-12: a HIGH stockpile must not hurry a tool a colonist carries (the store-fetch-store
# shuffle), and an item its stockpile no longer allows must leave even when a process waits for
# its type (HaulingJobManager.ItemIsHeldForProcess, checked through the real method).
say "==> 38. stockpile priority: HIGH fills first, LOW last, hauling takes it, carried tools and evictions, and it saves"
out=$( cd "$(new_install case38)" && "$EXPORT" . --stockpile-priority-selftest 2>&1 ) || true
if echo "$out" | grep -q "stockpile priority self-test OK" && echo "$out" | grep -q "^  ok    "; then
  pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  echo "$out" | grep -A3 'Unhandled exception' | head -4
  fail "the stockpile priority self-test reported failures"
fi

# Map Editor plants (Kastuk, 2026-10-11): a plant placed grown showed its cut sprite, because the
# grown one needs HasBranches and the editor gave no crops (MapLoader.SetDefaultCrops); the AGE
# slider runs from a random age to MaxAge; the asset lists are in order, deposits and sounds
# together, numbers by value (SidePanelEditorEntity.EditorListOrder).
say "==> 39. Map Editor plants: grown shows grown, the AGE slider's range, the asset lists in order"
out=$( cd "$(new_install case39)" && "$EXPORT" . --editor-plants-selftest 2>&1 ) || true
if echo "$out" | grep -q "editor plants self-test OK" && echo "$out" | grep -q "^  ok    "; then
  pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  echo "$out" | grep -A3 'Unhandled exception' | head -4
  fail "the editor plants self-test reported failures"
fi

# Hide gear (Colonist equipment, step 1; jerrybi: "Do in numeric order"): with the switch on, a
# hide cloak and hide armour are gadgets whose effect profiles resolve, made from tanned hides the
# game can make, and a patrol asks for PatrolOrAttack gear, which no goal of the studio's did. The
# Mackintosh (Kastuk, "Colonist equipment"): a cloak and 2 marshcot sap, worn as the cloak, taken
# over it at night, and disassembled back into the cloak. With it off (the default), none of the
# new keys is in the tables and a patrol asks as before.
say "==> 40. hide gear: cloak, armour, backpack, cart; weapons at hand; fighters keep a full kit"
for mode in on off; do
  flag=--hidegear-selftest; [ "$mode" = off ] && flag=--hidegear-selftest=off
  out=$( cd "$(new_install case40$mode)" && "$EXPORT" . $flag 2>&1 ) || true
  if echo "$out" | grep -q "hide gear self-test OK" && echo "$out" | grep -q "^  ok    "; then
    pass "mod $mode: $(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
  else
    echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
    echo "$out" | grep -A3 'Unhandled exception\|FATAL\|validation' | head -8
    fail "the hide gear self-test (mod $mode) reported failures"
  fi
done

# FirewoodMod's KEEP DRY FIREWOOD IN THE WOODPILE (Kastuk, "Firewood out of any wood", 2026-10-17:
# "I like to have visual pile of firewood to check remained quantity"). The studio's tables must
# still give the woodpile room for one batch kept and one being made; the hauling planner's own
# ItemIsOK must leave a woodpile's firewood alone with the switch on and plan it with it off; a new
# batch puts outside only what it needs room for.
say "==> 41. woodpile: dried firewood stays in it, the next batch still fits, the overflow is hauled"
out=$( cd "$(new_install case41)" && "$EXPORT" . --woodpile-selftest 2>&1 ) || true
if echo "$out" | grep -q "woodpile self-test OK" && echo "$out" | grep -q "^  ok    "; then
  pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  echo "$out" | grep -A3 'Unhandled exception\|FATAL\|validation' | head -8
  fail "the woodpile self-test reported failures"
fi

# WeatherMod's SEASONS AND TEMPERATURE (Kastuk, "Weather and temperature", 2026-10-17: subtropical
# seasons, "Not freezing temperatures, but still cold enough for sickness. Then high solar heat during
# usually hot summer"). The real DateAndTime stepped through a year: the studio's sun peaks on "Mid
# winter" (a sawtooth) and the mod's on "Mid summer"; the air's range per season; spoilage through
# the real NonLivingEntity.ComputeDegradeDamage on a one-tile map; the shelf-life tooltips. Step 2,
# RAIN AND WIND: the seeded schedule, the climate over ten seeds of thirty years, the real
# WeatherManager.Update steered through a winter storm, the air it cools, the forecast. Step 3, COLD
# AND WET HURT: a night's exposure in the open, by a campfire and in a hut; the comfort through the
# real Intelligence.Comfort; the real EvaluateSleep.ScoreComfort; the seeded rate of colds; the cold
# through the real Locomotor, ProcessJob and BiologicalEntity (SicknessEffects, shared with case 43).
# Step 4, what keeps it off: a living spoak or sanctuary tree on a map of real tiles (not a dead,
# young or felled one, not beyond its reach, less without the caps), a PRECOL explorer by Twinkler
# Island's own description table, a hide cloak or a Mackintosh in Equipment; multiplied, and step
# 3's numbers to the bit with none of them. Step 5, RAIN AND WIND DRY OR WET: which processes dry, read
# from the tables; a real SimProcess of dried thunder chicken stepped through hours of rain, wind and
# still air with the real clock - on an open rack, a drying shed, a rack indoors, under a sanctuary
# tree's caps and a spoak; things left out to sun dry; both hooks found by IL.
say "==> 42. weather: the sun follows the season names, a subtropical year, spoilage and tooltips follow the air, rain and wind, cold and wet"
out=$( cd "$(new_install case42)" && "$EXPORT" . --weather-selftest 2>&1 ) || true
if echo "$out" | grep -q "weather self-test OK" && echo "$out" | grep -q "^  ok    "; then
  pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  echo "$out" | grep -A3 'Unhandled exception\|FATAL\|validation' | head -8
  fail "the weather self-test reported failures"
fi

# EmergencyEatingMod (Kastuk, "SimEffects and Emergency eating", 2026-10-17): a starving colonist
# with no food left eats crystal berries, glassy creeper pods, common oil tubers, raw fish, raw meat,
# in that order. Kastuk's answer the same day: comfort -5% for 0.4 days to -40% for 1.5 days, not
# stacking but restarting at the worse; a "Bad stomach" chance of 5..40% per meal adding up over a
# day; half nutrition with a bad stomach, from the meal that brought it; raw land meat a third of its
# energy and protein, raw fish 3/4 of its protein. The tiers against the tables (the fish from the
# fishing processes), the colonist's raw-food processes kept out of ConsumeProcesses (so nothing
# else counts raw stock as food), the effects registered with the switch off, the evaluator's
# ordering, the timers and the day's chance, the seeded rolls, the nutrition through Food.ConsumeBy,
# the roll-before-credit order in GoalEat.ConsumeStomachContents (by IL), and the bad stomach
# through Locomotor, ProcessJob and BiologicalEntity themselves.
say "==> 43. emergency eating: raw food in Kastuk's order when starving, its comfort cost and a bad stomach"
out=$( cd "$(new_install case43)" && "$EXPORT" . --emergency-eating-selftest 2>&1 ) || true
if echo "$out" | grep -q "emergency eating self-test OK" && echo "$out" | grep -q "^  ok    "; then
  pass "$(echo "$out" | grep -c "^  ok    ") check(s) passed inside the self-test"
else
  echo "$out" | sed -n 's/^  FAIL/      FAIL/p'
  echo "$out" | grep -A3 'Unhandled exception\|FATAL\|validation' | head -8
  fail "the emergency eating self-test reported failures"
fi

# ------------------------------------------------- 44. interface: the hover lets go
#
# The stuck double-arrow cursor (Kastuk, "Small interface issue"): test/UnclaimedWorld.Test's
# HoverTests drive the real GUIManager / UIComponent.CheckMouseStatus with no graphics device - a
# window's resize edge left straight onto a higher sibling must give the cursor back. ModsDialogTests
# build SELECT MODS entries the same way (a stand-in font and sprite sheet): the switch left of the
# bar (none in game, none for PORT), MOD OPTIONS folding and remembered, built by the shared
# ModSettingRows, a change and a key saved; every setting in exactly one place, OPTIONS only LANGUAGE.
# FixedSimStepTests check UWGame.Port.FixedSimStep's accumulator: the same steps at every frame rate, game
# speed, the per-frame cap, OFF, and a change of rate forgetting what is owed. TerrainPopInTests check
# GameWorldRenderer.AnyTileSeenAround: a hill in the shroud is drawn once a tile within twice its
# collider is seen, and the area is clipped at the map's edge (Kastuk, dev chat, 2026-10-23).
# TestScenarioListTests: the dev panel's TEST SCENARIO list holds every registered debug scenario, by
# name, with its map, and a pick starts that one (tripleacoder, #general, 2026-10-24).
# DebugMonitorTests: the debug monitor's page and snapshot over a real localhost request, the answer
# with no game running, and its field reader - cycles, collections, budget (tripleacoder, dev chat, 2026-10-28).
say "==> 44. interface: the hover lets go; SELECT MODS' switch and MOD OPTIONS"
# The exit code decides: a run whose test host crashed partway can still print "Passed!".
if out=$( "$DOTNET" test test/UnclaimedWorld.Test/UnclaimedWorld.Test.csproj -nologo 2>&1 ); then
  pass "$(echo "$out" | sed -n 's/^Passed! *- *//p' | cut -d, -f2 | tr -d ' ') in test/UnclaimedWorld.Test"
else
  echo "$out" | grep -E "Failed |Error Message|error |aborted" | head -8 | sed 's/^/      /'
  fail "the interface tests failed"
fi

# ------------------------------------------------- 8. the settings file round-trips
#
# The WRITE side of user/ModSettings.xml, which nothing else here exercises: a value survives a
# write and a re-read, an entry belonging to a mod that is not installed is not dropped on the way
# through, and the save signature says "stock" exactly when the content is stock. dataexport runs
# these against a throwaway installation and loads no data at all.
say "==> 8. ModSettings.xml round-trips, and signatures are computed from stock rather than default"
d=$(new_install case8)
out=$( cd "$d" && "$EXPORT" . --settings-selftest 2>&1 ) || { echo "$out"; fail "the settings self-test failed"; }
echo "$out" | grep -q 'settings self-test OK'   && pass "$(echo "$out" | grep -c '  ok    ') check(s) passed inside the self-test"   || { echo "$out" | sed -n 's/^  FAIL/      FAIL/p'; fail "the settings self-test reported failures"; }

rm -rf "$WORK"
say ""
if [ "$FAILURES" -eq 0 ]; then
  say "mod loader OK - 33/33 cases passed."
else
  say "mod loader FAILED - $FAILURES check(s)."
  exit 1
fi
