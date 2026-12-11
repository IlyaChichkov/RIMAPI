import json
from pathlib import Path
import subprocess
import tempfile
import unittest

from scripts.bump_version import bump_version


class VersionBumpTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.files = {
            "About/About.xml": "<ModMetaData><modVersion>1.12.0</modVersion></ModMetaData>",
            "About/Manifest.xml": "<Manifest><version>1.12.0</version></Manifest>",
            "Source/RIMAPI/RimApi.csproj": "<Project><PropertyGroup><Version>1.12.0</Version></PropertyGroup></Project>",
            "docs/_api_macroses/controllers/_meta.yml": 'title: RIMAPI\nversion: "1.12.0"\n',
            "CHANGELOG.md": "# Changelog\n## [Unreleased]\n\n### Added\n- A feature.\n\n## v1.12.0\n",
            ".config/dotnet-tools.json": json.dumps({"version": 1, "tools": {"csharpier": {"version": "0.30.0"}}}),
            "unrelated.txt": "owner work",
        }
        for name, content in self.files.items():
            path = self.root / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(content)

    def snapshot(self):
        return {name: (self.root / name).read_bytes() for name in self.files}

    def test_bump_preserves_tool_pins_and_release_history(self):
        changed = bump_version(self.root, "2.0.0", stage=False)
        self.assertEqual(len(changed), 5)
        self.assertEqual((self.root / ".config/dotnet-tools.json").read_text(), self.files[".config/dotnet-tools.json"])
        changelog = (self.root / "CHANGELOG.md").read_text()
        self.assertIn("## [Unreleased]\n\n## v2.0.0\n", changelog)
        self.assertIn("## v1.12.0", changelog)
        before = self.snapshot()
        self.assertEqual(bump_version(self.root, "2.0.0", stage=False), [])
        self.assertEqual(self.snapshot(), before)

    def test_invalid_version_and_incomplete_metadata_make_no_changes(self):
        for version in ["../2.0.0", "v2.0.0", "2.0", "2.0.0\ninvalid"]:
            before = self.snapshot()
            with self.assertRaises(ValueError):
                bump_version(self.root, version, stage=False)
            self.assertEqual(self.snapshot(), before)
        (self.root / "About/Manifest.xml").write_text("<Manifest />")
        before = self.snapshot()
        with self.assertRaises(ValueError):
            bump_version(self.root, "2.0.0", stage=False)
        self.assertEqual(self.snapshot(), before)

    def test_missing_changelog_heading_makes_no_partial_updates(self):
        (self.root / "CHANGELOG.md").write_text("# No unreleased section\n")
        before = self.snapshot()
        with self.assertRaises(ValueError):
            bump_version(self.root, "2.0.0", stage=False)
        self.assertEqual(self.snapshot(), before)

    def test_staging_does_not_include_unrelated_owner_changes(self):
        subprocess.run(["git", "init", "-q"], cwd=self.root, check=True)
        subprocess.run(["git", "add", "--", *self.files], cwd=self.root, check=True)
        subprocess.run(["git", "-c", "user.name=Tests", "-c", "user.email=test@example.invalid",
                        "commit", "-qm", "Initial test repository"], cwd=self.root, check=True)
        (self.root / "unrelated.txt").write_text("owner work changed")
        changed = bump_version(self.root, "2.0.0")
        staged = subprocess.check_output(["git", "diff", "--cached", "--name-only"], cwd=self.root, text=True).splitlines()
        self.assertEqual(set(staged), set(changed))
        self.assertNotIn("unrelated.txt", staged)


if __name__ == "__main__":
    unittest.main()
