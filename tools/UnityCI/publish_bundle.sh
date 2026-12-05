#!/usr/bin/env bash
# 预先固定本轮标签。发布时将附件留在草稿中，核对远端摘要后才公开。
set -euo pipefail

files=$1
# 一个 Actions 运行对应一个 Release，失败任务重跑仍沿原草稿继续。
tag="revgame-bundle-$GITHUB_RUN_ID"
metadata="$RUNNER_TEMP/revgame-release.json"
assets="$RUNNER_TEMP/revgame-uploaded-assets.json"

# 读远端的标签提交。带注释的标签优先取解引用后的提交，而不是标签对象。
tag_commit() {
  local refs
  refs=$(git ls-remote --tags origin "refs/tags/$tag" "refs/tags/$tag^{}") || return
  awk -v peeled="refs/tags/$tag^{}" '$2 == peeled { commit = $1 } NR == 1 { first = $1 } END { print commit ? commit : first }' <<< "$refs"
}

# 发布只认可本轮构建提交上的标签，并保留任何已有的不同标签供维护者排查。
require_source_tag() {
  if [[ -z "$1" ]]; then
    echo "::error::缺少本轮发布标签 $tag。请先固定本轮构建的提交。"
    exit 1
  fi
  if [[ "$1" != "$GITHUB_SHA" ]]; then
    echo "::error::Release 标签 $tag 指向另一个提交。"
    exit 1
  fi
}

tagged=$(tag_commit)
if [[ "$files" == '--prepare-tag' ]]; then
  # 在耗时的构建开始前创建标签。main 前进后，Release API 对显式历史目标可能要求额外的 workflows 权限。
  if [[ -z "$tagged" ]]; then
    gh api --method POST --silent "repos/$GH_REPO/git/refs" -f "ref=refs/tags/$tag" -f "sha=$GITHUB_SHA"
    tagged=$(tag_commit)
  fi
  require_source_tag "$tagged"
  printf '已固定本轮发布标签 %s 到 %s\n' "$tag" "$GITHUB_SHA"
  exit 0
fi

require_source_tag "$tagged"
if ! gh release view "$tag" --json databaseId,tagName,isDraft,url > "$metadata"; then
  # 标签已指向出包源码，创建草稿时复用它，避免向 API 请求处理历史 target_commitish。
  gh release create "$tag" --draft --verify-tag --latest=false \
    --title "RevGame 全平台出包 #$GITHUB_RUN_NUMBER" --notes-file "$files/release-notes.md"
  gh release view "$tag" --json databaseId,tagName,isDraft,url > "$metadata"
fi
if [[ $(jq -er .tagName "$metadata") != "$tag" ]]; then
  echo '::error::Release 返回的标签与本轮标签不同。'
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
tagged=$(tag_commit)
require_source_tag "$tagged"
if [[ "$draft" == true ]]; then
  gh release edit "$tag" --draft=false --latest=false >/dev/null
fi
published=$(gh release view "$tag" --json isDraft,url --jq 'select(.isDraft == false) | .url')
test -n "$published"
printf '### 全平台成品已公开\n\n- [Release 下载页](%s)\n- 源码提交 `%s`\n' "$published" "$GITHUB_SHA" >> "$GITHUB_STEP_SUMMARY"
