#!/usr/bin/env bash
set -euo pipefail
tag="v$(jq -r .version src/Dispatch.Web/package.json)"
[[ "$tag" =~ ^v[0-9]+\.[0-9]+\.[0-9]+-beta\.[0-9]+$ ]]
test "$(git log -1 --format=%s)" = "Release DISPATCH $tag"
test "$(git rev-parse HEAD)" = "$GITHUB_SHA"
grep -Fq "<Version>${tag#v}</Version>" Directory.Build.props
test -s "releases/$tag.md"

api="repos/$GH_REPO"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
mkdir "$work/out" "$work/verify"
gh api "$api/actions/runs/$GITHUB_RUN_ID/artifacts?per_page=100" > "$work/artifacts.json"
for rid in win-x64 linux-x64; do
    info=$(jq -ce --arg name "dispatch-$rid" '[.artifacts[] | select(.name == $name and .expired == false)] | select(length == 1) | .[0]' "$work/artifacts.json")
    digest=$(jq -er .digest <<<"$info")
    gh api "$api/actions/artifacts/$(jq -r .id <<<"$info")/zip" > "$work/input.zip"
    echo "${digest#sha256:}  $work/input.zip" | sha256sum -c -
    unzip -tq "$work/input.zip"
    if [[ "$rid" == win-x64 ]]; then
        unzip -Z1 "$work/input.zip" > "$work/files"
        grep -Fx DispatchDesktop.exe "$work/files"
        grep -Fx Dispatch.exe "$work/files"
        grep -Fx Dispatch.dll "$work/files"
        grep -Fx frame_host.dll "$work/files"
        grep -Fx coreclr.dll "$work/files"
        mv "$work/input.zip" "$work/out/Dispatch-win-x64.zip"
    else
        unzip -q "$work/input.zip" -d "$work/linux"
        test -s "$work/linux/Dispatch"
        chmod +x "$work/linux/Dispatch"
        tar -czf "$work/out/Dispatch-linux-x64.tar.gz" -C "$work/linux" .
    fi
done
(cd "$work/out" && sha256sum Dispatch-* > SHA256SUMS.txt)
test "$(gh api "$api/commits/main" --jq .sha)" = "$GITHUB_SHA"
tags=$(gh api "$api/git/matching-refs/tags/$tag" --jq '.[].ref')
test -z "$tags"
gh release create "$tag" --target "$GITHUB_SHA" --draft --prerelease --title "DISPATCH $tag" \
    --notes-file "releases/$tag.md" "$work"/out/*
gh release download "$tag" --dir "$work/verify"
(cd "$work/verify" && sha256sum -c ../out/SHA256SUMS.txt && cmp SHA256SUMS.txt ../out/SHA256SUMS.txt)
test "$(gh api "$api/commits/main" --jq .sha)" = "$GITHUB_SHA"
gh release edit "$tag" --draft=false --prerelease
gh api "$api/releases/tags/$tag" | jq -e '.prerelease and (.draft == false) and (.assets | length == 3)'
test "$(gh api "$api/commits/$tag" --jq .sha)" = "$GITHUB_SHA"
