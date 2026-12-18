using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;
using DesktopAssistant.Services;
using Microsoft.Win32;

namespace DesktopAssistant.Core
{
    /// <summary>
    /// 界面状态与业务编排：计时、配置、统计、遮罩之间的唯一数据源。
    /// 视图通过 DataContext 绑定，不直接操作引擎。
    /// </summary>
    public sealed class AppState : INotifyPropertyChanged
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "DesktopAssistant";
        private const double RingDiameter = 216;
        private const double RingStroke = 13;

        /// <summary>「5 分钟后再提醒」的延后时长。</summary>
        public const int SnoozeSeconds = 300;

        /// <summary>休息结束后判定「已离开工位」的静默窗口。</summary>
        public const int AutoLockSeconds = 5;

        private static readonly Brush WorkBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)));
        private static readonly Brush WorkSoftBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xEA, 0xF1, 0xFE)));
        private static readonly Brush BreakBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x0E, 0x9F, 0x6E)));
        private static readonly Brush BreakSoftBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xE6, 0xF7, 0xF0)));
        private static readonly Brush WarnBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xF9, 0x73, 0x16)));
        private static readonly Brush WarnSoftBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xF1, 0xE6)));
        private static readonly Brush IdleBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x98, 0xA2, 0xB3)));
        private static readonly Brush IdleSoftBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xED, 0xF0, 0xF6)));

        private readonly ConfigStore _store;
        private readonly TimerEngine _engine;
        private readonly DispatcherTimer _ticker;
        private readonly SessionLockWatcher _session;

        private DateTime _lastPersist = DateTime.UtcNow;
        private DateTime _lastTick = DateTime.UtcNow;
        private double _focusAccumulator;
        private int _lastSecond = -1;

        /// <summary>5 分钟提醒的绝对到期时刻（UTC）；为 null 表示未设定。</summary>
        private DateTime? _snoozeDeadline;

        /// <summary>自动锁屏的绝对到期时刻（UTC）；为 null 表示未进入静默窗口。</summary>
        private DateTime? _autoLockDeadline;

        /// <summary>进入静默窗口时记下的最后一次输入时间戳，用来判断期间是否有人操作。</summary>
        private uint _autoLockInputMark;

        /// <summary>当前是否处于提醒时段内（每帧判定一次，状态变化才触发副作用）。</summary>
        private bool _isWithinReminderWindow;

        /// <summary>上次判定的时段状态，用于边沿检测。</summary>
        private bool _lastWindowActive;

        /// <summary>时段外是否由我们主动暂停了引擎（区别于用户手动暂停）。</summary>
        private bool _windowPausedEngine;

        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>进入提前提醒（剩余 N 秒）。</summary>
        public event Action<int>? WarningDue;

        /// <summary>工作阶段自然结束，应弹出休息遮罩。</summary>
        public event Action? WorkFinished;

        /// <summary>休息阶段自然结束，应关闭遮罩。</summary>
        public event Action? BreakFinished;

        /// <summary>用户手动切换到休息模式，应弹出遮罩。</summary>
        public event Action? BreakStartRequested;

        /// <summary>窗口置顶开关变化。</summary>
        public event Action<bool>? AlwaysOnTopChanged;

        /// <summary>锁屏状态变化（true = 已锁屏）。遮罩据此收起与恢复。</summary>
        public event Action<bool>? SystemLockChanged;

        /// <summary>提醒时段状态变化（true = 进入时段，false = 离开时段）。</summary>
        public event Action<bool>? ReminderWindowChanged;

        public AppState()
        {
            _store = new ConfigStore();
            var cfg = _store.Config;

            _engine = new TimerEngine(cfg.WorkMinutes * 60.0, cfg.BreakMinutes * 60.0, cfg.WarnSeconds);

            _session = new SessionLockWatcher();
            _session.LockStateChanged += OnLockStateChanged;

            Calendar = new CalendarState();      // 小王子日历：2026-12 ~ 2027-12（独立视图状态）
            Wallpaper = new WallpaperState(_store);   // 桌面撕台日历（被动视图状态）
            BreakQuote = new BreakQuoteState();       // 休息页随机金句（进入休息取一句）
            Snow = new SnowState(_store);             // 桌面飘雪悬浮层（开关/暂停/密度/帧率）
            Calendar.PinRequested += date => Wallpaper.Pin(date);

            ToggleRunCommand = new RelayCommand(ToggleRun);
            ResetCommand = new RelayCommand(ResetTimer);
            ToggleModeCommand = new RelayCommand(ToggleMode);
            CompleteBreakCommand = new RelayCommand(CompleteBreak);
            SkipBreakCommand = new RelayCommand(SkipBreak);
            ResetStatsCommand = new RelayCommand(ResetStats);
            SnoozeCommand = new RelayCommand(() => DeferBreak());
            CancelSnoozeCommand = new RelayCommand(CancelSnooze);

            _ticker = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(200)
            };
            _ticker.Tick += OnTick;
            _ticker.Start();

            // 提醒时段：启动时就判定，时段外不启动引擎，避免开机即倒计时却不该提醒
            _isWithinReminderWindow = ReminderWindow.IsActive(
                DateTime.Now, cfg.ReminderWindowEnabled, cfg.ReminderWindowStart,
                cfg.ReminderWindowEnd, cfg.ReminderWeekdaysOnly);
            _lastWindowActive = _isWithinReminderWindow;
            if (_isWithinReminderWindow)
                _engine.Start();
            _lastTick = DateTime.UtcNow;
            AppLog.Info("Timer", "计时引擎启动",
                $"work={cfg.WorkMinutes}min break={cfg.BreakMinutes}min warn={cfg.WarnSeconds}s " +
                $"statsDate={cfg.Stats.Date} reminderWindow={_isWithinReminderWindow}");
        }

        // -------------------------------------------------------- 日历
        /// <summary>小王子日历的状态与命令入口，视图用 {Binding Calendar.X} 访问。</summary>
        public CalendarState Calendar { get; }

        /// <summary>桌面撕台日历壁纸的状态入口。</summary>
        public WallpaperState Wallpaper { get; }

        /// <summary>休息页随机金句的状态入口，视图用 {Binding BreakQuote.X} 访问。</summary>
        public BreakQuoteState BreakQuote { get; }

        /// <summary>桌面飘雪的状态与命令入口，视图用 {Binding Snow.X} 访问。</summary>
        public SnowState Snow { get; }

        /// <summary>首页插画：专注/休息两种情境，与遮罩金句、壁纸聚焦、飘雪共用统一休息态。</summary>
        public string HomeIllustrationKey => EffectiveBreak ? "Ill.PrinceRose" : "Ill.FoxWheat";

        // ---------------------------------------------------------- 命令
        public RelayCommand ToggleRunCommand { get; }
        public RelayCommand ResetCommand { get; }
        public RelayCommand ToggleModeCommand { get; }
        public RelayCommand CompleteBreakCommand { get; }
        public RelayCommand SkipBreakCommand { get; }
        public RelayCommand ResetStatsCommand { get; }
        public RelayCommand SnoozeCommand { get; }
        public RelayCommand CancelSnoozeCommand { get; }

        // ------------------------------------------------------ 计时循环
        private void OnTick(object? sender, EventArgs e)
        {
            // 提醒时段：每次心跳判定，边沿处暂停/恢复计时并静默所有提醒出口。
            // 放在引擎推进之前，保证时段外的这一帧不会弹出任何提醒。
            EvaluateReminderWindow();

            foreach (var ev in _engine.Advance())
            {
                switch (ev.Kind)
                {
                    case TimerEventKind.Warning:
                        // 锁屏或时段外不打扰：人已离开或非工作时间，提前提醒没有意义
                        if (!IsDoNotDisturb && _isWithinReminderWindow)
                            WarningDue?.Invoke((int)Math.Ceiling(ev.Value));
                        break;

                    case TimerEventKind.WorkFinished:
                        HandleWorkFinished();
                        break;

                    case TimerEventKind.BreakFinished:
                        AppLog.Info("Timer", "休息阶段自然结束", "source=Natural");
                        _store.Config.Stats.Breaks++;
                        PersistStats();
                        NotifyStats();
                        BreakFinished?.Invoke();
                        ArmAutoLock();          // 5 秒静默窗口从「休息结束」这一刻起算
                        break;
                }
            }

            var now = DateTime.UtcNow;
            var delta = (now - _lastTick).TotalSeconds;
            _lastTick = now;

            // 锁屏或时段外不计专注时长：人不在工位/非工作时间，算进去会虚增统计
            if (_engine.Running && _engine.Phase == TimerPhase.Work && !IsDoNotDisturb
                && _isWithinReminderWindow && delta > 0 && delta < 2)
            {
                _focusAccumulator += delta;
                if (_focusAccumulator >= 1)
                {
                    var whole = (int)_focusAccumulator;
                    _store.Config.Stats.FocusSeconds += whole;
                    _focusAccumulator -= whole;
                }
            }

            if ((now - _lastPersist).TotalSeconds >= 20)
            {
                _lastPersist = now;
                PersistStats();
                NotifyStats();
            }

            // 延后休息到期：直接重新进入休息，弹出遮罩
            if (_snoozeDeadline is { } due && now >= due)
            {
                EnterBreakNow();
            }

            // 自动锁屏到期：复核期间是否有人操作，无人操作则锁定工作站
            if (_autoLockDeadline is { } lockDue && now >= lockDue)
            {
                CompleteAutoLock();
            }

            // 统一休息态真源：三处消费方（壁纸/金句/飘雪）共用同一个布尔值，
            // 覆盖自然结束/跳过/延后/重置/锁屏所有路径，杜绝多份判断口径漂移。
            SyncBreakState();
            Wallpaper.Tick(now);

            var sec = (int)Math.Ceiling(_engine.Remaining);
            if (sec != _lastSecond)
            {
                _lastSecond = sec;
                NotifyTimer();
                if (IsDeferring) NotifySnooze();
                if (IsAutoLockPending) NotifyAutoLock();
            }
        }

        // ------------------------------------------------------ 提醒时段
        /// <summary>当前是否处于提醒时段内。</summary>
        public bool IsWithinReminderWindow => _isWithinReminderWindow;

        /// <summary>当前是否因时段外而静默（界面据此显示「时段外·已暂停」）。</summary>
        public bool IsOutsideReminderWindow => !_isWithinReminderWindow;

        /// <summary>提醒时段摘要文案，供设置页展示。</summary>
        public string ReminderWindowSummary =>
            $"{_store.Config.ReminderWindowStart} – {_store.Config.ReminderWindowEnd}" +
            (_store.Config.ReminderWeekdaysOnly ? " · 工作日" : " · 每天");

        /// <summary>
        /// 每次心跳判定提醒时段：进入时段时恢复此前被我们暂停的引擎；
        /// 离开时段时暂停引擎、撤销延后与自动锁屏，并收起遮罩（静默）。
        /// 只认「边沿」变化，时段内每帧零开销。
        /// </summary>
        private void EvaluateReminderWindow()
        {
            var cfg = _store.Config;
            var active = ReminderWindow.IsActive(
                DateTime.Now, cfg.ReminderWindowEnabled, cfg.ReminderWindowStart,
                cfg.ReminderWindowEnd, cfg.ReminderWeekdaysOnly);

            if (active == _lastWindowActive) return;
            _lastWindowActive = active;
            _isWithinReminderWindow = active;

            if (!active)
            {
                // 时段外：只暂停「由引擎自己运行」的计时，不覆盖用户主动暂停
                _windowPausedEngine = _engine.Running;
                if (_windowPausedEngine) _engine.Pause();

                // 撤销延后与自动锁屏，避免时段外到点触发提醒/锁屏
                if (_snoozeDeadline.HasValue)
                {
                    _snoozeDeadline = null;
                    NotifySnooze();
                }
                CancelAutoLock();

                AppLog.Info("ReminderWindow", "进入提醒时段外，暂停计时并静默",
                    $"now={DateTime.Now:HH:mm} weekday={DateTime.Now.DayOfWeek}");
            }
            else
            {
                // 回到时段：仅恢复此前由时段暂停的引擎，尊重用户手动暂停
                if (_windowPausedEngine)
                {
                    _engine.Start();
                    _windowPausedEngine = false;
                }
                _lastTick = DateTime.UtcNow;   // 丢弃时段外的时间差，避免虚增专注
                AppLog.Info("ReminderWindow", "进入提醒时段，恢复计时", $"now={DateTime.Now:HH:mm}");
            }

            OnPropertyChanged(nameof(IsWithinReminderWindow));
            OnPropertyChanged(nameof(IsOutsideReminderWindow));
            OnPropertyChanged(nameof(ReminderWindowSummary));
            NotifyTimer();
            SyncBreakState();
            ReminderWindowChanged?.Invoke(active);
        }

        // ------------------------------------------- 锁屏免打扰 / 自动锁屏
        /// <summary>当前是否锁屏。</summary>
        public bool IsSystemLocked => _session.IsLocked;

        /// <summary>
        /// 是否进入免打扰：锁屏且用户保留了「锁屏时跳过提醒」。
        /// 所有提醒出口（遮罩、提示音、气泡、闪烁）都以该值为总闸。
        /// </summary>
        public bool IsDoNotDisturb => _store.Config.SkipWhenLocked && _session.IsLocked;

        /// <summary>是否处于休息结束后的 5 秒静默窗口。</summary>
        public bool IsAutoLockPending => _autoLockDeadline.HasValue;

        /// <summary>主窗口展示用的锁屏倒计时文案。</summary>
        public string AutoLockText
        {
            get
            {
                if (_autoLockDeadline is not { } due) return string.Empty;
                var left = (int)Math.Ceiling(Math.Max(0, (due - DateTime.UtcNow).TotalSeconds));
                return $"无操作 {left} 秒后自动锁屏";
            }
        }

        /// <summary>把 WTS 会话通知挂到主窗口句柄，获得即时的锁屏与解锁事件。</summary>
        public void AttachSessionWindow(IntPtr hwnd) => _session.Attach(hwnd);

        private void OnLockStateChanged(bool locked)
        {
            // 已经锁屏，就不再需要「自动锁屏」这个动作
            if (locked) CancelAutoLock();

            OnPropertyChanged(nameof(IsSystemLocked));
            OnPropertyChanged(nameof(IsDoNotDisturb));
            SyncBreakState();
            Snow.SetLocked(locked);
            SystemLockChanged?.Invoke(locked);
        }

        /// <summary>
        /// 唯一休息态真源。判定口径：处于休息阶段、不在锁屏免打扰、且处于提醒时段内。
        /// 壁纸聚焦、休息页金句、飘雪「休息时」三者统一由此同步，
        /// 避免各写一份造成口径漂移。时段外视为非工作状态，不进入休息聚焦。
        /// </summary>
        private bool EffectiveBreak =>
            _engine.Phase == TimerPhase.Break && !IsDoNotDisturb && _isWithinReminderWindow;

        private bool _lastEffectiveBreak;

        private void SyncBreakState()
        {
            var value = EffectiveBreak;
            if (value == _lastEffectiveBreak) return;   // 心跳每 200ms 调用，状态未变时零开销
            _lastEffectiveBreak = value;
            AppLog.Info("State", "休息态真源变化",
                $"effectiveBreak={value} phase={_engine.Phase} doNotDisturb={IsDoNotDisturb}");
            Wallpaper.IsBreak = value;
            BreakQuote.IsBreak = value;
            Snow.SetBreak(value);
            // 主窗口插画也走统一休息态，锁屏免打扰切换时口径要同步
            OnPropertyChanged(nameof(HomeIllustrationKey));
        }

        /// <summary>
        /// 工作阶段结束。锁屏时静默跳过本轮休息：不弹遮罩、不发声、不闪任务栏，
        /// 只记一次「锁屏跳过」，用户回来时直接进入新的工作周期。
        /// </summary>
        private void HandleWorkFinished()
        {
            if (!IsDoNotDisturb && _isWithinReminderWindow)
            {
                WorkFinished?.Invoke();
                return;
            }

            AppLog.Info("Break", "免打扰或时段外，静默跳过本轮休息",
                $"source=WorkFinished doNotDisturb={IsDoNotDisturb} inWindow={_isWithinReminderWindow}");
            _store.Config.Stats.LockSkips++;
            PersistStats();
            NotifyStats();

            _engine.FinishBreak();          // Advance 已进入休息态，这里立刻收尾＝跳过本轮
            _lastTick = DateTime.UtcNow;
            NotifyTimer();
        }

        /// <summary>休息结束，进入 5 秒静默窗口并记下当时的最后输入时间。</summary>
        private void ArmAutoLock()
        {
            if (!_store.Config.AutoLockAfterBreak)
            {
                AppLog.Debug("AutoLock", "未布防：设置已关闭");
                return;
            }
            if (_session.IsLocked)
            {
                AppLog.Debug("AutoLock", "未布防：当前已锁屏");
                return;          // 已经锁屏，无需再锁
            }

            var mark = UserActivity.TryLastInputTick();
            if (mark == null)
            {
                AppLog.Warn("AutoLock", "未布防：无法读取最后输入时间，放弃自动锁屏判定", "reason=GetLastInputInfo-failed");
                return;               // 查不到输入时间就不做判定，宁可不锁
            }

            _autoLockInputMark = mark.Value;
            _autoLockDeadline = DateTime.UtcNow.AddSeconds(AutoLockSeconds);
            AppLog.Info("AutoLock", "休息结束已布防", $"window={AutoLockSeconds}s");
            NotifyAutoLock();
        }

        public void CancelAutoLock()
        {
            if (!_autoLockDeadline.HasValue) return;
            _autoLockDeadline = null;
            NotifyAutoLock();
        }

        /// <summary>
        /// 静默窗口到期：期间出现过任何键鼠操作即视为「人在工位」，放弃锁屏；
        /// 完全没有操作则锁定工作站。
        /// </summary>
        private void CompleteAutoLock()
        {
            _autoLockDeadline = null;
            NotifyAutoLock();

            if (_session.IsLocked)
            {
                AppLog.Debug("AutoLock", "窗口到期：已锁屏，跳过");
                return;
            }

            var current = UserActivity.TryLastInputTick();
            if (current == null)
            {
                AppLog.Warn("AutoLock", "窗口到期：输入时间戳读取失败，放弃锁屏", "reason=GetLastInputInfo-failed");
                return;
            }
            if (current.Value != _autoLockInputMark)
            {
                AppLog.Info("AutoLock", "窗口到期：检测到操作，取消自动锁屏", $"mark={_autoLockInputMark} current={current.Value}");
                return;
            }

            AppLog.Info("AutoLock", "窗口到期：无操作，执行锁屏", $"mark={current.Value}");
            var locked = UserActivity.LockWorkstation();
            if (!locked) AppLog.Warn("AutoLock", "锁屏调用返回失败", "api=LockWorkStation");
        }

        private void NotifyAutoLock()
        {
            OnPropertyChanged(nameof(IsAutoLockPending));
            OnPropertyChanged(nameof(AutoLockText));
        }

        // ------------------------------------------------------ 派生状态
        public string RemainingText => Format(_engine.Remaining);

        public double Progress => _engine.Progress;

        public bool IsRunning => _engine.Running;

        public bool IsBreak => _engine.Phase == TimerPhase.Break;

        public bool IsWarning => !IsBreak && IsRunning && _engine.Remaining > 0 && _engine.Remaining <= 60;

        public string PhaseTitle
        {
            get
            {
                if (IsDeferring) return "延后休息";
                if (!IsRunning) return "已暂停";
                if (IsBreak) return "休息放松";
                if (IsWarning) return "即将休息";
                return "专注工作";
            }
        }

        public string PhaseSubtitle =>
            IsDeferring ? "即将再次提醒" : IsBreak ? "休息剩余" : IsRunning ? "距离休息" : "计时已暂停";

        public string PrimaryText => IsDeferring ? "现在休息" : IsRunning ? "暂停" : "继续";

        public string PrimaryGlyph => IsDeferring ? "\uE823" : IsRunning ? "\uE769" : "\uE768";

        public string ModeText => IsBreak ? "结束休息" : "立马休息一下";

        public Brush AccentBrush =>
            IsDeferring ? WarnBrush : !IsRunning ? IdleBrush : IsBreak ? BreakBrush : IsWarning ? WarnBrush : WorkBrush;

        public Brush AccentSoftBrush =>
            IsDeferring ? WarnSoftBrush : !IsRunning ? IdleSoftBrush : IsBreak ? BreakSoftBrush
            : IsWarning ? WarnSoftBrush : WorkSoftBrush;

        private DoubleCollection? _ringDashCache;
        private double _ringDashProgress = -1;

        /// <summary>
        /// 圆环进度：把圆周换算成描边宽度的倍数，实现任意百分比的分段描边。
        /// 绑定/布局会多次读取本属性；按进度缓存，值未变时返回同一实例，避免重复分配。
        /// 进度变化必须新建实例——WPF 对引用相等的依赖属性值不会触发重绘。
        /// </summary>
        public DoubleCollection RingDash
        {
            get
            {
                var progress = Math.Clamp(_engine.Progress, 0, 1);
                if (_ringDashCache is null || Math.Abs(progress - _ringDashProgress) > 0.0001)
                {
                    var units = Math.PI * RingDiameter / RingStroke;
                    var dash = new DoubleCollection { progress * units, units };
                    dash.Freeze();
                    _ringDashCache = dash;
                    _ringDashProgress = progress;
                }
                return _ringDashCache;
            }
        }

        public string TodayText
        {
            get
            {
                var s = _store.Config.Stats;
                var text = $"今日完成 {s.Breaks} 次 · 跳过 {s.Skips} 次";
                if (s.LockSkips > 0) text += $" · 锁屏跳过 {s.LockSkips} 次";
                return text + $" · 专注 {s.FocusSeconds / 60} 分钟";
            }
        }

        public int BreaksToday => _store.Config.Stats.Breaks;
        public int SkipsToday => _store.Config.Stats.Skips;
        public int FocusMinutesToday => _store.Config.Stats.FocusSeconds / 60;

        public string DataFolder => ConfigStore.DataDirectory;

        /// <summary>
        /// 统一版本号：唯一来源是程序集 Version（csproj 的 &lt;Version&gt;）。
        /// 标题栏、设置页均绑定此属性，返回完整三段号以便按补丁级别递增。
        /// </summary>
        public string VersionText
        {
            get
            {
                var v = typeof(AppState).Assembly.GetName().Version;
                return v == null ? "2.5.0" : $"{v.Major}.{v.Minor}.{v.Build}";
            }
        }

        // ------------------------------------------------------ 延后休息
        /// <summary>是否处于「延后休息」倒计时中。</summary>
        public bool IsDeferring => _snoozeDeadline.HasValue;

        /// <summary>主窗口与遮罩共用的延后状态文案。</summary>
        public string SnoozeCaption => IsDeferring ? $"已延后 · {Format(SnoozeRemaining)}" : string.Empty;

        private double SnoozeRemaining =>
            _snoozeDeadline is { } due ? Math.Max(0, (due - DateTime.UtcNow).TotalSeconds) : 0;

        /// <summary>
        /// 把本次休息推迟 5 分钟：收起遮罩、停住计时，到点后重新进入休息。
        /// 用于「正好在忙，先把手上这件事收尾」的场景。
        /// </summary>
        public void DeferBreak() => DeferBreak(SnoozeSeconds);

        /// <summary>可注入延后时长，便于自检。</summary>
        internal void DeferBreak(int seconds)
        {
            if (_engine.Phase != TimerPhase.Break) return;

            _engine.FinishBreak();          // 先离开休息阶段
            _engine.Pause();                // 但不继续走工作计时，停住等延后期满
            _lastTick = DateTime.UtcNow;

            _snoozeDeadline = DateTime.UtcNow.AddSeconds(Math.Max(1, seconds));
            AppLog.Info("Break", "延后休息", $"seconds={seconds}");
            NotifyTimer();
            NotifySnooze();
        }

        /// <summary>取消延后：恢复工作计时，不再额外提醒。</summary>
        public void CancelSnooze()
        {
            if (!_snoozeDeadline.HasValue) return;

            AppLog.Info("Break", "取消延后，恢复计时");
            _snoozeDeadline = null;
            _engine.Start();
            _lastTick = DateTime.UtcNow;
            NotifyTimer();
            NotifySnooze();
        }

        /// <summary>立即进入休息（延后期满或用户主动触发）。</summary>
        private void EnterBreakNow()
        {
            AppLog.Info("Break", "立即进入休息", $"fromSnooze={_snoozeDeadline.HasValue}");
            _snoozeDeadline = null;
            _engine.EnterBreak();
            _lastTick = DateTime.UtcNow;
            NotifyTimer();
            NotifySnooze();
            BreakStartRequested?.Invoke();
        }

        private void NotifySnooze()
        {
            OnPropertyChanged(nameof(IsDeferring));
            OnPropertyChanged(nameof(SnoozeCaption));
        }

        // -------------------------------------------------------- 设置项
        public int WorkMinutes
        {
            get => _store.Config.WorkMinutes;
            set
            {
                var v = Math.Clamp(value, 1, 240);
                if (_store.Config.WorkMinutes == v) return;
                _store.Config.WorkMinutes = v;
                _engine.SetDurations(workSeconds: v * 60.0);
                SaveConfig();
                OnPropertyChanged(nameof(WorkMinutes));
                NotifyTimer();
            }
        }

        public int BreakMinutes
        {
            get => _store.Config.BreakMinutes;
            set
            {
                var v = Math.Clamp(value, 1, 60);
                if (_store.Config.BreakMinutes == v) return;
                _store.Config.BreakMinutes = v;
                _engine.SetDurations(breakSeconds: v * 60.0);
                SaveConfig();
                OnPropertyChanged(nameof(BreakMinutes));
                NotifyTimer();
            }
        }

        public int WarnSeconds
        {
            get => _store.Config.WarnSeconds;
            set
            {
                var v = Math.Clamp(value, 0, 120);
                if (_store.Config.WarnSeconds == v) return;
                _store.Config.WarnSeconds = v;
                _engine.SetDurations(warnSeconds: v);
                SaveConfig();
                OnPropertyChanged(nameof(WarnSeconds));
            }
        }

        /// <summary>是否启用提醒时段限制。</summary>
        public bool ReminderWindowEnabled
        {
            get => _store.Config.ReminderWindowEnabled;
            set
            {
                if (_store.Config.ReminderWindowEnabled == value) return;
                _store.Config.ReminderWindowEnabled = value;
                SaveConfig();
                OnPropertyChanged(nameof(ReminderWindowEnabled));
                EvaluateReminderWindow();   // 开关即时生效：本次心跳就能暂停/恢复
            }
        }

        /// <summary>提醒时段是否仅在工作日（周一至周五）生效。</summary>
        public bool ReminderWeekdaysOnly
        {
            get => _store.Config.ReminderWeekdaysOnly;
            set
            {
                if (_store.Config.ReminderWeekdaysOnly == value) return;
                _store.Config.ReminderWeekdaysOnly = value;
                SaveConfig();
                OnPropertyChanged(nameof(ReminderWeekdaysOnly));
                OnPropertyChanged(nameof(ReminderWindowSummary));
                EvaluateReminderWindow();
            }
        }

        /// <summary>提醒时段起点（HH:mm 字符串），供设置页文本框绑定。</summary>
        public string ReminderStartText
        {
            get => _store.Config.ReminderWindowStart;
            set => SetReminderTime(start: true, value);
        }

        /// <summary>提醒时段终点（HH:mm 字符串），供设置页文本框绑定。</summary>
        public string ReminderEndText
        {
            get => _store.Config.ReminderWindowEnd;
            set => SetReminderTime(start: false, value);
        }

        public int ReminderStartHour
        {
            get => ReminderWindow.Parse(_store.Config.ReminderWindowStart, ReminderWindow.DefaultStart) / 60;
            set => SetReminderPart(start: true, hour: value,
                minute: ReminderWindow.Parse(_store.Config.ReminderWindowStart, ReminderWindow.DefaultStart) % 60);
        }

        public int ReminderStartMinute
        {
            get => ReminderWindow.Parse(_store.Config.ReminderWindowStart, ReminderWindow.DefaultStart) % 60;
            set => SetReminderPart(start: true,
                hour: ReminderWindow.Parse(_store.Config.ReminderWindowStart, ReminderWindow.DefaultStart) / 60,
                minute: value);
        }

        public int ReminderEndHour
        {
            get => ReminderWindow.Parse(_store.Config.ReminderWindowEnd, ReminderWindow.DefaultEnd) / 60;
            set => SetReminderPart(start: false, hour: value,
                minute: ReminderWindow.Parse(_store.Config.ReminderWindowEnd, ReminderWindow.DefaultEnd) % 60);
        }

        public int ReminderEndMinute
        {
            get => ReminderWindow.Parse(_store.Config.ReminderWindowEnd, ReminderWindow.DefaultEnd) % 60;
            set => SetReminderPart(start: false,
                hour: ReminderWindow.Parse(_store.Config.ReminderWindowEnd, ReminderWindow.DefaultEnd) / 60,
                minute: value);
        }

        private void SetReminderPart(bool start, int hour, int minute) =>
            SetReminderTime(start, ReminderWindow.Format(Math.Clamp(hour, 0, 23) * 60 + Math.Clamp(minute, 0, 59)));

        /// <summary>
        /// 校验并写入时段时刻。非法输入回退到默认值，避免用户误填后全天静默。
        /// </summary>
        private void SetReminderTime(bool start, string? value)
        {
            var fallback = start ? ReminderWindow.DefaultStart : ReminderWindow.DefaultEnd;
            var minutes = ReminderWindow.Parse(value, fallback);
            var normalized = ReminderWindow.Format(minutes);

            if (start)
            {
                if (_store.Config.ReminderWindowStart == normalized) return;
                _store.Config.ReminderWindowStart = normalized;
            }
            else
            {
                if (_store.Config.ReminderWindowEnd == normalized) return;
                _store.Config.ReminderWindowEnd = normalized;
            }

            SaveConfig();
            OnPropertyChanged(nameof(ReminderStartText));
            OnPropertyChanged(nameof(ReminderEndText));
            OnPropertyChanged(nameof(ReminderStartHour));
            OnPropertyChanged(nameof(ReminderStartMinute));
            OnPropertyChanged(nameof(ReminderEndHour));
            OnPropertyChanged(nameof(ReminderEndMinute));
            OnPropertyChanged(nameof(ReminderWindowSummary));
            EvaluateReminderWindow();
        }

        public bool Sound
        {
            get => _store.Config.Sound;
            set
            {
                if (_store.Config.Sound == value) return;
                _store.Config.Sound = value;
                SaveConfig();
                OnPropertyChanged(nameof(Sound));
            }
        }

        public bool FullScreenBreak
        {
            get => _store.Config.FullScreenBreak;
            set
            {
                if (_store.Config.FullScreenBreak == value) return;
                _store.Config.FullScreenBreak = value;
                SaveConfig();
                OnPropertyChanged(nameof(FullScreenBreak));
            }
        }

        public bool AlwaysOnTop
        {
            get => _store.Config.AlwaysOnTop;
            set
            {
                if (_store.Config.AlwaysOnTop == value) return;
                _store.Config.AlwaysOnTop = value;
                SaveConfig();
                OnPropertyChanged(nameof(AlwaysOnTop));
                AlwaysOnTopChanged?.Invoke(value);
            }
        }

        public bool AllowSkip
        {
            get => _store.Config.AllowSkip;
            set
            {
                if (_store.Config.AllowSkip == value) return;
                _store.Config.AllowSkip = value;
                SaveConfig();
                OnPropertyChanged(nameof(AllowSkip));
            }
        }

        public bool AutoStart
        {
            get => _store.Config.AutoStart;
            set
            {
                if (_store.Config.AutoStart == value) return;
                _store.Config.AutoStart = value;
                SaveConfig();
                OnPropertyChanged(nameof(AutoStart));
                ApplyAutoStart(value);
            }
        }

        /// <summary>锁屏时跳过提醒（默认开启）。关闭后锁屏期间照常弹遮罩，一般不建议。</summary>
        public bool SkipWhenLocked
        {
            get => _store.Config.SkipWhenLocked;
            set
            {
                if (_store.Config.SkipWhenLocked == value) return;
                _store.Config.SkipWhenLocked = value;
                SaveConfig();
                OnPropertyChanged(nameof(SkipWhenLocked));
                OnPropertyChanged(nameof(IsDoNotDisturb));
            }
        }

        /// <summary>休息结束后，5 秒内无键鼠操作则自动锁屏。</summary>
        public bool AutoLockAfterBreak
        {
            get => _store.Config.AutoLockAfterBreak;
            set
            {
                if (_store.Config.AutoLockAfterBreak == value) return;
                _store.Config.AutoLockAfterBreak = value;
                SaveConfig();
                OnPropertyChanged(nameof(AutoLockAfterBreak));
                if (!value) CancelAutoLock();
            }
        }

        // -------------------------------------------------------- 操作
        public void ToggleRun()
        {
            // 延后期内，主按钮语义是「不等了，现在就休息」
            if (IsDeferring)
            {
                EnterBreakNow();
                return;
            }

            _engine.Toggle();
            _lastTick = DateTime.UtcNow;
            NotifyTimer();
        }

        private void ResetTimer()
        {
            _engine.Reset();
            _snoozeDeadline = null;
            CancelAutoLock();
            _lastTick = DateTime.UtcNow;
            NotifyTimer();
            NotifySnooze();
        }

        private void ToggleMode()
        {
            if (_engine.Phase == TimerPhase.Break)
            {
                CompleteBreak();
                return;
            }

            EnterBreakNow();
        }

        /// <summary>正常结束休息（按钮或自然结束后的确认）。</summary>
        public void CompleteBreak()
        {
            _store.Config.Stats.Breaks++;
            PersistStats();
            NotifyStats();
            _engine.FinishBreak();
            _snoozeDeadline = null;
            _lastTick = DateTime.UtcNow;
            NotifyTimer();
            NotifySnooze();
        }

        /// <summary>跳过本次休息。</summary>
        public void SkipBreak()
        {
            _store.Config.Stats.Skips++;
            PersistStats();
            NotifyStats();
            _engine.FinishBreak();
            _snoozeDeadline = null;
            _lastTick = DateTime.UtcNow;
            NotifyTimer();
            NotifySnooze();
        }

        private void ResetStats()
        {
            _store.Config.Stats = new StatsData { Date = DateTime.Now.ToString("yyyy-MM-dd") };
            PersistStats();
            NotifyStats();
        }

        // -------------------------------------------------------- 持久化
        private void SaveConfig() => _store.Save();

        private void PersistStats() => _store.Save();

        private void NotifyStats()
        {
            OnPropertyChanged(nameof(TodayText));
            OnPropertyChanged(nameof(BreaksToday));
            OnPropertyChanged(nameof(SkipsToday));
            OnPropertyChanged(nameof(FocusMinutesToday));
        }

        private void NotifyTimer()
        {
            OnPropertyChanged(nameof(RemainingText));
            OnPropertyChanged(nameof(Progress));
            OnPropertyChanged(nameof(RingDash));
            OnPropertyChanged(nameof(IsRunning));
            OnPropertyChanged(nameof(IsBreak));
            OnPropertyChanged(nameof(HomeIllustrationKey));
            OnPropertyChanged(nameof(IsWarning));
            OnPropertyChanged(nameof(PhaseTitle));
            OnPropertyChanged(nameof(PhaseSubtitle));
            OnPropertyChanged(nameof(PrimaryText));
            OnPropertyChanged(nameof(PrimaryGlyph));
            OnPropertyChanged(nameof(ModeText));
            OnPropertyChanged(nameof(AccentBrush));
            OnPropertyChanged(nameof(AccentSoftBrush));
            ToggleRunCommand.RaiseCanExecuteChanged();
        }

        private void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        private static string Format(double seconds)
        {
            var s = (int)Math.Ceiling(Math.Max(0, seconds));
            return $"{s / 60:00}:{s % 60:00}";
        }

        private static Brush Freeze(Brush brush)
        {
            brush.Freeze();
            return brush;
        }

        // ------------------------------------------------------ 开机自启
        private static void ApplyAutoStart(bool enabled)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                                ?? Registry.CurrentUser.CreateSubKey(RunKeyPath);
                if (key == null) return;

                if (enabled)
                {
                    var exe = Process.GetCurrentProcess().MainModule?.FileName;
                    if (string.IsNullOrEmpty(exe)) return;
                    key.SetValue(RunValueName, $"\"{exe}\" --tray");
                }
                else if (key.GetValue(RunValueName) != null)
                {
                    key.DeleteValue(RunValueName, throwOnMissingValue: false);
                }
            }
            catch (Exception ex)
            {
                // 无权限时静默失败，不影响主流程
                AppLog.Warn("AutoStart", "开机自启注册表操作失败", $"enabled={enabled} impact=startup-only", ex);
            }
        }

        public void Shutdown()
        {
            _ticker.Stop();
            _session.LockStateChanged -= OnLockStateChanged;
            _session.Dispose();
            _store.Save();
        }
    }
}
