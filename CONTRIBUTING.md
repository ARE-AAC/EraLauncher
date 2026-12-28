# 参与浮星启动器（StarEra Launcher）开发

## 环境与检查

Windows 10/11 x64，.NET SDK 8、WebView2 Runtime、Node.js 22.13+（建议 24 LTS）、npm、PowerShell。安装包可选 Inno Setup 6。首次还原需要 NuGet/npm 包源，此后测试只用模拟 HTTP 和临时实例。

在仓库根目录执行：

```powershell
npm --prefix src/EraLauncher.Web ci
dotnet test EraLauncher.sln -c Release
dotnet build EraLauncher.sln -c Release --no-restore
npm --prefix src/EraLauncher.Web run lint
npm --prefix src/EraLauncher.Web run build
```

## 本地打包

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-release.ps1
powershell -ExecutionPolicy Bypass -File scripts\smoke-release.ps1
powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1 -Version 0.6.6 -Label M5.6
```

`publish` 是输出目录，不要把自己的游戏实例放在这里。冒烟检查 Lite 的哈希、隔离窗口及临时目录清理，不等同于安装程序、网络或游戏实测。发版前复核版本、变更说明、两个 ZIP 的 SHA-256、安装程序和 latest.json；打包不代表已发布。

## PR 自查

- [ ] 按 [.editorconfig](.editorconfig) 和 [架构说明](docs/ARCHITECTURE.md) 组织代码。新增服务保持短小；业务文件上限 450 行，复杂流程拆出按职责命名的函数。
- [ ] Core 无宿主依赖，切片不引用 Bridge。保留旧 RPC、事件及存储路径。新增端点同步类型表、领域 API、路由和离线测试。
- [ ] 前端不引入 any、原生下拉、Emoji 或第八个顶栏；使用 EraSelect、主题变量及已有按钮规范。
- [ ] 下载经过统一镜像和大小/完整性检查，错误或取消不留下部分目标；验证路径、重名、链接及损坏输入。不要上传个人目录、访问凭据或玩家数据。
- [ ] 测试、lint、构建通过；PR 写明行为差异、验证命令、实际结果与未实测范围。禁止为通过测试删除断言或全局关闭分析器。
- [ ] M5.5 / 0.6.5 光影变更：在临时实例回归 `ShaderSyncTests`、旧翻译测试与 RPC 测试；比较原 ZIP、账本哈希，检查原生中文、颜色、同级参数、启用、冲突和还原。不提交本地模型、玩家缓存或第三方光影包。冒烟不能证明游戏内实际着色和选项显示。
