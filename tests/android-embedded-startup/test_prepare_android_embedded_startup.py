"""Offline packaging boundaries; synthetic ELF retains the real patch coordinates."""
import contextlib
from dataclasses import replace
import hashlib
import importlib.util
import io
import json
from pathlib import Path
import struct
import tempfile
import unittest
from unittest.mock import patch
import zipfile

SCRIPT = Path(__file__).resolve().parents[2] / 'scripts/prepare_android_embedded_startup.py'
NEW_INPUT_SHA = '4b40edd3e7eefb6df43e6777d566bda366179b5e245dd8f20e87810b0b56732d'
OLD_INPUT_SHA = 'ef575e6c4fd14a473efd6aeacca61bd22ca4d401ca18721e61f918428d833a4e'
INPUT_SHA_245 = 'd6bb84dc77efda84889fca5bec46ee525a4319f4fdc60fd57a6a8986be269f73'
INPUT_SHA_253 = 'ca4dc3467f746ae25c7dabdaacdd9f374f99e38fd8f7ba96592670784cf6dca1'
NATIVE = 'lib/arm64-v8a/libil2cpp.so'
META = 'assets/bin/Data/Managed/Metadata/global-metadata.dat'


def digest(data):
    return hashlib.sha256(data).hexdigest()


def elf(offset, segment_offset, segment_va, instruction):
    data = bytearray(offset + 16)
    struct.pack_into('<16sHHIQQQIHHHHHH', data, 0,
                     b'\x7fELF\x02\x01\x01' + bytes(9), 3, 183, 1, 0,
                     64, 0, 0, 64, 56, 3, 0, 0, 0)
    struct.pack_into('<IIQQQQQQ', data, 64 + 2 * 56,
                     1, 5, segment_offset, segment_va, 0,
                     len(data) - segment_offset, len(data) - segment_offset, 0x1000)
    data[offset:offset + 4] = instruction
    return bytes(data)


def load_packager():
    spec = importlib.util.spec_from_file_location('startup_packager', SCRIPT)
    packager = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(packager)
    return packager


class Packaging240Tests(unittest.TestCase):
    profile = 'fulldlc-4b40'
    native_sha = '774871434d39fe5145f05c9dc51101d973f0bf7dc63bba0f062d7c0848104157'
    metadata_sha = 'ef1cc0cce412d3f3402cbfcb5a5e2ef1ca0d6ff47c4a90a705909f8301deae19'
    offset, va = 0x262c6f0, 0x26306f0
    segment_offset, segment_va = 0x1f4d630, 0x1f51630
    instruction = bytes.fromhex('c04b0236')

    @classmethod
    def setUpClass(cls):
        cls.native = elf(cls.offset, cls.segment_offset, cls.segment_va, cls.instruction)

    def setUp(self):
        self.mod = load_packager()
        _, self.startup = self.mod.PROFILES[self.profile]
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        self.source = self.root / 'input.apk'
        self.output = self.root / 'output.apk'
        self.entries = {
            NATIVE: self.native, META: b'synthetic metadata',
            'assets/game.data': b'game\x00resources',
            'META-INF/MANIFEST.MF': b'old manifest',
            'META-INF/CERT.SF': b'old digest',
            'META-INF/CERT.RSA': b'old rsa',
            'META-INF/CERT.DSA': b'old dsa',
            'META-INF/cert.ec': b'old ec',
            'META-INF/services/example': b'keep service',
            'META-INF/notice.txt': b'keep notice',
        }
        self.make_input()

    def make_input(self):
        with zipfile.ZipFile(self.source, 'w', zipfile.ZIP_DEFLATED) as z:
            for name, data in self.entries.items():
                z.writestr(name, data)
        self.original = self.source.read_bytes()
        self.input_sha = digest(self.original)
        self.patch_spec = replace(self.startup, native_sha256=digest(self.entries[NATIVE]),
                                  metadata_sha256=digest(self.entries[META]))

    def run_helper(self, output=None):
        with patch.dict(self.mod.PROFILES, {self.profile: (self.input_sha, self.patch_spec)}):
            with contextlib.redirect_stdout(io.StringIO()) as stdout:
                code = self.mod.main([str(self.source), str(output or self.output)])
        return code, stdout.getvalue()

    def assert_rejected(self):
        with patch('tempfile.NamedTemporaryFile', side_effect=AssertionError('write before validation')):
            with self.assertRaises(ValueError):
                self.run_helper()
        self.assertEqual(list(self.root.iterdir()), [self.source])
        self.assertEqual(self.source.read_bytes(), self.original)

    def test_only_authorized_native_bytes_change_and_signatures_are_removed(self):
        # Catches an incorrect offset/opcode, dropped resources, or stale signatures.
        self.assertEqual(self.startup.native_sha256, self.native_sha)
        self.assertEqual(self.startup.metadata_sha256, self.metadata_sha)
        code, stdout = self.run_helper()
        self.assertEqual(code, 0)
        receipt = json.loads(stdout)
        self.assertEqual(receipt['profile'], self.profile)
        self.assertTrue(receipt['unsigned'])
        self.assertEqual(receipt['output_sha256'], digest(self.output.read_bytes()))
        self.assertEqual(receipt['patch_va'], hex(self.va))
        self.assertEqual(receipt['patch_offset'], hex(self.offset))
        self.assertEqual(receipt['original'], self.instruction.hex())
        self.assertEqual(receipt['replacement'], '01000014')
        self.assertEqual(receipt['native_mapping'], {
            'mapping_index': 2, 'segment_flags': 5,
            'segment_file_offset': self.segment_offset, 'segment_va': self.segment_va,
            'segment_file_size': len(self.native) - self.segment_offset,
        })
        with zipfile.ZipFile(self.output) as z:
            expected_names = {NATIVE, META, 'assets/game.data',
                              'META-INF/services/example', 'META-INF/notice.txt'}
            self.assertEqual(set(z.namelist()), expected_names)
            result = z.read(NATIVE)
            self.assertEqual(result[:self.offset], self.native[:self.offset])
            self.assertEqual(result[self.offset:self.offset + 4], bytes.fromhex('01000014'))
            self.assertEqual(result[self.offset + 4:], self.native[self.offset + 4:])
            for name in expected_names - {NATIVE}:
                self.assertEqual(z.read(name), self.entries[name])
        self.assertEqual(self.source.read_bytes(), self.original)

    def test_apk_signing_block_not_carried_into_output(self):
        # A well-shaped synthetic v2 signing block sits outside ZIP entries.
        data = bytearray(self.original)
        eocd = data.rfind(b'PK\x05\x06')
        central = struct.unpack_from('<I', data, eocd + 16)[0]
        payload = b'private-old-signer-payload'
        block_size = len(payload) + 24
        block = (struct.pack('<Q', block_size) + payload
                 + struct.pack('<Q', block_size) + b'APK Sig Block 42')
        data[central:central] = block
        struct.pack_into('<I', data, eocd + len(block) + 16, central + len(block))
        self.source.write_bytes(data)
        self.original = bytes(data)
        self.input_sha = digest(data)
        self.run_helper()
        self.assertNotIn(payload, self.output.read_bytes())
        self.assertEqual(self.source.read_bytes(), self.original)
        with zipfile.ZipFile(self.output) as z:
            self.assertEqual(z.read('assets/game.data'), b'game\x00resources')

    def test_missing_required_entry_rejected_before_output_creation(self):
        del self.entries[META]
        with zipfile.ZipFile(self.source, 'w', zipfile.ZIP_DEFLATED) as z:
            for name, data in self.entries.items():
                z.writestr(name, data)
        self.original = self.source.read_bytes()
        self.input_sha = digest(self.original)
        self.assert_rejected()

    def test_unknown_input_hash_rejected_without_output(self):
        self.input_sha = '0' * 64
        self.assert_rejected()

    def test_wrong_native_hash_rejected_without_output(self):
        self.patch_spec = replace(self.patch_spec, native_sha256='0' * 64)
        self.assert_rejected()

    def test_wrong_metadata_hash_rejected_without_output(self):
        self.patch_spec = replace(self.patch_spec, metadata_sha256='0' * 64)
        self.assert_rejected()

    def test_wrong_instruction_rejected_even_if_hashes_match(self):
        data = bytearray(self.native)
        data[self.offset:self.offset + 4] = bytes.fromhex('01000014')
        self.entries[NATIVE] = data
        self.make_input()
        self.assert_rejected()

    def test_invalid_elf_or_mapping_rejected_even_if_hashes_match(self):
        # Covers class, endian, machine, header, executable mapping and file bounds.
        ph = 64 + 2 * 56
        for offset, replacement in [
            (0, b'BAD!'), (4, b'\x01'), (5, b'\x02'),
            (18, b'\x3e\x00'), (54, b'\x00\x00'),
            (ph, struct.pack('<I', 0)),
            (ph + 4, struct.pack('<I', 4)),
            (ph + 4, struct.pack('<I', 7)),
            (ph + 8, struct.pack('<Q', self.segment_offset + 1)),
            (ph + 16, struct.pack('<Q', self.segment_va + 1)),
            (ph + 32, struct.pack('<Q', self.offset - self.segment_offset + 3)),
            (ph + 32, struct.pack('<Q', len(self.native))),
        ]:
            with self.subTest(offset=offset):
                data = bytearray(self.native)
                data[offset:offset+len(replacement)] = replacement
                self.entries[NATIVE] = data
                self.make_input()
                self.assert_rejected()

    def test_same_path_symlink_and_hardlink_rejected(self):
        for kind in ('same', 'symlink', 'hardlink'):
            with self.subTest(kind=kind):
                dest = self.source if kind == 'same' else self.output
                if kind == 'symlink':
                    dest.symlink_to(self.source)
                elif kind == 'hardlink':
                    import os
                    os.link(self.source, dest)
                try:
                    with self.assertRaises((ValueError, OSError)):
                        self.run_helper(dest)
                    self.assertEqual(self.source.read_bytes(), self.original)
                finally:
                    if kind != 'same':
                        dest.unlink()

    def test_existing_output_and_repeat_run_never_overwrite(self):
        self.run_helper()
        saved = self.output.read_bytes()
        with self.assertRaises((ValueError, OSError)):
            self.run_helper()
        self.assertEqual(self.output.read_bytes(), saved)
        self.assertEqual(set(self.root.iterdir()), {self.source, self.output})

    def test_failed_publish_cleans_temp_and_preserves_racing_output(self):
        # os.link is the atomic publication boundary; simulate a competing creator.
        def racing_link(src, dst):
            Path(dst).write_bytes(b'other writer')
            raise FileExistsError('output appeared')
        with patch('os.link', side_effect=racing_link):
            with self.assertRaises(FileExistsError):
                self.run_helper()
        self.assertEqual(self.output.read_bytes(), b'other writer')
        self.assertEqual(set(self.root.iterdir()), {self.source, self.output})
        self.assertEqual(self.source.read_bytes(), self.original)

    def test_failed_zip_write_cleans_temp(self):
        def fail_during_write(*args, **kwargs):
            pending = list(self.root.glob('.output.apk.*.tmp'))
            self.assertEqual(len(pending), 1)
            self.assertTrue(pending[0].is_file())
            raise OSError('disk failure')

        with patch('zipfile.ZipFile.writestr', side_effect=fail_during_write):
            with self.assertRaises(OSError):
                self.run_helper()
        self.assertEqual(list(self.root.iterdir()), [self.source])

    def test_multiple_executable_mappings_covering_target_rejected(self):
        segment_size = len(self.native) - self.segment_offset
        # Reject any second executable PT_LOAD at the VA, even in its zero-filled tail.
        for file_size in (segment_size, self.offset - self.segment_offset):
            with self.subTest(file_size=file_size):
                data = bytearray(self.native)
                struct.pack_into('<IIQQQQQQ', data, 64 + 56,
                                 1, 5, self.segment_offset, self.segment_va, 0,
                                 file_size, segment_size, 0x1000)
                self.entries[NATIVE] = data
                self.make_input()
                self.assert_rejected()

    def test_only_mapping_covers_target_at_wrong_index_rejected(self):
        data = bytearray(self.native)
        data[64 + 56:64 + 2 * 56] = data[64 + 2 * 56:64 + 3 * 56]
        data[64 + 2 * 56:64 + 3 * 56] = bytes(56)
        self.entries[NATIVE] = data
        self.make_input()
        self.assert_rejected()


class Packaging245Tests(Packaging240Tests):
    profile = 'android-245-d6bb'
    native_sha = 'd9f52b08483604a1b56bd0cfc144ad8c5b67fa6af67eaf9d26e1f6c230c2afae'
    metadata_sha = 'e83de51f33ce69c40433c02100e30ca815be748aafade368341c5e94941a9f95'
    offset, va = 0x2cdbc28, 0x2cdfc28
    segment_offset, segment_va = 0x24d0a20, 0x24d4a20
    instruction = bytes.fromhex('604d0236')


class Packaging253Tests(Packaging240Tests):
    profile = 'android-253-ca4d'
    native_sha = '50615fa2376bf83a1316de9b7905e9190c4951b7c373fa354495090704df346a'
    metadata_sha = '57e5517f20f7dc048533ffa1921da3d7bf01d13b4ece2b39a1a0e085904aeb43'
    offset, va = 0x2ce2b20, 0x2ce6b20
    segment_offset, segment_va = 0x24d2d00, 0x24d6d00
    instruction = bytes.fromhex('00650236')


class ProfileTests(unittest.TestCase):
    def test_supported_input_hashes_resolve_to_named_profiles(self):
        mod = load_packager()
        self.assertEqual(mod.resolve_profile(NEW_INPUT_SHA), 'fulldlc-4b40')
        self.assertEqual(mod.resolve_profile(OLD_INPUT_SHA), 'installed-base-ef575')
        self.assertEqual(mod.resolve_profile(INPUT_SHA_245), 'android-245-d6bb')
        self.assertEqual(mod.resolve_profile(INPUT_SHA_253), 'android-253-ca4d')
        self.assertEqual(mod.PROFILES['fulldlc-4b40'][1], mod.PROFILES['installed-base-ef575'][1])

    def test_unknown_profile_rejected(self):
        with self.assertRaises(ValueError):
            load_packager().resolve_profile('0' * 64)


if __name__ == '__main__':
    unittest.main()
