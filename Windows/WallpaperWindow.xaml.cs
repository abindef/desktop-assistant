using System;
using System.Windows;
using System.Windows.Controls;
using DesktopAssistant.Core;

namespace DesktopAssistant.Windows
{
    /// <summary>
    /// 桌面撕台日历：一张当日纸卡。
    /// 离屏渲染画布（UserControl，非 Window）——由 WallpaperRenderer 显式
    /// Measure/Arrange 后用 RenderTargetBitmap 渲染成位图并设为系统壁纸。
    /// 不显示、不挂接桌面层、不接收交互、不创建任何 HWND。
    ///
    /// v2.6.0：原为 AllowsTransparency 分层窗口，WPF 按物理分辨率分配
    /// 3840×2160 双缓冲约 66MB 且 Hide() 不释放，是壁纸常驻 +167MB 的主因。
    /// 改为纯 UserControl 后视觉树与绑定不变，仅渲染时短暂布局。
    /// </summary>
    public partial class WallpaperWindow : UserControl
    {
        public WallpaperWindow(AppState state)
        {
            InitializeComponent();
            DataContext = state;
        }

        /// <summary>
        /// 按给定 DIP 尺寸布局画布，供 RenderTargetBitmap 渲染。
        /// 不再 Show 窗口，也不在屏幕上占位；渲染完无需 Hide。
        /// </summary>
        public void PrepareForRender(double dipWidth, double dipHeight)
        {
            dipWidth = Math.Max(1, dipWidth);
            dipHeight = Math.Max(1, dipHeight);
            Width = dipWidth;
            Height = dipHeight;
            Measure(new Size(dipWidth, dipHeight));
            Arrange(new Rect(0, 0, dipWidth, dipHeight));
            UpdateLayout();
        }

        /// <summary>
        /// 退出流程兼容方法：UserControl 无需关闭，保留空实现供 App 调用。
        /// </summary>
        public void ForceClose()
        {
        }
    }
}
