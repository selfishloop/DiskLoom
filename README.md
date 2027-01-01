<p align="center">
  <a href="https://selfishloop.github.io/DiskLoom/">
    <img src="docs/assets/hero-banner.svg" alt="DiskLoom — Ultra-Fast Windows 11 Disk Analyzer, Local AI Cleanup & Speed Benchmark" width="100%" />
  </a>
</p>

<p align="center">
  <a href="https://github.com/selfishloop/DiskLoom/releases/latest">
    <img src="https://img.shields.io/github/v/release/selfishloop/DiskLoom?style=for-the-badge&color=38bdf8&label=Release" alt="Latest Release" />
  </a>
  <a href="https://github.com/selfishloop/DiskLoom/releases/latest">
    <img src="https://img.shields.io/github/downloads/selfishloop/DiskLoom/total?style=for-the-badge&color=8b5cf6&label=Downloads" alt="Downloads" />
  </a>
  <a href="LICENSE">
    <img src="https://img.shields.io/badge/License-MIT-22c55e?style=for-the-badge" alt="MIT License" />
  </a>
  <img src="https://img.shields.io/badge/Windows%2011-x64-0ea5e9?style=for-the-badge&logo=windows11&logoColor=white" alt="Windows 11 x64" />
  <img src="https://img.shields.io/badge/.NET-8.0-7c3aed?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET 8" />
</p>

<p align="center">
  <a href="https://github.com/selfishloop/DiskLoom/releases/latest/download/DiskLoom-win-Setup.exe">
    <strong>⬇️ Download Installer (Setup.exe)</strong>
  </a>
  &nbsp;&nbsp;•&nbsp;&nbsp;
  <a href="https://selfishloop.github.io/DiskLoom/">
    <strong>🌐 Interactive Website</strong>
  </a>
  &nbsp;&nbsp;•&nbsp;&nbsp;
  <a href="https://github.com/selfishloop/DiskLoom/releases/latest">
    <strong>📦 Portable ZIP</strong>
  </a>
  &nbsp;&nbsp;•&nbsp;&nbsp;
  <a href="#-features">
    <strong>✨ Features</strong>
  </a>
</p>

---

## 🖥️ Interactive Interface Preview

<p align="center">
  <img src="docs/assets/preview-ui.svg" alt="DiskLoom Main Window — Hybrid NTFS MFT TreeListView & Neon Glassmorphism Treemap" width="100%" />
</p>

<p align="center">
  <img src="docs/assets/preview-ai-bench.svg" alt="DiskLoom Local AI Smart Insights & Direct Hardware Speed Benchmark" width="100%" />
</p>

---

## ✨ Features

| Feature | What DiskLoom Does |
| :--- | :--- |
| **⚡ Hybrid NTFS `$MFT` + NT API Scanner** | Reads raw NTFS Master File Table in **16 MB sequential chunks** (Admin) or zero-marshaling `unsafe NtQueryDirectoryFile` (Standard). Scans hundreds of thousands of files in seconds with a compact **24-byte per-file struct** memory footprint. |
| **✨ 100% Local AI Smart Insights** | Completely offline cleanup engine (zero cloud uploads, zero telemetry). Detects Windows/GPU/Browser/Steam caches, **Rust Cargo intermediate build artifacts** (`deps`, `incremental`, `build`, `.fingerprint` — always preserving your latest compiled `.exe` binaries!), and large duplicates via partial SHA-256 (skipping OneDrive/cloud placeholders). |
| **🚀 Parallel Fast Deleter** | Multi-threaded Win32 `\\?\` long-path deletion engine. Automatically skips locked files in use (no more Windows Shell `Temp` delete failures!), preserves container folders like `Temp`, and clears massive folders in seconds. |
| **⏱️ Hardware Disk Speed Benchmark** | CrystalDiskMark-grade `SEQ1M Q8T1`, `SEQ1M Q1T1`, `RND4K Q32T1`, and `RND4K Q1T1` benchmarks using `FILE_FLAG_NO_BUFFERING \| FILE_FLAG_WRITE_THROUGH \| FILE_FLAG_OVERLAPPED` and 4 KB-aligned memory buffers (256 MB – 8 GB, 1/3/5 passes). |
| **🎨 Windows 11 Fluent & Neon Treemap** | Frameless dark & light themes, real-time USB/external drive hot-plug cards (`WM_DEVICECHANGE`), squarified Neon Glassmorphism Treemap, interactive Donut Chart, Extensions breakdown, and Top 100 largest files. |
| **🔄 Velopack Auto-Updates & Bilingual UI** | Instant silent installer (`Setup.exe`), automatic delta updates via GitHub Releases, live **Turkish / English** language switching, Windows Explorer right-click integration, and CSV/HTML report export. |

---

## 🆚 Why DiskLoom?

| Capability | DiskLoom | Traditional Disk Analyzers |
| :--- | :---: | :---: |
| Hybrid Raw NTFS `$MFT` + Native NT API | ✅ | ⚠️ Usually one or the other |
| Modern Windows 11 Dark/Light Fluent UI | ✅ | ❌ Legacy Win32 look |
| Built-in Local Cleanup & Rust Build Artifact Detection | ✅ | ❌ |
| Multi-Threaded Fast Deleter (Skips Locked Files) | ✅ | ❌ Fails on locked `Temp` files |
| Built-in Direct Unbuffered Speed Benchmark | ✅ | ❌ |
| Auto-Updating Velopack Installer + MIT Open Source | ✅ | ❌ |

---

## ⬇️ Installation

1. Download **[DiskLoom-win-Setup.exe](https://github.com/selfishloop/DiskLoom/releases/latest/download/DiskLoom-win-Setup.exe)** from the [Latest Release](https://github.com/selfishloop/DiskLoom/releases/latest).
2. Run it — **[Velopack](https://velopack.io/)** installs DiskLoom silently in seconds and creates Desktop & Start Menu shortcuts.
3. Future updates can be checked anytime via **Menu (`☰`) → About → Check Updates**.

> **System Requirements:** Windows 10 / Windows 11 (x64) with [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) *(the installer prompts automatically if not already installed)*.

---

<details>
<summary><strong>⌨️ Keyboard Shortcuts</strong></summary>

| Shortcut | Action |
| :--- | :--- |
| `Ctrl + O` | Select Folder & Scan |
| `F5` | Rescan Current Drive / Folder |
| `Esc` | Stop Active Scan |
| `Ctrl + D` | Toggle Dark / Light Theme |
| `Ctrl + ,` | Open Settings |
| `Delete` | Fast Permanent Delete Selected Item |

</details>

<details>
<summary><strong>🛠️ Build & Velopack Packaging from Source</strong></summary>

```powershell
# Clone & build
git clone https://github.com/selfishloop/DiskLoom.git
cd DiskLoom
dotnet build -c Release

# Publish & pack with Velopack CLI (vpk)
dotnet publish DiskLoom.csproj -c Release -r win-x64 --self-contained false -p:DebugType=none -p:DebugSymbols=false -o publish_vpk
vpk pack -u DiskLoom -v 0.9.5 -r win-x64 --framework net8.0-x64-desktop -p publish_vpk -e DiskLoom.exe -i Assets\DiskLoom.ico --packTitle "DiskLoom" --packAuthors "Selfishloop" -o Releases
```

</details>

---

<p align="center">
  Made with ❤️ by <strong>Selfishloop</strong> • Released under the <a href="LICENSE">MIT License</a>
</p>
