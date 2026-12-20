#!/usr/bin/env bash
# Stop hook: when the turn changed files of an IronNet solution, run the checker and, if it finds
# errors, block the stop with them so Claude fixes them before handing back. Warnings never block.
# Off with IRONNET_CHECK_HOOK=0. Needs git and the .NET 10 SDK; without them it does nothing.

[ "${IRONNET_CHECK_HOOK:-1}" = "0" ] && exit 0
input=$(cat)
# A stop that this hook already blocked once: let it through, so a finding Claude cannot fix
# does not keep the session running.
echo "$input" | grep -q '"stop_hook_active"[[:space:]]*:[[:space:]]*true' && exit 0

command -v dotnet >/dev/null 2>&1 || exit 0
command -v git >/dev/null 2>&1 || exit 0
root=$(git rev-parse --show-toplevel 2>/dev/null) || exit 0

# Only IronNet solutions.
grep -rqs --include='*.csproj' -E 'IronNet' "$root" 2>/dev/null || exit 0

# Only when something the checker reads changed and is not committed yet.
changed=$(git -C "$root" status --porcelain 2>/dev/null | grep -E '\.(cs|json|ts|tsx)$' | grep -vE '/(bin|obj|node_modules)/')
[ -z "$changed" ] && exit 0

script="$(dirname "$0")/../skills/ironnet/scripts/ironnet-check.cs"
out=$(cd "$root" && dotnet run "$script" -- "$root" 2>&1)
status=$?
[ $status -ne 1 ] && exit 0

# Only errors in files this work changed: older findings are the user's to decide on (/ironnet:check).
paths=$(echo "$changed" | sed -E 's/^.{3}//; s/^.* -> //; s/^"(.*)"$/\1/')
errors=$(echo "$out" | grep -E '^  error:' | while IFS= read -r line; do
  where=${line#  error: }; where=${where%%: *}; where=${where#client/}
  echo "$paths" | grep -qF -- "$where" && echo "$line"
done)
[ -z "$errors" ] && exit 0

{
  echo "The IronNet checker found errors in the changed solution. Fix them (or tell the user why one is intended), then finish:"
  echo "$errors" | head -40
  n=$(echo "$errors" | grep -c .)
  [ "$n" -gt 40 ] && echo "  … and $((n - 40)) more: run /ironnet:check for the full list."
} >&2
exit 2
