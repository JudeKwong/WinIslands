# -*- coding: utf-8 -*-
"""Verify that every Mach-O binary in a macOS app supports the target macOS.

Run standalone:

    python3 check_min_macos.py path/to/WinIslands.app --maximum 11.0

The release packaging script calls verify_application() before signing, so a
macOS 11 package fails fast if any native library or managed host requires a
newer system than the Info.plist claims.
"""
from __future__ import annotations

import argparse
import struct
import sys
from pathlib import Path

LC_VERSION_MIN_MACOSX = 0x24
LC_BUILD_VERSION = 0x32
MH_MAGIC = 0xFEEDFACE
MH_MAGIC_64 = 0xFEEDFACF
FAT_MAGIC = 0xCAFEBABE


def parse_version(raw: int) -> tuple[int, int, int]:
    return raw >> 16, (raw >> 8) & 0xFF, raw & 0xFF


def format_version(version: tuple[int, int, int]) -> str:
    return '.'.join(str(part) for part in version)


def parse_thin(data: bytes, offset: int) -> list[tuple[int, int, int]] | None:
    if offset + 28 > len(data):
        return None

    little = struct.unpack_from('<I', data, offset)[0]
    big = struct.unpack_from('>I', data, offset)[0]
    if little in (MH_MAGIC, MH_MAGIC_64):
        endian = '<'
        magic = little
    elif big in (MH_MAGIC, MH_MAGIC_64):
        endian = '>'
        magic = big
    else:
        return None

    is_64 = magic == MH_MAGIC_64
    header_size = 32 if is_64 else 28
    if offset + header_size > len(data):
        raise ValueError('truncated Mach-O header')

    ncmds = struct.unpack_from(endian + 'I', data, offset + 16)[0]
    command_offset = offset + header_size
    minimums: list[tuple[int, int, int]] = []
    for _ in range(ncmds):
        if command_offset + 8 > len(data):
            raise ValueError('truncated load command')
        command, command_size = struct.unpack_from(
            endian + 'II', data, command_offset)
        if command_size < 8 or command_offset + command_size > len(data):
            raise ValueError('invalid load command size')
        if command == LC_BUILD_VERSION:
            platform, minos = struct.unpack_from(
                endian + 'II', data, command_offset + 8)
            if platform == 1:  # PLATFORM_MACOS
                minimums.append(parse_version(minos))
        elif command == LC_VERSION_MIN_MACOSX:
            minos = struct.unpack_from(
                endian + 'I', data, command_offset + 8)[0]
            minimums.append(parse_version(minos))
        command_offset += command_size
    return minimums


def parse_macho(path: Path) -> list[tuple[str, tuple[int, int, int]]] | None:
    data = path.read_bytes()
    if len(data) < 28:
        return None

    big_magic = struct.unpack_from('>I', data, 0)[0]
    slices: list[tuple[str, int]] = []
    if big_magic == FAT_MAGIC:
        count = struct.unpack_from('>I', data, 4)[0]
        if count > 64:
            raise ValueError('unreasonable universal binary slice count')
        for index in range(count):
            _, _, offset, _, _ = struct.unpack_from(
                '>IIIII', data, 8 + index * 20)
            slices.append((f'slice-{index}', offset))
    else:
        slices.append(('thin', 0))

    results: list[tuple[str, tuple[int, int, int]]] = []
    found_macho = False
    for label, offset in slices:
        minimums = parse_thin(data, offset)
        if minimums is None:
            continue
        found_macho = True
        for minimum in minimums:
            results.append((label, minimum))
    return results if found_macho else None


def collect_minimums(application: Path) -> tuple[int, list[tuple[str, tuple[int, int, int]]]]:
    files = 0
    minimums: list[tuple[str, tuple[int, int, int]]] = []
    for path in sorted(application.rglob('*')):
        if not path.is_file():
            continue
        try:
            parsed = parse_macho(path)
        except (OSError, ValueError, struct.error) as error:
            raise ValueError(f'{path}: {error}') from error
        if parsed is None:
            continue
        files += 1
        for _, minimum in parsed:
            minimums.append((str(path.relative_to(application)), minimum))
    return files, minimums


def verify_application(application: Path, maximum: str) -> None:
    parts = [int(part) for part in maximum.split('.')]
    if not 1 <= len(parts) <= 3:
        raise ValueError(f'invalid maximum macOS version: {maximum}')
    limit = tuple(parts + [0] * (3 - len(parts)))

    files, minimums = collect_minimums(application)
    if files == 0:
        raise ValueError(f'no Mach-O binaries found under {application}')
    if not minimums:
        raise ValueError(f'Mach-O binaries under {application} declare no minimum macOS version')

    violations = [(name, version) for name, version in minimums if version > limit]
    highest = max(version for _, version in minimums)
    print(f'  Mach-O check: {files} files, highest minimum macOS {format_version(highest)}, '
          f'allowed <= {maximum}')
    if violations:
        details = '\n'.join(
            f'  {name}: requires macOS {format_version(version)}'
            for name, version in violations)
        raise ValueError(f'Mach-O components exceed macOS {maximum}:\n{details}')


def main() -> int:
    parser = argparse.ArgumentParser(
        description='Verify the minimum macOS version of every Mach-O in an app')
    parser.add_argument('application', type=Path,
                        help='path to WinIslands.app or another bundle')
    parser.add_argument('--maximum', required=True,
                        help='highest allowed minimum macOS version, for example 11.0')
    args = parser.parse_args()
    try:
        verify_application(args.application, args.maximum)
    except (OSError, ValueError) as error:
        print(f'error: {error}', file=sys.stderr)
        return 1
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
