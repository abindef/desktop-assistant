using System;
using System.IO;
using System.Linq;
using System.Media;
using System.Threading;
using System.Windows;
using DesktopAssistant.Core;
using DesktopAssistant.Services;
using DesktopAssistant.Windows;

namespace DesktopAssistant
{
    public partial class App : Application
    {
        private Mutex? _mutex;
        private AppState? _state;
        private MainWindow? _main;
        private OverlayWindow? _overlay;
        private WallpaperWindow? _wallpaper;
        private WallpaperRenderer? _wallpaperRenderer;
        private SnowWindow? _snow;
        private TrayService? _tray;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // 截图模式是一次性批处理工具，不参与单实例约束，否则会被正在运行的实例挡掉
            var shotDir = Dev.ShotMode.RequestedDirectory(e.Args);

            if (shotDir == null)
            {
                // 单实例：重复启动时直接退出，交由已运行的实例处理
                _mutex = new Mutex(true, @"Local\DesktopAssistant.SingleInstance", out var isFirst);
                if (!isFirst)
                {
                    Shutdown();
                    return;
                }
            }

            DispatcherUnhandledException += (_, args) =>
            {
                TryLog(args.Exception);
                args.Handled = true;
            };

            _state = new AppState();
            _main = new MainWindow(_state);
            _overlay = new OverlayWindow(_state);
            _wallpaper = new WallpaperWindow(_state);
            // --bench-snow 仅用于性能测量：忽略遮挡暂停，始终按配置渲染
            _snow = new SnowWindow(_state.Snow, e.Args.Any(a => a == "--bench-snow"));

            // 开发期截图模式：渲染各页面后退出，不启动托盘与计时提示
            if (shotDir != null)
            {
                _main.ShowInTaskbar = false;
                _main.Show();
                Dev.ShotMode.CaptureAsync(_state, _main, _overlay, _wallpaper, shotDir);
                return;
            }

            _tray = new TrayService(_state);

            _tray.ShowRequested += () => _main?.ShowFromTray();
            _tray.ExitRequested += ExitApplication;
            _main.TrayHidden += OnTrayHidden;

            _state.WarningDue += OnWarning;
            _state.WorkFinished += ShowOverlay;
            _state.BreakStartRequested += ShowOverlay;
            _state.BreakFinished += HideOverlay;
            _state.SystemLockChanged += OnSystemLockChanged;

            // 把 WTS 会话通知挂到主窗口句柄：锁屏与解锁都能即时感知
            try
            {
                _state.AttachSessionWindow(new System.Windows.Interop.WindowInteropHelper(_main).EnsureHandle());
            }
            catch
            {
                // 句柄创建失败时退化为轮询，不影响功能
            }

            var startInTray = e.Args.Any(a =>
                string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase));

            if (!startInTray)
            {
                _main.Show();
                _main.Activate();
            }

            InitWallpaper();
            InitSnow();
        }

        /// <summary>
        /// 桌面飘雪：透明悬浮层只在总开关开启时显示，锁屏/暂停由 SnowState 统一裁决。
        /// 句柄就绪后应用初始状态，保证覆盖虚拟桌面时 DPI 上下文已建立。
        /// </summary>
        private void InitSnow()
        {
            if (_snow == null || _state == null) return;
            try
            {
                Dispatcher.BeginInvoke(new Action(() => _snow.ApplyInitial()));
            }
            catch
            {
                // 飘雪是增强功能，失败不影响计时与壁纸
            }
        }

        /// <summary>
        /// 桌面撕台日历：把日历离屏渲染成位图并设为系统壁纸。
        /// 不再使用 SetParent 嵌入 WorkerW——该方式在本机（Win11/150% DPI）不被 DWM 合成。
        /// 壁纸内容变化（跨天、进入休息、开关切换）时刷新一次，不设定时循环。
        /// </summary>
        private void InitWallpaper()
        {
            if (_wallpaper == null || _state == null) return;
            try
            {
                _wallpaperRenderer = new WallpaperRenderer(_wallpaper);
                _state.Wallpaper.ContentChanged += () =>
                    _wallpaperRenderer?.Refresh(_state.Wallpaper.Enabled);

                // 主窗口句柄就绪后再渲染，保证 WPF 布局与 DPI 上下文已建立
                Dispatcher.BeginInvoke(new Action(() =>
                    _wallpaperRenderer?.Refresh(_state.Wallpaper.Enabled)));
            }
            catch
            {
                // 壁纸是增强功能，失败不影响计时、提醒与托盘
            }
        }

        private void OnTrayHidden()
        {
            _tray?.ShowBalloon("仍在后台运行", "计时不会中断，双击托盘图标可重新打开");
        }

        private void OnWarning(int seconds)
        {
            if (_state == null || _state.IsDoNotDisturb) return;

            if (_state.Sound) SystemSounds.Asterisk.Play();

            if (_main is { IsVisible: true })
                TaskbarFlasher.Flash(_main, 2);
            else
                _tray?.ShowBalloon("即将休息", $"{seconds} 秒后进入休息模式");
        }

        private void ShowOverlay()
        {
            if (_state == null || _state.IsDoNotDisturb) return;

            if (_state.Sound) SystemSounds.Exclamation.Play();

            if (_state.FullScreenBreak)
                _overlay?.Present();
            else
                _tray?.ShowBalloon("该休息了", "起身活动一下，稍后自动回到专注");
        }

        private void HideOverlay()
        {
            _overlay?.Dismiss();
            if (_state is { Sound: true, IsDoNotDisturb: false }) SystemSounds.Asterisk.Play();
        }

        /// <summary>
        /// 锁屏与免打扰的衔接：锁屏立刻收起遮罩，避免在安全桌面上残留窗口；
        /// 解锁后若休息尚未结束，则恢复遮罩，保证休息时长不被打断。
        /// </summary>
        private void OnSystemLockChanged(bool locked)
        {
            if (locked)
            {
                _overlay?.Dismiss();
                return;
            }

            if (_state is { IsBreak: true, FullScreenBreak: true, IsDeferring: false })
                _overlay?.Present();
        }

        private void ExitApplication()
        {
            _state?.Shutdown();
            _tray?.Dispose();
            _overlay?.ForceClose();
            _wallpaper?.ForceClose();
            _snow?.ForceClose();
            _main?.ForceClose();
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                _tray?.Dispose();
            }
            catch
            {
                // 退出阶段忽略
            }

            try
            {
                _mutex?.ReleaseMutex();
                _mutex?.Dispose();
            }
            catch
            {
                // 忽略
            }

            base.OnExit(e);
        }

        private static void TryLog(Exception ex)
        {
            try
            {
                Directory.CreateDirectory(ConfigStore.DataDirectory);
                File.AppendAllText(
                    Path.Combine(ConfigStore.DataDirectory, "error.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
            }
            catch
            {
                // 日志失败不处理
            }
        }
    }
}
