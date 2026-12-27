# 浮星启动器（StarEra Launcher）架构 · M5

## 依赖方向

箭头代表调用或引用。Core 不引用 Host，也不要求 WPF。只有组合根知道如何创建服务。业务切片不接触 RPC、WebView 或原生对话框。

```text
Vue view → channel / settings component → api/{domain}.ts → endpoint → bridge.ts
         ↘ useAppStore → theme / instance / task （组合式状态）
                                            ↓ WebView2 消息
Host: MainWindow + MainWindow.Chrome → EraServices.Create(paths, dialogHooks)
                                            ↓
Core: RpcDispatcher → IRpcModule × 8 → Maps / Maintenance / Discover / PackUpdates / Dlc / ...
                                            ↓
                    Infrastructure (EraJson, MirrorPolicy, ResilientDownloadClient,
                                    ArchiveReader, LegacyText) + LocalFiles
CLI:  EraLauncher.Pack → PackPublisherService
```

- 一个窗口持有一张服务图，关闭时释放其拥有的 HTTP 客户端、存储及联机服务。宿主线程处理窗口和对话框。旧构造函数保留给无界面集成和离线注入。
- 取消信号留在任务模块，翻译进程按任务创建和释放。Bridge 不保存游戏数据，不在请求中重复组装服务。
- `DiscoverService` 是给旧调用方的门面。版本缓存、Modrinth 搜索和依赖安装分别由独立组件完成。整合包识别、外部实例探测、皮肤来源、导出元数据也各自独立。
- `api/contracts.ts` 是请求、返回和事件的类型表。仅传输层有通用调用，页面不传任意方法名。纯 DTO 不依赖运行时 Store。

## 一次请求：导入 ZIP

1. 下载中心选择“地图”。`MapsChannel` 读取当前实例 id，原生对话框只返回玩家选择的路径。
2. `mapsApi.importZip({ instanceId, path })` 发送 `{id,method,params}`。主窗口检查来源并在后台调用 `DispatchAsync`。
3. `DiscoverAndMapsRpcModule` 从注册表取得游戏目录，检查游戏状态；调用方不直接指定游戏目录。
4. `MapArchiveInstaller` 预检所有路径、类型、数量与长度，查找唯一的 `level.dat`。仅解压世界子树。暂存与目标在同一文件系统；校验 GZip/NBT 后以目录移动提交，冲突追加编号，失败清理暂存。
5. 返回 `{id,ok:true,data}` 或 `{id,ok:false,error,code}`。保留旧错误文本字段，事件仍走 `{event,data}`。前端只刷新仍处于选中状态的实例。

## 新增切片和频道

1. 在 `src/EraLauncher.Core/<Feature>/` 定义 DTO 和服务。通过构造参数注入路径、配置、HTTP；不要引用 Bridge 或宿主。内部 helper 使用 `internal`，测试由 `InternalsVisibleTo` 访问。
2. 在 `Composition/EraServices.cs` 声明所有权、构造和释放顺序。在 `Bridge/Modules` 注册端点；新增模块时在 `RpcDispatcher.Register` 装配一次。重复路由在初始化阶段失败。
3. 更新 `api/contracts.ts` 与对应的 `api/<feature>.ts`。在 `components/discover` 新建频道，由 `stores/models.ts` 的 `DownloadChannel` 和 `DiscoverView.vue` 选择；不要新增顶栏或直接操作 WebView。
4. 使用 `EraSelect`、已有样式变量与 lucide 图标。长任务要处理错误、取消、切换实例后的迟到结果。为新切片加入依赖护栏与模拟 HTTP 回归测试。

## 安全不变量

- 保留 `config.json`、`accounts.dpapi.json`、`instances`、`.era-pack`、`.era-dlc`、`EraAutoChinese.zip`。账号不进日志或导出。旧配置缺字段时沿用默认值。
- 共享下载器只接受无用户信息的 HTTPS；镜像只匹配精确域名。国内优先加速，官方优先遵循旧功能的回退策略。校验成功后才替换目标。整合包、DLC、精选地图须带 SHA-256。手贴直链若无作者哈希，只做传输、大小及内容校验。
- 账本只管理登记文件，种子文件不覆盖用户改动。DLC 挂载单独记账。不得把保险库当作普通世界目录。备份跳过链接和 session.lock，不覆盖已有备份。
- 地图目录按来源 URL 分缓存，10 分钟新鲜期；留空关闭，断网可读上次成功结果。地图不以 Modrinth 项目类型搜索。ZIP 和展开后总量各上限 2 GiB，条目上限 10 万，最多剥离两层。NBT 校验不代表特定 MC 版本、数据包或 Mod 兼容性。
- 测试只用临时数据根。冒烟只运行隔离启动器，不运行游戏，不操作其他启动器窗口。

## M5.5（0.6.5）· 光影翻译发布

- 入口：`ShaderWorkbenchView` → `api/localization.ts` → `ShadersAndLocalizationRpcModule`。`i18n.translateShader` 复用本地翻译流水线；`shaders.syncChinese` 从旧缓存显式同步并启用，`shaders.restoreOriginal` 还原。后两者均返回 `Inspection`：`effectiveName` 决定读写哪个 .txt，`hasCopy`、`synced` 和 `inUse` 分别表示有副本回执、哈希匹配和当前选中。预览计数不是游戏内计数；languageKeys 仅对匹配的副本展示重读查验过的语言键数（含作者原文）。
- Iris 1.8.14-beta.1 / MC 1.21.1：`ShaderPack` 将 shaders 下的 lang 目录交给 `LanguageMap`，文件名按 Locale.ROOT 小写，每种语言整表注册。`Properties.load(Reader)` 读取 UTF-8，输出唯一的 `shaders/lang/zh_cn.lang`（无 BOM）；`ShaderProperties` 解析的是另一份配置。`MixinClientLanguage` 先让普通语言表的同名键生效，故不把跨包重名键写入全局资源包。[OptiFine 说明](https://github.com/sp614x/optifine/blob/master/OptiFineDoc/doc/shaders.properties) 仅作包内布局参考，未验证其运行时行为。
- `ShaderPackParser` 区分原始值与去颜色的预览；`ShaderPropertiesText` 处理续行、注释、空白、转义和原生空值。`ShaderLabels` 为光影单独处理首尾颜色及可定位的装饰，最终仍须通过 `PlaceholderShield.Matches` 的完整顺序校验。不能安全还原的旧缓存只供预览或重新翻译。原生键（含空值）优先，不参与自动翻译。
- `ShaderArchive` 使用 ArchiveReader 和 PackIo 路径校验，不落盘解压。拒绝链接、穿越、重名、多根和异常压缩比；上限 5 万项、单项 128 MiB、总展开 512 MiB。目录按排序后的完整内容识别；受管目录拒绝发布。源 ZIP 的字节哈希继续作为缓存键。
- `ShaderConfigService` 串行化提交，经 PackIo.Gate、组合根注入的启动进程互斥检查、配置锁，再复查源哈希及账本。`ShaderPublication` 以私有 `data/shader-sync` 回执保存源、输出及初始设置摘要，后缀本身不授予删除权。首次复制用户参数；后续按初始摘要判定单侧更新或拒绝双侧冲突。版本戳包括目标文件名，阻止跨副本旧页面保存。
- 独立 ZIP 由 LocalFiles.Replace 原子替换，重读校验后提交设置、回执，最后原子更新 `config/iris.properties`（非 ASCII 文件名转义）。`ShaderMutation` 对一般写入异常回退，非跨文件断电事务。清理只删除有回执且哈希匹配的副本；选中时切回原名，不强制开启已关闭的光影。不会更新整合包账本。运行状态仅覆盖本启动器跟踪的进程。
