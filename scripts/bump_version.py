"""Update RIMAPI release metadata without changing dependency versions."""

import argparse
from pathlib import Path
import re
import subprocess


VERSION_FIELDS = {
    "About/About.xml": r"(<modVersion>)([^<]*)(</modVersion>)",
    "About/Manifest.xml": r"(<version>)([^<]*)(</version>)",
    "Source/RIMAPI/RimApi.csproj": r"(<Version>)([^<]*)(</Version>)",
    "docs/_api_macroses/controllers/_meta.yml": r'(?m)^(version:\s*")([^"\n]*)(")',
}


def bump_version(root: Path, version: str, stage: bool = True) -> list[str]:
    if not re.fullmatch(r"\d+\.\d+\.\d+(?:-[A-Za-z0-9]+(?:[.-][A-Za-z0-9]+)*)?", version):
        raise ValueError("Version must be x.y.z or an x.y.z-prerelease version")

    # Validate every input before writing any file. Tool/dependency pins are unrelated.
    updates = {}
    current_versions = []
    for name, pattern in VERSION_FIELDS.items():
        content = (root / name).read_text(encoding="utf-8")
        matches = list(re.finditer(pattern, content))
        if len(matches) != 1:
            raise ValueError(f"Expected exactly one version field in {name}")
        current_versions.append(matches[0].group(2))
        updated = re.sub(pattern, lambda match: match.group(1) + version + match.group(3), content)
        if updated != content:
            updates[name] = updated

    name = "CHANGELOG.md"
    content = (root / name).read_text(encoding="utf-8")
    if len(re.findall(r"(?m)^## \[Unreleased\]\s*$", content)) != 1:
        raise ValueError("Expected exactly one [Unreleased] changelog heading")
    existing = re.search(r"(?m)^## v" + re.escape(version) + r"(?:\s|$)", content)
    if existing:
        if any(current != version for current in current_versions):
            raise ValueError(f"Release {version} already exists in the changelog")
    else:
        updates[name] = content.replace("## [Unreleased]", f"## [Unreleased]\n\n## v{version}", 1)

    for name, content in updates.items():
        (root / name).write_text(content, encoding="utf-8")
    if stage and updates:
        subprocess.run(["git", "add", "--", *updates], cwd=root, check=True)
    return list(updates)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("version", help="New mod version, such as 2.0.0")
    parser.add_argument("--no-stage", action="store_true", help="Leave updated files unstaged")
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[1]
    try:
        changed = bump_version(root, args.version, stage=not args.no_stage)
    except (ValueError, OSError, subprocess.CalledProcessError) as error:
        parser.exit(1, f"Cannot bump version: {error}\n")
    for name in changed:
        print(f"Updated {name}")
    print(f"RIMAPI {args.version}: {len(changed)} files updated" +
          (" (not staged)." if args.no_stage else "; inspect the staged diff before committing."))


if __name__ == "__main__":
    main()
