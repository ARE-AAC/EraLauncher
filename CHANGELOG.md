# 更新日志 · Changelog

所有重要版本变更均记录于此。格式遵循 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)。

## [0.8.1] - M7.1 (2026-12-29)

### 修复
- **彻底修复内置网页浏览器被主界面 WebView2 遮挡（WPF HwndHost Airspace 冲突）**：将主界面与内置网页拆分为互不重叠的两行布局（`UiRow 60px` + `BrowserRow *`），点击任意书签或外链立即原生渲染网页工具栏与实时网页内容，切回「启动」「资源」时仍保持后台保活零重载。

## [0.8.0] - M7.0 (2026-12-29)

### 新增与优化
- **内置非阻塞网页浏览器（后台保活 + 一键自动翻译）**：
  - 顶栏新增「网页 / Web」标签（打开网页时点亮绿点指示），使用独立无 RPC 权限的原生 Chromium WebView2 沙箱直接打开 Modrinth、CurseForge、MC 百科、LittleSkin、GitHub 等外链，不受 `X-Frame-Options` 限制；
  - 切换回「启动」「资源」「光影」等页面下载或启动游戏时，网页自动隐藏并在后台保持原样，再次点击「网页」零延迟恢复；
  - 内置工具栏自带「自动翻译（简中 / 繁中 / EN）」与「双语对照 / 原地替换」模式切换，优先复用本机离线 `HY-MT1.5-1.8B` 模型并支持免模型在线翻译兜底。
- **Mod、资源包与光影多语种双向离线翻译（简中 / 繁中 / 英文）**：
  - 扩展 `NonDestructiveResourcePackWriter`、`LocalTranslationService` 与 `ShaderPublication`，全面支持 **汉化（`zh_cn`）、繁化（`zh_tw`）与英化（`en_us`）**；
  - 支持扫描并翻译含 `assets/*/lang/*.json` 的第三方资源包（ZIP 与解压目录），智能识别中文 Mod 混写在 `en_us.json` 内的中文键，按目标语种独立输出至 `EraAutoChinese.zip` / `EraAutoTraditional.zip` / `EraAutoEnglish.zip` 与 `*.EraZH.zip` / `*.EraTW.zip` / `*.EraEN.zip`，互不覆盖。
- **修复双击最大化显示异常与宽屏自适应布局**：
  - 修复 WPF `WindowChrome` 最大化时的四边 7px 溢出裁切、圆角间隙与多屏副屏偏移问题；
  - 拓宽宽屏容器上限并优化首页 Hero 与下方卡片的垂直弹性伸展，最大化后视觉饱满协调。

## [0.7.0] - M6.0 (2026-12-29)

### 新增与优化
- **全界面多语言国际化（`zh-CN` 简体中文 / `zh-TW` 繁體中文 / `en-US` English）**：
  - 在 `LauncherConfig` 新增 `UiLanguage` 持久化配置，前端采用类型安全的独立 JSON 词典（`src/i18n/locales/*.json`）覆盖顶栏、主启动页、资源下载、联机、实例库、资讯、设置与账号弹窗；
  - 顶栏与「设置 → 个性化与界面」均支持一键实时切换语言，并新增自动化架构守卫测试验证三语词典 100% 键完整率与 `{placeholder}` 占位符一致性。
- **启动器高速自动更新改造（多节点 EdgeOne/CDN + 6 线程并发 + 4 MB 增量热更包）**：
  - 将 `MirrorPolicy` 升级为 5 节点国内高速 GitHub 镜像容灾池（`edgeone.gh-proxy.org` → `cdn.gh-proxy.org` → `hk.gh-proxy.org` → `gh-proxy.org` → `gh-proxy.com` → 官方直连），实时展示当前加速节点与 `MB/s` 下载速率；
  - `UpdateService` 启用 6 线程 Range 分片并发下载（分片阈值下调至 4 MB），并新增绿色便携版增量热更包（`PortablePatch`，约 4 MB 替代 70 MB 全量包；严格校验本机 `.NET 8` 运行时版本精确匹配，不匹配时自动回退全量包，全程强制 SHA-256 校验）。
- **皮肤下载分页与跳页体验修补**：
  - 后端 `SkinGallery` 准确解析 LittleSkin `next_page_url` / `last_page` / `total` 元数据；
  - 前端 `EraPagination` 在无界分页模式下新增滑动可点击页码窗与 `+5` / `+10` 快捷跨页，配合 `SkinGalleryChannel` 竞态保护、翻页平滑回顶与空页一键返回，彻底告别机械逐页翻页。

## [0.6.7] - M5.7 (2026-12-28)

### 新增与修复
- **离线账号自定义皮肤与手臂模型自动注入游戏（`LocalSkinServer` + `authlib-injector`）**：
  - 彻底修复离线账号在启动器内导入或从 LittleSkin 皮肤库应用的皮肤仅在启动器 3D 预览显示、进游戏后仍为默认皮肤的问题（无需安装任何皮肤 Mod）；
  - 启动时在 `127.0.0.1` 临时开启免管理员权限的本地 Yggdrasil 服务，通过 BMCLAPI 镜像自动拉取并校验 `authlib-injector.jar`（缓存一次后永久离线可用，首次断网自动优雅降级不阻断启动），支持 RSA-2048 签名、粗臂/细臂（`classic` / `slim`）模型与 `OfflinePlayer` UUIDv3，单人与陶瓦 P2P 离线联机均生效，游戏退出后自动清理释放。

## [0.6.6] - M5.6 (2026-12-28)

### 修复
- **根治游戏加载期最小化后无法点回窗口的问题（`GameWindowGuard`）**：
  - 针对 Windows 下 NeoForge `EarlyDisplay` 与 GLFW 窗口交接时，最小化窗口被写入离屏哨兵坐标 `(-32000, -32000)` 导致还原后不可见的经典问题，新增独立进程窗口自愈守护 `GameWindowGuard`；
  - 保持当前最小化/显示状态不抢焦点，仅静默修正离屏 `rcNormalPosition` 至主屏正中，兼容多显示器负坐标（左侧副屏不误判），并随游戏进程退出自动释放。

## [0.6.5] - M5.5 (2026-12-27)

### 品牌升级与新增
- **正式更名为「浮星启动器 · StarEra Launcher」**：全面更新窗口标题、顶栏品牌、安装程序与文档（底层仓库、`EraLauncher.exe` 与数据目录保持不变，老用户自动更新 100% 无缝兼容）。
- **全下载频道自定义页码跳转**：新增统一分页栏组件 `EraPagination`，支持快捷页码按钮与输入任意页码直跳，全面覆盖在线地图、Mod / 整合包 / 数据包 / 资源包 / 光影包与玩家皮肤库。

### 优化与修复
- **光影译文实装同步至 Minecraft（Iris / OptiFine）**：新建独立无损 `*.EraZH.zip` 派生包，合并作者中文与经过色码/占位符校验的译文，多光影包汉化副本各自永久保留互不覆盖；支持旧缓存一键同步、无缝切换与一键还原原包；订阅整合包实例同样流畅支持 Iris 偏好文件读写。
- **在线地图库默认直连 6,800+ 全量实时库**：打开与切换分类默认实时检索 MCIM CurseForge Worlds 6,800+ 地图（支持最高 800 页翻阅、10 分钟内存 / 30 分钟本地磁盘缓存、非空岛分类去噪），仅在镜像超时时自动回退至内置 101 张精选直链库兜底。

## [0.6.4] - M5.4 (2026-12-27)

### 修复
- **彻底修复光影与 Mod 本地离线 AI 汉化（`HY-MT1.5-1.8B`）返回 `模型 0` 全部保留原文的问题**：
  - 将发送给离线模型的 JSON 提示词由多行缩进格式（`EraJson.Exact`）改为单行紧凑 JSON + 行内术语提示，根治 1.8B 小模型在 `json_object` 约束下输出空对象 `{  }` 的回归；
  - 将批次解析由「全有或全无」升级为保留单批内全部合法译文并仅对漏译项重试，同时缩窄长文本批次上限至 1,400 字符以提升长注释翻译稳定性与进度条响应速度。

## [0.6.3] - M5.3 (2026-12-27)

### 优化与修复
- **重构在线地图分类体系（秒开 + 去串味 + 抗 522 兜底）**：
  - 内置 101 张经实测核验、跨分类零重复且 100% 支持直链一键安装的 8 大玩法分类地图库（空岛单方块 / 生存 / 冒险地牢 / 建筑城市 / 跑酷 / 解谜密室 / 恐怖 / 模组世界），点选分类 0ms 秒开；
  - 实时联网搜索新增 OneBlock/SkyBlock 跨分类去噪、30 分钟磁盘持久化缓存与 MCIM 522 超时无感降级兜底；
  - 切换分类立即清空旧卡片并展示加载骨架屏，并新增「联网搜全网」按钮按需检索 6,800+ 全网地图。

## [0.6.2] - M5.2 (2026-12-27)

### 新增
- **在线地图库（6,800+ 世界地图实时检索）**：接入 MCIM CurseForge Worlds (`classId=17`) 镜像，支持中英文关键词搜索、按 7 大地图分类 / MC 版本 / 热度与下载量筛选、分页浏览、历史版本选择弹窗与一键导入当前实例（自动校验 `level.dat` 与路径安全）；尊重作者禁止直链分发设置并提供主页直达。

### 修复
- **彻底解决陶瓦联机（Terracotta）每次启动闪现「需下载」与更新后重复下载问题**：将二进制存储目录永久迁至 `data/runtime/terracotta` 并自动无缝迁移旧版 `runtime/terracotta` 中的核心文件；热更新脚本与 Windows 安装程序同步保护 `runtime/`；联机页面消除未检测完成前的误报闪烁并在切换标签时瞬时保持就绪状态。

## [0.6.1] - M5.1 (2026-12-27)

### 新增
- **实例安全卸载向导**（`instances.inspectStorage` / `instances.uninstall`）：实时统计 Mod、光影、资源包与存档体积；支持「仅移出列表」与「彻底卸载磁盘文件」两种模式；卸载前默认勾选将 `saves/` 备份为 ZIP；对外部纳管目录施加硬性防误删保护，并阻止在游戏运行或整合包同步期间执行删除。
- **实例内容管理器**（`instances.contentList` / `contentToggle` / `contentDelete`）：按 Mod / 光影 / 资源包 / 世界存档四个分页集中浏览、搜索，支持一键启用/停用 Mod（`.jar` ↔ `.jar.disabled`）及单项二次确认删除。
- **系统存储概览与清理**（`app.storageOverview` / `app.storageCleanup`）：在「设置 → 联机、诊断与系统」直观展示下载缓存、整合包备份、CAS 资产库、离线翻译模型与托管实例空间占用，并支持分项清理。
- **精选地图首批开源目录与分类筛选**：在 `catalog/featured-maps.json` 收录经真实下载与 `level.dat` / SHA-256 核验的开源 Java 版地图，在「资源 → 地图」增加分类筛选胶囊、目录刷新与社区地图投稿入口。
- **开源社区工程基建**：新增 GitHub Actions 自动 CI（Windows 构建、零警告检查、ESLint、全量测试与架构守卫）、Issue 表单模板（Bug / 功能建议 / 精选地图投稿）、PR 自查模板与独立 `CHANGELOG.md`。

### 变更
- 协议切换为 **MIT + No Capture License (`MITNC-1.1`)**（源码可用协议，保留 MIT 级自由使用与商用权限，排除对公众实施不对称研究封锁或 VIP 圈地并抓取公开作品训练的 AI 巨头）。
- 升级 `scripts/smoke-release.ps1` 自动读取 `latest.json` 中的 Lite 发行包名称。

## [0.6.0] - M5

### 新增
- **世界地图模块**：新增「资源 → 地图」频道，支持精选目录、本地 ZIP 导入、HTTPS 直链下载、自动剥离 1–2 层嵌套目录、UTF-8 / GB18030 中文文件名、GZip/NBT `level.dat` 校验、防路径穿越与 2 GiB 解压上限、同名自动编号以及世界 ZIP 备份导出。
- **Windows 中文安装程序**：新增 Inno Setup 6 安装包构建脚本，免管理员权限安装、自动创建快捷方式。
- **自动化架构护栏**：引入 `.editorconfig`、`Directory.Build.props`、ESLint `--max-warnings 0` 与 14 项架构守卫单元测试。

### 重构
- 后端 `RpcDispatcher` 拆分为 8 个领域 RPC 模块并由 `EraServices` 统一装配与释放；下载、镜像、哈希与原子文件替换收敛至 `Infrastructure/`。
- 前端建立 `api/contracts.ts` 端到端强类型契约与领域 API，彻底清除业务层 `any` 与裸 `bridge.call`。

## [0.5.0] - M4

### 新增
- **整合包增量更新**：支持 `owner/repo` 简写订阅、国内镜像回退、差量预览、SHA-256 校验、CAS 去重、受管文件账本保护、自动备份与回滚。
- **免费 DLC 拓展中心**：支持独立存储、NTFS 硬链接挂载、冲突检测、Tier 1/2/3 分级安全策略与世界存档保险库。
- **创作者发包引擎 & `era-pack` CLI**：支持全量/差量整合包与 DLC 打包、隐私清洗、Modrinth 公开模组哈希反查。
- **专属整合包主推频道**：`catalog/featured-packs.json` 支持首页/下载中心一键订阅推荐整合包。

## [0.4.0] - M3

### 新增
- **光影调参台**：解析光影 `shaders.properties` 预设、分类、开关、滑块与枚举，支持离线中文注释与无损配置保存。
- **离线自动汉化**：内置术语词典 + CFPAOrg 社区词库同步 + SQLite 缓存 + 本地 `HY-MT1.5-1.8B GGUF` / `llama.cpp` 推理，无损输出独立 `EraAutoChinese.zip` 资源包。

## [0.3.0] - M2

### 新增
- 陶瓦（Terracotta）P2P 免穿透联机、3D 角色皮肤实时试穿（`skinview3d` + LittleSkin）、全格式整合包双向导入导出、PCL 级崩溃日志自动诊断、国内 BMCLAPI 默认镜像与 GitHub Releases 一键热更新。
