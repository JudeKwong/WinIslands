#!/usr/bin/env python3
"""Sync website/data/releases.json and website/releases.xml from GitHub Releases.

Run from the repository root (or via the release workflow). Only published,
non-draft releases are included; prereleases are marked as the beta channel.
The script uses the public GitHub API and an optional GITHUB_TOKEN for a higher
rate limit, so it works both locally and in CI without extra dependencies.
"""

from __future__ import annotations

import json
import os
import re
import sys
import urllib.request
from datetime import datetime, timezone
from pathlib import Path

REPO = "JudeKwong/WinIslands"
ROOT = Path(__file__).resolve().parents[2]  # repo root
JSON_PATH = ROOT / "website" / "data" / "releases.json"
XML_PATH = ROOT / "website" / "releases.xml"
MAX_RELEASES = 12


def fetch_releases() -> list[dict]:
    request = urllib.request.Request(
        f"https://api.github.com/repos/{REPO}/releases?per_page=30",
        headers={
            "Accept": "application/vnd.github+json",
            "User-Agent": "WinIslands-release-sync",
            **({"Authorization": f"Bearer {os.environ['GITHUB_TOKEN']}"}
               if os.environ.get("GITHUB_TOKEN") else {}),
        },
    )
    with urllib.request.urlopen(request, timeout=30) as response:
        return json.load(response)


def clean_line(line: str) -> str:
    line = line.strip()
    line = re.sub(r"^#{1,6}\s*", "", line)
    line = re.sub(r"^[-*+]\s+", "", line)
    line = re.sub(r"\[([^\]]+)\]\([^)]+\)", r"\1", line)
    line = line.replace("**", "").replace("`", "")
    return line.strip()


def is_notice(line: str) -> bool:
    """Blockquote notices (for example the unsigned-build warning) are not content."""
    return line.strip().startswith(">")


def summarize(body: str) -> tuple[str, list[str]]:
    """Return (summary, highlights) from a markdown release body."""
    content = [line for line in (body or "").splitlines() if not is_notice(line)]
    lines = [clean_line(line) for line in content]
    lines = [line for line in lines if line]
    # Prefer explicit bullet lists; fall back to the lines after the title.
    bullets = [
        clean_line(raw)
        for raw in content
        if raw.strip().startswith(("-", "*", "+"))
    ]
    bullets = [line for line in bullets if line][:8]
    summary = lines[0] if lines else ""
    return summary[:200], bullets or lines[1:5]


def load_existing() -> dict[str, dict]:
    """Load the current feed so curated translations survive a resync."""
    if not JSON_PATH.exists():
        return {}
    try:
        data = json.loads(JSON_PATH.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError):
        return {}
    return {
        entry.get("version"): entry
        for entry in data.get("releases", [])
        if isinstance(entry, dict) and entry.get("version")
    }


def to_entry(release: dict) -> dict:
    tag = (release.get("tag_name") or "").strip()
    version = tag[1:] if tag.startswith("v") else tag
    name = (release.get("name") or tag or version).strip()
    name = re.sub(r"^WinIslands\s+", "", name, flags=re.IGNORECASE).strip()
    summary, highlights = summarize(release.get("body") or "")
    published = release.get("published_at") or release.get("created_at") or ""
    date = published[:10] if published else datetime.now(timezone.utc).date().isoformat()
    return {
        "version": version,
        "date": date,
        "channel": "beta" if release.get("prerelease") else "stable",
        "title": name or f"WinIslands {version}",
        "url": release.get("html_url") or f"https://github.com/{REPO}/releases/tag/{tag}",
        "summary": summary,
        "highlights": highlights,
    }


def rfc822(date: str) -> str:
    try:
        parsed = datetime.fromisoformat(date).replace(tzinfo=timezone.utc)
    except ValueError:
        parsed = datetime.now(timezone.utc)
    return parsed.strftime("%a, %d %b %Y %H:%M:%S GMT")


def xml_escape(value: str) -> str:
    return (value.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")
                 .replace('"', "&quot;"))


def write_json(entries: list[dict]) -> None:
    payload = {
        "updated": datetime.now(timezone.utc).date().isoformat(),
        "repo": REPO,
        "releases": entries,
    }
    JSON_PATH.parent.mkdir(parents=True, exist_ok=True)
    JSON_PATH.write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def write_xml(entries: list[dict]) -> None:
    items = []
    for entry in entries:
        description = " ".join([entry["summary"], *entry["highlights"]]).strip()
        items.append(
            "    <item>\n"
            f"      <title>WinIslands {xml_escape(entry['version'])} — {xml_escape(entry['title'])}</title>\n"
            f"      <link>{xml_escape(entry['url'])}</link>\n"
            f"      <guid isPermaLink=\"true\">{xml_escape(entry['url'])}</guid>\n"
            f"      <pubDate>{rfc822(entry['date'])}</pubDate>\n"
            f"      <category>{entry['channel']}</category>\n"
            f"      <description>{xml_escape(description)}</description>\n"
            "    </item>"
        )
    xml = f"""<?xml version="1.0" encoding="UTF-8"?>
<rss version="2.0" xmlns:atom="http://www.w3.org/2005/Atom">
  <channel>
    <title>WinIslands 更新日志</title>
    <link>https://winislands.judekwong.com/#changelog</link>
    <atom:link href="https://winislands.judekwong.com/releases.xml" rel="self" type="application/rss+xml" />
    <description>WinIslands 正式版更新说明，与 GitHub Releases 同步。</description>
    <language>zh-CN</language>
    <lastBuildDate>{rfc822(entries[0]['date'] if entries else '')}</lastBuildDate>
{chr(10).join(items)}
  </channel>
</rss>
"""
    XML_PATH.write_text(xml, encoding="utf-8")


def main() -> int:
    try:
        releases = fetch_releases()
    except Exception as error:  # network / API failure must never block a release
        print(f"warning: could not fetch GitHub releases: {error}", file=sys.stderr)
        return 0
    existing = load_existing()
    entries = [to_entry(r) for r in releases if not r.get("draft")]
    for entry in entries:
        previous = existing.get(entry["version"]) or {}
        for key in ("titleEn", "summaryEn", "highlightsEn"):
            if key in previous:
                entry[key] = previous[key]
    entries = entries[:MAX_RELEASES]
    write_json(entries)
    write_xml(entries)
    print(f"synced {len(entries)} releases into website/data/releases.json and website/releases.xml")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
