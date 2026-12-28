"""Assemble SCUT Wired from a clean checkout on Windows x64. Python 3.10+."""
from __future__ import annotations

import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
from tempfile import TemporaryDirectory
import zipfile

ROOT = Path(__file__).resolve().parents[1]
CORE = ROOT / "core"
UPSTREAM = "c945f2d6410eac510c77f8a59c92d157728a9111"
ARCHIVE = "drcom4scut-0.6.1-scut23-x64.zip"
BINARY = "drcom4scut.exe"
MAX_PACKAGE = 8 * 1024 * 1024
CS_INPUTS = ("Check.cs", "Dashboard.cs", "Engine.cs", "Npcap.cs", "NpcapGuide.cs", "Program.cs",
             "NetworkChange.cs", "NetworkGuide.cs", "WiredNetwork.cs", "NetworkChecks.cs",
             "Diagnosis.cs", "Probe.cs", "DiagnosticView.cs", "DiagnosticChecks.cs",
             "Session.cs", "Shared.cs", "Storage.cs", "Wired.ico", "build.cmd")
PIN = re.compile(rb'(public const string Checksum=")[0-9a-f]{64}(";)')
LICENSES = ("LICENSE", "COPYING3")


def sha(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def assemble(stage: Path, binary: bytes, toolchain: str) -> str:
    """Write the core package and pin only the disposable copy of Storage.cs."""
    if not 100_000 <= len(binary) <= 40_000_000:
        raise ValueError("Unexpected core size (see src/Engine.cs)")
    source = (ROOT / "src/Storage.cs").read_bytes()
    if f'FileName="{ARCHIVE}"'.encode() not in source or len(PIN.findall(source)) != 1:
        raise ValueError("Expected a single package pin and a matching archive filename")
    info = {
        "upstream": "SeaLoong/drcom4scut",
        "source_commit": UPSTREAM,
        "changes": "SCUT Wired 2.3 core, see core/LOCAL-CHANGES.md",
        "toolchain": toolchain,
        "binary_sha256": sha(binary),
    }
    archive = stage / ARCHIVE
    entries = {BINARY: binary, **{n: (CORE / n).read_bytes() for n in LICENSES},
               "BUILD-INFO.json": (json.dumps(info, indent=2) + "\n").encode()}
    with zipfile.ZipFile(archive, "x") as z:
        for name, data in entries.items():
            member = zipfile.ZipInfo(name, date_time=(1980, 1, 1, 0, 0, 0))
            member.create_system = 0
            z.writestr(member, data, compress_type=zipfile.ZIP_DEFLATED, compresslevel=9)
    if archive.stat().st_size > MAX_PACKAGE:
        raise ValueError("Core archive exceeds the desktop client's 8 MiB limit")
    digest = sha(archive.read_bytes())
    dest = stage / "src"
    dest.mkdir()
    for filename in CS_INPUTS:
        if filename != "Storage.cs":
            shutil.copyfile(ROOT / "src" / filename, dest / filename)
    (dest / "Storage.cs").write_bytes(
        PIN.sub(lambda m: m[1] + digest.encode("ascii") + m[2], source)
    )
    return digest


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--sdk", required=True, type=Path,
                        help="Npcap SDK root containing Lib/x64")
    parser.add_argument("--target", default="x86_64-pc-windows-msvc",
                        choices=("x86_64-pc-windows-msvc", "x86_64-pc-windows-gnu"))
    parser.add_argument("--test", action="store_true", help="Run the desktop offline checks")
    args = parser.parse_args()
    if os.name != "nt":
        parser.error("Run the build on Windows x64 with .NET Framework 4.8")
    sdk = args.sdk.resolve() / "Lib" / "x64"
    for filename in ("Packet.lib", "wpcap.lib"):
        if not (sdk / filename).is_file():
            parser.error(f"Missing Npcap SDK import library: {sdk / filename}")
    env = os.environ.copy()
    env["LIBPCAP_LIBDIR"] = str(sdk)
    env["LIB"] = str(sdk) + os.pathsep + env.get("LIB", "")
    # Keep paths with spaces intact even when the GNU toolchain is selected.
    if args.target.endswith("-gnu"):
        opts = env.get("CARGO_ENCODED_RUSTFLAGS")
        if opts is None:
            opts = "\x1f".join(env.get("RUSTFLAGS", "").split())
        env["CARGO_ENCODED_RUSTFLAGS"] = (opts + "\x1f" if opts else "") + "-Lnative=" + str(sdk)
    target = CORE / "target"
    subprocess.run(["cargo", "build", "--release", "--locked", "--bin", "drcom4scut",
                    "--target", args.target, "--target-dir", str(target)],
                   cwd=CORE, check=True, env=env)
    binary = (target / args.target / "release" / BINARY).read_bytes()
    compiler = subprocess.check_output(["rustc", "--version"], cwd=CORE, text=True).strip()
    dest = ROOT / "dist"
    dest.mkdir(exist_ok=True)
    with TemporaryDirectory(prefix="staging-", dir=dest) as tmp:
        stage = Path(tmp)
        digest = assemble(stage, binary, f"{compiler} {args.target}")
        command = r"src\build.cmd" + (" test" if args.test else "")
        subprocess.run(["cmd.exe", "/d", "/c", command], cwd=stage, check=True)
        if sha((stage / ARCHIVE).read_bytes()) != digest:
            raise ValueError("The core archive changed during the desktop build")
        for name in LICENSES:
            shutil.copyfile(ROOT / name, dest / name)
        for name in (ARCHIVE, "Wired.exe"):
            os.replace(stage / name, dest / name)
    print(f"Built {dest / 'Wired.exe'}\n{ARCHIVE}  SHA-256  {digest}")


if __name__ == "__main__":
    main()
