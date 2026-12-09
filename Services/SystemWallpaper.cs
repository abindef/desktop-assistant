using System;
using System.IO;
using System.Runtime.InteropServices;
using DesktopAssistant.Core;

namespace DesktopAssistant.Services
{
    /// <summary>
    /// 通过 Windows 官方系统壁纸 API 设置桌面背景。
    ///
    /// 为什么不用 SetParent 嵌入 WorkerW：
    /// 在部分 Windows 11 + 高 DPI 环境下，WPF 分层窗口嵌入 Explorer 的桌面子窗口后
    /// 不被 DWM 合成——窗口存在、可见、渲染正常，但桌面截图像素始终是原生壁纸。
    /// 实测本机（Win11 / 150% DPI / 3840x2160）四种宿主（WorkerW/Progman/DefView/顶层）
    /// 只有顶层可见，而顶层会遮挡桌面图标；系统壁纸 API 则稳定生效且不遮挡图标。
    /// 因此改为把日历渲染成位图，用 SPI_SETDESKWALLPAPER 设为真正的系统壁纸。
    /// </summary>
    public static class SystemWallpaper
    {
        private const uint SPI_GETDESKWALLPAPER = 0x0073;
        private const uint SPI_SETDESKWALLPAPER = 0x0014;
        private const uint SPIF_UPDATEINIFILE = 0x01;
        private const uint SPIF_SENDCHANGE = 0x02;

        /// <summary>壁纸位图存放目录：%APPDATA%\DesktopAssistant\wallpaper。</summary>
        public static string WallpaperDirectory { get; } =
            Path.Combine(ConfigStore.DataDirectory, "wallpaper");

        /// <summary>当前日历壁纸文件路径（PNG 无损，体积远小于旧 BMP）。</summary>
        public static string CalendarWallpaperPath => Path.Combine(WallpaperDirectory, "little-prince.png");

        /// <summary>读取当前系统壁纸路径。</summary>
        public static string GetCurrent()
        {
            var buf = new System.Text.StringBuilder(1024);
            return SystemParametersInfoW(SPI_GETDESKWALLPAPER, 1024, buf, IntPtr.Zero)
                ? buf.ToString()
                : string.Empty;
        }

        /// <summary>
        /// 把指定图片设为系统壁纸。返回是否成功。
        /// 用 BMP 而非 PNG：所有 Windows 版本都支持，无格式兼容问题。
        /// </summary>
        public static bool Set(string imagePath)
        {
            if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
            {
                AppLog.Warn("Wallpaper", "壁纸文件不存在，跳过设置", $"exists={File.Exists(imagePath)}");
                return false;
            }
            var ok = SystemParametersInfoW(SPI_SETDESKWALLPAPER, 0, imagePath,
                new IntPtr(SPIF_UPDATEINIFILE | SPIF_SENDCHANGE));
            if (!ok)
                AppLog.Warn("Wallpaper", "系统壁纸 API 调用失败", $"win32Error={Marshal.GetLastWin32Error()}");
            return ok;
        }

        /// <summary>确保壁纸目录存在。</summary>
        public static void EnsureDirectory() => Directory.CreateDirectory(WallpaperDirectory);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SystemParametersInfoW(uint uiAction, uint uiParam,
            System.Text.StringBuilder pvParam, IntPtr fWinIni);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SystemParametersInfoW(uint uiAction, uint uiParam,
            string pvParam, IntPtr fWinIni);
    }
}
