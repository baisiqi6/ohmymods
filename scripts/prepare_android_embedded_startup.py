#!/usr/bin/env python3
"""Prepare the frozen private embedded-resource APK for existing Patcher signing.

Usage: python3 scripts/prepare_android_embedded_startup.py INPUT OUTPUT
The output is unsigned. This is deliberately not a general APK patching tool.
"""
import argparse
import copy
from dataclasses import dataclass
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import struct
import sys
import tempfile
import zipfile

NATIVE_ENTRY = 'lib/arm64-v8a/libil2cpp.so'
METADATA_ENTRY = 'assets/bin/Data/Managed/Metadata/global-metadata.dat'
REPLACEMENT = bytes.fromhex('01000014')
OLD_SIGNATURE = re.compile(r'META-INF/(?:MANIFEST\.MF|[^/]+\.(?:SF|RSA|DSA|EC))', re.I)


@dataclass(frozen=True)
class StartupPatch:
    native_sha256: str
    metadata_sha256: str
    patch_va: int
    patch_offset: int
    original: bytes
    segment_offset: int
    segment_va: int


STARTUP_240 = StartupPatch(
    native_sha256='774871434d39fe5145f05c9dc51101d973f0bf7dc63bba0f062d7c0848104157',
    metadata_sha256='ef1cc0cce412d3f3402cbfcb5a5e2ef1ca0d6ff47c4a90a705909f8301deae19',
    patch_va=0x26306f0, patch_offset=0x262c6f0, original=bytes.fromhex('c04b0236'),
    segment_offset=0x1f4d630, segment_va=0x1f51630,
)
STARTUP_245 = StartupPatch(
    native_sha256='d9f52b08483604a1b56bd0cfc144ad8c5b67fa6af67eaf9d26e1f6c230c2afae',
    metadata_sha256='e83de51f33ce69c40433c02100e30ca815be748aafade368341c5e94941a9f95',
    patch_va=0x2cdfc28, patch_offset=0x2cdbc28, original=bytes.fromhex('604d0236'),
    segment_offset=0x24d0a20, segment_va=0x24d4a20,
)
STARTUP_253 = StartupPatch(
    native_sha256='50615fa2376bf83a1316de9b7905e9190c4951b7c373fa354495090704df346a',
    metadata_sha256='57e5517f20f7dc048533ffa1921da3d7bf01d13b4ece2b39a1a0e085904aeb43',
    patch_va=0x2ce6b20, patch_offset=0x2ce2b20, original=bytes.fromhex('00650236'),
    segment_offset=0x24d2d00, segment_va=0x24d6d00,
)
PROFILES = {
    'installed-base-ef575': ('ef575e6c4fd14a473efd6aeacca61bd22ca4d401ca18721e61f918428d833a4e', STARTUP_240),
    'fulldlc-4b40': ('4b40edd3e7eefb6df43e6777d566bda366179b5e245dd8f20e87810b0b56732d', STARTUP_240),
    'android-245-d6bb': ('d6bb84dc77efda84889fca5bec46ee525a4319f4fdc60fd57a6a8986be269f73', STARTUP_245),
    'android-253-ca4d': ('ca4dc3467f746ae25c7dabdaacdd9f374f99e38fd8f7ba96592670784cf6dca1', STARTUP_253),
}


def resolve_profile(input_sha):
    for name, (sha, _) in PROFILES.items():
        if input_sha == sha:
            return name
    raise ValueError('unsupported input APK SHA256')


def stream_sha256(stream):
    result = hashlib.sha256()
    while chunk := stream.read(1024 * 1024):
        result.update(chunk)
    return result.hexdigest()


def validate_native(data, patch):
    """Check ELF64 little-endian AArch64 and the unique executable target mapping."""
    if len(data) < 64 or data[:7] != b'\x7fELF\x02\x01\x01':
        raise ValueError('native is not ELF64 little-endian version 1')
    header = struct.unpack_from('<16sHHIQQQIHHHHHH', data)
    _, elf_type, machine, version, _, phoff, _, _, ehsize, phsize, phnum, *_ = header
    if (elf_type, machine, version, ehsize, phsize) != (3, 183, 1, 64, 56):
        raise ValueError('unexpected ELF header')
    if phnum < 3 or phoff < 64 or phoff + phsize * phnum > len(data):
        raise ValueError('invalid ELF program header table')
    mappings = []
    for index in range(phnum):
        kind, flags, offset, va, _, size, memsize, _ = struct.unpack_from(
            '<IIQQQQQQ', data, phoff + index * phsize)
        if kind != 1:
            continue
        if size > memsize or offset + size > len(data):
            raise ValueError('invalid ELF PT_LOAD bounds')
        if (flags & 1) and va <= patch.patch_va < va + memsize:
            mappings.append((index, flags, offset, va, size))
    if len(mappings) != 1:
        raise ValueError('patch target not in exactly one executable PT_LOAD')
    index, flags, offset, va, size = mappings[0]
    if (index, flags, offset, va) != (2, 5, patch.segment_offset, patch.segment_va):
        raise ValueError('unexpected executable PT_LOAD mapping')
    if offset + patch.patch_va - va != patch.patch_offset:
        raise ValueError('patch file offset does not match ELF PT_LOAD')
    if not (offset <= patch.patch_offset and patch.patch_offset + 4 <= offset + size):
        raise ValueError('patch outside executable file-backed PT_LOAD')
    if data[patch.patch_offset:patch.patch_offset + 4] != patch.original:
        raise ValueError('unexpected original instruction')
    return {
        'mapping_index': index,
        'segment_file_offset': offset,
        'segment_va': va,
        'segment_file_size': size,
        'segment_flags': flags,
    }


def prepare(source, output):
    source = Path(source)
    output = Path(output)
    if source.resolve() == output.resolve():
        raise ValueError('input and output overlap')
    if os.path.lexists(output):
        raise FileExistsError('output already exists')
    # Hash and ZIP reads use the same open source; no write is made before validation.
    with source.open('rb') as raw:
        input_sha = stream_sha256(raw)
        profile = resolve_profile(input_sha)
        _, patch = PROFILES[profile]
        raw.seek(0)
        with zipfile.ZipFile(raw) as original:
            try:
                native = original.read(NATIVE_ENTRY)
                with original.open(METADATA_ENTRY) as metadata:
                    metadata_sha = stream_sha256(metadata)
            except KeyError as exc:
                raise ValueError('required native or metadata entry missing') from exc
            if hashlib.sha256(native).hexdigest() != patch.native_sha256:
                raise ValueError('unexpected native SHA256')
            if metadata_sha != patch.metadata_sha256:
                raise ValueError('unexpected metadata SHA256')
            native_mapping = validate_native(native, patch)
            patched = bytearray(native)
            patched[patch.patch_offset:patch.patch_offset + 4] = REPLACEMENT
            removed = []
            temporary = None
            try:
                with tempfile.NamedTemporaryFile(dir=output.parent,
                                                 prefix='.' + output.name + '.',
                                                 suffix='.tmp', delete=False) as pending:
                    temporary = Path(pending.name)
                    # A fresh archive omits the APK signing block by construction.
                    with zipfile.ZipFile(pending, 'w', allowZip64=True) as rewritten:
                        rewritten.comment = original.comment
                        for entry in original.infolist():
                            if OLD_SIGNATURE.fullmatch(entry.filename):
                                removed.append(entry.filename)
                                continue
                            info = copy.copy(entry)
                            if entry.filename == NATIVE_ENTRY:
                                rewritten.writestr(info, patched)
                            else:
                                with original.open(entry) as src, rewritten.open(info, 'w') as dst:
                                    shutil.copyfileobj(src, dst, 1024 * 1024)
                    pending.flush()
                    os.fsync(pending.fileno())
                with temporary.open('rb') as result:
                    output_sha = stream_sha256(result)
                # Exclusive atomic publish: even a competing creator is never overwritten.
                os.link(temporary, output)
            finally:
                if temporary is not None:
                    temporary.unlink()
    return {
        'profile': profile,
        'input_sha256': input_sha, 'output_sha256': output_sha,
        'unsigned': True, 'native_entry': NATIVE_ENTRY,
        'native_mapping': native_mapping,
        'patch_offset': hex(patch.patch_offset), 'patch_va': hex(patch.patch_va),
        'original': patch.original.hex(), 'replacement': REPLACEMENT.hex(),
        'removed_signatures': removed,
    }


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('input', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args(argv)
    receipt = prepare(args.input, args.output)
    print(json.dumps(receipt, sort_keys=True))
    return 0


if __name__ == '__main__':
    try:
        sys.exit(main())
    except (OSError, ValueError, zipfile.BadZipFile) as exc:
        print(f'error: {exc}', file=sys.stderr)
        sys.exit(1)
