"""Package the RimWorld 1.7 mod, rejecting incomplete or mismatched releases."""

import argparse
from pathlib import Path
import xml.etree.ElementTree as ET
from zipfile import ZIP_DEFLATED, ZipFile


REQUIRED_ASSEMBLIES = {
    "RIMAPI.dll", "Newtonsoft.Json.dll", "WatsonWebserver.dll", "IpMatcher.dll",
    "RegexMatcher.dll", "UrlMatcher.dll", "Timestamps.dll", "Caching.dll",
}


def package_release(root: Path, assemblies: Path, version: str, output: Path) -> Path:
    if not version or any(c not in "0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ.-" for c in version):
        raise ValueError("Invalid release version")
    about = ET.parse(root / "About/About.xml").getroot()
    if [v.text for v in about.findall("supportedVersions/li")] != ["1.7"]:
        raise ValueError("Release metadata must support RimWorld 1.7 only")
    versions = {
        "About.xml": about.findtext("modVersion"),
        "Manifest.xml": ET.parse(root / "About/Manifest.xml").findtext("version"),
        "RimApi.csproj": ET.parse(root / "Source/RIMAPI/RimApi.csproj").findtext("PropertyGroup/Version"),
    }
    if any(v != version for v in versions.values()):
        raise ValueError(f"Tag version {version} does not match mod metadata: {versions}")
    actual = {p.name for p in assemblies.glob("*.dll")}
    missing = REQUIRED_ASSEMBLIES - actual
    if missing:
        raise ValueError(f"Missing runtime dependencies: {', '.join(sorted(missing))}")
    unexpected = actual - REQUIRED_ASSEMBLIES
    if unexpected:
        raise ValueError(f"Unexpected assemblies; use a clean build directory: {', '.join(sorted(unexpected))}")
    output.mkdir(parents=True, exist_ok=True)
    destination = output / f"RIMAPI-{version}.zip"
    with ZipFile(destination, "w", ZIP_DEFLATED) as archive:
        for folder in ("About", "Languages"):
            for path in sorted((root / folder).rglob("*")):
                if path.is_file():
                    archive.write(path, path.relative_to(root).as_posix())
        for name in ("README.md", "CHANGELOG.md", "LICENSE"):
            archive.write(root / name, name)
        release_notes = root / f"RELEASE_NOTES_{version}.md"
        if release_notes.is_file():
            archive.write(release_notes, release_notes.name)
        for path in sorted(assemblies.iterdir()):
            if path.is_file() and path.suffix.lower() in (".dll", ".pdb"):
                archive.write(path, f"1.7/Assemblies/{path.name}")
    return destination


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--version", required=True)
    parser.add_argument("--assemblies", type=Path, default=Path("1.7/Assemblies"))
    parser.add_argument("--output", type=Path, default=Path("."))
    args = parser.parse_args()
    try:
        path = package_release(Path(__file__).resolve().parents[1], args.assemblies, args.version, args.output)
    except (ValueError, OSError, ET.ParseError) as error:
        parser.exit(1, f"Cannot package release: {error}\n")
    print(f"Created {path}")


if __name__ == "__main__":
    main()
