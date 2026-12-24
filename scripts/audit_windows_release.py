#!/usr/bin/env python3
"""Read-only Windows release privacy gate (Python standard library only).

Examples:
  python -B scripts/audit_windows_release.py --directory STAGING
  python -B scripts/audit_windows_release.py --archive APP.zip --installer Setup.exe --payload APP.zip
  python -B scripts/audit_windows_release.py --archive APP.msix --deny-values-file PRIVATE.json

PRIVATE.json is a UTF-8 JSON array of nonempty strings. Its values, matches and
exception details are never printed. No decryption, extraction or AppData access
is performed. A pass proves only these structural/content checks, not that the
application cannot reuse an existing user's external profile. Run in clean CI.
Installer checks require the exact payload ZIP bytes to be embedded verbatim;
other installer formats fail closed and need a format-aware verifier.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import mmap
import os
from pathlib import Path, PurePosixPath
import re
import stat
import sys
import zipfile

MAX_FILE = 256 * 1024 * 1024
MAX_TOTAL = 2 * 1024 * 1024 * 1024
MAX_ENTRIES = 100000
CHUNK = 1024 * 1024
# Verified byte-for-byte against public NuGet packages Microsoft.WindowsAppSDK.WinUI
# and Microsoft.WindowsAppSDK.AI 2.7.2, runtimes-framework/win-x64/native.
# SDK upgrades must explicitly review and update these exact-path hashes.
SDK_HASHES = {
    'microsoft.ui.xaml/assets/map.html': '1c48985f80bf626fabe1b7e2be7d7c53c271c5f75f5800eba47587505d73f99d',
    'workloads.json': '520ac5806e5ecd9c1e7d0705d39a1d13308a90d3d69a6477887903a015c0c440',
    'workloads.365.json': '0c8d58b1fbe553942ca56be06fd0c9f867fbbc013816e74db29335ec4a16e778',
    'workloads.cpg.json': '7ad84327a123ca7a93e93fead345b17da1ba55b69e0f476aebcb30ad00047fa6',
    'workloads.j32.json': '850e01c9806f1e4a7ed6f5940fe2aa68980b4c85413303e6e0094650bcf870ec',
    'workloads.lnl.json': '258dfde1099dfbc56904dc913efb87c1ab13556a743d0ce37b704590717d1654',
    'workloads.qnn.json': 'f9e41f66344d93cec67d49170b299b79404e554feb51406ff67acb1b31c91d41',
    'workloads.stx.json': 'ca7dcaea3bd653170a13fca37b9257cdbbf67f5446a4cbcc00a16d9932bede04',
}
DATA_NAMES = {
    'cookies', 'cookies-journal', 'login data', 'login data-journal',
    'local state', 'preferences', 'secure preferences', 'history', 'history-journal',
    'credentials.bin', 'session.json', 'mail-session.bin', 'mobile-campus-token.txt',
    'chaoxing.session.bin', 'zhihuishu.session.bin', 'grades.json', 'schedule.json',
    'active-semester.txt', 'preferences.json', 'reminders.json', 'course-notes.json',
    'portal-balance-hidden.txt',
}
DATA_DIRS = {
    'webview2', 'ebwebview', 'user data', 'userdata', 'appdata', 'localappdata',
    'cache', 'caches', 'code cache', 'gpucache', 'service worker', 'local storage',
    'session storage', 'indexeddb', 'network', 'session', 'sessions', 'credentials', 'schedules', 'chaoxing',
    'profiles', '.git', '.vs', 'obj', 'tests', 'testresults',
}
DENY_EXT = {'.pfx', '.p12', '.key', '.pem', '.log', '.db', '.sqlite', '.sqlite3',
            '.dmp', '.dump', '.pdb', '.bak', '.tmp', '.cookie', '.cookies', '.binlog'}
RUNTIME_EXT = {'.dll', '.exe', '.winmd', '.pri', '.nativepri', '.mui', '.manifest'}
ASSET_DIRS = {'map', 'dorm', 'holidays', 'open_source', 'images', 'splash', 'licenses'}
JSON_DIRS = {'map', 'dorm', 'holidays', 'open_source'}
ASSET_EXT = {'.png', '.jpg', '.jpeg', '.webp', '.gif', '.svg', '.ico', '.css',
             '.js', '.html', '.htm', '.txt', '.md', '.license', '.json', '.geojson'}
CONTENT_MARKERS = (
    b'-----BEGIN PRIVATE KEY-----', b'-----BEGIN RSA PRIVATE KEY-----',
    b'-----BEGIN EC PRIVATE KEY-----', b'# Netscape HTTP Cookie File',
)
LOCALE = re.compile(r'[a-z]{2,3}(?:-[a-z0-9]{2,8})*\Z')


class Audit:
    def __init__(self, deny_values=()):
        self.values = tuple(deny_values)
        self.needles = tuple(dict.fromkeys(v.encode(enc) for v in self.values
                                           for enc in ('utf-8', 'utf-16le')))
        self.markers = tuple(dict.fromkeys(CONTENT_MARKERS + tuple(
            m.decode('ascii').encode('utf-16le') for m in CONTENT_MARKERS)))
        self.findings = set()
        self.files = 0
        self.total = 0
        self.expected_hashes = {}

    def safe(self, value):
        text = str(value)
        # A forbidden value may itself occur in a filename. Redact it there too.
        for value in sorted(self.values, key=len, reverse=True):
            text = text.replace(value, '<redacted>')
        return text

    def flag(self, path, category):
        self.findings.add((self.safe(path), category))

    def check_path(self, label, relative, is_dir=False):
        # Treat both separators as Windows separators on every host.
        raw = relative.replace('\\', '/')
        parts = raw.split('/')
        if is_dir and parts and parts[-1] == '':
            parts.pop()
        if (not parts or any(p in ('', '.', '..') for p in parts)
                or raw.startswith('/') or any(':' in p or '\x00' in p for p in parts)
                or any(p.endswith((' ', '.')) for p in parts)):
            self.flag(label, 'unsafe-path')
            return False
        lowered = [p.casefold() for p in parts]
        # Portable archives may contain one conventional application root.
        if lowered[0] == 'mychu' and len(parts) > 1:
            lowered = lowered[1:]
        leaf = lowered[-1]
        if any(p in DATA_DIRS or p.endswith('.webview2') for p in lowered[:-1 if not is_dir else None]):
            self.flag(label, 'user-data-directory')
            return False
        if is_dir:
            if leaf in DATA_DIRS or leaf.endswith('.webview2'):
                self.flag(label, 'user-data-directory')
                return False
            return True
        if (leaf in DATA_NAMES or leaf.startswith(('credentials.', 'mail-session.', 'mobile-campus-token.'))
                or leaf.endswith(('.session.bin', '.db-wal', '.db-shm', '.sqlite-wal', '.sqlite-shm'))):
            self.flag(label, 'user-state-file')
            return False
        sdk_key = '/'.join(lowered)
        if sdk_key in SDK_HASHES:
            self.expected_hashes[label] = SDK_HASHES[sdk_key]
            return True
        ext = PurePosixPath(leaf).suffix
        if ext in DENY_EXT:
            self.flag(label, 'private-or-development-file')
            return False
        if ext == '.json':
            allowed = (len(lowered) >= 3 and lowered[0] == 'assets' and lowered[1] in JSON_DIRS)
            allowed = allowed or (len(lowered) == 1 and leaf.endswith(('.deps.json', '.runtimeconfig.json')))
            if not allowed:
                self.flag(label, 'unapproved-json')
                return False
            return True
        runtime_location = (len(lowered) == 1 or
                            all(p == 'microsoft.ui.xaml' or LOCALE.fullmatch(p) for p in lowered[:-1]))
        if ext in RUNTIME_EXT and runtime_location:
            return True
        if ext == '.license' and len(lowered) == 1:
            return True
        if len(lowered) >= 3 and lowered[0] == 'assets' and lowered[1] in ASSET_DIRS and (ext in ASSET_EXT or leaf in {'license', 'notice', 'copying'}):
            return True
        # Exact framework-owned resources shipped by the current WinUI runtime.
        # Do not allow arbitrary HTML/JS or JSON beneath framework directories.
        if lowered == ['microsoft.ui.xaml', 'assets', 'noiseasset_256x256_png.png']:
            return True
        if len(lowered) == 2 and lowered[0] == 'assets' and (ext in {'.png', '.ico'} or leaf in {'changelog.md', 'windows_changelog.md'}):
            return True
        if len(lowered) == 1 and leaf in {'appxmanifest.xml', 'appxblockmap.xml', 'appxsignature.p7x', '[content_types].xml'}:
            return True
        if len(lowered) == 2 and lowered[0] == 'appxmetadata' and leaf == 'codeintegrity.cat':
            return True
        self.flag(label, 'not-allowlisted')
        return False

    def scan(self, stream, label, expected_size=None):
        overlap = max((len(n) for n in self.needles + self.markers), default=1) - 1
        carry = b''
        count = 0
        digest = hashlib.sha256()
        seen_private = seen_marker = False
        while True:
            chunk = stream.read(CHUNK)
            if not chunk:
                break
            count += len(chunk)
            digest.update(chunk)
            self.total += len(chunk)
            if count > MAX_FILE or self.total > MAX_TOTAL:
                self.flag(label, 'scan-size-limit')
                return
            data = carry + chunk
            if not seen_private and any(n in data for n in self.needles):
                self.flag(label, 'denied-content')
                seen_private = True
            if not seen_marker and any(n in data for n in self.markers):
                self.flag(label, 'private-material-marker')
                seen_marker = True
            carry = data[-overlap:] if overlap else b''
        if label in self.expected_hashes and digest.hexdigest() != self.expected_hashes[label]:
            self.flag(label, 'sdk-resource-hash-mismatch')
        if expected_size is not None and count != expected_size:
            self.flag(label, 'size-mismatch')
        self.files += 1

    def directory(self, root):
        root = Path(root)
        if not root.is_dir() or root.is_symlink() or is_reparse(root):
            self.flag(root, 'invalid-directory')
            return
        entries = 0
        try:
            for current, dirs, files in os.walk(root, followlinks=False, onerror=lambda _: self.flag(root, 'directory-read-error')):
                for name in list(dirs):
                    path = Path(current, name)
                    relative = path.relative_to(root).as_posix()
                    if path.is_symlink() or is_reparse(path):
                        self.flag(relative, 'link-or-reparse-point')
                        dirs.remove(name)
                    elif not self.check_path(relative, relative, True):
                        dirs.remove(name)
                for name in files:
                    entries += 1
                    if entries > MAX_ENTRIES:
                        self.flag(root, 'entry-count-limit')
                        return
                    path = Path(current, name)
                    relative = path.relative_to(root).as_posix()
                    self.check_path(relative, relative)
                    if path.is_symlink() or is_reparse(path) or not stat.S_ISREG(path.stat().st_mode):
                        self.flag(relative, 'link-or-special-file')
                        continue
                    with path.open('rb') as stream:
                        self.scan(stream, relative, path.stat().st_size)
            if entries == 0:
                self.flag(root, 'empty-directory')
        except Exception:
            self.flag(root, 'directory-read-error')

    def archive(self, path):
        try:
            with zipfile.ZipFile(path) as archive:
                entries = archive.infolist()
                if not entries or not any(not entry.is_dir() for entry in entries):
                    self.flag(path, 'empty-archive')
                if len(entries) > MAX_ENTRIES:
                    self.flag(path, 'entry-count-limit')
                    return
                seen = set()
                total = 0
                for entry in entries:
                    label = str(path) + '!' + entry.filename
                    # Case-insensitive duplicate names are ambiguous on Windows.
                    canonical = entry.filename.replace('\\', '/').rstrip('/').casefold()
                    if canonical in seen:
                        self.flag(label, 'duplicate-entry')
                    seen.add(canonical)
                    self.check_path(label, entry.filename, entry.is_dir())
                    mode = entry.external_attr >> 16
                    if stat.S_ISLNK(mode) or mode & 0x400:  # Unix symlink / Windows reparse
                        self.flag(label, 'link-or-reparse-point')
                    if entry.flag_bits & 1:
                        self.flag(label, 'encrypted-uninspectable-entry')
                        continue
                    if entry.is_dir():
                        continue
                    total += entry.file_size
                    if (entry.file_size > MAX_FILE or total > MAX_TOTAL or
                            entry.file_size > max(entry.compress_size, 1) * 2000):
                        self.flag(label, 'archive-size-limit')
                        continue
                    try:
                        with archive.open(entry) as stream:
                            self.scan(stream, label, entry.file_size)
                    except Exception:
                        self.flag(label, 'entry-read-error')
        except Exception:
            self.flag(path, 'invalid-or-unreadable-archive')

    def installer(self, installer, payload):
        if not payload:
            self.flag(installer, 'installer-requires-exact-payload')
            return
        try:
            size = Path(payload).stat().st_size
            if size == 0 or size > MAX_FILE:
                self.flag(installer, 'payload-size-limit')
                return
            payload_bytes = Path(payload).read_bytes()
            # Compare every byte, not just a ZIP signature or a filename/hash string.
            # Memory mapping avoids quadratic overlapping copies for large payloads.
            with Path(installer).open('rb') as stream:
                if os.fstat(stream.fileno()).st_size == 0:
                    found = False
                else:
                    with mmap.mmap(stream.fileno(), 0, access=mmap.ACCESS_READ) as mapped:
                        found = mapped.find(payload_bytes) >= 0
            if not found:
                self.flag(installer, 'exact-payload-not-embedded')
            # Scan the complete installer too, including data outside the payload.
            # Unusually large installers fail closed under the ordinary size cap.
            with Path(installer).open('rb') as stream:
                self.scan(stream, str(installer))
        except Exception:
            self.flag(installer, 'installer-or-payload-read-error')


def is_reparse(path):
    return bool(getattr(path.lstat(), 'st_file_attributes', 0) & 0x400)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ('directory', 'archive', 'installer'):
        parser.add_argument('--' + name, action='append', default=[])
    parser.add_argument('--payload')
    parser.add_argument('--deny-values-file')
    args = parser.parse_args(argv)
    if not (args.directory or args.archive or args.installer or args.payload):
        parser.error('at least one audit input is required')
    values = []
    if args.deny_values_file:
        try:
            # Deliberately never include parser exception messages or input bytes.
            with open(args.deny_values_file, encoding='utf-8-sig') as stream:
                values = json.load(stream)
            if (not isinstance(values, list) or
                    any(not isinstance(v, str) or not v for v in values) or
                    len(values) > 10000 or sum(len(v) for v in values) > 1024 * 1024):
                raise ValueError()
        except Exception:
            print(json.dumps({'ok': False, 'findings': [{'path': '<configuration>', 'category': 'invalid-private-values-file'}]}))
            return 2
    audit = Audit(values)
    for directory in args.directory:
        audit.directory(directory)
    archives = list(dict.fromkeys(args.archive + ([args.payload] if args.payload else [])))
    for archive in archives:
        audit.archive(archive)
    for installer in args.installer:
        audit.installer(installer, args.payload)
    print(json.dumps({'ok': not audit.findings, 'files_scanned': audit.files,
                      'findings': [{'path': p, 'category': c} for p, c in sorted(audit.findings)]},
                     ensure_ascii=True))
    return 1 if audit.findings else 0


if __name__ == '__main__':
    try:
        sys.exit(main())
    except (KeyboardInterrupt, BrokenPipeError):
        sys.exit(2)
    except Exception:
        print('{"ok": false, "findings": [{"path": "<audit>", "category": "audit-error"}]}')
        sys.exit(2)
