#!/usr/bin/env bash
# 由总出包的发布任务调用。附件留在草稿中，远端摘要全部一致后才公开。
set -euo pipefail

files=$1
# 一个 Actions 运行对应一个 Release，失败任务重跑仍沿原草稿继续。
tag="revgame-bundle-$GITHUB_RUN_ID"
metadata="$RUNNER_TEMP/revgame-release.json"
assets="$RUNNER_TEMP/revgame-uploaded-assets.json"

# 已存在的标签需指向本轮构建源码。自动标签不会被改写或移动。
refs=$(git ls-remote --tags origin "refs/tags/$tag" "refs/tags/$tag^{}")
if [[ -n "$refs" ]]; then
  tagged=$(printf '%s\n' "$refs" | awk 'END {print $1}')
  if [[ "$tagged" != "$GITHUB_SHA" ]]; then
    echo '::error::Release 标签指向另一个提交。'
    exit 1
  fi
fi
if ! gh release view "$tag" --json databaseId,targetCommitish,isDraft,url > "$metadata"; then
  gh release create "$tag" --draft --target "$GITHUB_SHA" --latest=false \
    --title "RevGame 全平台出包 #$GITHUB_RUN_NUMBER" --notes-file "$files/release-notes.md"
  gh release view "$tag" --json databaseId,targetCommitish,isDraft,url > "$metadata"
fi
if [[ $(jq -er .targetCommitish "$metadata") != "$GITHUB_SHA" ]]; then
  echo '::error::Release 草稿与本轮构建提交不同。'
  exit 1
fi
release_id=$(jq -er .databaseId "$metadata")
draft=$(jq -r .isDraft "$metadata")
if [[ "$draft" == true ]]; then
  # 只上传约定类型的成品和校验文件。已公开的附件保持原状。
  gh release upload "$tag" "$files"/*.apk "$files"/*.zip "$files"/*.tar.gz \
    "$files/release-manifest.json" "$files/SHA256SUMS.txt" --clobber
fi
gh api "repos/$GH_REPO/releases/$release_id/assets?per_page=100" > "$assets"
python -B tools/UnityCI/release_bundle.py verify "$files" "$assets"
if [[ "$draft" == true ]]; then
  gh release edit "$tag" --draft=false --latest=false >/dev/null
fi
published=$(gh release view "$tag" --json isDraft,url --jq 'select(.isDraft == false) | .url')
test -n "$published"
printf '### 全平台成品已公开\n\n- [Release 下载页](%s)\n- 源码提交 `%s`\n' "$published" "$GITHUB_SHA" >> "$GITHUB_STEP_SUMMARY"
