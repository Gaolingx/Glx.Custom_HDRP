"""Evidence sealing, protected-asset verification, and SHA256 manifest helpers (LF bytes)."""
import hashlib
import os
import shutil
import sys
from pathlib import Path

REPO_ROOT = Path(r"E:\GitHub\Glx.Custom_HDRP")
PROTECTED = [
    r"Custom_HDRP/Assets/Art/ClassicSponza/HDRPDefaultResources/DefaultSettingsVolumeProfile.asset",
    r"Custom_HDRP/Assets/Art/ClassicSponza/Scenes/Sponza_2.unity",
    r"Custom_HDRP/Assets/Art/ClassicSponza/Scenes/Sponza_2/Scene Settings Profile - Day.asset",
    r"Custom_HDRP/Assets/Art/ClassicSponza/Settings/HDRP/HDRP High Fidelity.asset",
    r"Custom_HDRP/ProjectSettings/GraphicsSettings.asset",
    r"Custom_HDRP/ProjectSettings/QualitySettings.asset",
]
EXTRA_HASH = r"Custom_HDRP/ProjectSettings/ProjectSettings.asset"
MASTER_BACKUP = Path(r"E:\DLSSRR-Evidence\BN-Protected-Backup")


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def protected_hashes():
    return {p: sha256_file(REPO_ROOT / p) for p in PROTECTED}


def write_manifest(path: Path, entries):
    lines = [f"{digest} *{rel}" for rel, digest in sorted(entries.items())]
    path.write_bytes(("\n".join(lines) + "\n").encode("utf-8"))


def ensure_master_backup():
    MASTER_BACKUP.mkdir(parents=True, exist_ok=True)
    for p in PROTECTED:
        dst = MASTER_BACKUP / os.path.basename(p)
        if not dst.exists():
            shutil.copy2(REPO_ROOT / p, dst)


def check_and_restore(before: dict):
    after_raw = protected_hashes()
    changed = [p for p in PROTECTED if after_raw[p] != before[p]]
    restored = []
    for p in changed:
        shutil.copyfile(MASTER_BACKUP / os.path.basename(p), REPO_ROOT / p)
        restored.append(p)
    after = protected_hashes()
    ok = after == before
    return ok, changed, restored, after


def untracked_test_residue():
    # Report untracked entries under Assets/ that look like Unity test leftovers.
    import subprocess
    out = subprocess.run(["git", "status", "--porcelain", "-uall", "--", "Custom_HDRP/Assets"],
                         cwd=REPO_ROOT, capture_output=True, text=True, check=True).stdout
    entries = []
    for line in out.splitlines():
        rel = line[3:].strip()
        if "HDGlobalSetttingsTests_" in rel or rel.startswith("Custom_HDRP/Assets/Temporary"):
            entries.append(rel)
    return entries


def self_seal(directory: Path):
    entries = {}
    for p in sorted(directory.rglob("*")):
        if p.is_file() and p.name != "Evidence.sha256":
            rel = p.relative_to(directory).as_posix()
            entries[rel] = sha256_file(p)
    write_manifest(directory / "Evidence.sha256", entries)
    verify_seal(directory)
    return entries


def verify_seal(directory: Path):
    raw = (directory / "Evidence.sha256").read_bytes()
    assert b"\r" not in raw, f"CRLF found in {directory / 'Evidence.sha256'}"
    for line in raw.decode("utf-8").splitlines():
        digest, rel = line.split(" *", 1)
        actual = sha256_file(directory / rel)
        if actual != digest:
            raise AssertionError(f"Seal mismatch: {rel}")


if __name__ == "__main__":
    cmd = sys.argv[1]
    if cmd == "seal":
        self_seal(Path(sys.argv[2]))
        print("SEAL_OK")
    elif cmd == "verify":
        verify_seal(Path(sys.argv[2]))
        print("VERIFY_OK")
