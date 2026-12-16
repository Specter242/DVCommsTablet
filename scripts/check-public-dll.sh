#!/usr/bin/env bash
# Fails if a build of CommsTablet.dll holds anything of the in-game self-test,
# which the public release leaves out (no developer options or testbeds in a
# public release): its access to the mod's internals, its hooks (a pointer or aim
# put in place of the player's, presses, pages opened for it, VR plates on a
# desktop), its stand-in's place in the Settings app, and the records kept only
# for it. (The mod has no settings of its own: the contract check finds no
# settings type in it.) Nor anything of the Units setting and its US units, which are in private
# and test builds only (IMPERIAL_UNITS): no setting or tooltip, no Auto or Imperial choice, no
# imperial units API or map link, no conversions; the public release is metric. Names are looked
# for among the DLL's identifiers (ASCII) and its string literals (UTF-16), as AI Engineer's
# check-public-dll.sh does.
set -euo pipefail
dll="${1:?usage: scripts/check-public-dll.sh CommsTablet.dll}"
[[ -f "$dll" ]] || { echo "DLL not found: $dll" >&2; exit 1; }
command -v strings >/dev/null || { echo "strings is required" >&2; exit 1; }
names=(ForTest SelfTest HitInPlace SlotsShown MapButtonShown HostPartsShown LocoMarks TrackAtCanvas
       PaperReplaced FailedIn PageShown StationShown TabSetShown ViewShown FitShown SlotAt ViewOf Renders
       Imperial imperial ImperialApi MapLink UnitsChoice UnitSet MurphyBranch LoadedMapName
       IsSpeedActive IsLengthsActive MetersPerFoot MetersPerMile KgPerShortTon KgPerPound PsiPerBar
       "Auto uses metric")
labels=("self-test" "selftest" "Test App" "imperial" "LIMIT mph" " ft" " lb")
found=()
literals="$(strings -el "$dll")"
has_match() {
    local rc=0
    LC_ALL=C grep "$@" || rc=$?
    if (( rc == 0 )); then return 0; fi
    if (( rc == 1 )); then return 1; fi
    echo "grep failed with status $rc" >&2
    exit "$rc"
}
for n in "${names[@]}"; do
    if has_match -a -q -F -- "$n" "$dll" || has_match -q -F -- "$n" <<<"$literals"; then found+=("$n"); fi
done
for l in "${labels[@]}"; do
    if has_match -q -i -F -- "$l" <<<"$literals"; then found+=("\"$l\""); fi
done
if (( ${#found[@]} )); then
    echo "The public build holds the self-test's access, hooks, or records, or the units setting: ${found[*]}" >&2
    exit 1
fi
echo "No self-test access, hooks, or records, and no units setting, in $(basename "$dll")"
