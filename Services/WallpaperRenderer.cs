using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DesktopAssistant.Core;

namespace DesktopAssistant.Services
{
    /// <summary>
    /// 把日历窗口离屏渲染成物理分辨率位图，设为系统桌面壁纸。
    ///
    /// DPI 处理（本机 3840x2160 @150%）：
    /// - 窗口按 DIP 布局（2560x1440），RenderTargetBitmap 按物理像素输出（3840x2160），
    ///   两者 DPI 均为 144，保证纸卡清晰、位置与桌面像素一一对应。
    /// - 直接从窗口 Visual 渲染，无需窗口显示在屏幕上。
    /// </summary>
    public sealed class WallpaperRenderer
    {
        private readonly Window _window;
        private readonly object _gate = new();
        private bool _busy;

        public WallpaperRenderer(Window window)
        {
            _window = window;
        }

        /// <summary>
        /// 渲染日历并把结果设为系统壁纸。Enabled=false 时恢复用户原壁纸。
        /// </summary>
        public bool Refresh(bool enabled)
        {
            lock (_gate)
            {
                if (_busy)
                {
                    AppLog.Debug("Wallpaper", "刷新跳过：上一次渲染尚未结束");
                    return false;
                }
                _busy = true;
            }

            try
            {
                SystemWallpaper.EnsureDirectory();

                if (!enabled)
                {
                    var original = ReadOriginalPath();
                    return !string.IsNullOrEmpty(original) && SystemWallpaper.Set(original);
                }

                // 首次启用时记录用户原壁纸，供关闭时恢复
                var current = SystemWallpaper.GetCurrent();
                if (!IsOurWallpaper(current) && !string.IsNullOrEmpty(current))
                    SaveOriginalPath(current);

                var target = SystemWallpaper.CalendarWallpaperPath;
                RenderToBmp(target);
                var ok = SystemWallpaper.Set(target);
                AppLog.Info("Wallpaper", "壁纸刷新完成", $"enabled=true applied={ok}");
                return ok;
            }
            catch (Exception ex)
            {
                AppLog.Error("Wallpaper", "壁纸渲染异常", $"enabled={enabled} impact=decoration-only", ex);
                return false;
            }
            finally
            {
                lock (_gate) { _busy = false; }
            }
        }

        /// <summary>离屏渲染：按虚拟桌面物理像素输出位图。</summary>
        private void RenderToBmp(string path)
        {
            var dpi = VisualTreeHelper.GetDpi(_window);
            var dpiW = SystemParameters.VirtualScreenWidth;
            var dpiH = SystemParameters.VirtualScreenHeight;
            var pxW = (int)Math.Round(dpiW * dpi.DpiScaleX);
            var pxH = (int)Math.Round(dpiH * dpi.DpiScaleY);
            if (pxW <= 0 || pxH <= 0) { pxW = 3840; pxH = 2160; }

            // 壁纸是矢量纸卡，长边封顶 2560px：4K 屏肉眼无差，位图内存降至 1/2.25
            const int maxEdge = 2560;
            if (pxW > maxEdge || pxH > maxEdge)
            {
                var k = (double)maxEdge / Math.Max(pxW, pxH);
                pxW = (int)Math.Round(pxW * k);
                pxH = (int)Math.Round(pxH * k);
            }

            // 按虚拟桌面 DIP 尺寸布局，确保 Viewbox / 纸卡定位完成
            if (_window is Windows.WallpaperWindow wallpaper)
                wallpaper.PrepareForRender();
            _window.UpdateLayout();

            // RenderTargetBitmap 落在 LOH 且不可 Dispose；降分辨率是降低 LOH 压力的主要手段
            var bmp = new RenderTargetBitmap(pxW, pxH, dpi.PixelsPerInchX, dpi.PixelsPerInchY,
                PixelFormats.Pbgra32);
            bmp.Render(_window);
            // PNG 无损且体积远小于 BMP（原 32MB → 约 1–3MB），Windows 壁纸原生支持
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
                encoder.Save(stream);
            // 位图与编码器随方法返回脱离作用域，由 GC 回收；降分辨率已显著降低 LOH 单对象体积

            // 渲染完成后隐藏离屏窗口，避免长期占用窗口资源
            _window.Hide();
        }

        private static bool IsOurWallpaper(string path) =>
            !string.IsNullOrEmpty(path) &&
            path.StartsWith(SystemWallpaper.WallpaperDirectory, StringComparison.OrdinalIgnoreCase);

        private static string OriginalPathFile =>
            Path.Combine(SystemWallpaper.WallpaperDirectory, "original-wallpaper.txt");

        private static string ReadOriginalPath()
        {
            try { return File.Exists(OriginalPathFile) ? File.ReadAllText(OriginalPathFile) : string.Empty; }
            catch { return string.Empty; }
        }

        private static void SaveOriginalPath(string path)
        {
            try { File.WriteAllText(OriginalPathFile, path); }
            catch { /* 忽略：不影响壁纸设置 */ }
        }
    }
}
