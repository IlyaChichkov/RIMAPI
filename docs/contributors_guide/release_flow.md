# :material-rocket-launch: Release Flow

This document outlines the standard procedure for publishing a new release of RIMAPI. By following these steps, we ensure that version numbers, documentation, and compiled binaries stay perfectly in sync.

!!! info "Prerequisites"
    Before starting a release, ensure that:
    
    * All new features and bug fixes have been tested locally in RimWorld.
    * The Bruno API collection runs successfully against the new build.
    * Documentation for any new endpoints has been added to the respective `_api_macroses/controllers/` YAML files.

---

## 1. Update the Changelog
Before bumping the version, finalize the `CHANGELOG.md`. 

1. Review the `## [Unreleased]` section.
2. Ensure all significant changes (Features, Fixes, Breaking Changes) are accurately categorized.
3. Keep the `[Unreleased]` header in place: the version bump script creates the release section. Add today's date to the generated version header after running it (e.g., `## v2.0.0 - 2026-12-11`).

## 2. Format and Validate API Documentation
Before finalizing the release, ensure all YAML documentation is properly formatted, HTTP methods are synced, and no endpoints are missing or undocumented.

Use distinct YAML keys for methods sharing a path, for example
`GET /api/v1/map/zone/growing` and `POST /api/v1/map/zone/growing`.
The strict loader rejects duplicate keys, and validation compares method/path pairs.

Run the read-only checks from the repository root:

```bash
python3 -m unittest discover -s tests -p test_api_docs.py
python3 scripts/docs/mkdocs_check_api.py
```

If formatting or method corrections are necessary, run
`scripts/docs/mkdocs_format_yaml.py` and `scripts/docs/mkdocs_fix_yaml_methods.py`
in a disposable copy first, inspect their diff, then validate the release source.
Build the documentation with the dependencies in `.github/workflows/deploy.yml`.

## 3. Run the Version Bump Script
RimAPI uses a Python script to enforce a "Single Source of Truth" for versioning. You do not need to manually edit XML or C# files.

From the root directory of the repository, run the bump script with your new version number:

```bash
python scripts/bump_version.py 2.0.0
```

What this script does automatically:

- Updates <modVersion> in About/About.xml
- Updates <version> in About/Manifest.xml
- Updates <Version> in Source/RIMAPI/RimApi.csproj
- Updates the documentation metadata in docs/_api_macroses/controllers/_meta.yml
- Creates a version heading beneath `[Unreleased]` in CHANGELOG.md
- Stages only the metadata/changelog files it changed; inspect the staged diff before committing. Use `--no-stage` to leave them unstaged
- Preserves unrelated dependency/tool versions, validates inputs before writing, and does not duplicate an existing release heading

## 4. Build and Package the Mod

RIMAPI 2.0 targets **RimWorld 1.7 only**. Install the .NET 10 SDK and build:

```bash
dotnet build Source/RIMAPI/RimApi.csproj -c Release
python scripts/package_release.py --version 2.0.0 --output dist
```

`Debug` and `Release` both write to `1.7/Assemblies/`; `Release-1.7` is retained as a release alias. The old `Release-1.5` and `Release-1.6` configurations are rejected. Harmony 3 and the game assemblies are provided by the game and Harmony mod.

The packaging script checks the tag version against mod metadata and requires all eight runtime DLLs: RIMAPI, Newtonsoft.Json, WatsonWebserver, IpMatcher, RegexMatcher, UrlMatcher, Timestamps and Caching. The ZIP contains only `1.7/Assemblies/`, mod metadata, translations, license, README/changelog and matching release notes when present. It never includes stale `1.5/` or `1.6/` output directories from a developer's machine.

Keep [RIMAPI 1.12.0](https://github.com/IlyaChichkov/RIMAPI/releases/tag/v1.12.0) available as the last release for RimWorld 1.5 and 1.6. A mod version bump does not change the HTTP API version: compatible endpoints remain under `/api/v1`.

## 5. Merge and Tag

Once the script finishes, inspect the staged changes, add the changelog date, build for RimWorld 1.7 and commit on the release preparation branch:

```bash

# Commit the version bump
git commit -m "chore: prepare v2.0.0 release"
```

Push `develop` after approval and open a `develop` → `master` PR titled `Release v2.0.0`. Squash-merge the PR. Fetch the merged result and, after approval, create the annotated tag **on `origin/master`** and push it:

```bash
git fetch origin
git tag -a v2.0.0 -m "Release v2.0.0" origin/master
git push origin v2.0.0
```

Check the release workflow and download its ZIP. Verify that the ZIP contains only `1.7/Assemblies/` and that the folder includes RIMAPI, Newtonsoft.Json, WatsonWebserver, IpMatcher, RegexMatcher, UrlMatcher, Timestamps and Caching DLLs. Steam Workshop uploads are performed manually by the maintainer.

## 6. Synchronize develop

After the release, merge the squash commit back into `develop` so the next release has a shared base. Merge and push after approval:

```bash
git switch develop
git merge origin/master --no-ff -m "chore: sync develop with squash merge v2.0.0"
git push origin develop
```
