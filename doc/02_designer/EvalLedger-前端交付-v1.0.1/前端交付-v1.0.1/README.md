# EvalLedger v1.0.1 前端实现说明

从本说明的上一级目录打开 [交互原型](../EvalLedger-交互原型-v1.0.1.html)。演示账号为 `demo`，密码为 `EvalDemo123`。下表的页面链接会在登录后回到对应位置。桌面对照图采用 1440 × 900 视口，窄屏登录图采用 390 × 844，均为 1× 截图。

## 从哪里开始

| 要做的事 | 交付件 |
| --- | --- |
| 在现有 .NET 10 WPF 客户端搭建界面 | [浅色画刷](wpf/Colors.Light.xaml)、[深色画刷](wpf/Colors.Dark.xaml)、[矢量图标](wpf/Icons.xaml)、[登录插画 PNG](wpf/login-print.png) |
| 在 Web 或 WebView 中还原布局 | [主题 CSS](styles/theme.css) 包含基础字体、窗口尺寸变量及浅深色；[原型 CSS](styles/prototype.css) 引入主题并保留组件样式、容器断点和交互状态。将 `styles/` 和 `assets/` 放在同一级 |
| 核对页面和操作 | 下方的页面表链接到实图及可操作原型。查组件实现时，在原型 HTML 内搜索给出的选择器或函数名 |
| 查单个图形或替换头像 | [素材清单](#素材清单) 列出文件、原始尺寸及使用位置 |

## 窗口与公共组件

以下尺寸为 CSS 像素，WPF 按同数值的 DIP 布局；系统缩放交给渲染层处理。

| 部位 | 尺寸与状态 | 实现定位 |
| --- | --- | --- |
| 工作区外壳 | 顶栏高 43，视口宽 ≤670 时高 46。顶栏跨两列，左边是品牌和项目，中间是工具搜索，右边切换主题。内容和侧栏各自滚动 | `.topbar`、`.sidebar`、`main` |
| 左侧导航 | 默认展开宽 176，图标栏宽 56。展开最小宽度取 144 与可用上限的较小值，最大取 360 与窗口宽度 40% 的较小值。首次在 ≤1100 宽打开时折叠，已保存的选择优先 | `bindSidebar`、`.rail-splitter` |
| 菜单条目 | 展开时行高至少 39，图标底座 32 × 32。选中项使用导航选中色与实心图标底座；折叠时鼠标悬停、键盘聚焦均显示名称。底部账号入口独立于菜单滚动 | `.nav-link[aria-current="page"]`、`.account-footer` |
| 内容边缘 | 标准资料页左右外边距 8，面包屑最小高 28，下方间距 6。评测详情将面包屑放在独立行，只有下方卡片滚动，滚动时检查顶栏下沿是否露出正文 | `--page-inset`、`.browse-trail`、`main[data-record-detail]` |
| 卡片与按钮 | 通用卡片为 1 像素边框、7 像素圆角。通用按钮最小高 33，圆角 5，文字 13；主操作用强调色实底。工具栏里的紧凑控件、登录表单各有独立尺寸 | `.card`、`.btn`、`.btn.primary` |
| 资料表 | 表头与数据行高 40，字号 13。表头吸附在表格滚动区顶部，分页栏独立。选中行使用选中底色，首列出现 3 像素强调线，悬停与选中可区分 | `.browse-scroll`、`.browse-table`、`.browse-pager` |
| 弹窗与反馈 | 标准弹窗最大宽度取 520 与窗口宽度减 28 的较小值，最高 80vh，圆角 10。保留标题、关闭按钮和 Esc 操作。输入错误关联字段并聚焦；异步结果使用状态区 | `dialog`、`#overlay`、`[role="alert"]`、`[role="status"]` |

正文使用 Segoe UI、Microsoft YaHei UI、PingFang SC 回退，基础字号 14、行高 1.5。文件路径、工作项编号和紧凑数值使用 Cascadia Code、Consolas 等宽字体。导航、资料表、登录页有各自的语义颜色，两种主题均已附资源。

| 常用颜色 | 浅色 | 深色 | 用途 |
| --- | --- | --- | --- |
| `bg` / `field` | `#F3F5F7` / `#FFFFFF` | `#161A21` / `#19212C` | 页面底色、输入与内容底色 |
| `text` / `muted` | `#202831` / `#516377` | `#EDF1F5` / `#B2BECD` | 正文、元信息 |
| `accent` / `selected` | `#116770` / `#DEEAEC` | `#83E3E8` / `#25353B` | 主操作、选中行 |
| `nav-key` / `nav-wash` | `#18564B` / `#E4EEEA` | `#9BDFC9` / `#2B393A` | 导航图标底座、选中条目 |
| `good` / `danger` | `#177459` / `#A03D39` | `#86DCBA` / `#FFAAA2` | 成功、错误及行内增减 |
| `login-cover` / `login-paper` | `#123E38` / `#F9FAF6` | `#10362F` / `#19231F` | 登录封面、表单区域 |

## 页面与交互

| 页面 | 布局和主要操作 | 对照图 |
| --- | --- | --- |
| [登录](../EvalLedger-交互原型-v1.0.1.html#login) | 桌面品牌封面与账号表单按 1.08∶1 分栏，表单最大宽 404；账号框、密码框和提交按钮高 48。视口宽 ≤760 时封面置顶，表单在下。密码可显隐；点登录或回车提交。空字段提示「请输入账号。」或「请输入密码。」并聚焦，凭据不匹配时选中密码以便重输 | [桌面](screens/01-login.png) · [窄屏](screens/02-login-narrow.png) |
| [首页](../EvalLedger-交互原型-v1.0.1.html#home) | 实线为模型通过率，虚线为 Batch 完成率。选采集点联动分布卡，再进入对应快照。右击或长按侧栏「首页」进入布局编辑，可拖动与缩放卡片，保存或撤销；键盘支持 Shift+F10 打开菜单 | [首页](screens/03-home.png) |
| [我负责的工作](../EvalLedger-交互原型-v1.0.1.html#work) | 状态标签、搜索、类型筛选和新建操作放在表格工具栏。按列排序，点击标题进入工作项详情；可编辑、记录进展或查看历史，返回时恢复列表筛选、排序与位置。空项目提供「登记第一项工作」，筛选无结果提供「清除筛选」 | [工作项列表](screens/04-work-items.png) |
| [项目知识库](../EvalLedger-交互原型-v1.0.1.html#knowledge) | 左边搜索、选心得，右边读正文、看证据与编辑。桌面左列为 34%，至少 290；内容容器 ≤720 时上下排列，列表可单独滚动。正文最大宽度 76ch，保留段落和换行 | [知识库](screens/05-knowledge.png) |
| [评测记录](../EvalLedger-交互原型-v1.0.1.html#records) | 默认显示列表，提供搜索、时间依据与日期范围。点记录 ID 打开详情。「采集快照」打开作业 ID 表单。「概览」「关联产物」「共享状态」共用详情框架。上一份快照不存在时禁用比较按钮 | [记录列表](screens/06-records.png) · [快照详情](screens/07-record-detail.png) |
| [数据集](../EvalLedger-交互原型-v1.0.1.html#browse/datasets) · [模型](../EvalLedger-交互原型-v1.0.1.html#browse/models) · [评测结果](../EvalLedger-交互原型-v1.0.1.html#browse/results) · [分析报告](../EvalLedger-交互原型-v1.0.1.html#browse/reports) · [深度分析报告](../EvalLedger-交互原型-v1.0.1.html#browse/studies) | 五个资料模块共用浏览表和面包屑。有上下两张表时可拖动中间分隔条；每张表有独立滚动、分页和选中状态。可导航数据行单击选中、双击打开；键盘 Space 选中、Enter 打开 | [浅色](screens/08-datasets.png) · [深色](screens/09-datasets-dark.png) |
| [文档对比](../EvalLedger-交互原型-v1.0.1.html#compare) | 每侧一个「选择」入口，文件可直接预览，目录展开文件树。顶部来源、树节点选择和正文视图按下表联动。切到 DeepSWE 评测项目可体验双目录样例 | [双目录对比](screens/10-compare.png) |

**项目和返回路径。** 顶栏切换当前项目，左下「我的账号 → 项目管理」负责创建和重命名。在详情切换项目，返回新项目的对应模块列表；新建项目呈现空列表。资料详情保留访问来源，例如从「模型 → 来自评测记录」打开快照时，面包屑、侧栏高亮和返回目标都指向「模型」。可在源码搜索 `switchProject`、`recordRoute` 和 `navigationRoute`。工具搜索使用 Ctrl+K；原型还包含[工具目录](../EvalLedger-交互原型-v1.0.1.html#catalog)、[工作区设置](../EvalLedger-交互原型-v1.0.1.html#settings)及[暂缓评审的个人工作台](../EvalLedger-交互原型-v1.0.1.html#workbench)。

**评测记录字段。** 列表按记录 ID、数据集、评测模型、effort、评测人、评测时间、采集人、采集时间排列。详情保留数据集路径与结果集路径；每组模型和 effort 占一行，展示 pass、fail、infra、unknown、clean rate 和模型账号别名。再展示评测作业的 Batch Job、Run、入口、并发参数，以及 skill、CLI、Harbor 等环境版本。缺失值显示「未记录」，真实的零显示为 0。模型通过率的分母是有效评分数，Batch 完成率的分母是任务总数。

**分隔条。** 上下表先各保留至少 96 的表格视口，再把剩余高度按默认 80∶20 分配。分隔条高 12，触控设备为 24；上下键按 5 个百分点调整，Home / End 到边界。分页栏持续可见，高度偏好按模块保存。全局侧栏支持单击或 Enter 收展、左右键每次 8 调宽。公共焦点环宽 2；图标按钮提供可读名称，当前导航使用 `aria-current`，收展状态使用 `aria-expanded`。

### 文档对比状态

顶部来源栏跨到两侧边缘。每侧保存「选择」确认的来源路径；当前树节点另外保存相对路径及节点类型。可在原型搜索 `compareHeader`、`chooseDirectoryGroup`、`loadComparison`、`directoryPreview`。

| 用户动作 | 树与正文的结果 |
| --- | --- |
| 为一侧选文件或目录 | 选文件显示文件正文，选目录显示目录树。浏览器选择器支持浏览授权位置、确认当前条目或拖入一个文件／目录 |
| 点任一树的文件，另一树有同相对路径文件 | 两侧高亮匹配文件，展开必要的祖先，左右分别显示各自版本。根目录名可不同 |
| 点仅存在于一侧的文件 | 保留该侧正文，立即清空另一侧旧正文。文件状态用「仅左侧」「仅右侧」；行内文本差异另用加减号和底色 |
| 点目录 | 两树有匹配目录时同步选择、收展；只有一侧存在时选中该侧目录。两侧正文清空，顶部仍显示各自的来源 |
| 收展或拖动一棵树 | 左右独立。宽布局树宽至少 128，上限取 400 与半个布局宽减 160 的较小值。对比区宽 ≤860 时树移到正文上方，分隔条改为调高；键盘方向键步长 8，按 Shift 为 32 |
| 快速换节点、换项目或遇到无法解码的文件 | 只渲染当前选择对应的异步读取结果。读取失败、二进制／非 UTF 文本及超过 1 MiB 的文件显示对应提示。再次切回项目时可恢复本次打开的对比来源 |

## 素材清单

| 文件 | 原始规格 | 使用位置 |
| --- | --- | --- |
| [品牌标识](assets/brand.png) | 43 × 38，透明 PNG | 顶栏和站点图标共用；顶栏图像盒为 24 × 23，保持比例 |
| [登录封面](assets/login-print.webp) · [WPF PNG](wpf/login-print.png) | 1120 × 742，两份解码后的像素一致 | 登录页封面。桌面随左栏等比缩放；窄屏在封面右侧裁切。品牌文字为实际文本 |
| [示例账号头像](assets/account-avatar.png) | 108 × 108，PNG | 侧栏底部按 36 × 36 圆形裁切，折叠时 32 × 32 |
| [评测记录](assets/badge-records.png) · [模型验证](assets/badge-model.png) · [文档对比](assets/badge-compare.png) | 分别为 33 × 35、40 × 41、36 × 35，PNG | 工具目录徽标，使用 `.badge` 样式；侧栏导航使用线性图标 |
| [个人工作台插画](assets/workbench-hero.png) | 566 × 307，透明 PNG | 早期个人工作台的 `.hero-art` |
| [图标库](assets/icons.svg) · [WPF 图标几何](wpf/Icons.xaml) · [授权文本](assets/icon-licenses.txt) | 31 个矢量图标，统一 24 × 24 坐标系 | CSS 默认显示 17 × 17，描边 1.75、圆端点与圆连接；使用控件前景色。分发时随附图标授权 |

## 引用示例

**WPF。** 将 `wpf/` 和所用图片复制到工程的 `UI/` 下。在应用资源中合并图标字典和当前主题字典；切换主题时替换颜色字典，界面通过 `DynamicResource` 取色。XAML 资源字典使用 WPF 的 Page 生成操作，打包图片使用 Resource。

```xml
<ResourceDictionary.MergedDictionaries>
    <ResourceDictionary Source="UI/wpf/Colors.Light.xaml" />
    <ResourceDictionary Source="UI/wpf/Icons.xaml" />
</ResourceDictionary.MergedDictionaries>
```

保持 24 × 24 的图标设计坐标，再由外层 Viewbox 缩放到所需尺寸。

```xml
<Viewbox Width="17" Height="17">
    <Grid Width="24" Height="24">
        <Path Data="{StaticResource EvalLedger.Icon.files}"
              Stroke="{DynamicResource EvalLedger.Brush.nav-ink}"
              StrokeThickness="1.75" StrokeStartLineCap="Round"
              StrokeEndLineCap="Round" StrokeLineJoin="Round" />
    </Grid>
</Viewbox>
```

**Web。** 完整样式已引入基础主题，在页面根元素上设置 `data-theme="light"` 或 `"dark"`。通过同源静态资源服务引用 SVG 图标；单文件离线页面可像原型一样将符号表内联，再使用 `href="#i-files"`。

```html
<link rel="stylesheet" href="./styles/prototype.css">
<svg class="icon" aria-hidden="true" focusable="false">
  <use href="./assets/icons.svg#i-files"></use>
</svg>
```

## 联调时走一遍

1. 从模型列表的「来自评测记录」进入一条记录，检查模型导航高亮，向下滚动详情后返回，核对面包屑、列表位置和焦点。
2. 在资料浏览上下表中选一行，用鼠标双击和键盘 Enter 分别打开；调整分隔条，确认两表仍可独立滚动和翻页。
3. 在 DeepSWE 目录样例中依次点 `prompt.md`、`notes.txt` 和 `tasks`。应分别看到两份正文、仅左侧正文、两侧正文清空；三次操作顶部来源路径一致。
4. 在工作项或心得详情切换项目，检查新项目的数据；重命名项目后检查同一批记录和证据关联。
5. 用键盘完成账号密码登录、密码显隐及错误重输。切换浅深色，并在窄窗口检查表单提交按钮、弹窗关闭按钮及侧栏入口可达。

原型在本机校验演示凭据、保存样例，并模拟采集和共享。正式客户端的会话由身份服务提供；快照、评分、文件路径和同步结果使用项目数据源返回的值。
