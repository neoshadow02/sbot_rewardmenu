#!/usr/bin/env python3
"""
Standardized Dual-Package Exporter for sbot_* plugins (Streamer.bot v1.0.7+, schema v24).
Synchronizes byteCode in import.sb & update.sb from main.cs, writes SHA256SUMS,
syncs plugin.catalog.json (version) & README.md (IMPORT_SB block), and self-verifies.
"""
import base64
import gzip
import hashlib
import json
import pathlib
import re
import sys

REPO = pathlib.Path(__file__).resolve().parent.parent
MAIN_CS = REPO / "main.cs"
IMPORT_SB = REPO / "import.sb"
UPDATE_SB = REPO / "update.sb"
SHA256SUMS = REPO / "SHA256SUMS"
README_MD = REPO / "README.md"
CATALOG_JSON = REPO / "plugin.catalog.json"


def encode_sb(obj: dict) -> str:
    json_bytes = json.dumps(obj, separators=(",", ":"), ensure_ascii=False).encode("utf-8")
    payload = b"SBAE" + gzip.compress(json_bytes, compresslevel=9, mtime=0)
    sb = base64.b64encode(payload).decode("ascii")
    if not sb.startswith("U0JBRR+LCAAAAAAA"):
        raise ValueError("Generated SBAE string has invalid header.")
    return sb


def decode_sb(path: pathlib.Path) -> dict:
    raw = path.read_text(encoding="utf-8").strip()
    blob = base64.b64decode(raw)
    if blob[:4] != b"SBAE":
        raise ValueError(f"{path.name}: invalid SBAE magic header")
    return json.loads(gzip.decompress(blob[4:]).decode("utf-8"))


def update_bytecode(obj: dict, b64_code: str) -> int:
    replaced = 0
    for action in obj.get("data", {}).get("actions", []):
        for sa in action.get("subActions", []):
            if "byteCode" in sa and sa["byteCode"]:
                sa["byteCode"] = b64_code
                replaced += 1
    return replaced


def sync_readme(import_sb_text: str) -> None:
    if not README_MD.exists():
        return
    readme = README_MD.read_text(encoding="utf-8")
    pattern = re.compile(
        r"(<!--\s*IMPORT_SB_START\s*-->\s*```[^\n]*\n)(.*?)(\n```\s*<!--\s*IMPORT_SB_END\s*-->)",
        re.DOTALL,
    )
    if pattern.search(readme):
        updated = pattern.sub(lambda m: m.group(1) + import_sb_text + m.group(3), readme, count=1)
        if updated != readme:
            README_MD.write_text(updated, encoding="utf-8", newline="\n")
            print("[OK] Synced README.md IMPORT_SB block")
    else:
        print("[WARN] README.md has no IMPORT_SB_START / IMPORT_SB_END markers")


def sync_catalog(version: str) -> None:
    if not CATALOG_JSON.exists() or not version:
        return
    data = json.loads(CATALOG_JSON.read_text(encoding="utf-8"))
    if data.get("version") != version:
        data["version"] = version
        CATALOG_JSON.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
        print(f"[OK] Synced plugin.catalog.json version -> {version}")


def verify(main_bytes: bytes) -> None:
    main_norm = main_bytes.replace(b"\r\n", b"\n")
    sums = {}
    for line in SHA256SUMS.read_text(encoding="utf-8").splitlines():
        line = line.strip()
        if not line:
            continue
        m = re.match(r"^([0-9a-f]{64})  (\S+)$", line)
        if not m:
            raise ValueError(f"Invalid SHA256SUMS line: {line}")
        sums[m.group(2)] = m.group(1)

    for path in (IMPORT_SB, UPDATE_SB):
        raw = path.read_bytes()
        actual = hashlib.sha256(raw).hexdigest().lower()
        if sums.get(path.name) != actual:
            raise ValueError(f"SHA256 mismatch for {path.name}: {actual} != {sums.get(path.name)}")
        obj = decode_sb(path)
        found = 0
        for action in obj.get("data", {}).get("actions", []):
            for sa in action.get("subActions", []):
                if "byteCode" in sa and sa["byteCode"]:
                    bc = base64.b64decode(sa["byteCode"]).replace(b"\r\n", b"\n")
                    if bc != main_norm:
                        raise ValueError(f"{path.name}: byteCode does not match main.cs")
                    found += 1
        if found == 0:
            raise ValueError(f"{path.name}: no byteCode subAction found")


def main() -> int:
    if not MAIN_CS.exists():
        print(f"[ERROR] Missing {MAIN_CS}", file=sys.stderr)
        return 1

    cs_bytes = MAIN_CS.read_bytes()
    cs_text = cs_bytes.decode("utf-8")
    m = re.search(r'private\s+const\s+string\s+ScriptVersion\s*=\s*"([^"]+)"\s*;', cs_text)
    version = m.group(1) if m else ""
    b64_code = base64.b64encode(cs_bytes).decode("ascii")

    hashes = {}
    import_text = ""
    for path in (IMPORT_SB, UPDATE_SB):
        if not path.exists():
            print(f"[ERROR] Missing {path}", file=sys.stderr)
            return 1
        obj = decode_sb(path)
        if version and isinstance(obj.get("meta"), dict):
            obj["meta"]["version"] = version
        count = update_bytecode(obj, b64_code)
        if count == 0:
            print(f"[ERROR] No byteCode subAction found in {path.name}", file=sys.stderr)
            return 1
        sb_text = encode_sb(obj)
        path.write_text(sb_text, encoding="utf-8", newline="")
        hashes[path.name] = hashlib.sha256(path.read_bytes()).hexdigest().lower()
        if path == IMPORT_SB:
            import_text = sb_text

    sums_text = f"{hashes['import.sb']}  import.sb\n{hashes['update.sb']}  update.sb\n"
    SHA256SUMS.write_text(sums_text, encoding="utf-8", newline="\n")

    sync_catalog(version)
    sync_readme(import_text)
    verify(cs_bytes)

    ver_info = f" (v{version})" if version else ""
    print(f"[OK] Exported import.sb ({len(import_text)} chars), update.sb ({UPDATE_SB.stat().st_size} chars), SHA256SUMS{ver_info}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
