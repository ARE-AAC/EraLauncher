# 纪元启动器 · Era Launcher

**100% MIT 开源的现代轻量 Minecraft Java 启动器**（Windows 10/11 x64），面向所有玩家与整合包创作者打造。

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
