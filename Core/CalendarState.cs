using System;
using System.Collections.ObjectModel;
using System.ComponentModel;

namespace DesktopAssistant.Core
{
    /// <summary>月历网格中的一格。</summary>
    public sealed class CalendarCell
    {
        public DateTime Date { get; init; }
        public int Day => Date.Day;
        public string Text => Date.Day.ToString("00");
        public bool IsCurrentMonth { get; init; }
        public bool IsToday { get; init; }
        public bool IsSelected { get; init; }

        /// <summary>该日期所属的节气名称（月历每格标注）。数据来自 SolarTerms 已核对的日期表。</summary>
        public string TermName { get; init; } = "";
        /// <summary>该日期是否恰为节气交节的当天（第 1 天），用于醒目标记。</summary>
        public bool IsTermDay { get; init; }
        /// <summary>今天角标符号（趣味符号池），按日期确定性选择；仅今天一格显示。</summary>
        public string TodayMark { get; init; } = "";
        /// <summary>今天角标的语义色组键（nature/sport/celebration/face/calm），由视图映射为前景色。</summary>
        public string TodayMarkTone { get; init; } = "";
        /// <summary>
        /// 今天角标是否显示：仅今天且非节气交节日。节气日优先展示节气文字，
        /// 角标让位，避免两者在同一格争夺视觉位（壁纸左月历/纸卡内月历/应用日历页统一）。
        /// </summary>
        public bool ShowTodayMark => IsToday && !IsTermDay;
    }

    /// <summary>
    /// 小王子日历的视图状态。作为 AppState.Calendar 暴露，
    /// 视图绑定路径为 {Binding Calendar.X}，与现有的单一数据源结构一致。
    /// </summary>
    public sealed class CalendarState : INotifyPropertyChanged
    {
        private DateTime _selectedDate;
        private DateTime _displayMonth;
        private ObservableCollection<CalendarCell> _cells = new();

        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>请求把当前选中的日期固定到桌面壁纸，由 AppState 转给 WallpaperState。</summary>
        public event Action<DateTime>? PinRequested;

        public CalendarState()
        {
            var today = DateTime.Today;
            _selectedDate = LittlePrinceCalendar.Contains(today)
                ? today
                : LittlePrinceCalendar.FirstDay;
            _displayMonth = new DateTime(_selectedDate.Year, _selectedDate.Month, 1);

            PrevDayCommand = new RelayCommand(() => MoveDays(-1));
            NextDayCommand = new RelayCommand(() => MoveDays(1));
            PrevWeekCommand = new RelayCommand(() => MoveDays(-7));
            NextWeekCommand = new RelayCommand(() => MoveDays(7));
            PrevMonthCommand = new RelayCommand(() => MoveMonths(-1));
            NextMonthCommand = new RelayCommand(() => MoveMonths(1));
            GoTodayCommand = new RelayCommand(GoToday);
            SelectDayCommand = new RelayCommand(SelectDay);
            PinToDesktopCommand = new RelayCommand(() => PinRequested?.Invoke(_selectedDate));

            RebuildCells();
        }

        // ---------------------------------------------------- 命令
        public RelayCommand PrevDayCommand { get; }
        public RelayCommand NextDayCommand { get; }
        public RelayCommand PrevWeekCommand { get; }
        public RelayCommand NextWeekCommand { get; }
        public RelayCommand PrevMonthCommand { get; }
        public RelayCommand NextMonthCommand { get; }
        public RelayCommand GoTodayCommand { get; }
        public RelayCommand SelectDayCommand { get; }
        public RelayCommand PinToDesktopCommand { get; }

        // ---------------------------------------------------- 绑定属性
        public ObservableCollection<CalendarCell> Cells
        {
            get => _cells;
            private set
            {
                _cells = value;
                OnPropertyChanged(nameof(Cells));
            }
        }

        public string YearText => $"{_selectedDate.Year}";
        public string MonthText => $"{_selectedDate.Month:00} 月";
        public string DayText => $"{_selectedDate.Day:00}";
        public string LunarText => LittlePrinceCalendar.LunarText(_selectedDate);
        public string WeekdayText => LittlePrinceCalendar.Weekday(_selectedDate);
        public string QuoteText => LittlePrinceCalendar.QuoteFor(_selectedDate);
        public string DayOfYearText => $"{_selectedDate.Year} 年第 {_selectedDate.DayOfYear} 天";

        /// <summary>按日期确定性选择的插画资源键，同一天恒定、跨天轮换。</summary>
        public string IllustrationKey => IllustrationPicker.ForDate(_selectedDate);
        public string MonthLabel => $"{_displayMonth.Year} 年 {_displayMonth.Month:00} 月";
        public bool IsToday => _selectedDate.Date == DateTime.Today;
        public string TodayBadge => IsToday ? "今天" : string.Empty;

        public string HintText => "← → 翻日　↑ ↓ 翻周　T 回到今天";

        /// <summary>标题下的范围说明，随日历覆盖范围自动更新。</summary>
        public string RangeText => $"每一天，一句话 · {LittlePrinceCalendar.RangeText}";

        /// <summary>今天不在覆盖范围内时，按钮的提示文案。</summary>
        public string TodayToolTip => LittlePrinceCalendar.Contains(DateTime.Today)
            ? "回到今天"
            : $"今天不在覆盖范围（{LittlePrinceCalendar.RangeText}）内，回到首日";

        // ---------------------------------------------------- 操作
        public void MoveDays(int delta) => SetDate(_selectedDate.AddDays(delta));

        public void MoveMonths(int delta)
        {
            var first = _displayMonth.AddMonths(delta);
            var lower = new DateTime(LittlePrinceCalendar.FirstDay.Year, LittlePrinceCalendar.FirstDay.Month, 1);
            var upper = new DateTime(LittlePrinceCalendar.LastDay.Year, LittlePrinceCalendar.LastDay.Month, 1);

            if (first < lower || first > upper)
            {
                // 超出覆盖范围时把选中日推到边界，不留下空白月份
                SetDate(first < lower ? LittlePrinceCalendar.FirstDay : LittlePrinceCalendar.LastDay);
                return;
            }

            _displayMonth = first;
            var day = Math.Min(_selectedDate.Day, DateTime.DaysInMonth(first.Year, first.Month));
            SetDate(new DateTime(first.Year, first.Month, day));
        }

        public void GoToday()
        {
            var today = DateTime.Today;
            SetDate(LittlePrinceCalendar.Contains(today) ? today : LittlePrinceCalendar.FirstDay);
        }

        private void SelectDay(object? parameter)
        {
            var raw = parameter?.ToString();
            if (!int.TryParse(raw, out var day)) return;
            if (day < 1 || day > DateTime.DaysInMonth(_displayMonth.Year, _displayMonth.Month)) return;
            SetDate(new DateTime(_displayMonth.Year, _displayMonth.Month, day));
        }

        private void SetDate(DateTime date)
        {
            var next = LittlePrinceCalendar.Clamp(date);
            if (next == _selectedDate) return;

            _selectedDate = next;
            var first = new DateTime(next.Year, next.Month, 1);
            if (first != _displayMonth) _displayMonth = first;

            RebuildCells();
            NotifyAll();
        }

        private void RebuildCells()
        {
            var first = new DateTime(_displayMonth.Year, _displayMonth.Month, 1);
            var offset = (int)first.DayOfWeek == 0 ? 6 : (int)first.DayOfWeek - 1;
            var start = first.AddDays(-offset);
            var today = DateTime.Today;

            var list = new ObservableCollection<CalendarCell>();
            for (var i = 0; i < 42; i++)
            {
                var date = start.AddDays(i);
                var term = SolarTerms.For(date);
                var isToday = date.Date == today;
                list.Add(new CalendarCell
                {
                    Date = date,
                    IsCurrentMonth = date.Month == first.Month && date.Year == first.Year,
                    IsToday = isToday,
                    IsSelected = date.Date == _selectedDate.Date,
                    TermName = term.Name,
                    IsTermDay = term.DayNumber == 1,
                    TodayMark = isToday ? TodayMarkPicker.ForDate(date) : "",
                    TodayMarkTone = isToday ? TodayMarkPicker.ToneFor(date) : ""
                });
            }

            Cells = list;
        }

        private void NotifyAll()
        {
            OnPropertyChanged(nameof(YearText));
            OnPropertyChanged(nameof(MonthText));
            OnPropertyChanged(nameof(DayText));
            OnPropertyChanged(nameof(LunarText));
            OnPropertyChanged(nameof(WeekdayText));
            OnPropertyChanged(nameof(QuoteText));
            OnPropertyChanged(nameof(DayOfYearText));
            OnPropertyChanged(nameof(IllustrationKey));
            OnPropertyChanged(nameof(MonthLabel));
            OnPropertyChanged(nameof(IsToday));
            OnPropertyChanged(nameof(TodayBadge));
        }

        private void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
