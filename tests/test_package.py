"""Offline checks for the packaging boundary. No driver, compiler or account."""
import hashlib
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import zipfile

from tools import build


class PackageTests(unittest.TestCase):
    def setUp(self):
        work = tempfile.TemporaryDirectory()
        self.addCleanup(work.cleanup)
        self.stage = Path(work.name)
        self.payload = b"not executable!" * 10_000

    def test_exact_contents_and_pin(self):
        storage = build.ROOT / "src/Storage.cs"
        original = storage.read_bytes()
        digest = build.assemble(self.stage, self.payload, "unit-test")
        archive = self.stage / build.ARCHIVE
        self.assertEqual(hashlib.sha256(archive.read_bytes()).hexdigest(), digest)
        with zipfile.ZipFile(archive) as z:
            self.assertEqual(z.namelist(), [build.BINARY, "LICENSE", "COPYING3", "BUILD-INFO.json"])
            self.assertEqual(z.read(build.BINARY), self.payload)
            info = json.loads(z.read("BUILD-INFO.json"))
            self.assertEqual(info["binary_sha256"], hashlib.sha256(self.payload).hexdigest())
            for name in build.LICENSES:
                self.assertEqual(z.read(name), (build.ROOT / name).read_bytes())
        staged = (self.stage / "src/Storage.cs").read_bytes()
        self.assertIn(f'Checksum="{digest}"'.encode(), staged)
        self.assertEqual(build.PIN.sub(b"", staged), build.PIN.sub(b"", original))
        self.assertEqual(storage.read_bytes(), original)
        self.assertEqual({f.name for f in (self.stage / "src").iterdir()}, set(build.CS_INPUTS))
        self.assertEqual({f.name for f in (self.stage / "src").glob("*.cs")},
                         {f.name for f in (build.ROOT / "src").glob("*.cs")})

    def test_rejects_small_binary(self):
        with self.assertRaises(ValueError):
            build.assemble(self.stage, b"bad", "unit-test")

    def test_rejects_oversized_archive(self):
        with patch.object(build, "MAX_PACKAGE", 1024):
            with self.assertRaisesRegex(ValueError, "8 MiB"):
                build.assemble(self.stage, self.payload, "unit-test")
        self.assertFalse((self.stage / "src").exists())

    def test_rejects_unknown_archive_name(self):
        with patch.object(build, "ARCHIVE", "other.zip"):
            with self.assertRaisesRegex(ValueError, "filename"):
                build.assemble(self.stage, self.payload, "unit-test")

    def test_pins_are_repeatable_for_same_inputs(self):
        other = self.stage / "other"
        other.mkdir()
        self.assertEqual(build.assemble(self.stage, self.payload, "unit-test"),
                         build.assemble(other, self.payload, "unit-test"))


if __name__ == "__main__":
    unittest.main()
