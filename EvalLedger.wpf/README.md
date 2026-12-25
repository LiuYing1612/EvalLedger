# EvalLedger 桌面客户端

解压整个离线包，双击 `EvalLedger.wpf.exe`。现代 Windows 的 x64、ARM64 包包含对应架构的 .NET 桌面运行时。Windows 7 SP1 的 32 位系统使用 `win7-x86` 包，64 位系统使用 `win7-x64` 包，均使用机器上已安装的 .NET Framework 4.8。Windows 7 两种位数的程序已在 Windows 11 上验证，SP1 和 ARM64 的目标机仍待实测。

从源码运行需要 .NET 10 或更高版本的 SDK，在本目录执行 `dotnet run --project EvalLedger.wpf.csproj -c Release`。从解决方案根目录运行 `.\tools\Publish-Desktop.ps1` 可生成四个 ZIP；单独生成某个包时加 `-Target win7-x86` 等参数。生成兼容版需要 .NET Framework 4.8 的引用程序集。

默认使用当前 Windows 账号进入个人工作区。首次进入会创建一个空项目。左下角「我的账号」可创建或重命名项目，顶栏可切换项目。工作项、进展、心得及快照保存到 `%LOCALAPPDATA%\EvalLedger\Desktop\<Windows SID>\workspace.sqlite`。在「工作区设置」可备份所有本机项目，也可在同一 Windows 身份下从备份恢复。

## 离线工作区

- **我负责的工作**中可以新建任务或缺陷、记录进展、变更状态，并在详情中查看历次记录。
- **项目知识库**支持撰写和编辑心得，按标题或正文检索，可关联本项目的评测快照。
- 在**评测记录 → 登记快照**输入 Batch Job ID 和任务计数。有评分结果时填写有效评分数和通过数，也可记录数据集、模型及产物的无凭据 HTTPS 地址。每次登记保留一份独立快照，详情中的「与上一份比较」会对照同一 Job 的前一份记录。历史列表支持按登记、评测或产物修改时间筛选。
- **导出原始快照**生成 JSON，可在相同项目 ID 下通过「导入快照」读回。重复导入同一份文件只保留一份。快照登记后补充关联的产物随工作区备份保存。
- 在**我的账号 → 工作区设置**选择「备份工作区」保存 SQLite 文件。「从备份恢复」会在确认后替换当前 Windows 账号的全部项目。重新进入工作区即可查看恢复的数据。

## 桌面录制

在工作台顶栏打开「录制」。面板检测系统画面采集、音频设备和 H.264/AAC 编码能力，显示受限原因。用系统选择器选定一个窗口或一块显示器，按需开启麦克风和电脑声音，选择实际使用的设备。电脑声音包含同一播放设备上的通话及提示音。点击「开始录制」后选择成品目录，顶栏可查看状态和时长。

录制中可更换画面或单独开关任一来源。全关或锁屏会暂停，重新选定来源后点击「继续」。点击「停止并保存」生成 MP4（含画面）或 M4A（全程仅音频）。文件保存在所选目录。中断后再次打开工作台的「恢复录制」，可将已经完成的本机分段导出。

## 演示模式

从本目录运行 `dotnet run --project EvalLedger.wpf.csproj -c Release -- --demo` 进入原有样例。演示账号为 `demo`，密码为 `EvalDemo123`。旧演示数据继续保存在 `demo-workspace-v1.json`。Ctrl+K 搜索工具，Alt+左方向键返回详情的访问来源。

## 演示模式操作

- 在「接口回归评测 → 模型」的「来自评测记录」表内选一行，按 Enter 打开快照。返回后可以接着使用原表格。「数据集 → 接口回归集 v2 → 基线 B」可以继续查看关联评测和逐题证据。
- 在「评测记录」中使用 `demo-hurl-rest13-adf` 或 `liuying-deepswe296-astra-medium-20261214-r1` 采集内置样例。项目配置可切换离线、共享中断和产物状态。共享重试更新同一份本地记录。
- 在「DeepSWE 评测 → 文档对比」中依次选 `tasks/task-017/prompt.md`、`notes.txt`、`tasks`，核对匹配、单侧文件和目录状态。每侧「选择」支持本机文件与目录，也可将一个条目拖到该侧来源栏。支持 UTF-8 和带 BOM 的 UTF-16，单文件预览上限为 1 MiB。
- 对于一对本机目录，点击「变更文件」会按相对路径比较两侧文件。「全部文件」可查看相同文件和无法比较的条目。正文的「上一处」「下一处」按连续差异段定位。「编辑文本」比较本次打开的临时副本，重新打开文件可读回磁盘内容。
- 首页导航项的上下文菜单进入布局编辑。卡片支持移动、缩放、按数值调整、钉入和移除。布局按项目保存，侧栏、主题和资料双表比例按用户保存。

## MVVM 与服务接入

`App.OnStartup` 负责组装客户端服务、工作区 ViewModel 和主窗口。桌面端接入点为 `Client/Workspace.cs` 中的 `IWorkspaceClient`。身份服务在适配器中维护会话，项目服务按稳定项目 ID 返回资料、记录、工作项和心得。模型评分中的可空字段保留缺失语义。

`ViewModels/` 持有会话、表单、筛选、排序分页、首页布局及对比选择状态。`Views/` 通过 WPF 绑定、命令和属性通知显示这些状态，处理视图切换、焦点、原生文件选择器、拖动及图表绘制。文档读取通过 `IDocumentReader` 注入。

默认适配器为 `LocalWorkspaceClient`。`EvalLedger.Contracts` 定义工作区契约，`EvalLedger.Local` 使用 Dapper 与 Microsoft.Data.Sqlite 持久化数据。`Kernel.Wpf` 提供命令和属性通知，`Kernel.Net` 提供操作计时及跟踪上下文。Serilog 在本机记录操作名、结果、耗时和 TraceId。

## 验证

运行 `dotnet run --project Tests/Smoke.csproj -c Release`。测试入口创建独立的 Windows 桌面，在其中打开 WPF 窗口和弹框，当前显示器和键盘焦点继续由你使用。若无法创建隔离桌面，测试会退出并输出错误。测试数据使用独立临时目录。可在命令末尾加 `-- <截图目录>` 导出界面核对图。

从本目录运行 `dotnet run --project Tests/Smoke.csproj -c Release -- "<截图目录>" --visual` 可复现十张交付图对应的界面。桌面内容区为 1440 × 900，窄屏登录为 390 × 844。该模式还检查卡片位置、表格宽度、进展摘要、目录筛选和临时文本编辑。

原始资源和交互清单见 EvalLedger.Doc 仓库的[前端交付 v1.0.1](https://github.com/LiuYing1612/EvalLedger.Doc/tree/main/02_designer/EvalLedger-前端交付-v1.0.1)。图标授权随输出复制到 `UI/assets/icon-licenses.txt`。

