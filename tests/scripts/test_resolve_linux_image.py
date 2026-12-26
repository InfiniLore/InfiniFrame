"""Exercise the Linux CI resolver without contacting GitHub or GHCR."""

import subprocess
import sys
from pathlib import Path

import pytest

pytestmark = pytest.mark.skipif(sys.platform != "linux", reason="Linux Actions runner")
RESOLVER = Path(__file__).resolve().parents[2] / ".github/ci/resolve-linux-image.sh"
IMAGE = "ghcr.io/infinilore/infiniframe-ci"
DIGEST = "sha256:" + "a" * 64
PINS = {
    "LINUX_CI_IMAGE_VERSION": "v1.0.42",
    "LINUX_CI_IMAGE_DIGEST_X64": DIGEST,
    "LINUX_CI_IMAGE_DIGEST_ARM64": "sha256:" + "b" * 64,
}


def resolve(tmp_path, **overrides):
    output = tmp_path / "output"
    env = {
        "REGISTRY": "ghcr.io", "IMAGE_NAME": "infinilore/infiniframe-ci",
        "GITHUB_OUTPUT": str(output), "GITHUB_STEP_SUMMARY": str(tmp_path / "summary"),
        "GITHUB_REPOSITORY": "InfiniLore/InfiniFrame", "GITHUB_ACTOR": "contributor",
        "GH_TOKEN": "test", "FORK_PR": "true", "PR_NUMBER": "123", "PR_SHA": "abc",
        "BUILT_IMAGE": "", "RUN_ID": "77", "CORE_DIGEST": DIGEST, "PR_DIGEST": "",
        **overrides,
    }
    stubs = r"""
    gh() {
        [[ "$1" == api && "$2" == "repos/InfiniLore/InfiniFrame/actions/workflows/ci-build-linux-images.yml/runs?branch=core&event=push&status=success&per_page=1" ]] || return 1
        echo "$RUN_ID"
    }
    docker() {
        case "$*" in
            login*) cat >/dev/null ;;
            "buildx imagetools inspect ghcr.io/infinilore/infiniframe-ci:pr-123-abc") echo "Digest: $PR_DIGEST" ;;
            "buildx imagetools inspect ghcr.io/infinilore/infiniframe-ci:v1.0.77") echo "Digest: $CORE_DIGEST" ;;
            *) return 1 ;;
        esac
    }
    source "$1"
    """
    result = subprocess.run(["bash", "-c", stubs, "test", str(RESOLVER)], env=env, text=True, capture_output=True)
    if result.returncode:
        assert not output.exists()
        return result.stdout
    return dict(line.split("=", 1) for line in output.read_text().splitlines())


def test_fork_without_variables_pins_core_manifest(tmp_path):
    ref = f"{IMAGE}:v1.0.77@{DIGEST}"
    assert resolve(tmp_path) == {"source": "core-push", "image_x64": ref, "image_arm64": ref}


def test_configured_pins_keep_architecture_specific_digests(tmp_path):
    assert resolve(tmp_path, **PINS) == {
        "source": "core",
        "image_x64": f"{IMAGE}:x64-v1.0.42@{DIGEST}",
        "image_arm64": f"{IMAGE}:arm64-v1.0.42@{PINS['LINUX_CI_IMAGE_DIGEST_ARM64']}",
    }


def test_published_manifest_takes_priority_over_pr_image(tmp_path):
    ref = f"{IMAGE}:v1.0.99@{DIGEST}"
    assert resolve(tmp_path, BUILT_IMAGE=ref, PR_DIGEST=DIGEST, **PINS)["image_x64"] == ref


def test_pr_image_takes_priority_over_core(tmp_path):
    ref = f"{IMAGE}:pr-123-abc@{DIGEST}"
    assert resolve(tmp_path, PR_DIGEST=DIGEST, **PINS)["image_arm64"] == ref


@pytest.mark.parametrize("missing", PINS)
def test_incomplete_configuration_names_missing_variable(tmp_path, missing):
    assert missing in resolve(tmp_path, **{**PINS, missing: ""})


@pytest.mark.parametrize("overrides", [
    {"FORK_PR": "false"},
    {"RUN_ID": ""},
    {"CORE_DIGEST": "sha256:abc"},
    {**PINS, "LINUX_CI_IMAGE_VERSION": "bad tag"},
    {**PINS, "LINUX_CI_IMAGE_DIGEST_ARM64": "invalid"},
])
def test_invalid_fallback_fails_before_emitting_outputs(tmp_path, overrides):
    assert "::error::" in resolve(tmp_path, **overrides)
