## 变更摘要

- 解决了什么问题 / 新增了什么能力：
- 涉及模块（Core / Host / Web / Pack / Catalog / Docs）：

## 架构与代码规范自查

- [ ] 业务文件严格保持 ≤ 450 行，未引入上帝文件或跨层反向依赖
- [ ] Core 保持无 WPF / 宿主依赖，业务切片不引用 `Bridge` / `RpcDispatcher`
- [ ] 前端零 `any`、零裸调 `bridge.call`、零原生 `<select>` / `<datalist>`、零 Emoji
- [ ] 若新增 RPC，已同步 `api/contracts.ts`、领域 API、C# 路由模块与离线单元测试
- [ ] 下载/解压路径遵循统一 `MirrorPolicy`、`ResilientDownloadClient` 与路径安全校验
- [ ] 未提交任何个人数据、Token、凭据或临时产物

## 本地验证结果

请勾选并补充实际命令结果：

- [ ] `npm --prefix src/EraLauncher.Web run lint`（0 错误 0 警告）
- [ ] `npm --prefix src/EraLauncher.Web run build`
- [ ] `dotnet build EraLauncher.sln -c Release --no-restore -warnaserror`
- [ ] `dotnet test EraLauncher.sln -c Release`（全量测试与架构守卫通过）

## UI 截图与未实测边界（如有）

- 截图 / 录屏：
- 尚未实机验证的范围（如实机游戏启动、安装程序运行等）：
