#!/usr/bin/env python3
"""Run the macOS app in startup-benchmark mode and enforce budgets.

Usage:
    python3 macos/tools/bench_startup.py --app path/to/WinIslands.app
    python3 macos/tools/bench_startup.py --app macos/build/publish-macos11/osx-arm64

Exit codes: 0 = within budget, 1 = benchmark failed, 2 = over budget.
Pure standard library, no extra dependencies.
"""
from __future__ import annotations

import argparse
import json
import os
import subprocess
import sys
import tempfile

DEFAULT_BUDGET_MS = 12_000
DEFAULT_BUDGET_MIB = 350


# The packaged executable is CFBundleExecutable ("WinIslands"); a bare
# dotnet publish folder keeps the apphost name too. Older drafts referenced
# "WinIslands.Mac", so keep that as a fallback for stale build folders.
CANDIDATE_NAMES = ("WinIslands", "WinIslands.Mac")


def _pick_payload(directory: str) -> str | None:
    for name in CANDIDATE_NAMES:
        candidate = os.path.join(directory, name)
        if os.path.isfile(candidate):
            return candidate
    # Last resort: the first entry that is not a managed assembly. Never pick
    # a .dll (or its .json/.pdb siblings), which would fail to execute.
    for entry in sorted(os.listdir(directory)):
        if entry.endswith((".dll", ".pdb", ".json", ".xml", ".config", ".so", ".dylib")):
            continue
        candidate = os.path.join(directory, entry)
        if os.path.isfile(candidate) and os.access(candidate, os.X_OK):
            return candidate
    return None


def resolve_executable(app: str) -> str:
    if app.endswith(".app") and os.path.isdir(app):
        picked = _pick_payload(os.path.join(app, "Contents", "MacOS"))
        return picked or app
    if os.path.isdir(app):
        picked = _pick_payload(app)
        return picked or app
    return app


def main() -> int:
    parser = argparse.ArgumentParser(description="macOS cold-start / memory benchmark")
    parser.add_argument("--app", required=True, help="path to .app bundle or executable")
    parser.add_argument("--budget-ms", type=int, default=DEFAULT_BUDGET_MS)
    parser.add_argument("--budget-mib", type=int, default=DEFAULT_BUDGET_MIB)
    parser.add_argument("--timeout", type=int, default=60)
    parser.add_argument("--json-out", default="", help="optional copy of the raw report")
    args = parser.parse_args()

    exe = resolve_executable(args.app)
    if not os.path.exists(exe):
        print(f"FAIL: executable not found: {exe}", file=sys.stderr)
        return 1

    with tempfile.TemporaryDirectory(prefix="winislands-bench-") as tmp:
        report_path = os.path.join(tmp, "startup.json")
        try:
            subprocess.run(
                [exe, f"--startup-benchmark={report_path}"],
                check=False,
                timeout=args.timeout,
            )
        except subprocess.TimeoutExpired:
            print(f"FAIL: benchmark timed out after {args.timeout}s", file=sys.stderr)
            return 1
        if not os.path.exists(report_path):
            print("FAIL: app exited without writing a benchmark report", file=sys.stderr)
            return 1
        with open(report_path, encoding="utf-8") as handle:
            report = json.load(handle)
        if args.json_out:
            with open(args.json_out, "w", encoding="utf-8") as handle:
                json.dump(report, handle, indent=2)

    elapsed_ms = int(report.get("elapsed_ms", -1))
    working_set_mib = int(report.get("working_set_bytes", 0)) / (1024 * 1024)
    private_mib = int(report.get("private_memory_bytes", 0)) / (1024 * 1024)
    print(f"elapsed_ms={elapsed_ms} working_set_mib={working_set_mib:.1f} private_mib={private_mib:.1f}")

    failures = []
    if elapsed_ms < 0 or elapsed_ms > args.budget_ms:
        failures.append(f"cold start {elapsed_ms} ms > {args.budget_ms} ms")
    if working_set_mib > args.budget_mib:
        failures.append(f"working set {working_set_mib:.1f} MiB > {args.budget_mib} MiB")
    if failures:
        for failure in failures:
            print(f"FAIL: {failure}", file=sys.stderr)
        return 2
    print("PASS: within startup / memory budget")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
