import tempfile
import unittest
from pathlib import Path
from zipfile import ZipFile

from scripts.package_release import REQUIRED_ASSEMBLIES, package_release


class ReleasePackagingTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.assemblies = self.root / "compiled"
        self.assemblies.mkdir()
        metadata = {
            "About/About.xml": "<ModMetaData><modVersion>2.0.0</modVersion><supportedVersions><li>1.7</li></supportedVersions></ModMetaData>",
            "About/Manifest.xml": "<Manifest><version>2.0.0</version></Manifest>",
            "Source/RIMAPI/RimApi.csproj": "<Project><PropertyGroup><Version>2.0.0</Version></PropertyGroup></Project>",
            "Languages/English/Keyed/Settings.xml": "<LanguageData />",
            "README.md": "Readme", "CHANGELOG.md": "Changelog", "LICENSE": "License",
            "RELEASE_NOTES_2.0.0.md": "Current release notes",
            "1.5/Assemblies/obsolete.dll": "legacy", "1.6/Assemblies/obsolete.dll": "legacy",
        }
        for name, contents in metadata.items():
            path = self.root / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(contents)
        for name in REQUIRED_ASSEMBLIES:
            (self.assemblies / name).write_bytes(b"test assembly")

    def package(self, version="2.0.0"):
        return package_release(self.root, self.assemblies, version, self.root / "dist")

    def test_complete_release_contains_only_current_runtime_and_mod_files(self):
        with ZipFile(self.package()) as archive:
            names = archive.namelist()
            self.assertEqual({p.split("/")[0] for p in names}, {"About", "Languages", "1.7", "README.md", "CHANGELOG.md", "LICENSE", "RELEASE_NOTES_2.0.0.md"})
            self.assertEqual({Path(p).name for p in names if p.endswith(".dll")}, REQUIRED_ASSEMBLIES)
            self.assertEqual(archive.read("1.7/Assemblies/RIMAPI.dll"), b"test assembly")
            self.assertEqual(archive.read("RELEASE_NOTES_2.0.0.md"), b"Current release notes")

    def test_missing_dependency_rejects_archive(self):
        (self.assemblies / "WatsonWebserver.dll").unlink()
        with self.assertRaisesRegex(ValueError, "Missing runtime dependencies.*WatsonWebserver"):
            self.package()
        self.assertFalse((self.root / "dist").exists())

    def test_game_or_harmony_assemblies_cannot_be_accidentally_shipped(self):
        (self.assemblies / "Assembly-CSharp.dll").write_bytes(b"game reference")
        with self.assertRaisesRegex(ValueError, "Unexpected assemblies"):
            self.package()

    def test_tag_must_match_metadata(self):
        with self.assertRaisesRegex(ValueError, "does not match"):
            self.package("2.0.1")

    def test_legacy_supported_versions_are_rejected(self):
        path = self.root / "About/About.xml"
        path.write_text(path.read_text().replace("<li>1.7</li>", "<li>1.6</li><li>1.7</li>"))
        with self.assertRaisesRegex(ValueError, "1.7 only"):
            self.package()

    def test_version_cannot_escape_output_directory(self):
        with self.assertRaisesRegex(ValueError, "Invalid release version"):
            self.package("../bad")
