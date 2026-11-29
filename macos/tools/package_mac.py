# -*- coding: utf-8 -*-
"""Package WinIslands for macOS.

Input:  macos/build/publish-macos11/<rid> (.NET 7, macOS 11+)
Output: one DMG per chip, and both support macOS 11 Big Sur and later.

    macOS:  macos/dist/<version>/WinIslands-<version>-for-MacOS-Apple-Silicon.dmg
            macos/dist/<version>/WinIslands-<version>-for-MacOS-Intel.dmg
    other:  macos/dist/<version>/WinIslands-<version>-for-MacOS-<chip>.zip (smoke test)

Each DMG contains exactly one self-contained app:

    WinIslands-...-for-MacOS-Apple-Silicon.dmg -> WinIslands (Apple Silicon).app (osx-arm64)
    WinIslands-...-for-MacOS-Intel.dmg         -> WinIslands (Intel).app         (osx-x64)

Both are built from the net7.0 target, so each app supports macOS 11 Big Sur
and later. The script uses Developer ID signing and Apple notarization when the
required environment variables are present. Without them it creates ad-hoc
signed builds for local development; release automation passes
--require-signing and fails instead of publishing an ad-hoc artifact.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import zipfile
from datetime import datetime, timezone
from pathlib import Path

import macho_sign
from check_min_macos import verify_application

ROOT = Path(__file__).resolve().parent.parent
CSPROJ = ROOT / 'src' / 'WinIslands.Mac' / 'WinIslands.Mac.csproj'
ICNS = ROOT / 'src' / 'WinIslands.Mac' / 'Assets' / 'AppIcon.icns'
ENTITLEMENTS = ROOT / 'tools' / 'WinIslands.entitlements'
PUBLISH_ROOT = ROOT / 'build' / 'publish-macos11'
DEFAULT_OUTPUT = ROOT / 'dist'
MIN_MACOS = '11.0'
INSTALL_NOTE_NAME = '安装说明.txt'
PACKAGE_TARGETS = (
    ('osx-arm64', 'WinIslands (Apple Silicon)', 'com.winislands.mac',
     'Apple-Silicon', 'Apple 芯片（M1 / M2 / M3 / M4）'),
    ('osx-x64', 'WinIslands (Intel)', 'com.winislands.mac.intel',
     'Intel', 'Intel 芯片'),
)

FILE_ATTR = 0o100755 << 16
FILE_NOEXEC_ATTR = 0o100644 << 16
DIR_ATTR = (0o40755 << 16) | 0x10
TXT_ATTR = 0o100644 << 16

def install_note(app_name: str, chip: str) -> str:
    """Per-package install note: each DMG ships exactly one app."""
    return f"""WinIslands for macOS 安装说明

1. 本安装包适用于 {chip}，请把「{app_name}.app」拖入「应用程序」文件夹。
   本版本支持 macOS 11 Big Sur 及以上，无需单独安装 .NET 运行时。
2. 若首次打开出现系统安全性提示，请前往「系统设置 → 隐私与安全性」点击「仍要打开」，
   或右键点击 App 选择「打开」。正式版经 Developer ID 签名与 Apple 公证后不会出现
   「已损坏」提示；本地 ad-hoc 签名仅用于开发测试。
3. 打开后应用驻留在菜单栏（Dock 图标），点击菜单栏图标即可显示/隐藏灵动岛。
4. 媒体控制支持 Apple Music 与 Spotify，需要在「系统设置 → 隐私与安全性 → 自动化」
   中允许 WinIslands 控制对应应用。Cider 通过本地 HTTP API 连接。

文件校验值见 Release 页面的 SHA256SUMS.txt。
"""




def read_version() -> str:
    match = re.search(r'<Version>([^<]+)</Version>', CSPROJ.read_text(encoding='utf-8'))
    if not match:
        raise SystemExit(f'Cannot find <Version> in {CSPROJ}')
    return match.group(1).strip()


def info_plist(version: str, min_macos: str, bundle_id: str) -> str:
    return f'''<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key><string>WinIslands</string>
    <key>CFBundleDisplayName</key><string>WinIslands</string>
    <key>CFBundleIdentifier</key><string>{bundle_id}</string>
    <key>CFBundleVersion</key><string>{version}</string>
    <key>CFBundleShortVersionString</key><string>{version}</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleExecutable</key><string>WinIslands</string>
    <key>CFBundleIconFile</key><string>AppIcon</string>
    <key>CFBundleInfoDictionaryVersion</key><string>6.0</string>
    <key>LSMinimumSystemVersion</key><string>{min_macos}</string>
    <key>NSHighResolutionCapable</key><true/>
    <key>LSUIElement</key><true/>
    <key>NSAppleEventsUsageDescription</key><string>WinIslands uses Apple Events to read and control your music player.</string>
</dict>
</plist>
'''


def redact_command(command: list[str]) -> list[str]:
    redacted = list(command)
    for index, _ in enumerate(redacted):
        if index > 0 and redacted[index - 1] in ('--password', '-p', '/p'):
            redacted[index] = '***'
    return redacted


def run(command: list[str], *, capture_output: bool = False, check: bool = True):
    print('  $', ' '.join(redact_command(command)), flush=True)
    return subprocess.run(command, check=check, text=True,
                          capture_output=capture_output)


def notarization_credentials() -> tuple[str, str, str]:
    apple_id = os.environ.get('APPLE_ID', '').strip()
    team_id = os.environ.get('APPLE_TEAM_ID', '').strip()
    password = os.environ.get('APPLE_APP_PASSWORD', '').strip()
    missing = [name for name, value in (
        ('APPLE_ID', apple_id), ('APPLE_TEAM_ID', team_id),
        ('APPLE_APP_PASSWORD', password)) if not value]
    if missing:
        raise SystemExit('Missing Apple notarization credentials: ' + ', '.join(missing))
    return apple_id, team_id, password


def resolve_identity(identity: str | None, require_signing: bool) -> str | None:
    identity = (identity or '').strip() or None
    if require_signing:
        if sys.platform != 'darwin':
            raise SystemExit('--require-signing must run on macOS.')
        if not identity:
            raise SystemExit('MACOS_SIGN_IDENTITY is required for a signed release.')
        notarization_credentials()
    elif identity:
        # Partial credentials are always an error; silently producing an
        # unnotarized bundle is the failure mode this release gate prevents.
        notarization_credentials()
    return identity


def ensure_ad_hoc_signed(macos_dir: Path) -> None:
    """Sign thin Mach-O executables when cross-compiling on Windows/Linux."""
    signed = 0
    for path in sorted(macos_dir.iterdir()):
        if not path.is_file():
            continue
        result = macho_sign.analyze_file(str(path))
        if result is None:
            continue
        if isinstance(result, list):
            for cputype, info in result:
                if not info['signed'] or not info['valid']:
                    raise SystemExit(f'FAT binary signature is invalid: {path.name} [{cputype}]')
            continue
        info = result
        if info['signed'] and info['valid']:
            continue
        if info['filetype'] != 2:  # MH_EXECUTE
            raise SystemExit(f'Unsigned non-executable Mach-O: {path.name}')
        info = macho_sign.sign_file(str(path), ident=path.stem)
        if not info['valid']:
            raise SystemExit(f'ad-hoc signing failed: {path.name}')
        print(f'    ad-hoc signed {path.name}')
        signed += 1
    if not signed:
        print('    all Mach-O files already carry a valid signature')


def iter_macho_files(app: Path):
    contents = app / 'Contents'
    files = [path for path in contents.rglob('*') if path.is_file() and is_macho(path)]
    # Nested libraries must be sealed before the containing bundle.
    return sorted(files, key=lambda path: len(path.parts), reverse=True)


def signing_details(path: Path) -> str:
    result = run(['codesign', '--display', '--verbose=4', str(path)],
                 capture_output=True, check=False)
    output = ((result.stdout or '') + (result.stderr or '')).strip()
    return output


def sign_app(app: Path, identity: str | None) -> dict:
    if sys.platform != 'darwin':
        if identity:
            raise SystemExit('Developer ID signing requires macOS.')
        ensure_ad_hoc_signed(app / 'Contents' / 'MacOS')
        return {'mode': 'ad-hoc', 'verified': True, 'crossBuilt': True}

    if identity:
        if not ENTITLEMENTS.is_file():
            raise SystemExit(f'Entitlements file not found: {ENTITLEMENTS}')
        for binary in iter_macho_files(app):
            run(['codesign', '--force', '--options', 'runtime', '--timestamp',
                 '--sign', identity, str(binary)])
        run(['codesign', '--force', '--options', 'runtime', '--timestamp',
             '--generate-entitlement-der', '--entitlements', str(ENTITLEMENTS),
             '--sign', identity, str(app)])
        run(['codesign', '--verify', '--deep', '--strict', '--verbose=2', str(app)])
        return {'mode': 'developer-id', 'identity': identity,
                'verified': True, 'details': signing_details(app)}

    # Ad-hoc signing is enough for local development, not for distribution.
    run(['codesign', '--force', '--deep', '--sign', '-', str(app)])
    run(['codesign', '--verify', '--deep', '--strict', '--verbose=2', str(app)])
    return {'mode': 'ad-hoc', 'verified': True}


def is_macho(path: Path) -> bool:
    try:
        with path.open('rb') as handle:
            return handle.read(4) in (
                b'\xcf\xfa\xed\xfe', b'\xce\xfa\xed\xfe',
                b'\xca\xfe\xba\xbe', b'\xca\xfe\xba\xbf',
            )
    except OSError:
        return False


def assemble_app(rid: str, version: str, stage: Path,
                 app_name: str, bundle_id: str) -> Path:
    src = PUBLISH_ROOT / rid
    if not src.is_dir():
        raise SystemExit(f'Missing publish output: {src}. Run dotnet publish first.')
    app = stage / f'{app_name}.app'
    if app.exists():
        shutil.rmtree(app)
    macos = app / 'Contents' / 'MacOS'
    resources = app / 'Contents' / 'Resources'
    macos.mkdir(parents=True)
    resources.mkdir(parents=True)

    count = 0
    for item in src.iterdir():
        if item.name.lower().endswith('.pdb'):
            continue
        target = macos / item.name
        if item.is_dir():
            shutil.copytree(item, target, symlinks=True)
        else:
            shutil.copy2(item, target)
        count += 1
    shutil.copy2(ICNS, resources / 'AppIcon.icns')
    (app / 'Contents' / 'Info.plist').write_text(
        info_plist(version, MIN_MACOS, bundle_id), encoding='utf-8', newline='\n')
    print(f'  {rid}: assembled {count} items -> {app.name}')
    return app


def add_tree(zf: zipfile.ZipFile, base: Path, rel_root: str) -> None:
    root = base / rel_root
    for dirpath, dirnames, filenames in os.walk(root):
        dirnames.sort()
        current = Path(dirpath)
        rel = current.relative_to(base).as_posix()
        if rel != rel_root:
            zinfo = zipfile.ZipInfo(rel + '/')
            zinfo.external_attr = DIR_ATTR
            zf.writestr(zinfo, b'')
        for filename in sorted(filenames):
            file = current / filename
            arc = file.relative_to(base).as_posix()
            zinfo = zipfile.ZipInfo(arc)
            zinfo.compress_type = zipfile.ZIP_DEFLATED
            zinfo._compresslevel = 9
            zinfo.external_attr = FILE_ATTR if is_macho(file) else FILE_NOEXEC_ATTR
            zf.writestr(zinfo, file.read_bytes())


def make_zip(stage: Path, destination: Path) -> None:
    """Fallback used only for local smoke tests outside macOS."""
    destination.unlink(missing_ok=True)
    with zipfile.ZipFile(destination, 'w', zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        for child in sorted(stage.iterdir()):
            if child.is_symlink():
                continue
            if child.is_file():
                zinfo = zipfile.ZipInfo(child.name)
                zinfo.external_attr = TXT_ATTR
                zf.writestr(zinfo, child.read_bytes())
            elif child.is_dir():
                add_tree(zf, stage, child.name)


def make_dmg(stage: Path, destination: Path, version: str) -> None:
    if sys.platform != 'darwin':
        raise SystemExit('DMG creation requires macOS (hdiutil).')
    destination.unlink(missing_ok=True)
    run(['hdiutil', 'create', '-volname', f'WinIslands {version}',
         '-srcfolder', str(stage), '-ov', '-format', 'UDZO', str(destination)])


def submit_notarization(target: Path) -> dict:
    apple_id, team_id, password = notarization_credentials()
    result = run([
        'xcrun', 'notarytool', 'submit', str(target),
        '--apple-id', apple_id, '--team-id', team_id,
        '--password', password, '--wait', '--output-format', 'json',
    ], capture_output=True, check=False)

    raw = (result.stdout or '').strip()
    try:
        payload = json.loads(raw)
    except json.JSONDecodeError as exc:
        detail = raw or (result.stderr or '').strip()
        raise SystemExit(f'notarytool returned unreadable output: {detail}') from exc

    status = payload.get('status')
    if result.returncode != 0 or status != 'Accepted':
        raise SystemExit(
            f'Notarization failed for {target.name}: status={status!r} '
            f'id={payload.get("id", "")} message={payload.get("message", "")} '
            f'log={payload.get("id", "")}')
    return payload


def notarize_dmg(dmg: Path) -> dict:
    payload = submit_notarization(dmg)
    run(['xcrun', 'stapler', 'staple', str(dmg)])
    run(['xcrun', 'stapler', 'validate', str(dmg)])
    run(['spctl', '--assess', '--type', 'open',
         '--context', 'context:primary-signature', '--verbose=4', str(dmg)])
    return payload


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open('rb') as handle:
        for chunk in iter(lambda: handle.read(1 << 20), b''):
            digest.update(chunk)
    return digest.hexdigest()


def update_checksums(path: Path, entries: list[tuple[Path, str]]) -> None:
    """Write checksums for the single macOS artifact and its signature report."""
    existing: dict[str, str] = {}
    if path.is_file():
        for line in path.read_text(encoding='utf-8').splitlines():
            parts = line.split('  ', 1)
            if len(parts) == 2 and parts[0] and parts[1]:
                existing[parts[1]] = parts[0]
    for file, digest in entries:
        existing[file.name] = digest
    path.write_text(''.join(f'{existing[name]}  {name}\n' for name in sorted(existing)),
                    encoding='utf-8', newline='\n')


def main() -> None:
    parser = argparse.ArgumentParser(description='Package WinIslands for macOS')
    parser.add_argument('--version', default=None, help='release version; defaults to csproj Version')
    parser.add_argument('--output-dir', default=None, help='output directory; defaults to macos/dist/<version>')
    parser.add_argument('--identity', default=os.environ.get('MACOS_SIGN_IDENTITY'),
                        help='Developer ID Application identity')
    parser.add_argument('--require-signing', action='store_true',
                        help='fail unless Developer ID signing and notarization credentials are configured')
    args = parser.parse_args()

    version = args.version or read_version()
    if not re.fullmatch(r'\d+\.\d+\.\d+', version):
        raise SystemExit(f'Invalid version: {version}')
    identity = resolve_identity(args.identity, args.require_signing)
    output = Path(args.output_dir) if args.output_dir else DEFAULT_OUTPUT / version
    output.mkdir(parents=True, exist_ok=True)

    print(f'WinIslands macOS packages v{version} (macOS {MIN_MACOS}+, one DMG per chip) -> {output}')
    if not PUBLISH_ROOT.is_dir():
        raise SystemExit(f'Missing publish root: {PUBLISH_ROOT}. Run dotnet publish first.')

    stage_root = ROOT / 'build' / 'package' / 'macos'
    if stage_root.exists():
        shutil.rmtree(stage_root)

    artifacts: list[dict] = []
    all_packages: list[dict] = []
    for rid, app_name, bundle_id, flavor, chip in PACKAGE_TARGETS:
        stage = stage_root / rid
        stage.mkdir(parents=True)
        app = assemble_app(rid, version, stage, app_name, bundle_id)
        try:
            verify_application(app, MIN_MACOS)
        except (OSError, ValueError) as error:
            raise SystemExit(
                f'{rid} package is not compatible with macOS {MIN_MACOS}+: {error}') from error
        signature = sign_app(app, identity)
        package = {
            'rid': rid,
            'app': app.name,
            'bundleIdentifier': bundle_id,
            'minMacOS': MIN_MACOS,
            'signing': signature,
        }
        all_packages.append(package)
        (stage / INSTALL_NOTE_NAME).write_text(
            install_note(app_name, chip), encoding='utf-8', newline='\n')

        if sys.platform == 'darwin':
            applications = stage / 'Applications'
            if applications.is_symlink() or applications.exists():
                applications.unlink()
            applications.symlink_to('/Applications', target_is_directory=True)
            artifact = output / f'WinIslands-{version}-for-MacOS-{flavor}.dmg'
            make_dmg(stage, artifact, f'{version} {flavor.replace("-", " ")}')
            notarization = notarize_dmg(artifact) if identity else None
            kind = 'dmg'
        else:
            artifact = output / f'WinIslands-{version}-for-MacOS-{flavor}.zip'
            make_zip(stage, artifact)
            notarization = None
            kind = 'zip'
            print('  DMG creation requires macOS; wrote a local smoke-test zip instead.')

        digest = sha256(artifact)
        print(f'  {rid}: {artifact.name}: {artifact.stat().st_size / 1048576:.1f} MB')
        artifacts.append({
            'file': artifact.name,
            'kind': kind,
            'flavor': flavor,
            'chip': chip,
            'sha256': digest,
            'notarization': notarization,
            'packages': [package],
        })

    report_path = output / f'WinIslands-{version}-macos-signatures.json'
    report = {
        'schemaVersion': 2,
        'generatedAtUtc': datetime.now(timezone.utc).isoformat(),
        'minimumMacOS': MIN_MACOS,
        'signed': bool(identity),
        'notarized': bool(identity and all(item['kind'] == 'dmg' for item in artifacts)),
        'identity': identity,
        'artifacts': artifacts,
        'packages': all_packages,
    }
    report_path.write_text(json.dumps(report, ensure_ascii=False, indent=2) + '\n',
                           encoding='utf-8', newline='\n')
    print(f'  signature report: {report_path.name}')

    checksum_file = output / 'SHA256SUMS.txt'
    entries = [(output / item['file'], item['sha256']) for item in artifacts]
    entries.append((report_path, sha256(report_path)))
    update_checksums(checksum_file, entries)
    print(f'  checksums: {checksum_file}')


if __name__ == '__main__':
    main()
