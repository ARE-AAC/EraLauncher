# 参与浮星启动器（StarEra Launcher）开发

## 环境与检查

Windows 10/11 x64，.NET SDK 8、WebView2 Runtime、Node.js 22.13+（建议 24 LTS）、npm、PowerShell。安装包可选 Inno Setup 6。首次还原需要 NuGet/npm 包源，此后测试只用模拟 HTTP 和临时实例。

在仓库根目录执行：

```powershell
npm --prefix src/EraLauncher.Web ci
npm --prefix src/EraLauncher.Web run lint
npm --prefix src/EraLauncher.Web run build
node --test tests/BrowserAndState.test.cjs
dotnet build EraLauncher.sln -c Release -warnaserror
dotnet test EraLauncher.sln -c Release --no-build --verbosity minimal
```

离线复核可给 build 追加 `-p:NuGetAudit=false`，仅限已有可信还原缓存的本地验证，不改变项目或 CI 策略。Node 用例取生产注入脚本、Vue 响应式对象和模拟 DOM/RPC 测竞态；这不等同 WebView2 实机交互。

## 守卫和发版约定（0.8.6 / M7.6）

- `ArchitectureGuardTests`：Core 不依赖 WPF，业务切片不依赖 Bridge；组合根、镜像策略、资源包列表解析器各一处；核对后端路由、TS 类型表、领域封装、三语键与插值参数。新增 UI 选项请同时检查简中、繁中、英文及宿主托盘。
- 常规文件以 350 行为目标。Core / Host 的 C# 与 Web 的 Vue / TS 不超过 450 行；`MainWindow.xaml.cs` ≤ 200，`stores/*.ts` ≤ 220。串行保存设置，异步搜索、换肤和翻译必须拒绝过期结果；不要直接给远程网页注册 Bridge。
- 版本同步只有四处：`src/EraLauncher.Core/Updates/UpdateService.cs` 的 CurrentVersion、`src/EraLauncher.Host/EraLauncher.Host.csproj` 的 Version、`scripts/build-release.ps1` 的 version、`installer/EraLauncher.iss` 的 AppVersion。另核对打包标签、`CHANGELOG.md` 和下载示例。修复候选无需提前升版。
- 手验用独立数据根：隐藏到托盘再运行第二次、切三语、恢复、完全退出；切换实例后验证下载目标；快速跳页/切原文后确认无旧译文回填。关机与更新重启请在可丢弃的 Windows 测试机上验收。

## 本地打包

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-release.ps1
powershell -ExecutionPolicy Bypass -File scripts\smoke-release.ps1
powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1 -Version 0.8.6 -Label M7.6
```

`publish` 是输出目录，不要把自己的游戏实例放在这里。冒烟检查 Lite 的哈希、隔离窗口及临时目录清理，不等同于安装程序、网络或游戏实测。发版前复核版本、变更说明、三个 ZIP（Lite、Portable、PortablePatch） 的 SHA-256、安装程序和 latest.json；打包不代表已发布。

## PR 自查

- [ ] 按 [.editorconfig](.editorconfig) 和 [架构说明](docs/ARCHITECTURE.md) 组织代码。新增服务保持短小；业务文件上限 450 行，复杂流程拆出按职责命名的函数。
- [ ] Core 无宿主依赖，切片不引用 Bridge。保留旧 RPC、事件及存储路径。新增端点同步类型表、领域 API、路由和离线测试。
- [ ] 前端不引入 any、原生下拉、Emoji 或第八个顶栏；使用 EraSelect、主题变量及已有按钮规范。
- [ ] 下载经过统一镜像和大小/完整性检查，错误或取消不留下部分目标；验证路径、重名、链接及损坏输入。不要上传个人目录、访问凭据或玩家数据。
- [ ] 测试、lint、构建通过；PR 写明行为差异、验证命令、实际结果与未实测范围。禁止为通过测试删除断言或全局关闭分析器。
- [ ] M5.5 / 0.6.5 光影变更：在临时实例回归 `ShaderSyncTests`、旧翻译测试与 RPC 测试；比较原 ZIP、账本哈希，检查原生中文、颜色、同级参数、启用、冲突和还原。不提交本地模型、玩家缓存或第三方光影包。冒烟不能证明游戏内实际着色和选项显示。

## 资源库与浏览器改动的本地复核

- 快捷安装、资源库安装须共用目录预约与分类。保留原始文件，不以扩展名、显示名称、界面标签或第一个实例兜底。安装操作先捕获目标和选择快照，成功创建后的预装错误单独呈现。不要把数据包写到实例根并报成功。
- 保留真实 Vue 调度和注入脚本的 Node 测试；合成 JAR、假 HTTP 与独立目录用于 .NET 回归。至少覆盖并发保存、重复点击、失败清理、旧页面回调、缓存失效、认证拒绝、调用方取消。原生字符串与三份 Web 字典同步检查。
- 执行 npm lint（零警告）、Web build、Release -warnaserror、.NET 和 Node 测试后再本地构建。先保存 publish 下同名旧产物；只在独立临时目录对新 Lite ZIP 执行 smoke-release。标题、窗口归属、Vue 挂载和清理通过不代表所有下载、代理、真实网页或关机流程都已实测。
- 验收报告必须说明外部进程、非配合式取消与断电边界。禁止用回滚脚本改写正在复核的工作树。打包不等于授权提交或发布。
