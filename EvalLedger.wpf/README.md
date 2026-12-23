# EvalLedger 桌面客户端

在 Windows 上从本目录运行 `dotnet run --project EvalLedger.wpf.csproj -c Release`。目标框架为 `net10.0-windows`，运行已构建的客户端需要 .NET 10 Windows Desktop Runtime。

首次打开使用本地演示账号 `demo`，密码为 `EvalDemo123`。左下角「我的账号」管理项目或退出登录。顶栏切换项目，Ctrl+K 搜索工具，Alt+左方向键返回详情的访问来源。

## 联调入口

- 在「接口回归评测 → 模型」的「来自评测记录」表内选一行，按 Enter 打开快照。返回后可以接着使用原表格。「数据集 → 接口回归集 v2 → 基线 B」可以继续查看关联评测和逐题证据。
- 在「评测记录」中使用 `demo-hurl-rest13-adf` 或 `liuying-deepswe296-astra-medium-20261214-r1` 采集内置样例。项目配置可切换离线、共享中断和产物状态。共享重试更新同一份本地记录。
- 在「DeepSWE 评测 → 文档对比」中依次选 `tasks/task-017/prompt.md`、`notes.txt`、`tasks`，核对匹配、单侧文件和目录状态。每侧「选择」支持本机文件与目录，也可将一个条目拖到该侧来源栏。支持 UTF-8 和带 BOM 的 UTF-16，单文件预览上限为 1 MiB。
- 对于一对本机目录，点击「变更文件」会按相对路径比较两侧文件。「全部文件」可查看相同文件和无法比较的条目。正文的「上一处」「下一处」按连续差异段定位。「编辑文本」比较本次打开的临时副本，重新打开文件可读回磁盘内容。
- 首页导航项的上下文菜单进入布局编辑。卡片支持移动、缩放、按数值调整、钉入和移除。布局按项目保存，侧栏、主题和资料双表比例按用户保存。

## MVVM 与服务接入

`App.OnStartup` 负责组装客户端服务、工作区 ViewModel 和主窗口。生产接入点为 `Client/Workspace.cs` 中的 `IWorkspaceClient`。身份服务在适配器中维护会话，项目服务按稳定项目 ID 返回资料、记录、工作项和心得。模型评分中的可空字段保留缺失语义。

`ViewModels/` 持有会话、表单、筛选、排序分页、首页布局及对比选择状态。`Views/` 通过 WPF 绑定、命令和属性通知显示这些状态，处理视图切换、焦点、原生文件选择器、拖动及图表绘制。文档读取通过 `IDocumentReader` 注入。

当前默认适配器为 `DemoWorkspaceClient`，界面标记「本地演示」。演示快照、认证、模型响应与共享由本地样例驱动。编辑过的数据保存在 `%LOCALAPPDATA%\EvalLedger\Desktop\demo-workspace-v1.json`，外观偏好保存在同目录的 `appearance.json`。密码只用于本次会话的校验。本机文件预览使用实际磁盘内容。

正式身份、项目权限、Batch / ADF 采集、评分与产物、模型端点和团队同步需要服务端实现。数据库选择与连接由服务端负责。个人工作台保留导航入口，早期暂缓评审的个人评测档案流程留待产品确认。

## 验证

运行 `dotnet run --project Tests/Smoke.csproj -c Release`。测试使用独立临时目录，在 STA 线程上加载实际 WPF 窗口、资源及控件，并验证 ViewModel 和适配器。可在命令末尾加 `-- <截图目录>` 导出界面核对图。

从本目录运行 `dotnet run --project Tests/Smoke.csproj -c Release -- "<截图目录>" --visual` 可复现十张交付图对应的界面。桌面内容区为 1440 × 900，窄屏登录为 390 × 844。该模式还检查卡片位置、表格宽度、进展摘要、目录筛选和临时文本编辑。

原始资源和交互清单见 EvalLedger.Doc 仓库的[前端交付 v1.0.1](https://github.com/LiuYing1612/EvalLedger.Doc/tree/main/02_designer/EvalLedger-前端交付-v1.0.1)。图标授权随输出复制到 `UI/assets/icon-licenses.txt`。

