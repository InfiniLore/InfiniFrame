"""Check release inputs and packed artifacts without changing any files."""

from __future__ import annotations

import argparse
import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path
from zipfile import BadZipFile, ZipFile

from scripts.validate_package_id_prefix import REPO_ROOT, _extract_package_ids, _load_projects_from_solution_filter

NATIVE_PACKAGE = "InfiniLore.InfiniFrame.NativeBridge"


def check(label: str, actual: str | None, expected: str) -> None:
    if actual != expected:
        raise ValueError(f"{label}: expected {expected!r}, found {actual!r}")


def release_version(props: Path) -> str:
    versions = ET.parse(props).findall("./PropertyGroup/Version")
    version = versions[0].text if len(versions) == 1 else None
    if not version or not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+(?:-[A-Za-z0-9]+[.-][0-9]+)?", version):
        raise ValueError(f"{props}: expected one release version, e.g. 0.100.0 or 0.100.0-preview.1")
    return version


def validate_js_manifest(manifest: Path) -> None:
    # pnpm verifies the resolved catalog and lockfile during the frozen install in CI.
    package = json.loads(manifest.read_text(encoding="utf-8-sig"))
    for field in ("name", "version"):
        value = package.get(field)
        if not isinstance(value, str) or not value:
            raise ValueError(f"{manifest}: missing {field}")
    if manifest.with_name("package-lock.json").exists():
        raise ValueError(f"{manifest}: remove the per-project npm lockfile")
    for section in ("dependencies", "devDependencies", "optionalDependencies"):
        for name, specifier in package.get(section, {}).items():
            check(f"{manifest} {section}.{name}", specifier, "catalog:")
    for field in ("overrides", "allowScripts", "ncu"):
        if field in package:
            raise ValueError(f"{manifest}: configure {field} centrally in pnpm-workspace.yaml")


def release_package_ids() -> set[str]:
    projects = _load_projects_from_solution_filter(REPO_ROOT / "InfiniFrame.GitHubActions.Release.slnf")
    ids = set()
    for project in projects:
        values = _extract_package_ids(project)
        if len(values) != 1 or values[0] in ids:
            raise ValueError(f"{project}: expected one unique PackageId, found {values}")
        ids.add(values[0])
    return ids


def validate_natives(archive: ZipFile, root: Path, version: str) -> None:
    for platform, rid, extension in (("windows", "win", "dll"), ("linux", "linux", "so"), ("osx", "osx", "dylib")):
        for arch in ("x64", "arm64"):
            directory = root / platform / arch / "Release"
            marker = directory / "InfiniFrame.Native.version"
            check(str(marker), marker.read_text(encoding="utf-8").strip(), version)
            files = [f"InfiniFrame.Native.{extension}"]
            if platform == "windows":
                files.append("WebView2Loader.dll")
            for name in files:
                entry = f"runtimes/{rid}-{arch}/native/{name}"
                if entry not in archive.namelist() or archive.read(entry) != (directory / name).read_bytes():
                    raise ValueError(f"{archive.filename}: missing or mismatched {entry}")


def validate_packages(directory: Path, version: str, native_root: Path | None = None) -> None:
    ids = release_package_ids()
    if native_root and NATIVE_PACKAGE not in ids:
        raise ValueError(f"Release solution is missing {NATIVE_PACKAGE}")
    expected = {f"{package_id}.{version}.nupkg": package_id for package_id in ids}
    actual = {p.name for p in directory.glob("*.nupkg")}
    if actual != expected.keys():
        missing = sorted(expected.keys() - actual)
        unexpected = sorted(actual - expected.keys())
        raise ValueError(f"{directory}: missing {missing}, unexpected {unexpected}")

    for filename, package_id in expected.items():
        with ZipFile(directory / filename) as archive:
            specs = [name for name in archive.namelist() if name.endswith(".nuspec")]
            if len(specs) != 1:
                raise ValueError(f"{filename}: expected one .nuspec")
            metadata = ET.fromstring(archive.read(specs[0])).find("{*}metadata")
            if metadata is None:
                raise ValueError(f"{filename}: missing nuspec metadata")
            check(f"{filename} id", metadata.findtext("{*}id"), package_id)
            check(f"{filename} version", metadata.findtext("{*}version"), version)
            for dependency in metadata.findall(".//{*}dependency"):
                dep_id = dependency.get("id")
                if dep_id in ids:
                    check(f"{filename} dependency {dep_id}", dependency.get("version"), version)
            if native_root and package_id == NATIVE_PACKAGE:
                validate_natives(archive, native_root, version)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--version", help="Expected release version")
    parser.add_argument("--tag", help="Expected release tag")
    parser.add_argument("--packages", type=Path, help="Directory containing the packed release")
    parser.add_argument("--native-root", type=Path, help="Compare the packed runtimes with all six native builds")
    args = parser.parse_args()
    if args.native_root and not args.packages:
        parser.error("--native-root requires --packages")

    try:
        version = release_version(REPO_ROOT / "src/Directory.Build.props")
        if args.version is not None:
            check("Release version", version, args.version)
        if args.tag is not None:
            check("Release tag", args.tag, f"v{version}")
        for filename in ("pnpm-workspace.yaml", "pnpm-lock.yaml"):
            if not (REPO_ROOT / filename).is_file():
                raise ValueError(f"Missing workspace file: {filename}")
        for manifest in (
            REPO_ROOT / "docs/package.json",
            REPO_ROOT / "src/InfiniFrame.Js/package.json",
            *REPO_ROOT.glob("examples/WebApp/*/Source/*/package.json"),
            *REPO_ROOT.glob("tests/InfiniAutomationTests.WebApp*/package.json"),
        ):
            validate_js_manifest(manifest)
        if args.packages:
            validate_packages(args.packages, version, args.native_root)
    except (OSError, ValueError, ET.ParseError, BadZipFile) as error:
        print(f"Release validation failed: {error}", file=sys.stderr)
        return 1
    print(f"Release version checks passed for {version}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
