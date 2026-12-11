#!/usr/bin/env bash
set -euo pipefail

# Decides, before a publish workflow pushes to nuget.org, which tag marks the version it ships, so that no
# version reaches nuget.org without a tag on the commit it was built from.
#
#   nuget-release-tag.sh PACKAGE_ID CSPROJ TAG_PREFIX
#
# The version is the csproj <Version>. Writes version, tag and push_tag to $GITHUB_OUTPUT:
#   - A release run must be tagged TAG_PREFIX<version>. The tag already exists, so push_tag=false.
#   - A manual run of a version not yet on nuget.org must run on main. push_tag=true, unless the tag
#     already marks this commit (a rerun after a failed push).
#   - A manual run of a version already on nuget.org publishes nothing new for PACKAGE_ID, so it tags
#     nothing. Other packages the workflow packs at their own versions still go up.
package_id="${1:?Pass the NuGet package id}"
csproj="${2:?Pass the csproj path}"
prefix="${3:?Pass the tag prefix, such as plugin-nuget/v}"
out="${GITHUB_OUTPUT:-/dev/stdout}"

version="${VERSION_OVERRIDE:-$(dotnet msbuild "$csproj" -getProperty:Version)}"
tag="${prefix}${version}"
{
  echo "version=$version"
  echo "tag=$tag"
} >> "$out"

if [[ "${GITHUB_EVENT_NAME:-}" == release ]]; then
  if [[ "${GITHUB_REF:-}" != "refs/tags/$tag" ]]; then
    echo "::error::The release is tagged ${GITHUB_REF#refs/tags/}, but $csproj is at $version. Tag the release $tag, or change the csproj <Version> first."
    exit 1
  fi
  echo "push_tag=false" >> "$out"
  exit 0
fi

versions="$(mktemp)"
status="$(curl -sS -o "$versions" -w '%{http_code}' "https://api.nuget.org/v3-flatcontainer/${package_id,,}/index.json")"
case "$status" in
  200) published="$(jq -r --arg v "${version,,}" '.versions | index($v) != null' "$versions")" ;;
  404) published=false ;;
  *) echo "::error::nuget.org answered $status for $package_id's version list."; exit 1 ;;
esac

if [[ "$published" == true ]]; then
  echo "::notice::$package_id $version is already on nuget.org, so this run tags nothing and pushes only packages with a new version."
  echo "push_tag=false" >> "$out"
  exit 0
fi

if [[ "${GITHUB_REF:-}" != refs/heads/main ]]; then
  echo "::error::$package_id $version is not on nuget.org yet, and a new version is published only from main. This run is on ${GITHUB_REF:-an unknown ref}."
  exit 1
fi

if git fetch --quiet --depth=1 origin "refs/tags/$tag:refs/tags/$tag" 2>/dev/null; then
  tagged="$(git rev-parse "$tag^{commit}")"
  if [[ "$tagged" != "$GITHUB_SHA" ]]; then
    echo "::error::$tag already marks $tagged, but $package_id $version is not on nuget.org. Publish it from that tag's release, or move the tag."
    exit 1
  fi
  echo "push_tag=false" >> "$out"
else
  echo "push_tag=true" >> "$out"
fi
