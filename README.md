# 纪元启动器 · Era Launcher

**100% MIT 开源的现代轻量 Minecraft Java 启动器**（Windows 10/11 x64），面向所有玩家与整合包创作者打造。

## 快速下载安装（推荐）

前往 [GitHub Releases 最新版](https://github.com/ARE-AAC/EraLauncher/releases/latest) 下载：

- **Windows 安装程序（推荐新手）**：`EraLauncher-v0.6.0-Setup-win-x64.exe`（内置完整 .NET 8 运行环境，中文图形化安装向导，免管理员权限，自动建桌面图标与开始菜单，支持后续启动器内一键热更新）
- **Portable 绿色免安装版**：`EraLauncher-M5-Portable-win-x64.zip`（解压即用，免 .NET 运行库）
- **Lite 极简轻量版**：`EraLauncher-M5-Lite-win-x64.zip`（需本机已安装 .NET 8 Desktop Runtime）

## M5 · v0.6.0

在「下载 → 地图」选择 Java 版地图 ZIP 或输入 HTTPS 直链，导入至当前实例。支持两层嵌套目录、同名另存、查看世界体积与修改时间、备份及打开存档目录。请自行确认地图适用的游戏版本和依赖。

精选目录为 [catalog/featured-maps.json](catalog/featured-maps.json)，暂无托管地图时隐藏推荐区。可在「设置 → 下载与镜像源」修改或留空关闭。开发者请先阅读 [架构说明](docs/ARCHITECTURE.md) 和 [贡献指南](CONTRIBUTING.md)。

## M4 · v0.5.x

**实例 → 整合包更新**：填入 `owner/repo` 或 HTTPS 清单地址。选择「安装为新实例」，或对当前实例「绑定并预览」。只订阅信任的作者；SHA-256 用来核对下载内容与清单是否一致。先退出游戏再更新，预览后源或本地状态变化须重新核对。解除订阅不会删除文件，换整合包请使用新实例。

- 仅修改上次已登记且哈希仍一致的受管文件。首次遇到的现有同名文件即使内容一致也保留为玩家文件，不会自动接管。预设文件只在首次同步且不存在时写入。备份按版本列出，回滚时若文件被手动修改则中止。
- **实例 → DLC 拓展中心**：同步目录并启用拓展。Tier 2 切换前备份受影响目录。Tier 3 需手动选择关联世界，创建新世界后记得返回绑定；关闭会要求核对清单，只有已绑定的世界会被移入保险库。恢复时同名世界不会被覆盖。修改过的挂载文件会阻止卸载。
- **实例 → 创作者发包** 与命令行共用同一引擎。脚本需要 .NET 8 SDK，在项目根目录运行：

```powershell
.\scripts\era-pack.ps1 -InputDir .\my-pack -OutputDir .\out -PackId sample -Name Sample -Version 1.0.0 -McVersion 1.21.1 -LoaderType Fabric -LoaderVersion 0.16.10 -BaseUrl https://github.com/owner/repo/releases/download/v1.0.0/ -Changelog "首发" -DlcCatalogUrl https://github.com/owner/repo/releases/latest/download/dlc-catalog.json
.\scripts\era-pack.ps1 -Mode dlc -InputDir .\my-addon -OutputDir .\out -PackId sample -Name Art -DlcId art -Version 1.0.0 -Tier 1 -BaseUrl https://github.com/owner/repo/releases/download/v1.0.0/
```

输入为游戏目录或包含 `.minecraft` 的实例目录；DLC 目录中的相对路径就是挂载路径。用 `-Previous` 指定旧的 `pack-manifest.json` 生成差量，或指定旧的 `dlc-catalog.json` 合并目录。可加 `-Modrinth` 开启公开模组哈希反查。默认配置目录和 options.txt 使用 seed-only；服务器列表、存档、账户、日志、地图、隔离仓及已挂载 DLC 等不参与发布。请在发布前人工检查自定义脚本和配置是否含私人信息。

将各个 **upload 目录内的文件逐项上传** 到对应 GitHub Release，不是只上传 upload-full.zip 或 upload-delta.zip。下载前缀需使用固定 tag；未改动文件沿用此前的 URL，所以要保留旧 Release。若用 releases/latest 订阅，最新 Release 需同时提供当前清单和关联目录。diff-report.json 只用于本机复核。工具本身不会执行上传。

## M3 · v0.4.0

- **光影**：选择 ZIP 或目录，修改预设、开关和滑块后点「保存」。只有显式启用才写入实例的 `config/iris.properties`。恢复默认会删除所选包的外部覆盖文件；修改前先退出游戏以免冲突。
- **实例 → 扫描并汉化全部 Mod**：读入各命名空间的英文和简体中文 JSON，仅将通过占位符校验的缺失项写到 `resourcepacks/EraAutoChinese.zip`。停用时在游戏资源包列表取消选择即可。光影译文仅存于 `cache/shader-lang`。
- **设置 → 离线汉化**：内置词典无需联网。社区同步和模型安装均为手动操作，遵循下载镜像设置。翻译时只访问本机，未命中或验收失败的词条保留原文。模型和引擎放在数据目录下的 `translation-models`，也可选择本地模型和引擎；安装包不含模型权重。
- 本地推理：[HY-MT1.5-1.8B GGUF](https://huggingface.co/tencent/HY-MT1.5-1.8B-GGUF) Q4_K_M 与 [llama.cpp CPU b13721](https://github.com/ggml-org/llama.cpp/releases/tag/b13721)，下载完成后校验 SHA-256。使用自选引擎时需支持 llama-server 离线模式及 Chat Completions。
- [CFPAOrg 社区译文](https://github.com/CFPAOrg/Minecraft-Mod-Language-Package) 按 [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/) 使用，独立于启动器源码许可。合并后的资源包中保留来源和修改说明。

## 核心特性

- **圆滑灵动的现代游戏启动器界面**：全幅暮色实景舞台、3D 角色皮肤实时旋转试穿（`skinview3d`）、4 套氛围配色（星光晨露 / 星夜极光 / 波西米亚琥珀 / 林间微风）与首页自定义壁纸。
- **全格式整合包双向导入导出**：
  - 导入支持：Modrinth (`.mrpack`)、CurseForge (`.zip`)、MCBBS / HMCL、MultiMC / Prism、PCL2 整合包，以及一键零拷贝纳管本机已有目录。
  - **全能通用导出（单包跨启动器识别）**：单个 `.zip` 同时写入 `mcbbs.packmeta` + `manifest.json` + `overrides/`，拖进 PCL2 / HMCL / BakaXL / CurseForge / 纪元均可直接导入，默认自动隐私脱敏。
- **全能资源下载中心 + 国内高速镜像默认加速**：
  - 支持 100+ Mojang 全部正式版 / 预览版 / 远古版 / 愚人节版 + NeoForge / Fabric / Forge 一键安装；
  - 支持 Mod（自动递归补齐缺失前置、跳过已有前置）、整合包、数据包、资源包、光影包与 **LittleSkin 实时 3D 社区皮肤库**；
  - 默认国内 **BMCLAPI 高速镜像**，海外玩家可在设置一键切换官方直连。
- **陶瓦（Terracotta）P2P 免穿透联机**：通过未修改官方二进制 + 本地回环 HTTP IPC 集成，一键开房生成邀请码、访客粘贴直连进服，跨最新 HMCL / PCL-CE 互通。
- **PCL 级崩溃日志自动诊断**：异常退出自动定位最新 `crash-reports` 与 `latest.log`，识别常见崩溃原因与疑似模组，支持一键导出自动脱敏的错误报告 `.zip`。
- **GitHub Releases 自动检测与一键热更新**：支持国内镜像加速拉取 `latest.json`、强制 SHA-256 校验，更新时完整保留 `data/` 账号与实例配置。

## 技术栈

- **后端与桌面壳**：C# `.NET 8` + `CmlLib.Core` + Win32 DWM 无边框 `WebView2`
- **前端界面**：`Vue 3` + `TypeScript` + `Tailwind CSS` + `Pinia` + `skinview3d`

## 构建方式

```powershell
# 1. 运行后端单元测试
dotnet test EraLauncher.sln -c Release

# 2. 一键编译前端并打包 Lite (3.6 MB) + Portable (70 MB) + latest.json
powershell -ExecutionPolicy Bypass -File scripts\build-release.ps1
```

## 开源许可与第三方致谢

- 本项目主体源码采用 **[MIT License](./LICENSE)** 开源。
- P2P 联机模块集成自开源项目 [burningtnt/Terracotta](https://github.com/burningtnt/Terracotta)（AGPL-3.0），严格以未修改独立进程 + 本地 HTTP IPC 方式调用。
