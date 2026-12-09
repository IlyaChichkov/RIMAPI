"""Live screenshot regression checks against an already loaded, visible test map.

Run: uv run --with pillow python tests/test_camera_screenshots.py --output /tmp/rimapi-shots
Does not load/save games or change the camera. Native file checks require host access.
"""

import argparse
import base64
from concurrent.futures import ThreadPoolExecutor
import io
import json
from pathlib import Path
import time
import urllib.error
import urllib.request

from PIL import Image, ImageStat


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--url", default="http://127.0.0.1:8765")
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    records = []
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))

    def call(body, path="/api/v1/camera/screenshot", raw=None):
        payload = raw if raw is not None else json.dumps(body).encode()
        req = urllib.request.Request(args.url.rstrip("/") + path, data=payload,
                                     headers={"Content-Type": "application/json"})
        started = time.monotonic()
        try:
            with opener.open(req, timeout=30) as response:
                status, result = response.status, json.load(response)
        except urllib.error.HTTPError as error:
            status, result = error.code, json.load(error)
        return status, result, round(time.monotonic() - started, 3)

    def capture(name, body, expected_size=None):
        status, result, elapsed = call(body)
        assert status == 200 and result["success"], (name, status, result)
        data = result["data"]
        uri = data["image"].pop("data_uri")
        header, encoded = uri.split(",", 1)
        content = base64.b64decode(encoded, validate=True)
        metadata = data["metadata"]
        with Image.open(io.BytesIO(content)) as image:
            image.load()
            assert image.size == (metadata["width"], metadata["height"])
            if expected_size:
                assert image.size == expected_size, (name, image.size)
            expected_format = "PNG" if metadata["format"] == "png" else "JPEG"
            assert image.format == expected_format
            assert header == f'data:image/{metadata["format"]};base64'
            assert len(content) == metadata["size_bytes"]
            assert max(ImageStat.Stat(image.convert("RGB")).stddev) > 3, "Uniform/black image"
        assert data["game_context"]["current_tick"] >= 0
        suffix = ".png" if metadata["format"] == "png" else ".jpg"
        (args.output / (name + suffix)).write_bytes(content)
        records.append({"name": name, "status": status, "seconds": elapsed, "response": result})
        print(name, status, len(content), flush=True)
        return len(content)

    capture("png-ui", {"format": "png", "hide_ui": False})
    capture("png-hidden", {"format": "png", "hide_ui": True})
    capture("png-ui-restored", {"format": "png", "hide_ui": False})
    capture("png-resized", {"format": "PNG", "width": 640, "height": 360}, (640, 360))
    capture("jpeg-default", {}, None)
    low = capture("jpeg-low", {"format": "jpg", "quality": 10, "width": 640, "height": 360}, (640, 360))
    high = capture("jpeg-high", {"format": "jpeg", "quality": 95, "width": 640, "height": 360}, (640, 360))
    assert high > low, "JPEG quality has no effect"
    capture("size-clamped", {"format": "png", "width": 1, "height": -1}, (16, 16))
    capture("null-body", None)

    for name, body, path, raw in [
        ("bad-format", {"format": "gif"}, "/api/v1/camera/screenshot", None),
        ("bad-json", None, "/api/v1/camera/screenshot", b'{"width":'),
        ("native-traversal", {"file_name": "../escape"}, "/api/v1/camera/screenshot/native", None),
        ("native-partial-position", {"center_x": 10}, "/api/v1/camera/screenshot/native", None),
        ("native-invalid-zoom", {"center_x": 10, "center_z": 10, "zoom_level": 0}, "/api/v1/camera/screenshot/native", None),
    ]:
        status, result, elapsed = call(body, path, raw)
        assert status == 400 and not result["success"], (name, status, result)
        assert result["error_code"] == "validation_error"
        records.append({"name": name, "status": status, "seconds": elapsed, "response": result})
        print(name, status, flush=True)

    # Requests queued in one update must not overwrite each other's shared UI state.
    with ThreadPoolExecutor(max_workers=8) as pool:
        burst = list(pool.map(lambda i: call({"format": "png", "width": 320, "height": 180, "hide_ui": bool(i % 2)}), range(8)))
    statuses = [status for status, _, _ in burst]
    assert 200 in statuses and 409 in statuses, statuses
    assert set(statuses) <= {200, 409}, statuses
    for status, result, elapsed in burst:
        if status == 200:
            result["data"]["image"].pop("data_uri")
        else:
            assert result["error_code"] == "conflict"
        records.append({"name": "concurrent", "status": status, "seconds": elapsed, "response": result})
    capture("after-concurrent-ui", {"format": "png", "hide_ui": False})
    (args.output / "report.json").write_text(json.dumps(records, indent=2), encoding="utf-8")
    print(f"Passed {len(records)} HTTP checks; inspect UI/hidden images and verify native files on the host.")


if __name__ == "__main__":
    main()
