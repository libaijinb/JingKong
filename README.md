<div align="center">

<img src="assets/banner.png" alt="净空 JingKong Banner" width="100%"/>

<br/><br/>

[![Release](https://img.shields.io/github/v/release/libaijinb/JingKong?style=for-the-badge&color=2F6FEB&label=Release)](https://github.com/libaijinb/JingKong/releases/latest)
[![Binary Size](https://img.shields.io/badge/Size-89.5%20KB-3FB984?style=for-the-badge)](#)
[![Platform](https://img.shields.io/badge/Windows%2011-x64%20Native%20WPF-7C83FD?style=for-the-badge)](#)
[![License](https://img.shields.io/github/license/libaijinb/JingKong?style=for-the-badge&color=475569)](LICENSE)

**一个 89.5 KB 的原生 Windows 11 内存账本、白名单清场与 `.sys` 内核驱动按需控制台**  
*拒绝 Electron 套壳吃掉 300 MB 内存的“内存清理器”——用极致轻量的原生工具，把每一兆物理内存还给游戏与生产力。*

[简体中文](README.md) · [English](README_EN.md) · [下载免安装单文件版](https://github.com/libaijinb/JingKong/releases/latest)

</div>

---

## 为什么做「净空」？

许多 Windows 11 用户都有过同样的困惑：
- **为什么我 16 GB 内存刚开机啥也没干就占了 7 GB，人家 8 GB 电脑却跑得很流畅？**
- **为什么装了几个模拟器、虚拟机、远程控制，哪怕软件关掉了，内核池依然在后台锁着近 2 GB 内存？**
- **为什么市面上的清理工具自己就用 Electron / WebView2 套壳，安装包上百兆、打开先吃 350 MB 内存还带弹窗广告？**

**净空（JingKong）** 就是为了彻底解决这三个痛点而写的：**纯原生 C# WPF + Windows 底层 API（`psapi.dll` / `dwmapi.dll`），零第三方运行时依赖，整个单文件 `.exe` 仅 `89.5 KB`，打开后自身经过工作集修剪仅占约 `18 MB` 内存，用完即走、零常驻弹窗。**

---

## 实测效果对比

<div align="center">
  <img src="assets/benchmark-compare.png" alt="实测效果对比" width="100%"/>
</div>

### 1. 16 GB Windows 11 实机清理前后对比

> 测试环境：Windows 11 (26100) / 16 GB RAM，通过底层 `GetPerformanceInfo` 物理内存账本实测。

| 状态阶段 | 物理内存已用 | 剩余随时可用 | 内核驱动池 (`KernelTotal`) | 空闲 `.sys` 内核驱动 |
| :--- | :---: | :---: | :---: | :---: |
| **优化前**（开机自启驱动 + VBS + 驻留软件） | `10.78 GB` (68%) | `5.04 GB` | `1.87 GB` | 7+ 个开机强占内核 |
| **「清场入局」+「瞬时释压」后** | `7.33 GB` (46%) | **`8.49 GB`** (**`+3.45 GB`**) | `1.33 GB` | 实时卸载并转为按需 |
| **开启 VBS 开关并重启待机** | `~5.00 GB` (31%) | **`10.8+ GB`** | **`~1.1–1.3 GB`** | **闲置 0 占用** |

### 2. 工具自身开销横向对比

| 对比维度 | **净空 (JingKong)** | Electron / WebView2 清理器 | 传统商业电脑管家 |
| :--- | :---: | :---: | :---: |
| **安装包 / 程序体积** | **`89.5 KB` 单文件绿色版** | ~120–180 MB | ~250+ MB |
| **运行时自身内存** | **`~18 MB`**（含自动修剪） | ~300–450 MB | ~150–250 MB（常驻托盘） |
| **内核驱动级清理** | **支持（服务 + `.sys` 一起转按需）** | ❌ 仅杀表面进程 | ❌ 常伴随自家驱动常驻 |
| **软件扫描机制** | **白名单全盘动态识别** | 固定黑名单（漏杀多） | 固定黑名单 + 捆绑推荐 |
| **广告 / 静默后台** | **0 广告 · 0 后台 · MIT 开源** | 部分含统计/更新服务 | 弹窗 / 推广 / 驻留服务 |

---

## 极简界面与核心特性

<div align="center">
  <img src="assets/ui-live.png" alt="净空实机界面" width="430"/>
</div>

1. **真实物理内存账本（不玩虚的加速球）**
   - 直接读取内核 `PERFORMANCE_INFORMATION`，用一条 5px 比例尺真实拆分 **应用与共享 / 内核驱动池 / 系统缓存 / 剩余留白**，清理前后释放了多少 GB 一目了然。

2. **白名单全盘猎杀（告别死名单漏杀）**
   - 不靠写死几十个软件名的笨办法：默认只保护 **Windows 核心、硬件显卡/风扇控制台、反作弊（`ACE` / `SGuard`）与网络代理转发核心**。
   - 不管后台偷跑的是**腾讯视频、WeGame、Tabbit、浏览器、网盘还是任何冷门软件**，2 秒内自动分组列进「驻留」清单，支持勾选/全选后点击 **`清场入局`** 一锅端。
   - **贴心防误杀**：正在编辑的 Office 文档、当前 AI 对话与正在运行的 3D 游戏主程序默认不勾选，需要时可手动勾上。

3. **`.sys` 内核驱动按需挂载（「随启」胶囊）**
   - 雷电模拟器（`Ld9BoxSup.sys`）、VMware 虚拟机（`vmx86` / `vmci` / `vsock` / `hcmon` / `VMnetBridge` / `VMnetuserif` 等 6 个驱动）、网易 UU 远程、小米互联，**平时不用时连同内核驱动一起设为 `demand`（按需）并实时卸载，做到真正 0 占用**。
   - 需要用的时候，点一下底部对应的「随启」胶囊：自动按顺序挂载所需驱动与服务并拉起程序；用完再点一下即刻休眠。路径通过注册表动态探测，**零本机路径硬编码**。

4. **微软同款 `EmptyWorkingSet` 瞬时释压 + VBS 游戏稳帧开关**
   - **`瞬时释压`**：不关闭你正在用的软件，直接调用 `psapi.dll` 的 `EmptyWorkingSet` 挤压全系统冷内存页面并清理系统资讯/小组件驻留。
   - **`VBS · 已关/开启`**：一键切换 Windows 11 的 VBS 内核隔离与 Hyper-V 启动项（不开 Docker / WSL2 时关闭它可减少内核虚拟化内存锁定，改善部分内核级反作弊游戏的 1% Low 帧表现；需要用 Docker 时随时一键恢复）。

5. **全量备份与一键回滚**
   - 配合仓库内置的 [`scripts/Kill-Background.ps1`](scripts/Kill-Background.ps1) 与 [`scripts/Restore-Background.ps1`](scripts/Restore-Background.ps1)，所有服务、驱动启动类型、计划任务与注册表变更均可随时一键回滚。

---

## 快速开始

### 方式一：直接下载使用（推荐）
1. 前往 [Releases 页面](https://github.com/libaijinb/JingKong/releases/latest) 下载最新的 **`JingKong-v2.0.0-win64.exe`**（仅 `89.5 KB`，无需安装任何运行时）。
2. 双击运行即可查看实时内存账本与后台驻留软件。
3. 需要停止服务、卸载空闲驱动或切换 VBS 时，点击左上角标题旁的小圆点提权（或右键「以管理员身份运行」）。

### 方式二：3 秒零依赖源码编译
**不需要安装 Visual Studio，也不需要下载 .NET SDK！** 任何 Windows 10/11 电脑都自带 `.NET Framework 4.x` 编译器，直接运行：

```powershell
git clone https://github.com/libaijinb/JingKong.git
cd JingKong
powershell -ExecutionPolicy Bypass -File .\build.ps1
```
编译产物将直接输出到 `dist\JingKong-v2.0.0-win64.exe`。

---

## 项目结构

```text
JingKong/
├── src/
│   ├── JingKong.cs              # 全部原生 WPF 界面与底层 Win32/内核控制代码（单文件源码）
│   └── app.manifest             # DPI Per-Monitor V2 清晰度清单
├── scripts/
│   ├── Kill-Background.ps1      # 带完整备份的 PowerShell 清理引擎
│   └── Restore-Background.ps1   # 一键回滚服务、驱动与注册表脚本
├── assets/                      # 图标与 README 展示图
├── build.ps1                    # 零依赖 3 秒编译脚本
└── LICENSE                      # MIT License
```

---

## 安全与白名单声明

- **绝对不碰**：Windows Defender 安全中心、Audio 音频服务、网络栈、输入法、机械革命/OEM 风扇与显卡控制中心（已保护 `inpoutx64` / `GCUBridge` / `NVDisplay`）、打印后台（`Spooler`，保证 PDF 打印正常）、代理软件窗口（不会破坏 Tauri/WebView2 句柄）及反作弊服务（`ACE-Tray` / `SGuard64`）。
- **透明可审计**：全部代码集中在单个文件 [`src/JingKong.cs`](src/JingKong.cs) 中，无任何联网行为、无遥测上传、无第三方封闭 DLL。

---

如果这个 `89.5 KB` 的小工具帮你找回了几个 GB 的内存，欢迎点一个 **Star ⭐** 支持一下！
