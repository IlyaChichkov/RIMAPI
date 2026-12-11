"""Shared, lossless API documentation loading and route-key parsing."""

import re

import yaml


class UniqueKeyLoader(yaml.SafeLoader):
    def construct_mapping(self, node, deep=False):
        keys = set()
        for key_node, _ in node.value:
            key = self.construct_object(key_node, deep=deep)
            if key in keys:
                raise yaml.constructor.ConstructorError(
                    "API documentation requires unique YAML keys", node.start_mark,
                    f"Duplicate key: {key!r}. Use 'GET /path' and 'POST /path' for shared paths.",
                    key_node.start_mark,
                )
            keys.add(key)
        return super().construct_mapping(node, deep=deep)


def load_api_yaml(stream):
    return yaml.load(stream, Loader=UniqueKeyLoader)


def iter_endpoints(data):
    """Yield (source key, path, method, entry) for plain or method-qualified keys."""
    for key, entry in (data or {}).items():
        if not isinstance(key, str):
            continue
        qualified = re.fullmatch(r"(GET|POST|PUT|DELETE|PATCH|HEAD|OPTIONS)\s+(/.*)", key)
        if not key.startswith("/") and not qualified:
            continue
        path = qualified[2] if qualified else key
        method = entry.get("method", qualified[1] if qualified else "GET").upper()
        if qualified and method != qualified[1]:
            raise ValueError(f"Method in {key!r} conflicts with method: {method}")
        yield key, path, method, entry


def normalize_controller(data):
    """Give templates unique slash-prefixed keys while retaining the real URL."""
    normalized = dict(data or {})
    for key, path, method, entry in iter_endpoints(data):
        normalized.pop(key)
        normalized[path if key.startswith("/") else f"{path}#{method}"] = {
            **entry, "path": path, "method": method,
        }
    return normalized
