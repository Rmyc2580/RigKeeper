# Third-Party Notices & Open-Source Attribution

RigKeeper (`硬件管家`) is licensed under the **GNU General Public License v3.0 (`GPL-3.0`)** (see [LICENSE](LICENSE)).

This repository and its release packages incorporate or interact with the following open-source / upstream components. Full credit and gratitude go to their original authors and maintainers.

---

## 1. PawnIO Universal Kernel Driver (`tools/PawnIO_setup.exe`)

- **Author**: namazso
- **Official Website**: https://pawnio.eu
- **Upstream Source Code**:
  - Driver: https://github.com/namazso/PawnIO
  - Setup / Installer: https://github.com/namazso/PawnIO.Setup
- **License**: GNU General Public License v2.0 or later (`GPL-2.0-or-later`, compatible with `GPL-3.0`)
- **Usage in RigKeeper**:
  `tools/PawnIO_setup.exe` is the official, unmodified, Microsoft-signed PawnIO installer distributed to let users install the signed kernel driver (`PawnIO.sys`) cleanly without disabling Secure Boot, HVCI (Memory Integrity), or Microsoft Vulnerable Driver Blocklist. Complete corresponding source code for PawnIO and its installer is available at the upstream repositories listed above.

---

## 2. PawnIO Signed Hardware Modules (`src/Resources/*.bin`)

Included module binaries:
- `src/Resources/AMDFamily17.bin` — AMD Family 17h/19h/1Ah SMN & MSR telemetry module
- `src/Resources/IntelMSR.bin` — Intel Core / Core Ultra MSR package temperature, power & voltage module
- `src/Resources/LpcIO.bin` — Motherboard Super I/O (Nuvoton / ITE) sensor telemetry module
- `src/Resources/Nvidia.bin` — NVIDIA GPU BAR0 HotSpot & VRAM junction temperature module

- **Author**: namazso & PawnIO contributors
- **Upstream Source Code**: https://github.com/namazso/PawnIO.Modules
- **License**: GNU Lesser General Public License v2.1 or later (`LGPL-2.1-or-later`, compatible with `GPL-3.0`)
- **Usage in RigKeeper**:
  These cryptographically signed PawnIO bytecode modules are loaded unmodified at runtime through the `\\.\PawnIO` device IOCTL interface for read-only hardware sensor telemetry. Complete source code (`Pawn` language `.p` files and build scripts) is maintained at https://github.com/namazso/PawnIO.Modules.

---

## 3. Hardware Sensor Register References

- **LibreHardwareMonitor** (https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) — Licensed under Mozilla Public License 2.0 (`MPL-2.0`). Sensor register layouts for Nuvoton/ITE Super I/O chips, AMD SMU/SMN offsets, and Intel MSRs were cross-referenced against public hardware datasheets and open-source community documentation.
