using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DesktopAssistant.Core;
using DesktopAssistant.Windows;

namespace DesktopAssistant.Dev
{
    /// <summary>
    /// 开发期截图模式：以 <c>--shot &lt;目录&gt;</c> 启动时，依次把各页面渲染成 PNG 后退出。
    /// 走的是 WPF 自己的渲染管线（RenderTargetBitmap），不依赖屏幕抓取，
    /// 因此不受窗口遮挡、多显示器缩放影响，可用于生成文档配图或做视觉回归。
    /// </summary>
    internal static class ShotMode
    {
        /// <summary>解析命令行，返回截图输出目录；未请求截图时返回 null。</summary>
        public static string? RequestedDirectory(string[] args)
        {
            for (var i = 0; i < args.Length; i++)
            {
                if (!string.Equals(args[i], "--shot", StringComparison.OrdinalIgnoreCase)) continue;

                var dir = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)
                    ? args[i + 1]
                    : "shots";

                Directory.CreateDirectory(dir);
                return Path.GetFullPath(dir);
            }

            return null;
        }

        public static async void CaptureAsync(AppState state, MainWindow main,
                                              OverlayWindow overlay, WallpaperWindow wallpaper,
                                              string dir)
        {
            // 截图会临时固定壁纸日期；记录原值以便结束时还原，避免污染用户真实配置
            var savedPinned = state.Wallpaper.PinnedDate;
            var savedDate = state.Wallpaper.Date;
            try
            {
                await Task.Delay(450);                       // 等首帧布局完成
                Save(main, Path.Combine(dir, "shot-timer.png"));

                main.ShowSettingsPage();
                await Task.Delay(520);                       // 等页面切换动画结束
                Save(main, Path.Combine(dir, "shot-settings.png"));

                main.ShowCalendarPage();
                await Task.Delay(520);
                Save(main, Path.Combine(dir, "shot-calendar.png"));

                // 进入休息 → 遮罩
                main.ShowTimerPage();
                state.ToggleModeCommand.Execute(null);
                await Task.Delay(340);
                Save(main, Path.Combine(dir, "shot-timer-break.png"));

                await Task.Delay(160);
                overlay.Present();
                await Task.Delay(600);
                Save(overlay, Path.Combine(dir, "shot-overlay.png"), 0.5);

                // 自检：此时处于休息态，把延后压到 1 秒验证整条链路
                var verdict = await VerifyDeferAsync(state);

                // 点「5 分钟后再提醒」→ 遮罩收起，主窗口进入延后状态
                overlay.Dismiss();
                state.DeferBreak();
                await Task.Delay(360);
                Save(main, Path.Combine(dir, "shot-timer-deferred.png"));

                state.CancelSnooze();

                // 壁纸：指定要显示的日期后渲染，验证纸卡定位与内容
                state.Wallpaper.Pin(new DateTime(2027, 1, 1));
                await Task.Delay(320);
                wallpaper.PrepareForRender(
                    SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
                Save(wallpaper, Path.Combine(dir, "shot-wallpaper.png"));

                await File.WriteAllTextAsync(Path.Combine(dir, "shot-info.txt"),
                    $"窗口 DIP 尺寸    : {main.ActualWidth} x {main.ActualHeight}\n" +
                    $"DPI 缩放         : {VisualTreeHelper.GetDpi(main).DpiScaleX:0.###}\n" +
                    $"主屏 (DIP)       : {SystemParameters.PrimaryScreenWidth} x {SystemParameters.PrimaryScreenHeight}\n" +
                    $"虚拟桌面 (DIP)   : {SystemParameters.VirtualScreenWidth} x {SystemParameters.VirtualScreenHeight}\n" +
                    $"WinForms 主屏(px): {System.Windows.Forms.Screen.PrimaryScreen?.Bounds}\n" +
                    $"延后休息自检     : {verdict}\n");
            }
            catch (Exception ex)
            {
                AppLog.Error("ShotMode", "截图流程异常", $"dir={Path.GetFileName(dir)}", ex);
                File.AppendAllText(Path.Combine(dir, "shot-error.log"),
                    $"[{DateTime.Now:HH:mm:ss}] {ex}\n\n");
            }
            finally
            {
                // 还原截图期间临时固定的日期，保持用户配置原样
                try
                {
                    if (savedPinned.HasValue)
                        state.Wallpaper.Pin(savedDate);
                    else
                        state.Wallpaper.PinToday();
                }
                catch (Exception ex)
                {
                    AppLog.Warn("ShotMode", "还原壁纸日期失败", "impact=config", ex);
                }
                Application.Current.Shutdown();
            }
        }

        /// <summary>
        /// 延后休息自检：把延后压到 1 秒，确认「离开休息 → 到点重新进入休息」整条链路成立。
        /// 走的是与正式路径完全相同的判定逻辑，唯一区别是延后时长被缩短。
        /// </summary>
        private static async Task<string> VerifyDeferAsync(AppState state)
        {
            if (!state.IsBreak) return "跳过（未处于休息态）";

            var reentered = false;
            void OnBreakStart() => reentered = true;
            state.BreakStartRequested += OnBreakStart;

            state.DeferBreak(1);
            var leftBreak = !state.IsBreak;
            var deferring = state.IsDeferring;

            await Task.Delay(1800);
            state.BreakStartRequested -= OnBreakStart;

            var reenteredBreak = state.IsBreak;
            var cleared = !state.IsDeferring;

            if (leftBreak && deferring && reentered && reenteredBreak && cleared)
                return "通过（收起遮罩 → 1s 后自动重新进入休息）";

            return $"失败（离开休息={leftBreak}，延后中={deferring}，事件={reentered}，" +
                   $"重新休息={reenteredBreak}，状态复位={cleared}）";
        }

        private static void Save(FrameworkElement element, string path, double scale = 1.0)
        {
            element.UpdateLayout();

            var width = (int)Math.Ceiling(element.ActualWidth * scale);
            var height = (int)Math.Ceiling(element.ActualHeight * scale);
            if (width <= 0 || height <= 0) return;

            var bitmap = new RenderTargetBitmap(width, height,
                96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(element);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));

            using var stream = File.Create(path);
            encoder.Save(stream);
        }
    }
}
