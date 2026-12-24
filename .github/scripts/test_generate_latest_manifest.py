#!/usr/bin/env python3
from __future__ import annotations

import json
import sys
import tempfile
import unittest
from pathlib import Path

SCRIPT_DIR = Path(__file__).resolve().parent
if str(SCRIPT_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPT_DIR))

import generate_latest_manifest as glm  # noqa: E402


class GenerateLatestManifestTests(unittest.TestCase):
    def test_excludes_latest_json_and_sorts_assets(self) -> None:
        dmg_sha = "A" * 64
        release = {
            "tag_name": "v0.2.0",
            "name": "GitX v0.2.0",
            "body": "Release notes",
            "html_url": "https://github.com/zcnovice/GitX/releases/tag/v0.2.0",
            "published_at": "2026-12-24T00:00:00Z",
            "draft": False,
            "prerelease": False,
            "assets": [
                {
                    "name": "latest.json",
                    "browser_download_url": "https://github.com/zcnovice/GitX/releases/download/v0.2.0/latest.json",
                    "size": 500,
                    "content_type": "application/json",
                },
                {
                    "name": "GitX-v0.2.0.dmg",
                    "browser_download_url": "https://github.com/zcnovice/GitX/releases/download/v0.2.0/GitX-v0.2.0.dmg",
                    "size": 12345,
                    "content_type": "application/x-apple-diskimage",
                    "digest": f"sha256:{dmg_sha}",
                },
                {
                    "name": "GitX-v0.2.0-Windows-x64.exe",
                    "browser_download_url": "https://github.com/zcnovice/GitX/releases/download/v0.2.0/GitX-v0.2.0-Windows-x64.exe",
                    "size": 67890,
                    "content_type": "application/octet-stream",
                },
            ],
        }

        manifest = glm.build_manifest(release)
        self.assertEqual(manifest["schema_version"], 1)
        self.assertEqual(manifest["tag_name"], "v0.2.0")
        self.assertEqual(
            [a["name"] for a in manifest["assets"]],
            ["GitX-v0.2.0-Windows-x64.exe", "GitX-v0.2.0.dmg"],
        )
        self.assertNotIn("digest", manifest["assets"][0])
        self.assertEqual(manifest["assets"][1]["digest"], f"sha256:{dmg_sha.lower()}")

    def test_fills_missing_digest_from_sha256_sidecar(self) -> None:
        win_sha = "0123456789ABCDEF" * 4
        with tempfile.TemporaryDirectory() as tmp:
            tmp_path = Path(tmp)
            input_path = tmp_path / "release.json"
            output_path = tmp_path / "latest.json"
            sidecar_path = tmp_path / "GitX-v0.2.0-Windows-x64.exe.sha256"
            sidecar_path.write_text(f"{win_sha}  GitX-v0.2.0-Windows-x64.exe", encoding="ascii")

            release = {
                "tag_name": "v0.2.0",
                "name": "GitX v0.2.0",
                "body": "notes",
                "html_url": "https://github.com/zcnovice/GitX/releases/tag/v0.2.0",
                "published_at": "2026-12-24T00:00:00Z",
                "draft": False,
                "prerelease": False,
                "assets": [
                    {
                        "name": "GitX-v0.2.0-Windows-x64.exe",
                        "browser_download_url": "https://github.com/zcnovice/GitX/releases/download/v0.2.0/GitX-v0.2.0-Windows-x64.exe",
                        "size": 67890,
                    }
                ],
            }
            input_path.write_text(json.dumps(release), encoding="utf-8")

            rc = glm.main(
                [
                    "--input",
                    str(input_path),
                    "--output",
                    str(output_path),
                    "--sha256-dir",
                    str(tmp_path),
                ]
            )
            self.assertEqual(rc, 0)
            parsed = json.loads(output_path.read_text(encoding="utf-8"))
            self.assertEqual(parsed["assets"][0]["digest"], f"sha256:{win_sha.lower()}")

    def test_preserves_existing_digest_over_sidecar(self) -> None:
        existing_sha = "b" * 64
        sidecar_sha = "c" * 64
        with tempfile.TemporaryDirectory() as tmp:
            tmp_path = Path(tmp)
            (tmp_path / "GitX-v0.2.0-Windows-x64.exe.sha256").write_text(
                f"{sidecar_sha}  GitX-v0.2.0-Windows-x64.exe", encoding="ascii"
            )
            release = {
                "tag_name": "v0.2.0",
                "html_url": "https://github.com/zcnovice/GitX/releases/tag/v0.2.0",
                "draft": False,
                "prerelease": False,
                "assets": [
                    {
                        "name": "GitX-v0.2.0-Windows-x64.exe",
                        "browser_download_url": "https://github.com/zcnovice/GitX/releases/download/v0.2.0/GitX-v0.2.0-Windows-x64.exe",
                        "size": 123,
                        "digest": f"sha256:{existing_sha}",
                    }
                ],
            }
            manifest = glm.build_manifest(release, sha256_dir=tmp_path)
            self.assertEqual(manifest["assets"][0]["digest"], f"sha256:{existing_sha}")

    def test_rejects_draft_and_prerelease_by_default(self) -> None:
        base = {
            "tag_name": "v0.2.0",
            "html_url": "https://github.com/zcnovice/GitX/releases/tag/v0.2.0",
            "assets": [],
        }
        with self.assertRaises(ValueError):
            glm.build_manifest({**base, "draft": True, "prerelease": False})
        with self.assertRaises(ValueError):
            glm.build_manifest({**base, "draft": False, "prerelease": True})
        allowed = glm.build_manifest({**base, "draft": False, "prerelease": True}, allow_prerelease=True)
        self.assertTrue(allowed["prerelease"])


if __name__ == "__main__":
    unittest.main()
