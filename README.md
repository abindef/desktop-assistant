# 桌面助手（Desktop Assistant）

常驻托盘的 Windows 桌面工具：**工作/休息节奏提醒** + **小王子撕台历壁纸**（农历、二十四节气、月历）。到点全屏遮罩打断，休息时切换聚焦语句。数据本地生成，不联网。当前版本 **v2.3.2**。

![计时页](shots/shot-timer.png)

---

## 1. 运行

```bash
publish\DesktopAssistant.exe   # 单文件免安装，需 .NET 8 Desktop Runtime
dotnet run                      # 从源码运行
```

- 开机自启：`--tray`（只进托盘，不弹主窗口）
- 开发截图：`--shot <目录>`（渲染各页面为 PNG）
- 重新发布：`dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish`

---

## 2. 功能

**计时与提醒** — 工作/休息两阶段，按绝对截止时刻计时（长时间运行不漂移）。状态徽章与圆环随阶段变色：专注蓝、即将休息橙、休息绿、暂停灰。支持提示音、任务栏闪烁、提前提醒（0–120 秒）。

**休息遮罩** — 覆盖全部显示器，阻止 Alt+F4；随机金句 + 插画，可「换一句」。三个动作：5 分钟后再提醒 / 结束休息 / 跳过休息。

**5 分钟后再提醒** — 点击后遮罩收起、计时停住，5 分钟后按绝对时刻回弹；期间可取消或点「现在休息」。可重复、不叠加，不计入统计。

**锁屏免打扰** — WTS 会话通知 + `OpenInputDesktop` 双通道检测。锁屏时抑制遮罩、声音与闪烁，到点的休息静默跳过（记为「锁屏跳过」）。休息自然结束后 5 秒无键鼠操作则自动锁屏。

**桌面撕台历壁纸** — 离屏渲染后经系统壁纸 API 设为桌面背景（非嵌入桌面层），按物理分辨率输出，4K 清晰。默认跟随今天，可在日历页一键钉住任意日期。左侧月历 + 右侧纸卡（年月日、农历、金句、节气、插画）；休息时语录放大聚焦，每次进入换一句。关闭时自动恢复原壁纸。

**日历** — 覆盖 2026-12-01 ~ 2027-12-31（396 天），每日一句取自 476 条金句库（种子 `20270101`，mulberry32 + Fisher–Yates，周期内不重复）。含二十四节气、农历（如「丙午年·十月三十」）、今天随机角标（♥/★ 按日期确定性）。方向键翻日/周，PageUp/PageDown 翻月，T 回今天。6 幅矢量插画按日期/情境轮换。

**设置** — 工作时长（1–240 分）、休息时长（1–60 分）、提示音、全屏遮罩、允许跳过、桌面日历、休息聚焦、锁屏跳过、结束自动锁屏、窗口置顶、开机自启、统计清空。各项即时生效并落盘。

![日历页](shots/shot-calendar.png)

![休息遮罩](shots/shot-overlay.png)

---

## 3. 架构

| 层 | 文件 | 职责 |
|---|---|---|
| 计时 | `Core/TimerEngine.cs` | 工作/休息状态机，绝对截止时刻计时 |
| 状态 | `Core/AppState.cs` | 状态翻译、200 ms 心跳、事件分发 |
| 配置 | `Core/ConfigStore.cs` | `config.json` 原子写入，跨天重置统计，旧版配置迁移 |
| 托盘/遮罩 | `Services/TrayService.cs`、`Windows/OverlayWindow.xaml` | 托盘菜单与气泡；全屏遮罩 |
| 日历 | `Core/LittlePrinceCalendar.cs`、`QuoteLibrary.cs`、`LunarDate.cs`、`SolarTerms.cs`、`CalendarState.cs` | 日期→金句映射、农历、节气、月历网格 |
| 壁纸 | `Core/WallpaperState.cs`、`Services/SystemWallpaper.cs`、`WallpaperRenderer.cs`、`Windows/WallpaperWindow.xaml` | 数据源、系统壁纸 API、物理分辨率渲染、离屏渲染源 |
| 插画 | `Themes/Illustrations.xaml`、`Core/IllustrationPicker.cs` | 6 幅矢量插画与选择策略 |
| 视图 | `Views/HomeView`、`CalendarView`、`SettingsView` | 计时/日历/设置三页，左侧竖向导航 |

技术栈：WPF / .NET 8（`net8.0-windows`）、单文件发布；MVVM 用 `RelayCommand` + `INotifyPropertyChanged`。

---

## 4. 路线图（规划，尚未实现）

待办、重要信息标记、统一提醒三项功能的设计已确定；当前版本 v2.3.2 不含。按「数据层 → 引擎层 → 视图层」推进，不改动计时、壁纸与锁屏既有逻辑。

| 功能 | 数据实体 | 核心设计 |
|---|---|---|
| 待办事项 | `TodoItem` | 标题/优先级/截止时间/状态；三组固定分组（今天到期/接下来/已完成）；行内编辑、勾选完成可撤销、删除二次确认 |
| 重要信息标记 | `InfoMark` | 重要程度三级 + 标签（≤8）；置顶、挂接日历日期、转为待办；与待办双向引用但不复制提醒规则 |
| 提醒机制 | `ReminderRule` | 三种触发模式（Absolute / BeforeDue / Repeating）；展示内容按 `TargetId` 现取；UTC 绝对时刻 + `LastFiredAt` 幂等；锁屏静默、休息延后 |

**联动**：待办↔信息双向引用；待办截止驱动提醒；日历角标与托盘计数；壁纸可选「今日关键一条」（默认关）。提醒不弹全屏遮罩，统一走托盘气泡 + 提示音。

**存储**：`tasks.json` / `marks.json` / `reminders.json` 三个独立文件，各自原子写入，带 `schemaVersion`，与 `config.json` 分离。

**落地顺序**：P1 数据模型 → P2 待办页 UI → P3 重要信息与双向引用 → P4 提醒引擎 → P5 壁纸可选显示。目标 v2.4.0（MINOR）。

---

## 5. 视觉与数据

- 视觉令牌集中在 `Themes/Theme.xaml`，页面不硬编码颜色。主色 `#2563EB`，休息 `#0E9F6E`，即将休息 `#F97316`，危险 `#DC2626`；窗口 486×752，圆角 14。
- 配置与统计：`%APPDATA%\DesktopAssistant\config.json`；错误日志 `error.log`（仅出错时写）；原壁纸路径 `wallpaper\original-wallpaper.txt`。
- 不联网、不采集、不上传。单实例运行，重复启动交由已有实例处理。

---

## 6. 图标

蓝色渐变圆角底 + 米金弯月 + 四角星芒，7 个尺寸（16/24/32/48/64/128/256）嵌入 exe，资源管理器、任务栏、托盘、标题栏统一使用。修改后运行 `python tools/make_icon.py` 并 `dotnet build -t:Rebuild`（增量编译不会重新嵌入图标）。

若仍显示旧闹钟图标，属 Windows 缓存：`ie4uinit.exe -ClearIconCache` 并重启资源管理器。

---

## 7. 开发者

```bash
DesktopAssistant.exe --shot shots   # 用 WPF 渲染管线输出各页面 PNG（不受遮挡/缩放影响）
```

目录：`Core/`（状态与数据）、`Views/`（三页）、`Windows/`（遮罩与壁纸）、`Services/`（托盘、图标、锁屏、壁纸）、`Themes/`（主题与插画）、`Dev/ShotMode.cs`、`tools/make_icon.py`、`shots/`（配图）。

已知取舍：无全局快捷键；延后固定 5 分钟且无次数上限；遮罩只覆盖屏幕，不劫持输入。

---

## 8. 版本历史

规则：`MAJOR.MINOR.PATCH`。MAJOR = 架构/数据格式不兼容，MINOR = 新增功能，PATCH = 视觉/文案/一致性/缺陷修复。版本号唯一来源为 `DesktopAssistant.csproj` 的 `<Version>`。

| 版本 | 变更 |
|---|---|
| v2.0.0 | Python 原型重构为 WPF：计时、托盘、全屏遮罩 |
| v2.1.0 | 更名「桌面助手」；新增壁纸、节气、月历、金句（476 条）、6 幅插画 |
| v2.1.1 | 月历展示方式设置、金句智能断行、壁纸月历可读性优化 |
| v2.1.2 | 重绘图标（亮蓝渐变 + 白描闹钟 + 星芒）；统一版本号来源 |
| v2.2.0 | 月历新增二十四节气标注；今天标记改朱红实心底 |
| v2.2.1 | 节气只在交节当天显示并改用高对比色，移除白色 |
| v2.2.2 | 图标改为星空＋弯月星芒，弃用闹钟意象 |
| v2.2.3 | 今天标记改玫瑰红数字 + 随机角标（♥/★） |
| v2.2.4 | 纸卡布局优化：基线对齐、留白稳定、时间信息卡统一 |
| v2.3.0 | 纸卡新增农历日期（内置 `ChineseLunisolarCalendar`） |
| v2.3.1 | 农历全中文表述；两处日期行字体/配色统一 |
| v2.3.2 | 图标生成脚本同步为弯月星芒；图标文档修正 |
