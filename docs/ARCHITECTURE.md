# 浮星启动器（StarEra Launcher）架构 · 0.8.14 / M7.14

## 依赖方向

箭头代表调用或引用。Core 不引用 Host，也不要求 WPF。只有组合根知道如何创建服务。业务切片不接触 RPC、WebView 或原生对话框。

```text
Vue view → channel / settings component → api/{domain}.ts → endpoint → bridge.ts
         ↘ useAppStore → theme / instance / task （组合式状态）
                                            ↓ WebView2 消息
Host: MainWindow + MainWindow.Chrome → EraServices.Create(paths, dialogHooks)
                                            ↓
Core: RpcDispatcher → IRpcModule × 9 → Maps / Maintenance / Discover / PackUpdates / Dlc / ...
                                            ↓
                    Infrastructure (EraJson, MirrorPolicy, ResilientDownloadClient,
                                    ArchiveReader, LegacyText) + LocalFiles
CLI:  EraLauncher.Pack → PackPublisherService
```

- 一个窗口持有一张服务图，关闭时释放其拥有的 HTTP 客户端、存储及联机服务。宿主线程处理窗口和对话框。旧构造函数保留给无界面集成和离线注入。
- 取消信号留在任务模块，翻译进程按任务创建和释放。Bridge 不保存游戏数据，不在请求中重复组装服务。
- `DiscoverService` 是给旧调用方的门面。版本缓存、Modrinth 搜索和依赖安装分别由独立组件完成。整合包识别、外部实例探测、皮肤来源、导出元数据也各自独立。
- `api/contracts.ts` 是请求、返回和事件的类型表。仅传输层有通用调用，页面不传任意方法名。纯 DTO 不依赖运行时 Store。

## 0.8 系列：十分钟读懂五条主线

1. **启动和退出**。`App.xaml.cs` 先创建会话内的唤醒事件，再竞争互斥量。后来的进程发信号后直接退出，不抢 WebView2 的数据目录。`--smoke-test` 只接受临时目录下全新的 EraSmoke-GUID 解压树，用独立的互斥量和事件。更新模块发 `force-close`，更新脚本等旧 PID 消失后才重启。
   `MainWindow` 管启动和本地来源校验；Dialogs 管原生对话框；Chrome 管窗口、系统注销和托盘。托盘注册成功才隐藏，Explorer 重启后重建；设置成功落盘后更新三语标签。系统结束会话、托盘退出和热更新不再拦截关闭。隐藏保留服务，退出才删除图标、释放句柄、WebView 和服务图；仅在配置允许时有限等待陶瓦关闭，不主动终止游戏。
2. **换肤和挂载**。`GameLaunchService` 用实例 ID 和规范化目录避免并发启动。`LoaderInstallation` 准备加载器，`GameArguments` 组装参数。离线账号由 `SkinService` 限制大小、PNG 签名、分块和尺寸；`LocalSkinServer` 提供临时回环服务，`OfflineSkinPackWriter` 写带所有权标记的 `EraOfflineSkin.zip`。账号切换或清除后在下次启动同步。无效或不属于启动器的同名包不覆盖；挂载失败可从启动日志排查。
   语言包和皮肤包共用 `ResourcePackOptions` 的锁和解析器。保留 BOM、其他行及无关条目的相对次序；新空列表先放 vanilla。拒绝重复行、坏 JSON 和读取后发生的变化。先写临时 ZIP，再挂载并替换；改名失败时仅在设置仍匹配本次结果时补偿。它不是跨进程或断电事务。`TranslationTarget.IsGeneratedPack` 统一列出三语及皮肤包；`PackIo` 复用导出策略保护个人输出。
3. **两个 WebView**。主界面用本地虚拟主机，只有核准来源的消息进入 RpcDispatcher。外部 HTTPS 文档使用独立 `webview2-browser`，禁 Host 对象，零业务 RPC；只处理受限翻译消息。导航、隐藏、关闭、切目标/模式会取消旧请求；会话号、递增批次和来源校验保护回写。脚本在停止时拆掉观察器和滚动监听；只还原仍为原译文的文本节点，跳过表单、代码、数字与版本号。关闭导航到空白页，最终释放在宿主退出。
   `WebPageTranslator` 先用术语表和缓存，之后依次尝试 Google clients5、Bing、MyMemory；带行号的批次必须逐行对齐，否则分开请求。过长文本不截断外发；未命中再尝试已就绪的本地模型或保留原文。网页翻译与 Mod/光影本地翻译是两条路径：后者按 `TranslationTarget` 选择 zh_cn / zh_tw / en_us、词典、缓存域和独立输出文件。
4. **网络路由**。`EraServices` 把配置接到共享 API、下载和更新的 `EraHttp`。显式代理优先，无效配置拒绝保存；自动模式下，指定国内域名的无正文 GET/HEAD 优先直连，失败再走系统。其他请求仅对确认拒绝连接的回环系统代理回退；有正文或非幂等请求在交给传输层前决定路线，回退层不重发。可重试请求创建新消息；取消不触发重试。镜像地址选择仍归 MirrorPolicy。此策略不控制系统浏览器或第三方独立网络栈。
5. **保活和数据归属**。`App.vue` 保活 Discover / News，Discover 再保活频道。搜索以实例 ID、MC 版本和加载器判定是否失效，隐藏期间只标记，重新激活再查。`ResourceDetailModal` 固定下载目标，迟到结果不写到下一实例。`appStore` 负责组合与串行保存；默认值归 `defaultConfig.ts`。主页拆出 `PlayNews` 和 `usePackPreview`。设置卡片通过 `t` 读三个同构字典。见 [参与指南](../CONTRIBUTING.md) 的守卫、四处版本同步和本地打包清单。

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

## M7.14 本地候选：生命周期与资源事务

- 浏览器只让 BrowserDownloads 选择下载目录的直属文件。打开白名单限普通文本和几种位图；目录按钮只传目录参数。活动任务不占历史的 40 项配额。WPF 每 200 ms 采样可见进度条，结束解绑；收起面板继续下载，关闭网页取消传输。历史只保存无查询、无片段、无用户信息的 HTTPS 来源。
- 关窗到托盘仍保留工作；退出先拒绝新操作，取消请求并异步等待已接收的 RPC 与快捷写入，再释放浏览器、主 WebView、服务及互斥量。系统会话结束不阻拦系统关机。陶瓦自动关闭只认本次启动握手确认的端口，用户的手动关闭命令独立。
- 资源库导入与浏览器快装共用分类器。存入资源库不代表已安装。世界数据包仅收藏，请复制到对应实例的 saves/世界名/datapacks；不推测第三方全局加载器。混合用途包需指定分类。模组识别依赖常见加载器标记，不代表来源可信。目录、条目与摘要检查也不代表游戏能加载。
- 安装在启动服务内预约实例 ID 和规范目录，复用启动互斥。库与快装逐文件原子发布：相同内容跳过，不覆盖同名不同内容的文件；部分成功保留并报告。地图继续由地图安装器处理。列表只缓存轻量字段，按路径、大小、写入与创建时间失效；摘要不解析模组。Modrinth 入库校验所有提供的 SHA-1/SHA-512，不再静默回退别的版本。
- 网页翻译单批协作取消预算 6/8/5 秒，最后给就绪的本地模型 6 秒。认证拒绝后仅刷新一次，限流按主机冷却。WebView2 只为视口附近候选测量布局，结构变动按子树更新；失效的译文不得覆盖新 DOM。
- 资讯缓存保持协议 3，以来源和代理指纹判定是否可复用。生产图由 EraHttp 提供独立自定义订阅传输，不跟随重定向；只连接校验后的公网地址。显式代理下暂停自定义源而非绕过代理。订阅最多 16 个，每组 8 个。外部注入的 HttpClient 由调用者负责等价策略。
- 原生打开、另存为和目录选择窗口：业务页面通过强类型字典在点击时取标题和筛选描述，文件掩码留在代码中。AppAndConfigRpcModule 按当前语言补缺省项，保留调用方显式传入的值。
