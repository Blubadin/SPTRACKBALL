"""Scan installed Python package licenses and enforce SPTRACKBALL license policy."""

from __future__ import annotations

import argparse
import re
import sys
from dataclasses import dataclass
from importlib import metadata
from typing import Iterable


@dataclass(frozen=True)
class PackageLicense:
    name: str
    version: str
    license_raw: str
    license_source: str


@dataclass(frozen=True)
class AllowlistEntry:
    reason: str


@dataclass(frozen=True)
class WarningEntry:
    reason: str


DEFAULT_ALLOWLIST: dict[str, AllowlistEntry] = {
    "numpy": AllowlistEntry(
        reason="BSD-3-Clause package; wheel bundles OpenBLAS/libgfortran with GCC Runtime Library Exception."
    ),
    "scipy": AllowlistEntry(
        reason="BSD-3-Clause package; wheel bundles OpenBLAS/libgfortran/GCC runtime libraries with GCC Runtime Library Exception (full GPL text appears in License metadata)."
    ),
    "opencv-python-headless": AllowlistEntry(
        reason="Apache-2.0 wrapper; wheel bundles LGPL FFmpeg binaries (documented in docs/licenses.md)."
    ),
}

DEFAULT_WARNINGS: dict[str, WarningEntry] = {
    "av": WarningEntry(
        reason=(
            "PyAV (pulled by supervision) bundles GPL libx264/libx265 DLLs — "
            "ห้ามแจกจ่าย ต้องแก้ก่อน v1.0 (strip/rebuild or replace before commercial distribution)."
        )
    ),
}

_FORBIDDEN_PATTERNS: tuple[tuple[str, re.Pattern[str]], ...] = (
    (
        "AGPL",
        re.compile(
            r"(?<![a-z])agpl(?:\b|[-_.\s]?v?\d)|affero\s+general\s+public\s+license",
            re.IGNORECASE,
        ),
    ),
    (
        "GPL (non-LGPL)",
        re.compile(
            r"(?<![a-z])gpl(?:\b|[-_.\s]?v?\d)|(?<!lesser\s)(?<!library\s)\bgeneral\s+public\s+license\b",
            re.IGNORECASE,
        ),
    ),
    ("CC-BY-NC", re.compile(r"cc[-_\s]?by[-_\s]?nc", re.IGNORECASE)),
    ("Non-Commercial", re.compile(r"non[-_\s]?commercial", re.IGNORECASE)),
    ("Ultralytics", re.compile(r"\bultralytics\b", re.IGNORECASE)),
)

_UNKNOWN_VALUES = {"", "unknown", "none", "not stated", "unspecified", "n/a"}


def _extract_license(dist: metadata.Distribution) -> PackageLicense:
    name = dist.metadata.get("Name") or dist.name or "<unknown>"
    version = dist.version or "0.0.0"

    expr = (dist.metadata.get("License-Expression") or "").strip()
    if expr:
        return PackageLicense(
            name=name,
            version=version,
            license_raw=expr,
            license_source="License-Expression",
        )

    lic = (dist.metadata.get("License") or "").strip()
    classifiers = [
        c.strip()
        for c in dist.metadata.get_all("Classifier", [])
        if c.strip().startswith("License ::")
    ]

    if lic and lic.lower() not in _UNKNOWN_VALUES:
        # Summarize long multi-line license texts using classifier when available,
        # while still preserving short license identifiers verbatim.
        if "\n" in lic or len(lic) > 120:
            if classifiers:
                summary = "; ".join(c.split("::")[-1].strip() for c in classifiers)
                return PackageLicense(
                    name=name,
                    version=version,
                    license_raw=summary,
                    license_source="Classifier (long License field)",
                )
            first_line = lic.splitlines()[0].strip()[:100]
            return PackageLicense(
                name=name,
                version=version,
                license_raw=first_line,
                license_source="License (truncated)",
            )
        return PackageLicense(
            name=name,
            version=version,
            license_raw=lic,
            license_source="License",
        )

    if classifiers:
        summary = "; ".join(c.split("::")[-1].strip() for c in classifiers)
        return PackageLicense(
            name=name,
            version=version,
            license_raw=summary,
            license_source="Classifier",
        )

    return PackageLicense(
        name=name,
        version=version,
        license_raw="UNKNOWN",
        license_source="none",
    )


def collect_installed_packages() -> list[PackageLicense]:
    seen: dict[str, PackageLicense] = {}
    for dist in metadata.distributions():
        rec = _extract_license(dist)
        key = rec.name.lower()
        if key not in seen:
            seen[key] = rec
    return [seen[k] for k in sorted(seen.keys())]


def is_forbidden_license(
    pkg: PackageLicense,
    allowlist: dict[str, AllowlistEntry] | None = None,
) -> str | None:
    """Return a failure reason string if package violates policy, else None."""
    active_allowlist = DEFAULT_ALLOWLIST if allowlist is None else allowlist
    key = pkg.name.lower()
    if key in active_allowlist:
        return None

    if key == "ultralytics":
        return "Forbidden package: ultralytics"

    raw = pkg.license_raw.strip()
    if raw.lower() in _UNKNOWN_VALUES:
        return "Unknown or unspecified license"

    for label, pattern in _FORBIDDEN_PATTERNS:
        if pattern.search(raw):
            return f"Forbidden license matched ({label}): {raw}"

    return None


def evaluate_packages(
    packages: Iterable[PackageLicense],
    allowlist: dict[str, AllowlistEntry] | None = None,
) -> list[PackageLicense]:
    """Return list of packages that fail the license policy."""
    failures: list[PackageLicense] = []
    for pkg in packages:
        if is_forbidden_license(pkg, allowlist=allowlist) is not None:
            failures.append(pkg)
    return failures


def format_report(
    packages: list[PackageLicense],
    allowlist: dict[str, AllowlistEntry] | None = None,
    warnings: dict[str, WarningEntry] | None = None,
) -> tuple[str, list[tuple[PackageLicense, str]]]:
    active_allowlist = DEFAULT_ALLOWLIST if allowlist is None else allowlist
    active_warnings = DEFAULT_WARNINGS if warnings is None else warnings
    lines = [
        f"{'Package':<32} {'Version':<14} {'Status':<11} {'License'}",
        "-" * 96,
    ]
    failures: list[tuple[PackageLicense, str]] = []
    warned_packages: list[tuple[PackageLicense, WarningEntry]] = []
    for pkg in packages:
        reason = is_forbidden_license(pkg, allowlist=active_allowlist)
        key = pkg.name.lower()
        if reason is not None:
            status = "FAIL"
            failures.append((pkg, reason))
        elif key in active_warnings:
            status = "WARNING"
            warned_packages.append((pkg, active_warnings[key]))
        elif key in active_allowlist:
            status = "ALLOWLIST"
        else:
            status = "OK"
        lines.append(
            f"{pkg.name:<32} {pkg.version:<14} {status:<11} {pkg.license_raw} [{pkg.license_source}]"
        )

    if active_allowlist:
        lines.append("")
        lines.append("Allowlist entries:")
        for pkg_name, entry in sorted(active_allowlist.items()):
            lines.append(f"  - {pkg_name}: {entry.reason}")

    if warned_packages:
        lines.append("")
        lines.append("WARNINGS:")
        for pkg, entry in warned_packages:
            lines.append(f"  - WARNING: {pkg.name}=={pkg.version}: {entry.reason}")

    return "\n".join(lines), failures


def main(argv: list[str] | None = None) -> int:
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    if hasattr(sys.stderr, "reconfigure"):
        sys.stderr.reconfigure(encoding="utf-8", errors="replace")

    parser = argparse.ArgumentParser(description="Check installed package licenses")
    parser.parse_args(argv)

    packages = collect_installed_packages()
    table, failures = format_report(packages)
    print(table)
    if failures:
        print("\nLICENSE POLICY FAILURES:", file=sys.stderr)
        for pkg, reason in failures:
            print(f"  - {pkg.name}=={pkg.version}: {reason}", file=sys.stderr)
        return 1
    print(f"\nLicense check passed ({len(packages)} packages scanned, 0 violations).")
    return 0


if __name__ == "__main__":
    sys.exit(main())
