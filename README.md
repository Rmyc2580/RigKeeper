<div align="center">

<img src="src/Resources/RigKeeper.svg" width="76" alt="RigKeeper Logo" />

# RigKeeper · 硬件管家

**面向 Windows 10 / 11 的极轻量原生硬件监测、磁盘 SMART 诊断、AI 深度体检与零注入游戏悬浮窗工具**

[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011%20x64-0078D4?style=flat-square)](#快速开始)
[![Zero Dependency](https://img.shields.io/badge/Build-Zero%20NuGet%20%7C%20.NET%204.x%20Native-512BD4?style=flat-square)](#从源码编译)
[![Signed Driver](https://img.shields.io/badge/Kernel%20Driver-PawnIO%20WHQL%20Signed-10B981?style=flat-square)](#安全隐私与杀软友好设计)
[![License](https://img.shields.io/badge/License-GPL--3.0-blue?style=flat-square)](LICENSE)

[核心亮点](#-核心亮点) · [界面预览](#-界面预览) · [快速开始](#-快速开始) · [从源码编译](#-从源码编译主推-universal-通用版) · [安全与隐私](#-安全隐私与杀软友好设计) · [English Summary](#-english-summary)

</div>

---

## ✨ 核心亮点

- **极致轻量 · 零第三方依赖一键编译**
  纯原生 C#（WinForms + GDI+ 双缓冲矢量自绘），不依赖任何第三方 NuGet 包或重型前端框架。直接调用 Windows 10 / 11 系统自带的 `.NET Framework 4.x x64 csc.exe` 即可毫秒级完成编译；软件常驻内存仅约 **`38 MB`**，游戏后台总 CPU 占用低至 **`~0.03%`**。

- **微软签名 PawnIO 硬件直读（告别 WinRing0 拦截与报毒）**
  摒弃早已被微软易受攻击驱动阻止列表（Vulnerable Driver Blocklist）封禁的 `WinRing0`，采用微软官方签名的 **[PawnIO](https://pawnio.eu)** 驱动与只读签名模块（`IntelMSR` / `AMDFamily17` / `LpcIO` / `Nvidia`）。在完整开启 **Secure Boot** 与 **内核隔离 / 内存完整性（HVCI）** 的 Windows 11 环境下，依然能够安全直读：
  - **Intel 酷睿 / 酷睿 Ultra** 与 **AMD 锐龙全系** 封装结温、CCD 温度、功耗与核心电压；
  - **NVIDIA / AMD / Intel 显卡** 核心温度、BAR0 热点温度（HotSpot）、显存结温、`16-Pin (12V-2x6)` 供电电压功率及 PCIe 插槽功率；
  - **Nuvoton / ITE 主板 Super I/O** 水冷水泵、机箱风扇转速、`Vcore / +12V / +5V / +3.3V` 供电轨以及笔记本电池充放电与 ACPI 温区。

- **CrystalDiskInfo 对齐级磁盘 SMART + 休眠机械盘 100% 免唤醒**
  - 原生 IOCTL 直读 **NVMe Health Log**（覆盖 `01..1D` 及多温区动态传感器）与 **ATA SMART** 属性表，十六进制 ID 编号与排序严格对齐 CrystalDiskInfo，支持 `1天 / 3天 / 7天` 读写与通电增量追踪。
  - **休眠机械盘免扰保护**：后台轮询绝不唤醒处于停转休眠状态的机械硬盘；针对机械盘 `C1`（磁头加载/卸载计数）采用**每通电小时真实增长率**与寿命余量联合评估，彻底消除健康高计数老盘的常态误报。

- **本地异常归因 + 结构化 AI 硬件深度体检**
  - 内置本地规则异常归因引擎，并支持按需接入你自己的 **DeepSeek API**（支持 `deepseek-reasoner` 深度推理与 `deepseek-chat`），提供 **`全面` / `游戏卡顿` / `散热噪音` / `供电磁盘`** 四档专项诊断视角。
  - 诊断结果自动结构化渲染为**单行定性横幅 + 四列子系统实测矩阵 + 分步可执行排查建议**，拒绝模棱两可的大段套话，同时支持一键展开完整 R1 推理思维链与上送的脱敏传感器日志原文。

- **零进程注入游戏悬浮窗（Game OSD）**
  - 采用纯 Win32 分层透明穿透窗口（`WS_EX_LAYERED | WS_EX_TRANSPARENT`），**零 DLL 注入、零 DirectX / Vulkan Hook**，从根源上杜绝反作弊系统（ACE / EAC / BattlEye / Vanguard）冲突风险。
  - 支持「常驻桌面穿透显示」与「仅全屏 / 3D 游戏运行时自动弹出（桌面日常零窗口开销）」双模式，内置 4 种排版样式、5 套高对比度抗亮场描边配色、28 项监控指标自由组合及 `1:1` / `16:9` 实时预览定位。

- **纯净暗/亮双色主题 + 中英双语热切换**
  - 提供纯净暗色（`#111424`）、明亮冰川（`#F2F5FA`）及跟随系统主题三态切换，12 类功能页均配有贴合硬件语义的顶部几何矢量徽章；支持 **简体中文 / English** 界面实时无感切换。

---

## 📸 界面预览

| 概览首页（暗色极光） | 概览首页（明亮冰川） |
| :---: | :---: |
| ![Overview Dark](docs/screenshots/overview-dark.png) | ![Overview Light](docs/screenshots/overview-light.png) |
| **整机体检 + 结构化 AI 深度诊断矩阵** | **独立显卡细则（HotSpot / 12V-2x6 直读）** |
| ![Health & AI Diagnosis](docs/screenshots/health-ai-diagnosis.png) | ![GPU Telemetry](docs/screenshots/gpu-telemetry.png) |
| **NVMe / ATA 磁盘 SMART 与增量定检** | **零注入游戏悬浮窗（OSD）定制工作台** |
| ![NVMe SMART](docs/screenshots/disk-nvme-smart.png) | ![Game OSD Workbench](docs/screenshots/game-osd-workbench.png) |

---

## 🚀 快速开始

### 方式一：直接下载便携版（推荐普通用户）

1. 前往本仓库右侧的 **[Releases](https://github.com/Rmyc2580/RigKeeper/releases)** 页面，下载最新的 **`RigKeeper_Universal_v6.0.zip`** 并解压到任意常规目录。
2. **安装硬件直读驱动（首次使用执行一次）**：
   双击根目录下的 `安装PawnIO硬件直读驱动.cmd`（或打开软件后在 **「设置」→「安装 PawnIO 直读驱动...」** 中一键调用内置的微软签名安装包）。
3. **启动程序**：
   - 直接双击 `dist\RigKeeper.exe` 即可运行。
   - **免 UAC 弹窗开机自启（可选）**：双击一次 `开启管理员免弹窗自启.cmd` 完成系统计划任务注册后，此后既可随系统静默启动至托盘，也可随时双击 `免弹窗启动RigKeeper.vbs` 免弹窗秒开主界面。

---

## 🛠️ 从源码编译（主推 Universal 通用版）

本项目无需安装 Visual Studio 或任何外部 SDK，只要是 **64 位 Windows 10 / 11** 系统（原生自带 `.NET Framework 4.x csc.exe`），克隆仓库后双击或命令行运行 `编译RigKeeper.cmd` 即可完成构建：

```bat
:: 1. 默认编译 Universal 全平台通用版 -> 输出至 dist\RigKeeper.exe（默认推荐）
编译RigKeeper.cmd

:: 2. 可选参数：编译单机精简定制版 -> 输出至 dist_dedicated\RigKeeper.exe
编译RigKeeper.cmd dedicated

:: 3. 可选参数：同时编译通用版与定制版
编译RigKeeper.cmd all
```

### 版本架构说明

| 编译目标 | 编译命令 | 输出路径 | 适用场景 |
| :--- | :--- | :--- | :--- |
| **Universal 通用版（默认主推）** | `编译RigKeeper.cmd` | `dist\RigKeeper.exe` | **面向所有台式机与笔记本用户**：完整包含 Intel Core / Core Ultra MSR、AMD Ryzen SMN、NVIDIA NVML+BAR0、AMD Radeon ADL2、Intel Arc/核显 WDDM、Nuvoton/ITE 多系主板芯片及笔记本电池与 ACPI 温区自适应逻辑。 |
| **Dedicated 定制版（可选参数）** | `编译RigKeeper.cmd dedicated` | `dist_dedicated\RigKeeper.exe` | **面向单机极致精简验证**：移除跨平台多厂商回退探测分支（未定义 `UNIVERSAL_EDITION` 宏），可供开发者参考如何为特定固定主机裁剪最小二进制体积。 |

### 打包绿色发布压缩包

```powershell
# 默认打包 Universal 通用版 (RigKeeper_Universal_v6.0.zip)
powershell -ExecutionPolicy Bypass -File .\打包发布版.ps1

# 可选：同时打包通用版与定制版
powershell -ExecutionPolicy Bypass -File .\打包发布版.ps1 -Edition All
```

---

## 📂 仓库目录结构

```text
RigKeeper/
├── src/
│   ├── Collectors/               # 多平台硬件传感器采集器（CPU/GPU/SuperIO/SMART/内存延迟/网络）
│   ├── Diagnosis/                # 本地硬件异常归因引擎 + 结构化 DeepSeek AI 诊断引擎
│   ├── MsiControl/               # 系统电源与散热档位联动辅助
│   ├── Resources/                # 应用图标与官方签名 PawnIO 只读硬件模块 (*.bin)
│   ├── UI/                       # 原生 GDI+ 双主题自绘主窗口、矢量徽章、多语言与 OSD 悬浮窗
│   ├── LiteJson.cs               # 内置零依赖轻量 JSON 解析/序列化器
│   ├── Models.cs                 # 核心硬件遥测与诊断数据模型
│   ├── NativeInterop.cs          # Win32 / NVML / IOCTL 原生互操作声明
│   └── Program.cs                # 单实例守护、IPC 唤醒、计划任务自启与命令行自检入口
├── tools/
│   └── PawnIO_setup.exe          # 微软官方签名 PawnIO 驱动安装包（上游原版分发）
├── docs/screenshots/             # README 界面实拍预览图
├── .github/workflows/build.yml   # GitHub Actions 云端自动编译、自检与 Release 发布流水线
├── 编译RigKeeper.cmd             # 零依赖一键编译脚本（默认 Universal 通用版）
├── 打包发布版.ps1                # 绿色便携包自动打包脚本
├── 安装PawnIO硬件直读驱动.cmd    # 一键引导安装 PawnIO 签名驱动
├── 开启管理员免弹窗自启.cmd      # 注册系统计划任务实现免 UAC 弹窗静默自启
├── 免弹窗启动RigKeeper.vbs       # 零黑框唤醒主界面脚本
├── LICENSE                       # GNU General Public License v3.0
└── THIRD_PARTY_NOTICES.md        # PawnIO 驱动与签名模块开源协议致谢声明
```

---

## 🔒 安全、隐私与杀软友好设计

硬件监控工具由于涉及底层寄存器与磁盘句柄访问，容易引起安全软件敏感。RigKeeper 在架构上严格遵循最小权限与透明化原则：

1. **零敏感行为**：无进程注入、无全局键盘钩子、无剪贴板读取、无 DPAPI 凭据解密、无隐藏后台联网遥测。
2. **纯本地配置与严格 ACL 保护**：所有运行配置仅保存在程序同级的 `logs\` 目录中；当用户主动配置 AI 诊断 API Key 时，程序会自动收紧 `logs\` 目录的 Windows NTFS ACL 访问控制列表（仅限当前登录用户与 SYSTEM 读取）。
3. **AI 诊断完全透明可控**：未点击「开始诊断 / 重新诊断」按钮时绝不发起任何外部网络请求；每次诊断所发送的硬件快照均剥离本机序列号与个人路径，且可在软件内点击 **「推理全文」** 逐字审阅原始上送文本。

---

## 🌐 English Summary

**RigKeeper** is an ultra-lightweight, zero-dependency native hardware telemetry, SMART disk health analyzer, structured AI diagnostics advisor, and zero-injection Game OSD utility for **Windows 10 / 11 (x64)**.

![RigKeeper English UI](docs/screenshots/overview-en.png)

### Key Highlights
- **Zero NuGet / Instant Native Build**: Written in pure C# on top of built-in Windows `.NET Framework 4.x` (`csc.exe`), consuming `~38 MB` RAM and `~0.03%` background CPU while gaming.
- **Microsoft-Signed PawnIO Hardware Access**: Replaces blocked/vulnerable legacy drivers (`WinRing0`) with signed **PawnIO** modules (`IntelMSR`, `AMDFamily17`, `LpcIO`, `Nvidia`), working seamlessly with **Windows 11 Secure Boot & HVCI (Memory Integrity)** enabled.
- **CrystalDiskInfo-Aligned Disk SMART & Sleeping HDD Protection**: Native NVMe Health Log & ATA SMART IOCTL reader with 1/3/7-day delta tracking, zero wake-ups on spun-down HDDs, and rate-based (`cycles / power-on hour`) `C1` load/unload evaluation.
- **Structured AI Deep Diagnostics**: Optional bring-your-own-key DeepSeek (`deepseek-reasoner` / `deepseek-chat`) integration that analyzes sanitized live & min/max telemetry, NVML throttle reasons, and a 60-second black-box ring buffer into a clean subsystem matrix and actionable troubleshooting steps.
- **Anti-Cheat Safe Game OSD**: Pure Win32 layered click-through window (`WS_EX_LAYERED | WS_EX_TRANSPARENT`) with zero process injection and zero graphics API hooks, plus full **English / Simplified Chinese** live UI switching in Settings.

### Build & Run
```bat
:: Build Universal Edition (default, supports Intel/AMD CPUs, NVIDIA/AMD/Intel GPUs, desktops & laptops)
编译RigKeeper.cmd

:: Optional: Build trimmed single-rig Dedicated Edition
编译RigKeeper.cmd dedicated
```
Or grab the latest portable archive `RigKeeper_Universal_v6.0.zip` directly from **[GitHub Releases](https://github.com/Rmyc2580/RigKeeper/releases)**, run `安装PawnIO硬件直读驱动.cmd` once to install the signed PawnIO driver, and launch `dist\RigKeeper.exe` (switch UI language to **English** anytime in **Settings ⚙️**).

---

## 📄 开源协议与致谢 (License & Credits)

- 本项目基于 **[GNU General Public License v3.0 (GPL-3.0)](LICENSE)** 协议开源。
- 底层硬件直读驱动与只读签名模块基于 **[namazso/PawnIO](https://github.com/namazso/PawnIO)**（`GPL-2.0-or-later`）及 **[namazso/PawnIO.Modules](https://github.com/namazso/PawnIO.Modules)**（`LGPL-2.1-or-later`），完整版权与上游源码指引请参阅 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
