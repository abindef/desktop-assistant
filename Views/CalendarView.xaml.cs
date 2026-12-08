using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DesktopAssistant.Core;

namespace DesktopAssistant.Views
{
    /// <summary>
    /// 小王子日历页面。业务状态全部在 AppState.Calendar，
    /// 本文件只处理键盘快捷键，与现有视图的职责划分一致。
    /// </summary>
    public partial class CalendarView : UserControl
    {
        public CalendarView()
        {
            InitializeComponent();

            Loaded += (_, _) => Focus();
            KeyDown += OnKeyDown;
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            var calendar = (DataContext as AppState)?.Calendar;
            if (calendar == null) return;

            switch (e.Key)
            {
                case Key.Left:
                    calendar.PrevDayCommand.Execute(null);
                    break;
                case Key.Right:
                    calendar.NextDayCommand.Execute(null);
                    break;
                case Key.Up:
                    calendar.PrevWeekCommand.Execute(null);
                    break;
                case Key.Down:
                    calendar.NextWeekCommand.Execute(null);
                    break;
                case Key.T:
                    calendar.GoTodayCommand.Execute(null);
                    break;
                case Key.PageUp:
                    calendar.PrevMonthCommand.Execute(null);
                    break;
                case Key.PageDown:
                    calendar.NextMonthCommand.Execute(null);
                    break;
                default:
                    return;
            }

            e.Handled = true;
        }
    }
}
