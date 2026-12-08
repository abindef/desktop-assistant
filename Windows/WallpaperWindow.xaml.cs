using System;
using System.ComponentModel;
using System.Windows;
using DesktopAssistant.Core;

namespace DesktopAssistant.Windows
{
    /// <summary>
    /// 桌面撕台日历：一张当日纸卡。
    /// 作为离屏渲染源使用——由 WallpaperRenderer 把它的视觉树渲染成位图并设为系统壁纸。
    /// 不显示、不挂接桌面层、不接收交互。
    /// </summary>
    public partial class WallpaperWindow : Window
    {
        private bool _forceClose;

        public WallpaperWindow(AppState state)
        {
            InitializeComponent();
            DataContext = state;
        }

        /// <summary>
        /// 把窗口放到屏幕外并显示，激活完整视觉树供 RenderTargetBitmap 渲染。
        /// 位置 -32000 在所有显示器之外，用户看不到；渲染完由 Renderer 调用 Hide()。
        /// WPF 对从未 Show 过的透明窗口离屏渲染会输出全黑，必须在 Show 状态下渲染。
        /// </summary>
        public void PrepareForRender()
        {
            Width = SystemParameters.VirtualScreenWidth;
            Height = SystemParameters.VirtualScreenHeight;
            WindowStartupLocation = WindowStartupLocation.Manual;

            // 放到所有显示器之外（负坐标），渲染期间也不出现在屏幕上
            Left = -32000;
            Top = -32000;

            if (!IsVisible) Show();
            UpdateLayout();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_forceClose)
            {
                e.Cancel = true;
                return;
            }
            base.OnClosing(e);
        }

        public void ForceClose()
        {
            _forceClose = true;
            try { Close(); } catch { /* 退出阶段忽略 */ }
        }
    }
}
