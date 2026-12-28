#!/usr/bin/env bash
set -euo pipefail

image="$REGISTRY/$IMAGE_NAME"
source=core
manifest="$BUILT_IMAGE"

inspect_digest() {
    docker buildx imagetools inspect "$1" | awk '$1 == "Digest:" { print $2 }'
}

if [[ -n "$manifest" ]]; then
    source=built
elif [[ -n "$PR_NUMBER" && -n "$PR_SHA" ]]; then
    pr_image="$image:pr-$PR_NUMBER-$PR_SHA"
    if printf '%s' "$GH_TOKEN" | docker login "$REGISTRY" --username "$GITHUB_ACTOR" --password-stdin >/dev/null &&
       digest="$(inspect_digest "$pr_image" 2>/dev/null)" && [[ "$digest" =~ ^sha256:[0-9a-f]{64}$ ]]; then
        manifest="$pr_image@$digest"
        source="pr"
    fi
fi

if [[ -z "$manifest" ]]; then
    missing=()
    for var in LINUX_CI_IMAGE_VERSION LINUX_CI_IMAGE_DIGEST_X64 LINUX_CI_IMAGE_DIGEST_ARM64; do
        if [[ -z "${!var:-}" ]]; then
            missing+=("$var")
        fi
    done

    # Forks cannot publish their smoke-test image. Only consider successful pushes
    # to core, whose multi-platform tag is derived from the publishing run ID.
    if [[ "$FORK_PR" == true && ${#missing[@]} == 3 ]]; then
        run_id="$(gh api "repos/$GITHUB_REPOSITORY/actions/workflows/ci-build-linux-images.yml/runs?branch=core&event=push&status=success&per_page=1" \
            --jq '.workflow_runs[0].id // empty')" || run_id=""
        if [[ ! "$run_id" =~ ^[0-9]+$ ]]; then
            echo "::error::No successful core image build found. Missing: ${missing[*]}"
            exit 1
        fi
        core_image="$image:v1.0.$run_id"
        if ! digest="$(inspect_digest "$core_image")" || [[ ! "$digest" =~ ^sha256:[0-9a-f]{64}$ ]]; then
            echo "::error::Cannot resolve $core_image to a digest. Missing: ${missing[*]}"
            exit 1
        fi
        manifest="$core_image@$digest"
        source=core-push
    elif (( ${#missing[@]} )); then
        echo "::error::Missing Linux CI image variables: ${missing[*]}"
        exit 1
    fi
fi

if [[ -n "$manifest" ]]; then
    image_x64="$manifest"
    image_arm64="$manifest"
else
    image_x64="$image:x64-$LINUX_CI_IMAGE_VERSION@$LINUX_CI_IMAGE_DIGEST_X64"
    image_arm64="$image:arm64-$LINUX_CI_IMAGE_VERSION@$LINUX_CI_IMAGE_DIGEST_ARM64"
fi

for ref in "$image_x64" "$image_arm64"; do
    if [[ ! "$ref" =~ ^"$image":[a-zA-Z0-9_][a-zA-Z0-9_.-]{0,127}@sha256:[0-9a-f]{64}$ ]]; then
        echo "::error::Invalid Linux CI image tag or SHA-256 digest from $source"
        exit 1
    fi
done

{
    echo "image_x64=$image_x64"
    echo "image_arm64=$image_arm64"
    echo "source=$source"
} >> "$GITHUB_OUTPUT"

{
    echo "### Linux CI image"
    echo
    echo "- Source: **$source**"
    echo "- x64: \`$image_x64\`"
    echo "- arm64: \`$image_arm64\`"
} >> "$GITHUB_STEP_SUMMARY"
