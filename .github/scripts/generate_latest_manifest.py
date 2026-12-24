#!/usr/bin/env python3
"""Generate the static latest.json update manifest from a GitHub Release JSON payload."""

from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path
from typing import Any

SHA256_HEX_RE = re.compile(r"^[0-9a-fA-F]{64}$")
MANIFEST_ASSET_NAME = "latest.json"


def normalize_sha256_digest(value: Any) -> str | None:
    if not isinstance(value, str):
        return None
    raw = value.strip()
    if raw.lower().startswith("sha256:"):
        raw = raw[len("sha256:") :].strip()
    if SHA256_HEX_RE.match(raw):
        return f"sha256:{raw.lower()}"
    return None


def read_sha256_sidecar(sha256_dir: Path | None, asset_name: str) -> str | None:
    if sha256_dir is None:
        return None
    sidecar = sha256_dir / f"{asset_name}.sha256"
    if not sidecar.is_file():
        return None
    text = sidecar.read_text(encoding="utf-8").strip()
    if not text:
        return None
    first_token = text.split()[0]
    return normalize_sha256_digest(first_token)


def build_manifest(
    release: dict[str, Any],
    *,
    sha256_dir: Path | None = None,
    allow_prerelease: bool = False,
) -> dict[str, Any]:
    if release.get("draft"):
        raise ValueError("Refusing to generate manifest for a draft release.")
    if release.get("prerelease") and not allow_prerelease:
        raise ValueError("Refusing to generate manifest for a prerelease.")

    tag_name = str(release.get("tag_name") or "").strip()
    html_url = str(release.get("html_url") or "").strip()
    if not tag_name:
        raise ValueError("Release payload is missing tag_name.")
    if not html_url:
        raise ValueError("Release payload is missing html_url.")

    raw_assets = release.get("assets") or []
    assets: list[dict[str, Any]] = []
    for raw in raw_assets:
        if not isinstance(raw, dict):
            continue
        name = str(raw.get("name") or "").strip()
        if not name or name == MANIFEST_ASSET_NAME:
            continue
        download_url = str(raw.get("browser_download_url") or "").strip()
        if not download_url:
            continue
        entry: dict[str, Any] = {
            "name": name,
            "browser_download_url": download_url,
            "size": int(raw.get("size") or 0),
        }
        content_type = raw.get("content_type")
        if isinstance(content_type, str) and content_type.strip():
            entry["content_type"] = content_type.strip()
        digest = normalize_sha256_digest(raw.get("digest")) or read_sha256_sidecar(sha256_dir, name)
        if digest:
            entry["digest"] = digest
        assets.append(entry)

    assets.sort(key=lambda item: item["name"])

    return {
        "schema_version": 1,
        "tag_name": tag_name,
        "name": release.get("name"),
        "body": release.get("body") or "",
        "html_url": html_url,
        "published_at": release.get("published_at"),
        "draft": False,
        "prerelease": bool(release.get("prerelease")),
        "assets": assets,
    }


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--input", required=True, type=Path, help="Path to GitHub Release JSON file")
    parser.add_argument("--output", required=True, type=Path, help="Path to output latest.json")
    parser.add_argument(
        "--sha256-dir",
        type=Path,
        default=None,
        help="Optional directory containing <asset-name>.sha256 sidecar files",
    )
    parser.add_argument(
        "--allow-prerelease",
        action="store_true",
        help="Allow generating manifest from a prerelease",
    )
    args = parser.parse_args(argv)

    try:
        release = json.loads(args.input.read_text(encoding="utf-8"))
        if not isinstance(release, dict):
            raise ValueError("Input JSON root must be an object.")
        manifest = build_manifest(
            release,
            sha256_dir=args.sha256_dir,
            allow_prerelease=args.allow_prerelease,
        )
    except Exception as exc:
        print(f"error: {exc}", file=sys.stderr)
        return 1

    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(manifest, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
