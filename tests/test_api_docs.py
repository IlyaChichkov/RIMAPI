import unittest
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch

import yaml

from scripts.docs.api_yaml import iter_endpoints, load_api_yaml, normalize_controller
from scripts.docs import mkdocs_check_api as checker


class ApiDocumentationTests(unittest.TestCase):
    def test_duplicate_keys_are_rejected(self):
        with self.assertRaises(yaml.constructor.ConstructorError):
            load_api_yaml("/same: {method: GET}\n/same: {method: POST}\n")

    def test_shared_path_retains_both_methods_and_urls(self):
        data = load_api_yaml("GET /same: {desc: Read}\nPOST /same: {desc: Write}\n")
        self.assertEqual([(path, method) for _, path, method, _ in iter_endpoints(data)],
                         [("/same", "GET"), ("/same", "POST")])
        normalized = normalize_controller(data)
        self.assertEqual(len(normalized), 2)
        self.assertTrue(all(entry["path"] == "/same" for entry in normalized.values()))
        self.assertEqual({entry["method"] for entry in normalized.values()}, {"GET", "POST"})

    def test_explicit_method_cannot_conflict_with_qualified_key(self):
        with self.assertRaises(ValueError):
            list(iter_endpoints(load_api_yaml("GET /same: {method: POST}")))

    def test_plain_routes_and_controller_metadata_still_work(self):
        normalized = normalize_controller(load_api_yaml("title: Example\n/read: {method: GET}\n"))
        self.assertEqual(normalized["title"], "Example")
        self.assertEqual(normalized["/read"]["path"], "/read")

    def test_checker_compares_each_method_on_a_shared_path(self):
        with TemporaryDirectory() as directory:
            Path(directory, "ExampleController.cs").write_text(
                '[Get("/same")]\n[Post("/same")]\n', encoding="utf-8")
            with patch.object(checker, "CS_DIRS", [directory]):
                routes = checker.get_csharp_routes()["ExampleController"]
        self.assertEqual(set(routes), {"GET /same", "POST /same"})
        documented = checker._extract_routes(load_api_yaml("POST /same: {method: POST}"))
        self.assertEqual(set(routes) - set(documented), {"GET /same"})


if __name__ == "__main__":
    unittest.main()
