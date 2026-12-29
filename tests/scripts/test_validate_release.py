from __future__ import annotations

import json
import sys
from pathlib import Path
from zipfile import ZipFile

import pytest

from scripts import validate_release as release


@pytest.mark.parametrize("version", ["0.100.0", "0.100.0-preview.1"])
def test_validate_release_inputs(tmp_path, monkeypatch, version):
    monkeypatch.setattr(release, "REPO_ROOT", tmp_path)
    props = tmp_path / "src/Directory.Build.props"
    props.parent.mkdir()
    original = f"<Project><PropertyGroup><Version>{version}</Version></PropertyGroup></Project>"
    props.write_text(original)
    for project in ("docs", "src/InfiniFrame.Js", "examples/WebApp/App/Source/App", "tests/InfiniAutomationTests.WebApp"):
        directory = tmp_path / project
        directory.mkdir(parents=True)
        package = {"name": "build", "version": "1.2.3", "devDependencies": {"typescript": "catalog:"}}
        (directory / "package.json").write_text(json.dumps(package))
    (tmp_path / "pnpm-workspace.yaml").touch()
    (tmp_path / "pnpm-lock.yaml").touch()

    monkeypatch.setattr(sys, "argv", ["validate_release", "--version", version, "--tag", f"v{version}"])
    assert release.main() == 0
    assert props.read_text() == original
    monkeypatch.setattr(sys, "argv", ["validate_release", "--version", "0.62.1"])
    assert release.main() == 1
    monkeypatch.setattr(sys, "argv", ["validate_release", "--tag", "v0.62.1"])
    assert release.main() == 1


@pytest.mark.parametrize("section", ["dependencies", "devDependencies", "optionalDependencies"])
def test_reject_dependency_outside_catalog(tmp_path, section):
    manifest = tmp_path / "package.json"
    manifest.write_text(json.dumps({"name": "build", "version": "1.2.3", section: {"vite": "^8.4.1"}}))
    with pytest.raises(ValueError, match="vite"):
        release.validate_js_manifest(manifest)


@pytest.mark.parametrize("field", ["overrides", "allowScripts", "ncu"])
def test_reject_local_dependency_policy(tmp_path, field):
    manifest = tmp_path / "package.json"
    manifest.write_text(json.dumps({"name": "build", "version": "1.2.3", field: {}}))
    with pytest.raises(ValueError, match=field):
        release.validate_js_manifest(manifest)


def test_reject_per_project_lockfile(tmp_path):
    manifest = tmp_path / "package.json"
    manifest.write_text(json.dumps({"name": "build", "version": "1.2.3"}))
    (tmp_path / "package-lock.json").touch()
    with pytest.raises(ValueError, match="lockfile"):
        release.validate_js_manifest(manifest)


def test_validate_nuget_packages(tmp_path, monkeypatch):
    monkeypatch.setattr(release, "release_package_ids", lambda: {"Foo", "Foo.Bar"})
    version = "0.100.0"

    def write_package(name, package_id=None, package_version=version, dependency=version):
        with ZipFile(tmp_path / f"{name}.{version}.nupkg", "w") as archive:
            archive.writestr(f"{name}.nuspec", f"""
                <package xmlns="urn:nuget"><metadata>
                  <id>{package_id or name}</id><version>{package_version}</version>
                  <dependencies><group>
                    <dependency id="External" version="4.3.2" />
                    <dependency id="Foo.Bar" version="{dependency}" />
                  </group></dependencies>
                </metadata></package>""")

    write_package("Foo.Bar")
    with pytest.raises(ValueError, match="missing"):
        release.validate_packages(tmp_path, version)
    write_package("Foo")
    release.validate_packages(tmp_path, version)
    write_package("Foo", package_id="Foo.Bar")
    with pytest.raises(ValueError, match="id"):
        release.validate_packages(tmp_path, version)
    write_package("Foo", package_version="0.62.1")
    with pytest.raises(ValueError, match="version"):
        release.validate_packages(tmp_path, version)
    write_package("Foo", dependency="0.62.1")
    with pytest.raises(ValueError, match="dependency Foo.Bar"):
        release.validate_packages(tmp_path, version)
    (tmp_path / "Foo.0.62.1.nupkg").touch()
    with pytest.raises(ValueError, match="unexpected"):
        release.validate_packages(tmp_path, version)


def test_validate_native_builds(tmp_path: Path):
    version = "0.100.0-preview.1"
    package = tmp_path / "NativeBridge.nupkg"
    with ZipFile(package, "w") as archive:
        for arch in ("x64", "arm64"):
            for rid, names in {
                "win": ["InfiniFrame.Native.dll", "WebView2Loader.dll"],
                "linux": ["InfiniFrame.Native.so"],
                "osx": ["InfiniFrame.Native.dylib"],
            }.items():
                directory = tmp_path / ("windows" if rid == "win" else rid) / arch / "Release"
                directory.mkdir(parents=True)
                (directory / "InfiniFrame.Native.version").write_text(version + "\n")
                for name in names:
                    (directory / name).write_text(arch)
                    archive.write(directory / name, f"runtimes/{rid}-{arch}/native/{name}")

    with ZipFile(package) as archive:
        release.validate_natives(archive, tmp_path, version)
        marker = tmp_path / "linux/arm64/Release/InfiniFrame.Native.version"
        marker.unlink()
        with pytest.raises(FileNotFoundError):
            release.validate_natives(archive, tmp_path, version)
        marker.write_text("0.100.0")
        with pytest.raises(ValueError, match="InfiniFrame.Native.version"):
            release.validate_natives(archive, tmp_path, version)
        marker.write_text(version)
        (marker.parent / "InfiniFrame.Native.so").write_text("x64")
        with pytest.raises(ValueError, match="linux-arm64"):
            release.validate_natives(archive, tmp_path, version)
