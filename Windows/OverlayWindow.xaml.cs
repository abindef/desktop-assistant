using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media.Animation;
using DesktopAssistant.Core;

namespace DesktopAssistant.Windows
{
    /// <summary>休息遮罩：覆盖全部显示器，展示倒计时与休息进度。</summary>
    public partial class OverlayWindow : Window
    {
        private readonly AppState _state;
        private readonly System.ComponentModel.PropertyChangedEventHandler _handler;
        private bool _allowClose;

        public OverlayWindow(AppState state)
        {
            _state = state;
            InitializeComponent();
            DataContext = state;

            SkipButton.Visibility = state.AllowSkip ? Visibility.Visible : Visibility.Collapsed;

            _handler = (_, e) =>
            {
                if (e.PropertyName == nameof(AppState.AllowSkip) && SkipButton != null)
                    SkipButton.Visibility = state.AllowSkip ? Visibility.Visible : Visibility.Collapsed;
            };
            state.PropertyChanged += _handler;

            Closing += OnClosingInternal;
        }

        private void OnClosingInternal(object? sender, CancelEventArgs e)
        {
            // Alt+F4 与关闭请求都不能让遮罩消失，只能通过按钮结束
            e.Cancel = !_allowClose;
        }

        /// <summary>程序退出时强制关闭。</summary>
        public void ForceClose()
        {
            _allowClose = true;
            _state.PropertyChanged -= _handler;
            Close();
        }

        /// <summary>显示并铺满虚拟桌面（多显示器）。</summary>
        public void Present()
        {
            CoverVirtualScreen();
            if (!IsVisible) Show();
            CoverVirtualScreen();

            Activate();
            Topmost = false;
            Topmost = true;
            FadeInContent();
        }

        public void Dismiss()
        {
            if (IsVisible) Hide();
        }

        private void CoverVirtualScreen()
        {
            Left = SystemParameters.VirtualScreenLeft;
            Top = SystemParameters.VirtualScreenTop;
            Width = Math.Max(200, SystemParameters.VirtualScreenWidth);
            Height = Math.Max(200, SystemParameters.VirtualScreenHeight);
        }

        /// <summary>
        /// 只对内容层做淡入；遮罩底立即不透明，否则动画期间主窗口文字会透出，形成重影。
        /// </summary>
        private void FadeInContent()
        {
            OverlayContent.Opacity = 0;
            OverlayContent.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
        }

        /// <summary>5 分钟后再提醒：收起遮罩，把休息往后推，到点重新弹回。</summary>
        private void OnDefer(object sender, RoutedEventArgs e)
        {
            _state.DeferBreak();
            Dismiss();
        }

        private void OnSkip(object sender, RoutedEventArgs e)
        {
            _state.SkipBreak();
            Dismiss();
        }

        private void OnFinish(object sender, RoutedEventArgs e)
        {
            _state.CompleteBreak();
            Dismiss();
        }
    }
}
