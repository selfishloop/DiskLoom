<p align="center">
  <img src="Assets/DiskLoom.png" alt="DiskLoom Logo" width="112" />
</p>

<h1 align="center">DiskLoom</h1>

<p align="center">
  <strong>Ultra-fast, modern Windows 11 disk space analyzer, local smart cleanup engine &amp; hardware speed benchmark.</strong>
</p>

<p align="center">
  <a href="https://selfishloop.github.io/DiskLoom/"><strong>🌐 Live Website</strong></a>
  &nbsp;•&nbsp;
  <a href="https://github.com/selfishloop/DiskLoom/releases/latest"><strong>⬇️ Download Installer (Windows x64)</strong></a>
  &nbsp;•&nbsp;
  <a href="LICENSE"><strong>⚖️ MIT License</strong></a>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/version-0.9.5-38bdf8?style=flat-square" alt="Version 0.9.5" />
  <img src="https://img.shields.io/badge/platform-Windows%2011%20x64-0ea5e9?style=flat-square" alt="Windows 11 x64" />
  <img src="https://img.shields.io/badge/.NET-8.0-7c3aed?style=flat-square" alt=".NET 8" />
  <img src="https://img.shields.io/badge/license-MIT-22c55e?style=flat-square" alt="MIT License" />
</p>

---

## ✨ Features

- **⚡ Hybrid NTFS `$MFT` & Native NT API Scanner** — Scans hundreds of thousands of files in seconds using direct raw NTFS Master File Table reads (Admin) or zero-marshaling `NtQueryDirectoryFile` (Standard), with ultra-low RAM footprint.
- **🎨 Windows 11 Fluent Design & Neon Glassmorphism** — Frameless dark/light themes, real-time USB/drive hot-plug cards, interactive squarified Treemap, Donut Chart, Extensions breakdown, and Top 100 largest files.
- **✨ 100% Local AI Smart Insights** — Offline cleanup engine that detects Windows/GPU/Browser/Steam caches, Rust Cargo intermediate build artifacts (`deps`, `incremental`, `build`, `.fingerprint` while preserving your compiled `.exe` binaries!), developer caches, and large duplicate files via partial SHA-256 hashing. Zero telemetry, zero cloud uploads.
- **🚀 Parallel Fast Deleter** — Multi-threaded Win32 `\\?\` long-path deletion engine that automatically skips locked files in use and clears massive folders (`Temp`, `node_modules`, `target`) in seconds.
- **⏱️ CrystalDiskMark-Grade Disk Speed Benchmark** — Direct unbuffered (`FILE_FLAG_NO_BUFFERING | FILE_FLAG_WRITE_THROUGH | FILE_FLAG_OVERLAPPED`) 4 KB-aligned `SEQ1M Q8T1`, `SEQ1M Q1T1`, `RND4K Q32T1`, and `RND4K Q1T1` benchmarks with MB/s and IOPS reporting.
- **🌍 Bilingual (TR / EN) & Explorer Integration** — Live Turkish/English language switching, CSV/HTML report export, Windows Explorer right-click integration, and automatic **Velopack** updates.

---

## ⬇️ Installation

Download **`DiskLoom-win-Setup.exe`** from the [Latest Release](https://github.com/selfishloop/DiskLoom/releases/latest).
DiskLoom uses **[Velopack](https://velopack.io/)** for instant silent installation and automatic updates via GitHub Releases.

> **Requirements:** Windows 10 / Windows 11 (x64) with [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/8.0).

---

## 🛠️ Building from Source

```powershell
git clone https://github.com/selfishloop/DiskLoom.git
cd DiskLoom
dotnet build -c Release
```

### Packaging with Velopack

```powershell
dotnet publish DiskLoom.csproj -c Release -r win-x64 --self-contained false -o publish_vpk
vpk pack -u DiskLoom -v 0.9.5 -p publish_vpk -e DiskLoom.exe -i Assets\DiskLoom.ico --packTitle "DiskLoom" --packAuthors "Selfishloop" -o Releases
```

---

## 📄 License

Released under the [MIT License](LICENSE) © 2026-2027 **Selfishloop**.
