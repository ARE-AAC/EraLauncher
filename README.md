# 浮星启动器 · StarEra Launcher

[![CI](https://github.com/ARE-AAC/EraLauncher/actions/workflows/ci.yml/badge.svg)](https://github.com/ARE-AAC/EraLauncher/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/ARE-AAC/EraLauncher?label=Release)](https://github.com/ARE-AAC/EraLauncher/releases/latest)
[![License: MITNC-1.1](https://img.shields.io/badge/License-MITNC--1.1-red.svg)](./LICENSE)

**面向现代玩家与整合包创作者的轻量 Minecraft Java 启动器**（Windows 10/11 x64，原名纪元启动器），基于 `.NET 8 + WebView2 + Vue 3 + TypeScript` 构建，内置自动化架构守卫与 250+ 离线测试。

---

## 快速下载安装

前往 **[GitHub Releases 最新版](https://github.com/ARE-AAC/EraLauncher/releases/latest)** 获取发行文件：

下表按源码 0.8.6（M7.6）举例；实际可下载资产以发布页为准。PortablePatch 仅供兼容运行时的增量更新，不是独立安装包。

| 版本 | 推荐人群 | 说明 |
|---|---|---|
| **`EraLauncher-v0.8.6-Setup-win-x64.exe`** | 新手与日常玩家（推荐） | 中文图形化安装向导，内置 `.NET 8` 运行环境，免管理员权限，自动建桌面图标与开始菜单，支持启动器内一键热更新 |
| **`EraLauncher-M7.6-Portable-win-x64.zip`** | 绿色免安装 / U 盘便携 | 解压即用，自带完整 `.NET 8` 运行环境 |
| **`EraLauncher-M7.6-Lite-win-x64.zip`** | 已有 `.NET 8 Desktop Runtime` 的进阶用户 | 不含 .NET 运行时 |

---

## 核心特性

- **现代轻盈界面与 3D 换肤**：全幅暮色实景舞台、`skinview3d` 实时 3D 角色试穿、4 套氛围主题配色、首页自定义壁纸。
- **全能资源与精选地图下载中心**：
  - 支持 100+ Mojang 正式版 / 快照 / 远古版与 NeoForge / Fabric / Forge 一键安装；
  - 支持 **Mod 模组**（自动递归补齐缺失前置、跳过已有前置）、**整合包**、**数据包**、**资源包**、**光影包**、**3D 社区皮肤（LittleSkin）**；
  - 支持 **世界地图**（接入 6,800+ 在线地图库中英文实时检索与历史版本选择 + 精选开源地图一键校验安装 + 本地 ZIP 导入、HTTPS 直链下载、自动剥离嵌套目录、GZip/NBT `level.dat` 校验与世界备份导出）；
  - 默认国内 **BMCLAPI + GitHub 镜像加速**，海外用户可在设置一键切换官方直连。
- **安全实例维护与空间治理（v0.6.1+）**：
  - **实例安全卸载向导**：卸载前展示体积明细、默认勾选 `saves/` 存档 ZIP 备份，对外部纳管目录施加硬性防误删锁；
  - **实例内容管理器**：按 Mod / 光影 / 资源包 / 世界分页集中浏览、一键启用/停用 Mod、单项卸载；
  - **存储概览与分项清理**：统一清理下载缓存、整合包历史备份、CAS 资产仓与 1.13 GB 本地翻译模型。
- **整合包增量更新、免费 DLC 与 `era-pack` 发包工具**：支持 `owner/repo` 订阅、SHA-256 校验、CAS 去重、自动备份回滚、NTFS 硬链接挂载与 Tier 1/2/3 存档保险库，配套图形界面与 `scripts/era-pack.ps1` CLI。
- **光影调参台 & 本地离线自动汉化**：Mod 汉化输出独立 `EraAutoChinese.zip`；光影汉化使用包内语言文件，生成独立 `*.EraZH.zip`。两者都不修改原始压缩包。支持内置词库与本地 `HY-MT1.5-1.8B GGUF` 推理，Mod 还可使用 CFPAOrg 社区词库。
- **全格式整合包互通、陶瓦 P2P 联机与崩溃诊断**：支持 Modrinth / CurseForge / MCBBS / HMCL / Prism / PCL2 导入与单包跨启动器通用导出；集成未修改官方 [Terracotta](https://github.com/burningtnt/Terracotta) P2P 联机；自动解析崩溃日志并支持一键导出脱敏报告。

### 0.8 系列：先了解哪些内容会写到本地

- **换肤**：离线账号启动时可同时使用本机临时皮肤服务和持久资源包。后者替换该实例的默认人物纹理，也可能影响使用默认外观的其他角色；不会修改正版账号。切换到无本地皮肤的账号后，下次启动才卸载本启动器生成的皮肤包。
- **关窗口**：开启“关闭到托盘”后，双击启动器可重新唤醒原窗口。要结束后台进程，请右键托盘图标选择“彻底退出”。是否同时关闭陶瓦由单独的开关决定。
- **三语与隐私**：界面支持简中、繁中和英文。Mod/光影可用本地词典和已备好的本地模型生成独立译包；下载模型或同步社区词库要联网。内置浏览器是独立 WebView2，无启动器 RPC 权限。网页翻译默认关闭，开启后可能向 MyMemory 发送可见文本，敏感页面请保持关闭。
- **代理**：下载设置里的显式代理适用于启动器共享 HTTP 客户端，不是系统全局开关，也不接管 WebView2 和游戏流量。留空走自动路由；填写后不再自动绕过该代理。
- **从哪读代码**：从 `src/EraLauncher.Web/src/views/` 找界面，沿 `api/` 的类型契约进入 Core 的 `Bridge/Modules/` 和业务切片。窗口、托盘、浏览器在 Host。[架构导览](docs/ARCHITECTURE.md) 列出生命周期与数据边界。

完整版本历史见 [CHANGELOG.md](./CHANGELOG.md)。

---

## 开发者 5 分钟上手

### 环境要求
- Windows 10/11 x64
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- [Node.js 22+](https://nodejs.org/)（建议 22 / 24 LTS）
- Microsoft Edge WebView2 Runtime（Windows 10/11 通常已预装）
- （可选）[Inno Setup 6](https://jrsoftware.org/isinfo.php)（仅构建 `.exe` 安装程序需要）

### 一键检验与构建

```powershell
# 1. 安装前端依赖、静态检查（零警告）并构建生产资源
npm --prefix src/EraLauncher.Web ci
npm --prefix src/EraLauncher.Web run lint
npm --prefix src/EraLauncher.Web run build
node --test tests/BrowserAndState.test.cjs

# 2. 编译 .NET 解决方案（零警告）并运行全部单元测试与架构守卫
dotnet build EraLauncher.sln -c Release -warnaserror
dotnet test EraLauncher.sln -c Release --no-build
```

### 打包发行与隔离冒烟

```powershell
# 生成 Lite / Portable / PortablePatch ZIP 与 latest.json（输出至 publish/）
powershell -ExecutionPolicy Bypass -File scripts\build-release.ps1

# 在临时隔离目录启动 Lite 版并校验窗口与 Vue 挂载
powershell -ExecutionPolicy Bypass -File scripts\smoke-release.ps1

# 编译 Windows 中文安装程序（需本机安装 Inno Setup 6）
powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1 -Version 0.8.6 -Label M7.6
```

### 架构与贡献文档
- 模块分层、RPC 生命周期与安全不变量：[docs/ARCHITECTURE.md](./docs/ARCHITECTURE.md)
- 代码规范、架构守卫与 PR 自查清单：[CONTRIBUTING.md](./CONTRIBUTING.md)
- 精选地图目录与社区投稿：[catalog/featured-maps.json](./catalog/featured-maps.json) · [提交精选地图推荐](https://github.com/ARE-AAC/EraLauncher/issues/new?template=submit_map.yml)

---

## 协议与第三方声明

- **主体源码协议**：本项目采用 **[MIT + No Capture License (MITNC-1.1)](./LICENSE)**（`SPDX-License-Identifier: LicenseRef-MITNC-1.1`）。
  - 这是一份**源码可用协议（非 OSI 认证开源协议）**：对普通个人开发者、团队、高校研究者、商业公司与不涉及不对称封锁的实验室，保留完整 MIT 级别的免费使用、修改、分发与商用权限；
  - 明确保留针对以下 AI 实体的全部权利（含文本与数据挖掘 TDM 权利）：抓取公开作品训练通用基础模型，同时却对公众实施不对称研究封锁或仅向特权 VIP 开放前沿能力的闭源垄断集团及其关联方。
- **独立第三方组件**：
  - P2P 联机集成自 [burningtnt/Terracotta](https://github.com/burningtnt/Terracotta)（`AGPL-3.0`），严格以未修改官方独立二进制 + 本地回环 HTTP IPC 方式调用；
  - 社区词库源自 [CFPAOrg/Minecraft-Mod-Language-Package](https://github.com/CFPAOrg/Minecraft-Mod-Language-Package)（`CC BY-NC-SA 4.0`），独立于启动器源码协议并在合并资源包内保留署名声明。

## M5.5 / 0.6.5 · 在 Iris 中使用光影中文

1. 请先退出游戏。进入光影调参台，选择**原包**。已有旧缓存可直接点「同步并启用汉化」，无需重新推理；首次使用先执行光影翻译。若原包已启用，翻译成功后自动切换，否则只生成副本。
2. 看状态而不是预览计数：「已同步至 Iris · 汉化副本已启用」表示配置选中了新包。下次运行时把游戏语言设为简体中文。作者中文优先，缺译或格式不可靠时由光影回退。若有其他资源包定义同名翻译键，请先排查冲突。
3. 首次同步复制同级 `<包名>.txt`。调参台显示实际写入的设置文件。「还原原包并清理副本」保留最新参数和译文缓存。两边均改过时，请先备份并合并设置再操作。原包更新后请重新翻译或同步。
4. 解压目录也只生成独立 ZIP；账本托管的目录会提示停止。不要手动替换同名汉化副本。自动选包仅针对 Iris，未自动改写 OptiFine 配置。请自行关闭由其他程序启动的游戏。
