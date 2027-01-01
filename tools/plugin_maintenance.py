#!/usr/bin/env python3
"""Verify a Fufu/Nana native plugin against the game build and its hook manifest.

The launcher never hard-codes game RVAs: each injected plugin resolves its own AOB
signatures. This tool answers the maintenance questions around that contract:

* Which game version was the plugin built for?
* Does the configured feature surface match the hook manifest?
* Which hashes/guard markers changed after a game or plugin update?
* Is the plugin still safe to enable automatically?

Run with --upx when the plugin is packed. The original files are never modified.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import shutil
import struct
import subprocess
import tempfile
from pathlib import Path
from typing import Any


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest().upper()


def read_text(path: Path) -> str:
    for encoding in ("utf-8-sig", "utf-8", "gb18030"):
        try:
            return path.read_text(encoding=encoding)
        except UnicodeDecodeError:
            continue
    return path.read_text(encoding="utf-8", errors="replace")


def parse_ini(text: str) -> dict[str, dict[str, str]]:
    result: dict[str, dict[str, str]] = {}
    section = ""
    for raw in text.splitlines():
        line = raw.strip()
        if not line or line.startswith((";", "#")):
            continue
        if line.startswith("[") and line.endswith("]"):
            section = line[1:-1].strip()
            result.setdefault(section, {})
            continue
        if "=" not in line or not section:
            continue
        key, value = line.split("=", 1)
        result[section][key.strip()] = value.strip()
    return result


def pe_info(path: Path) -> dict[str, Any]:
    data = path.read_bytes()
    if len(data) < 0x40 or data[:2] != b"MZ":
        return {"valid": False, "error": "missing MZ header"}
    pe_offset = struct.unpack_from("<I", data, 0x3C)[0]
    if data[pe_offset:pe_offset + 4] != b"PE\0\0":
        return {"valid": False, "error": "missing PE signature"}
    machine, section_count = struct.unpack_from("<HH", data, pe_offset + 4)
    optional_size = struct.unpack_from("<H", data, pe_offset + 20)[0]
    characteristics = struct.unpack_from("<H", data, pe_offset + 22)[0]
    optional = pe_offset + 24
    magic = struct.unpack_from("<H", data, optional)[0] if len(data) >= optional + 2 else 0
    size_of_image = struct.unpack_from("<I", data, optional + 56)[0] if len(data) >= optional + 60 else 0
    section_table = optional + optional_size
    sections = []
    for index in range(section_count):
        offset = section_table + index * 40
        if offset + 40 > len(data):
            break
        name = data[offset:offset + 8].rstrip(b"\0").decode("ascii", "replace")
        virtual_size, virtual_address = struct.unpack_from("<II", data, offset + 8)
        raw_size, raw_offset = struct.unpack_from("<II", data, offset + 16)
        sections.append({"name": name, "virtualSize": virtual_size, "virtualAddress": virtual_address,
                         "rawSize": raw_size, "rawOffset": raw_offset})
    return {
        "valid": magic in (0x10B, 0x20B),
        "machine": f"0x{machine:04X}",
        "architecture": {0x8664: "x64", 0x14C: "x86", 0xAA64: "ARM64"}.get(machine, "unknown"),
        "isDll": bool(characteristics & 0x2000),
        "isPe32Plus": magic == 0x20B,
        "sizeOfImage": size_of_image,
        "sections": sections,
        "packed": any(section["name"].upper() in ("UPX0", "UPX1", ".UPX") for section in sections),
    }


def unpack_copy(plugin: Path, upx: Path | None) -> tuple[bytes, str | None]:
    original = plugin.read_bytes()
    info = pe_info(plugin)
    if not info.get("packed") or upx is None:
        return original, None
    if not upx.exists():
        return original, f"upx not found: {upx}"
    with tempfile.TemporaryDirectory(prefix="nana-hook-unpack-") as temp:
        copy = Path(temp) / plugin.name
        copy.write_bytes(original)
        completed = subprocess.run([str(upx), "-d", str(copy)], capture_output=True, text=True)
        if completed.returncode != 0:
            return original, completed.stderr.strip() or completed.stdout.strip()
        return copy.read_bytes(), None


def ascii_strings(data: bytes, minimum: int = 4) -> list[str]:
    return [match.decode("ascii", "ignore") for match in re.findall(rb"[\x20-\x7e]{%d,}" % minimum, data)]


def scan_guard(data: bytes, markers: list[str]) -> dict[str, bool]:
    strings = ascii_strings(data)
    return {marker: any(marker.lower() in item.lower() for item in strings) for marker in markers}


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game", default=r"E:\Game\miHoYo Launcher\games\Genshin Impact Game")
    parser.add_argument("--plugin", default=str(Path(__file__).resolve().parent.parent /
                                                "NanaLauncher" / "Plugins" / "NanaPlugin"))
    parser.add_argument("--manifest", required=True)
    parser.add_argument("--out", required=True)
    parser.add_argument("--upx")
    args = parser.parse_args()

    game = Path(args.game)
    plugin_dir = Path(args.plugin)
    manifest_path = Path(args.manifest)
    upx = Path(args.upx) if args.upx else None

    issues: list[dict[str, str]] = []
    warnings: list[str] = []

    def issue(severity: str, code: str, message: str) -> None:
        issues.append({"severity": severity, "code": code, "message": message})

    game_exe = game / "YuanShen.exe"
    game_config = parse_ini(read_text(game / "config.ini")).get("General", {}) if (game / "config.ini").exists() else {}
    game_version = game_config.get("game_version", "")
    manifest = json.loads(read_text(manifest_path))
    manifest_version = manifest.get("game", {}).get("version", "")
    plugin_config_path = plugin_dir / "config.ini"
    plugin_config = parse_ini(read_text(plugin_config_path)) if plugin_config_path.exists() else {}
    plugin_general = plugin_config.get("General", {})

    main_source = manifest.get("sources", {}).get("mainPlugin", {})
    plugin_dll_name = main_source.get("dll") or plugin_general.get("File") or "NanaLauncher.UnlockerIsland.dll"
    plugin_dll = plugin_dir / plugin_dll_name
    if not plugin_dll.exists():
        issue("error", "plugin-missing", f"plugin DLL not found: {plugin_dll}")

    plugin_data, unpack_error = unpack_copy(plugin_dll, upx) if plugin_dll.exists() else (b"", None)
    if unpack_error:
        warnings.append(f"UPX unpack failed: {unpack_error}")
    plugin_pe = pe_info(plugin_dll) if plugin_dll.exists() else {"valid": False}
    unpacked_strings = ascii_strings(plugin_data)
    detected_version = None
    version_pattern = re.compile(r"(?:GenshinImpact|YuanShen)\s+(\d+\.\d+)", re.IGNORECASE)
    for text in unpacked_strings:
        match = version_pattern.search(text)
        if match:
            detected_version = match.group(1) + ".*"
            break

    actual_hashes = {
        "gameExecutable": sha256(game_exe) if game_exe.exists() else "",
        "antiCheatModule": sha256(game / "mhypbase.dll") if (game / "mhypbase.dll").exists() else "",
        "pluginDll": sha256(plugin_dll) if plugin_dll.exists() else "",
        "pluginConfig": sha256(plugin_config_path) if plugin_config_path.exists() else "",
        "manifest": sha256(manifest_path) if manifest_path.exists() else "",
    }
    expected_hashes = {
        "gameExecutable": manifest.get("game", {}).get("executableSha256", ""),
        "antiCheatModule": manifest.get("game", {}).get("antiCheatModuleSha256", ""),
        "pluginDll": main_source.get("sha256", ""),
    }
    for name, expected in expected_hashes.items():
        if not expected:
            warnings.append(f"manifest does not pin {name}")
        elif expected.upper() != actual_hashes[name].upper():
            issue("error", f"{name}-changed", f"{name} hash differs from the verified manifest")

    manifest_minor = ".".join(manifest_version.split(".")[:2])
    game_minor = ".".join(game_version.split(".")[:2])
    if manifest_version and game_version and manifest_minor != game_minor:
        issue("error", "game-version-mismatch",
              f"manifest {manifest_version} does not cover installed game {game_version}")
    if detected_version and manifest_version and detected_version.split(".")[0] != manifest_version.split(".")[0]:
        issue("warning", "plugin-marker-mismatch",
              f"plugin marker {detected_version} differs from manifest {manifest_version}")

    manifest_config = set()
    manifest_optional_config = set()
    for hook in manifest.get("hooks", []):
        manifest_config.update(hook.get("config", []))
        manifest_optional_config.update(hook.get("optionalConfig", []))
    configured = {name for name in plugin_config if name != "General"}
    missing = sorted(manifest_config - configured)
    optional_missing = sorted(manifest_optional_config - configured)
    uncovered = sorted(configured - manifest_config - manifest_optional_config - {"DEV"})
    if missing:
        issue("error", "manifest-config-missing",
              "manifest references missing config sections: " + ", ".join(missing))
    if uncovered:
        warnings.append("plugin config sections not listed in manifest: " + ", ".join(uncovered))

    guard_markers = manifest.get("verification", {}).get("pluginGuard", [])
    guard_hits = scan_guard(plugin_data, guard_markers)
    if guard_markers and not all(guard_hits.values()):
        missing_guards = [marker for marker, found in guard_hits.items() if not found]
        if unpack_error or plugin_pe.get("packed") and not args.upx:
            warnings.append("packed plugin cannot be version-marker scanned; pass --upx")
        else:
            issue("warning", "guard-marker-missing",
                  "guard markers not found after scan: " + ", ".join(missing_guards))

    report = {
        "schemaVersion": 1,
        "status": "needs-maintenance" if any(item["severity"] == "error" for item in issues) else "ok",
        "game": {
            "directory": str(game),
            "installedVersion": game_version,
            "manifestVersion": manifest_version,
            "hash": actual_hashes["gameExecutable"],
        },
        "plugin": {
            "directory": str(plugin_dir),
            "dll": str(plugin_dll),
            "declaredFile": plugin_general.get("File", ""),
            "configGameVersion": plugin_general.get("GameVersion", ""),
            "pe": plugin_pe,
            "packed": plugin_pe.get("packed", False),
            "unpackedBytes": len(plugin_data),
            "detectedVersionMarker": detected_version,
        },
        "hashes": actual_hashes,
        "manifest": {
            "path": str(manifest_path),
            "hookCount": len(manifest.get("hooks", [])),
            "configKeys": sorted(manifest_config),
            "optionalConfigKeys": sorted(manifest_optional_config),
            "missingConfigSections": missing,
            "optionalConfigSectionsAbsent": optional_missing,
            "uncoveredConfigSections": uncovered,
            "guardMarkers": guard_hits,
        },
        "issues": issues,
        "warnings": warnings,
    }

    out = Path(args.out)
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")

    print(f"game={game_version} manifest={manifest_version} plugin={plugin_pe.get('architecture', '?')}")
    print(f"status={report['status']} hooks={len(manifest.get('hooks', []))} "
          f"config={len(configured)} missing={len(missing)} uncovered={len(uncovered)}")
    for item in issues:
        print(f"{item['severity'].upper()} {item['code']}: {item['message']}")
    for warning in warnings:
        print("WARN " + warning)
    print(f"report={out}")
    return 0 if report["status"] == "ok" else 1


if __name__ == "__main__":
    raise SystemExit(main())
