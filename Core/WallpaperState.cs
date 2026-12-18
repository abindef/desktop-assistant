using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;

namespace DesktopAssistant.Core
{
    /// <summary>
    /// 桌面撕台日历的状态源：默认跟随系统当天，也可由日历页「一键设为壁纸」固定到某一天。
    /// 休息时切到句子聚焦态并按固定间隔换句，跨天与换句都走 200ms 心跳，和主计时共用节奏。
    /// </summary>
    public sealed class WallpaperState : INotifyPropertyChanged
    {
        private readonly ConfigStore _store;
        private DateTime? _pinnedDate;
        private DateTime _date;
        private bool _isBreak;
        private int _round;
        private ObservableCollection<CalendarCell> _monthCells = new();

        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>
        /// 壁纸内容发生变化，需要重新渲染到位图并刷新系统壁纸。
        /// 只在日期固定/恢复、进入或退出休息时触发，不做定时循环。
        /// </summary>
        public event Action? ContentChanged;

        public WallpaperState(ConfigStore store)
        {
            _store = store;

            // 空字符串 = 跟随今天；非空则还原上次「一键设为壁纸」定位的日期
            if (DateTime.TryParseExact(_store.Config.WallpaperPinnedDate, "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var pinned))
                _pinnedDate = LittlePrinceCalendar.Clamp(pinned);

            _date = LittlePrinceCalendar.Clamp(_pinnedDate ?? DateTime.Today);
            RebuildMonthCells();

            PinTodayCommand = new RelayCommand(PinToday);
            RemoveCommand = new RelayCommand(() => Enabled = false);
        }

        // ------------------------------------------------------ 开关
        /// <summary>是否启用桌面日历壁纸。</summary>
        public bool Enabled
        {
            get => _store.Config.WallpaperCalendar;
            set
            {
                if (_store.Config.WallpaperCalendar == value) return;
                _store.Config.WallpaperCalendar = value;
                _store.Save();
                OnPropertyChanged(nameof(Enabled));
                OnPropertyChanged(nameof(StatusText));
                ContentChanged?.Invoke();
            }
        }

        /// <summary>休息时是否在壁纸上聚焦显示句子。</summary>
        public bool FocusOnBreak
        {
            get => _store.Config.WallpaperFocusOnBreak;
            set
            {
                if (_store.Config.WallpaperFocusOnBreak == value) return;
                _store.Config.WallpaperFocusOnBreak = value;
                _store.Save();
                OnPropertyChanged(nameof(FocusOnBreak));
                OnPropertyChanged(nameof(IsFocusActive));
                OnPropertyChanged(nameof(QuoteText));
                OnPropertyChanged(nameof(QuoteDisplayText));
                ContentChanged?.Invoke();
            }
        }

        // ------------------------------------------------------ 月历展示方式
        /// <summary>合法取值；其它任何值（含旧配置缺失）一律回退到 left。</summary>
        private static readonly string[] ValidMonthLayouts = { "left", "center", "card", "hidden" };

        private static string NormalizeMonthLayout(string? value) =>
            value != null && Array.IndexOf(ValidMonthLayouts, value) >= 0 ? value : "left";

        /// <summary>
        /// 壁纸月历展示方式：left / center / card / hidden。
        /// 切换即写盘并重渲染壁纸；XAML 用 DataTrigger 绑定此值切换布局。
        /// </summary>
        public string MonthLayout
        {
            get => NormalizeMonthLayout(_store.Config.WallpaperMonthLayout);
            set
            {
                var next = NormalizeMonthLayout(value);
                if (MonthLayout == next) return;
                _store.Config.WallpaperMonthLayout = next;
                _store.Save();
                OnPropertyChanged(nameof(MonthLayout));
                OnPropertyChanged(nameof(IsMonthLeft));
                OnPropertyChanged(nameof(IsMonthCenter));
                OnPropertyChanged(nameof(IsMonthInCard));
                OnPropertyChanged(nameof(IsMonthHidden));
                ContentChanged?.Invoke();
            }
        }

        // 单选绑定用的布尔视图：设 true 即切到对应模式，避免额外 Converter
        public bool IsMonthLeft
        {
            get => MonthLayout == "left";
            set { if (value) MonthLayout = "left"; }
        }
        public bool IsMonthCenter
        {
            get => MonthLayout == "center";
            set { if (value) MonthLayout = "center"; }
        }
        public bool IsMonthInCard
        {
            get => MonthLayout == "card";
            set { if (value) MonthLayout = "card"; }
        }
        public bool IsMonthHidden
        {
            get => MonthLayout == "hidden";
            set { if (value) MonthLayout = "hidden"; }
        }

        // ------------------------------------------------------ 主题场景
        /// <summary>
        /// 壁纸左下角主题场景模式：auto / watch / rose / fox / pilot。
        /// auto 由日期确定性派生，其余为手动锁定；切换写盘并重渲染。
        /// </summary>
        public string ThemeMode
        {
            get => WallpaperThemePicker.Normalize(_store.Config.WallpaperTheme);
            set
            {
                var next = WallpaperThemePicker.Normalize(value);
                if (ThemeMode == next) return;
                _store.Config.WallpaperTheme = next;
                _store.Save();
                OnPropertyChanged(nameof(ThemeMode));
                OnPropertyChanged(nameof(SceneKey));
                OnPropertyChanged(nameof(SceneName));
                OnPropertyChanged(nameof(IsThemeAuto));
                OnPropertyChanged(nameof(IsThemeWatch));
                OnPropertyChanged(nameof(IsThemeRose));
                OnPropertyChanged(nameof(IsThemeFox));
                OnPropertyChanged(nameof(IsThemePilot));
                ContentChanged?.Invoke();
            }
        }

        /// <summary>当前实际生效的场景资源键（供 XAML Scene.Host 绑定）。</summary>
        public string SceneKey
        {
            get
            {
                var mode = ThemeMode;
                var fixedKey = WallpaperThemePicker.KeyForMode(mode);
                return string.IsNullOrEmpty(fixedKey)
                    ? WallpaperThemePicker.ForDate(_date)
                    : fixedKey;
            }
        }

        /// <summary>当前场景的中文名，供设置页说明文案。</summary>
        public string SceneName => WallpaperThemePicker.DisplayName(SceneKey);

        // 单选绑定用布尔视图：设 true 即切到对应模式，避免额外 Converter
        public bool IsThemeAuto
        {
            get => ThemeMode == WallpaperThemePicker.ModeAuto;
            set { if (value) ThemeMode = WallpaperThemePicker.ModeAuto; }
        }
        public bool IsThemeWatch
        {
            get => ThemeMode == WallpaperThemePicker.ModeWatch;
            set { if (value) ThemeMode = WallpaperThemePicker.ModeWatch; }
        }
        public bool IsThemeRose
        {
            get => ThemeMode == WallpaperThemePicker.ModeRose;
            set { if (value) ThemeMode = WallpaperThemePicker.ModeRose; }
        }
        public bool IsThemeFox
        {
            get => ThemeMode == WallpaperThemePicker.ModeFox;
            set { if (value) ThemeMode = WallpaperThemePicker.ModeFox; }
        }
        public bool IsThemePilot
        {
            get => ThemeMode == WallpaperThemePicker.ModePilot;
            set { if (value) ThemeMode = WallpaperThemePicker.ModePilot; }
        }

        // ------------------------------------------------------ 一键定位
        public RelayCommand PinTodayCommand { get; }
        public RelayCommand RemoveCommand { get; }

        /// <summary>壁纸已固定在用户指定的日期。</summary>
        public bool IsPinned => _pinnedDate.HasValue;

        /// <summary>当前固定的日期；null 表示跟随系统今天。供截图等临时改动的还原使用。</summary>
        public DateTime? PinnedDate => _pinnedDate;

        /// <summary>纸卡当前显示的日期。</summary>
        public DateTime Date => _date;

        /// <summary>日历页按钮文案：未固定时为动作，已固定时为更新。</summary>
        public string SetButtonText => IsPinned ? "更新壁纸日期" : "一键设为壁纸";

        /// <summary>日历页状态文案，说明壁纸当前显示哪一天。</summary>
        public string StatusText => !Enabled
            ? "桌面背景已关闭"
            : IsPinned
                ? $"桌面已显示 {_pinnedDate:yyyy-MM-dd}"
                : $"桌面显示跟随今天（{_date:yyyy-MM-dd}）";

        /// <summary>把指定日期钉到桌面背景，并自动开启壁纸。重复调用即更新。</summary>
        public void Pin(DateTime date)
        {
            var next = LittlePrinceCalendar.Clamp(date);
            _pinnedDate = next;
            _store.Config.WallpaperPinnedDate = next.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            _store.Save();

            _date = next;
            ResetQuote();
            Enabled = true;
            NotifyDate();
            OnPropertyChanged(nameof(IsPinned));
            OnPropertyChanged(nameof(SetButtonText));
            OnPropertyChanged(nameof(StatusText));
            ContentChanged?.Invoke();
        }

        /// <summary>恢复跟随系统日期，不关闭壁纸。</summary>
        public void PinToday()
        {
            if (!_pinnedDate.HasValue && _date.Date == DateTime.Today) return;
            _pinnedDate = null;
            _store.Config.WallpaperPinnedDate = "";
            _store.Save();

            _date = DateTime.Today;
            ResetQuote();
            NotifyDate();
            OnPropertyChanged(nameof(IsPinned));
            OnPropertyChanged(nameof(SetButtonText));
            OnPropertyChanged(nameof(StatusText));
            ContentChanged?.Invoke();
        }

        private void ResetQuote() => _round = 0;

        // ------------------------------------------------------ 显示
        public string YearText => $"{_date.Year}";
        public string MonthText => $"{_date.Month:00} 月";
        public string DayText => $"{_date.Day:00}";
        public string LunarText => LittlePrinceCalendar.LunarText(_date);
        public string WeekdayText => LittlePrinceCalendar.Weekday(_date);
        public string DayOfYearText => $"{_date.Year} 年第 {_date.DayOfYear} 天";

        // ------------------------------------------------------ 节气（纸卡）
        private SolarTerms.Snapshot Term => SolarTerms.For(_date);
        public string TermName => Term.Name;
        public string TermDayText => Term.DayText;
        public string TermCountdownText => Term.CountdownText;
        public string TermTip => Term.Tip;

        // ------------------------------------------------------ 月历（左侧）
        /// <summary>月历网格，6 行 × 7 列（周一起），跟随纸卡日期所在月。</summary>
        public ObservableCollection<CalendarCell> MonthCells => _monthCells;
        public string MonthGridTitle => $"{_date.Year} 年 {_date.Month:00} 月";

        private void RebuildMonthCells()
        {
            var first = new DateTime(_date.Year, _date.Month, 1);
            var offset = (int)first.DayOfWeek == 0 ? 6 : (int)first.DayOfWeek - 1;
            var start = first.AddDays(-offset);
            var today = DateTime.Today;

            var list = new ObservableCollection<CalendarCell>();
            for (var i = 0; i < 42; i++)
            {
                var d = start.AddDays(i);
                var term = SolarTerms.For(d);
                var isToday = d.Date == today;
                list.Add(new CalendarCell
                {
                    Date = d,
                    IsCurrentMonth = d.Month == first.Month && d.Year == first.Year,
                    IsToday = isToday,
                    IsSelected = d.Date == _date.Date,
                    TermName = term.Name,
                    IsTermDay = term.DayNumber == 1,
                    TodayMark = isToday ? TodayMarkPicker.ForDate(d) : "",
                    TodayMarkTone = isToday ? TodayMarkPicker.ToneFor(d) : ""
                });
            }
            _monthCells = list;
        }

        /// <summary>当前显示日期是否在日历覆盖范围内（2026-12 ~ 2027-12）。</summary>
        public bool IsInYear => LittlePrinceCalendar.Contains(_date);

        /// <summary>纸卡显示的日期恰好是系统今天时才显示「今天」徽章。</summary>
        public bool IsToday => _date.Date == DateTime.Today;

        /// <summary>按日期确定性选择的插画资源键，随日期变化轮换。</summary>
        public string IllustrationKey => IllustrationPicker.ForDate(_date);

        /// <summary>静态态用「当日对应句」，休息聚焦态用「派生随机句」。</summary>
        public string QuoteText => IsFocusActive
            ? LittlePrinceCalendar.RandomQuoteFor(_date, _round)
            : LittlePrinceCalendar.QuoteFor(_date);

        /// <summary>
        /// 纸卡显示用金句：在中文逗号处主动断行成两句，避免固定宽度自动换行
        /// 把尾字（如「惜。」）挤成孤行。选最靠近中点的逗号，让两行长度接近；
        /// 无逗号或断行后任一行过短则原样返回，交给 TextBlock 自然换行。
        /// </summary>
        public string QuoteDisplayText
        {
            get
            {
                var text = QuoteText;
                if (string.IsNullOrEmpty(text)) return text;

                var mid = text.Length / 2;
                var best = -1;
                var bestDistance = int.MaxValue;
                for (var i = 0; i < text.Length; i++)
                {
                    if (text[i] != '，') continue;
                    var distance = Math.Abs((i + 1) - mid);
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        best = i;
                    }
                }

                // 无逗号，或断行后任一行不足 4 字 → 不主动断行
                if (best < 0 || best + 1 < 4 || text.Length - best - 1 < 4) return text;
                return text.Insert(best + 1, "\n");
            }
        }

        /// <summary>休息聚焦是否真正生效：开关开启、当前处于休息、且未在免打扰。</summary>
        public bool IsFocusActive => FocusOnBreak && _isBreak;

        public bool IsBreak
        {
            get => _isBreak;
            set
            {
                if (_isBreak == value) return;
                _isBreak = value;

                // 每次进入休息换一句（轮次 +1），退出后归零，不设定时器循环。
                // 只在聚焦开关实际生效时才换句，避免无意义上的壁纸刷新。
                if (value && FocusOnBreak) _round++;
                else if (!value) ResetQuote();

                OnPropertyChanged(nameof(IsBreak));
                OnPropertyChanged(nameof(IsFocusActive));
                OnPropertyChanged(nameof(QuoteText));
                OnPropertyChanged(nameof(QuoteDisplayText));
                ContentChanged?.Invoke();
            }
        }

        /// <summary>由主心跳驱动：未固定日期时跨天刷新。换句只在进入休息时发生，不在此定时循环。</summary>
        public void Tick(DateTime utcNow)
        {
            if (_pinnedDate.HasValue) return;

            var today = DateTime.Today;
            if (today == _date) return;

            _date = today;
            ResetQuote();
            NotifyDate();
            OnPropertyChanged(nameof(StatusText));
            ContentChanged?.Invoke();
        }

        private void NotifyDate()
        {
            OnPropertyChanged(nameof(YearText));
            OnPropertyChanged(nameof(MonthText));
            OnPropertyChanged(nameof(DayText));
            OnPropertyChanged(nameof(LunarText));
            OnPropertyChanged(nameof(WeekdayText));
            OnPropertyChanged(nameof(DayOfYearText));
            OnPropertyChanged(nameof(QuoteText));
            OnPropertyChanged(nameof(QuoteDisplayText));
            OnPropertyChanged(nameof(IsToday));
            OnPropertyChanged(nameof(IllustrationKey));
            OnPropertyChanged(nameof(SceneKey));
            OnPropertyChanged(nameof(SceneName));
            OnPropertyChanged(nameof(TermName));
            OnPropertyChanged(nameof(TermDayText));
            OnPropertyChanged(nameof(TermCountdownText));
            OnPropertyChanged(nameof(TermTip));
            OnPropertyChanged(nameof(MonthGridTitle));
            RebuildMonthCells();
            OnPropertyChanged(nameof(MonthCells));
        }

        private void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
