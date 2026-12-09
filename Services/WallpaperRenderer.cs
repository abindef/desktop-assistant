using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DesktopAssistant.Core;

namespace DesktopAssistant.Services
{
    /// <summary>
    /// 把日历窗口离屏渲染成物理分辨率位图，设为系统桌面壁纸。
    ///
    /// DPI / 分辨率处理（本机 3840x2160 @150% => 2560x1440 DIP）：
    /// - 先取当前用户桌面真实像素尺寸，按长边封顶 2560 得到输出像素。
    /// - 渲染 DPI = 96 * 输出像素 / 窗口 DIP，保证 RenderTargetBitmap 的
    ///   逻辑画布与窗口 DIP 尺寸一致；否则右侧纸卡会被裁掉（v2.5.5 的 bug）。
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

        /// <summary>离屏渲染：先取当前桌面分辨率，再按与窗口 DIP 匹配的 DPI 输出位图。</summary>
        private void RenderToBmp(string path)
        {
            // 1) 当前用户桌面真实像素尺寸（跨屏时取整个虚拟桌面）
            var desktopW = GetSystemMetrics(SM_CXVIRTUALSCREEN);
            var desktopH = GetSystemMetrics(SM_CYVIRTUALSCREEN);
            if (desktopW <= 0 || desktopH <= 0)
            {
                var d = VisualTreeHelper.GetDpi(_window);
                desktopW = (int)Math.Round(SystemParameters.VirtualScreenWidth * d.DpiScaleX);
                desktopH = (int)Math.Round(SystemParameters.VirtualScreenHeight * d.DpiScaleY);
            }

            // 2) 窗口布局尺寸（DIP）——WallpaperWindow.PrepareForRender 亦按此设置
            var dipW = Math.Max(1.0, SystemParameters.VirtualScreenWidth);
            var dipH = Math.Max(1.0, SystemParameters.VirtualScreenHeight);

            // 3) 目标输出像素：长边封顶 2560，降低 LOH 位图内存（4K 屏肉眼无差）
            const int maxEdge = 2560;
            var k = Math.Min(1.0, maxEdge / (double)Math.Max(desktopW, desktopH));
            var pxW = Math.Max(1, (int)Math.Round(desktopW * k));
            var pxH = Math.Max(1, (int)Math.Round(desktopH * k));

            // 4) 关键：渲染 DPI 必须让逻辑画布 == 窗口 DIP 尺寸。
            //    RenderTargetBitmap 的 (pxW, pxH, dpiX, dpiY) 中逻辑 DIP = px / (dpi/96)。
            //    旧代码 px=2560 但 dpi=144 => 逻辑画布仅 1707 DIP，而窗口 2560 DIP，
            //    右侧纸卡被裁到画布之外。改用 96*px/dip 后两者恒等，任意分辨率/DPI 均不裁剪。
            var renderDpiX = 96.0 * pxW / dipW;
            var renderDpiY = 96.0 * pxH / dipH;
            AppLog.Debug("Wallpaper", "渲染参数",
                $"desktop={desktopW}x{desktopH} dip={dipW:0}x{dipH:0} " +
                $"out={pxW}x{pxH} dpi={renderDpiX:0.#}x{renderDpiY:0.#}");

            // 按虚拟桌面 DIP 尺寸布局，确保 Viewbox / 纸卡定位完成
            if (_window is Windows.WallpaperWindow wallpaper)
                wallpaper.PrepareForRender();
            _window.UpdateLayout();

            // RenderTargetBitmap 落在 LOH 且不可 Dispose；降分辨率是降低 LOH 压力的主要手段
            var bmp = new RenderTargetBitmap(pxW, pxH, renderDpiX, renderDpiY,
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

        private const int SM_CXVIRTUALSCREEN = 78;
        private const int SM_CYVIRTUALSCREEN = 79;

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);
    }
}
