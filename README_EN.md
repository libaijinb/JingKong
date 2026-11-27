<div align="center">

<img src="assets/banner.png" alt="JingKong Banner" width="100%"/>

<br/><br/>

[![Release](https://img.shields.io/github/v/release/libaijinb/JingKong?style=for-the-badge&color=2F6FEB&label=Release)](https://github.com/libaijinb/JingKong/releases/latest)
[![Binary Size](https://img.shields.io/badge/Size-89.5%20KB-3FB984?style=for-the-badge)](#)
[![Platform](https://img.shields.io/badge/Windows%2011-x64%20Native%20WPF-7C83FD?style=for-the-badge)](#)
[![License](https://img.shields.io/github/license/libaijinb/JingKong?style=for-the-badge&color=475569)](LICENSE)

**An 89.5 KB Native Windows 11 Physical RAM Ledger, Whitelist Game-Wipe & On-Demand `.sys` Kernel Driver Console**  
*Zero Electron/WebView2 bloat. Pure Win32/WPF precision that gives gigabytes of RAM back to your games and workflow.*

[简体中文](README.md) · [English](README_EN.md) · [Download Portable EXE](https://github.com/libaijinb/JingKong/releases/latest)

</div>

---

## Why Does Your PC Feel Sluggish Despite Decent Specs?

Many Windows 11 users—especially on **16 GB / single-channel laptops**—run into the exact same frustrating symptoms:

- **Boot feels fast, yet opening everyday apps lags**: Your desktop looks empty, yet launching an app stalls while pre-loaded third-party `.sys` kernel drivers and background services compete for I/O and memory bandwidth.
- **RAM nearly maxes out with only 2–3 apps open**: A couple of normal apps push usage past 80% because **invisible Chromium/WebView2 background processes, silent Widgets, a ~1.87 GB resident kernel driver pool, and VBS memory reservations** are quietly hoarding physical RAM.
- **Random 2–3 second freezes that recover on their own**: When free physical RAM hits the wall, Windows triggers sudden **Memory Compression bursts and hard pagefaults**, stalling the foreground UI until paging settles.
- **Unstable game FPS while GPU utilization stays low**: Stuttering and tanking 1% Low FPS despite spare GPU headroom—caused by background contention plus the **VBS virtualization address-translation layer** starving the CPU and memory bus so the GPU can never stay fed.

| Symptom | Root Culprit | How JingKong Fixes It |
| :--- | :--- | :--- |
| **Fast boot, slow app launches** | Idle VM/emulator/remote-desktop tools auto-load `.sys` drivers at boot, locking `~1.87 GB` in the kernel pool | **On-Demand Driver Loader**: Keeps heavy drivers & services stopped (`0 MB` idle) and mounts them in one click only when launched |
| **RAM nearly full with 2–3 apps** | Orphaned Chromium/WebView2 helpers, bloated tray GUIs, and un-trimmed working sets | **Deep Hunter + Tray Slimming**: Clears residual helpers and trims bloated GUIs (keeping proxy cores like Clash alive and restorable) |
| **Sudden 2–3s micro-freezes** | Physical RAM exhaustion triggering emergency Windows compression & disk paging | **Working-Set Trim + Real Headroom**: Reclaims `2–4+ GB` of fast physical RAM so foreground tasks stop paging |
| **Erratic FPS & under-utilized GPU** | **VBS / Hyper-V** translation overhead + background CPU/bus contention (brutal on single-channel RAM) | **Game Deep Clean + VBS Toggle**: Clears the deck before gaming and disables VBS (`~0.4 GB` freed on reboot + steadier frame pacing) |

Unlike bloated Electron-based "PC boosters" (200–400 MB themselves), **JingKong (净空)** is built in pure single-file C# WPF (`src/JingKong.cs`) targeting Windows' built-in `.NET Framework 4.x`:
- **Single portable `.exe`: `89.5 KB`** (zero external DLLs, zero installer).
- **Self memory footprint: `~18 MB`** after automatic working-set trim, `0 MB` when closed.
- **Zero telemetry, zero ads, 100% auditable source.**

---

## Benchmark & Footprint Comparison

<div align="center">
  <img src="assets/benchmark-compare.png" alt="Benchmark Comparison" width="100%"/>
</div>

| Stage (16 GB Windows 11 26100) | Physical RAM Used | Available RAM | Kernel Pool | Idle `.sys` Drivers |
| :--- | :---: | :---: | :---: | :---: |
| **Before** (Auto-start drivers + VBS + background apps) | `10.78 GB` | `5.04 GB` | `1.87 GB` | 7+ loaded at boot |
| **After `清场入局` (Game Wipe + Working-Set Trim)** | `7.33 GB` | **`8.49 GB`** (**`+3.45 GB`**) | `1.33 GB` | Unloaded & set to `demand` |
| **After Reboot (VBS off + On-Demand Drivers)** | `~5.00 GB` | **`10.8+ GB`** | **`~1.1–1.3 GB`** | **0 MB when idle** |

---

## Key Features

<div align="center">
  <img src="assets/ui-live.png" alt="JingKong Live UI" width="430"/>
</div>

- **Real Physical RAM Ledger**: Uses native `psapi.dll!GetPerformanceInfo` to break down Applications/Shared, Kernel Pool, System Cache, and Available RAM in real time.
- **Whitelist-Based App Hunter**: Instead of a brittle hardcoded blacklist, JingKong protects core Windows processes, GPU/fan control, anti-cheat (`ACE`/`SGuard`), and proxy cores—everything else running in the user session is automatically discovered, grouped, and shown with live Working Set usage for one-click termination.
- **On-Demand `.sys` Kernel Driver Capsules**: Automatically discovers installed paths via the Windows Uninstall registry (no hardcoded paths) for VMware Workstation (6 kernel drivers), LDPlayer (`Ld9BoxSup.sys`), NetEase GameViewer, and Xiaomi PC Continuity. Sleep = unloaded from kernel (`0 MB`); click the pill = loads drivers/services in order and launches the app.
- **Working-Set Compression (`瞬时释压`)**: Trims cold memory pages across running processes via `EmptyWorkingSet` without closing your active apps.
- **1-Click VBS / Hyper-V Boot Toggle**: Easily disable VBS/Hyper-V when gaming for lower kernel overhead and steadier frame times, and toggle it back on whenever you need Docker or WSL2.

---

## Quick Start

1. **Download**: Grab `JingKong-v2.0.0-win64.exe` from [Releases](https://github.com/libaijinb/JingKong/releases/latest) and run it directly.
2. **Or Build from Source in 3 Seconds** (No Visual Studio or .NET SDK required on Windows 10/11):
```powershell
git clone https://github.com/libaijinb/JingKong.git
cd JingKong
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

## License

[MIT](LICENSE)
