using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DesktopAssistant.Core;
using DesktopAssistant.Views;

namespace DesktopAssistant
{
    public partial class MainWindow : Window
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        private readonly AppState _state;
        private readonly HomeView _home;
        private readonly CalendarView _calendar;
        private readonly SettingsView _settings;
        private bool _allowClose;

        public MainWindow(AppState state)
        {
            _state = state;
            InitializeComponent();

            DataContext = state;

            _home = new HomeView();
            _calendar = new CalendarView();
            _settings = new SettingsView();
            PageHost.Content = _home;

            state.AlwaysOnTopChanged += ApplyTopmost;
            ApplyTopmost(state.AlwaysOnTop);

            Closing += OnClosing;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            TryApplyRoundedCorners();
        }

        /// <summary>Windows 11 上启用系统圆角，低版本系统自动忽略。</summary>
        private void TryApplyRoundedCorners()
        {
            try
            {
                var handle = new WindowInteropHelper(this).Handle;
                if (handle == IntPtr.Zero) return;
                var preference = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(handle, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */,
                    ref preference, sizeof(int));
            }
            catch (Exception ex)
            {
                // 不支持时保持直角
                AppLog.Debug("Window", "DWM 圆角设置失败，保持直角", "impact=visual-only", ex);
            }
        }

        private void ApplyTopmost(bool value) => Topmost = value;

        // -------------------------------------------------------- 标题栏
        private void OnTitleBarMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed && e.ClickCount == 1)
            {
                try
                {
                    DragMove();
                }
                catch
                {
                    // 拖动过程中窗口被关闭时忽略
                }
            }
        }

        private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        private void OnCloseToTray(object sender, RoutedEventArgs e) => HideToTray();

        /// <summary>隐藏到托盘并保留计时（关闭窗口不等于退出程序）。</summary>
        public void HideToTray()
        {
            Hide();
            TrayHidden?.Invoke();
        }

        public event Action? TrayHidden;

        public void ShowFromTray()
        {
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }

        // ---------------------------------------------------------- 导航
        /// <summary>切换到「设置」页（供托盘/自动化调用）。</summary>
        public void ShowSettingsPage() => SettingsTab.IsChecked = true;

        /// <summary>切换到「计时」页。</summary>
        public void ShowTimerPage() => TimerTab.IsChecked = true;

        /// <summary>切换到「日历」页。</summary>
        public void ShowCalendarPage() => CalendarTab.IsChecked = true;

        private void OnNavChecked(object sender, RoutedEventArgs e)
        {
            if (PageHost == null || _home == null) return;

            FrameworkElement target = _home;
            if (SettingsTab.IsChecked == true) target = _settings;
            else if (CalendarTab.IsChecked == true) target = _calendar;

            if (ReferenceEquals(PageHost.Content, target)) return;

            PageHost.Content = target;
            AnimateIn(target);
        }

        private static void AnimateIn(FrameworkElement view)
        {
            view.Opacity = 0;
            var translate = new TranslateTransform(10, 0);
            view.RenderTransform = translate;

            view.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)));

            translate.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(240))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
        }

        // ---------------------------------------------------------- 关闭
        private void OnClosing(object? sender, CancelEventArgs e)
        {
            if (_allowClose) return;
            e.Cancel = true;
            HideToTray();
        }

        /// <summary>由 App 在退出流程中调用，绕过“关闭即隐藏”的约定。</summary>
        public void ForceClose()
        {
            _allowClose = true;
            Close();
        }
    }
}
