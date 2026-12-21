#!/usr/bin/env bash
# Packs IronNet.Templates: each template's files come from its repository at the commit in sources.json,
# so the package always matches a known version of the templates. Usage: templates/pack.sh <output dir>
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
out="${1:-$here/../artifacts}"
content="$here/obj/content"
rm -rf "$content"
mkdir -p "$content"
for name in ironnet-api ironnet-client; do
  repo=$(python3 -c "import json,sys;print(json.load(open('$here/sources.json'))['$name']['repository'])")
  commit=$(python3 -c "import json,sys;print(json.load(open('$here/sources.json'))['$name']['commit'])")
  dir="$content/$name"
  git init -q "$dir"
  git -C "$dir" fetch -q --depth 1 "$repo" "$commit"
  git -C "$dir" checkout -q FETCH_HEAD
  rm -rf "$dir/.git"
  cp -r "$here/$name/.template.config" "$dir/"
done
dotnet pack "$here/IronNet.Templates.csproj" -c Release -o "$out" -p:ContinuousIntegrationBuild=true
