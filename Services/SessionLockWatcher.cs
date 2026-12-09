using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using DesktopAssistant.Core;

namespace DesktopAssistant.Services
{
    /// <summary>
    /// 跟踪当前会话是否处于锁屏（Win+L、登录界面、UAC 安全桌面、屏保触发锁屏）。
    /// 采用双通道：WTS 会话通知即时响应，OpenInputDesktop 轮询兜底，
    /// 任一通道失效都不会导致锁屏状态判断错误。
    /// </summary>
    public sealed class SessionLockWatcher : IDisposable
    {
        private const int WM_WTSSESSION_CHANGE = 0x02B1;
        private const int WTS_SESSION_LOCK = 0x7;
        private const int WTS_SESSION_UNLOCK = 0x8;
        private const int NOTIFY_FOR_THIS_SESSION = 0;

        private const uint DESKTOP_SWITCHDESKTOP = 0x0100;

        [DllImport("wtsapi32.dll", SetLastError = true)]
        private static extern bool WTSRegisterSessionNotification(IntPtr hWnd, int dwFlags);

        [DllImport("wtsapi32.dll", SetLastError = true)]
        private static extern bool WTSUnRegisterSessionNotification(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr OpenInputDesktop(uint dwFlags, bool fInherit, uint dwDesiredAccess);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool CloseDesktop(IntPtr hDesktop);

        private readonly DispatcherTimer _poll;
        private HwndSource? _source;
        private IntPtr _hwnd;
        private bool _locked;
        private bool _disposed;

        /// <summary>锁屏状态发生变化（true = 已锁屏）。</summary>
        public event Action<bool>? LockStateChanged;

        public SessionLockWatcher()
        {
            _locked = QueryLocked();

            _poll = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(700)
            };
            _poll.Tick += (_, _) => Refresh(QueryLocked());
            _poll.Start();
        }

        /// <summary>当前是否锁屏。所有提醒抑制逻辑都以该值为准。</summary>
        public bool IsLocked => _locked;

        /// <summary>把 WTS 会话通知挂到指定窗口句柄上，获得即时的锁屏/解锁事件。</summary>
        public void Attach(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || _hwnd == hwnd) return;

            Detach();

            _hwnd = hwnd;
            _source = HwndSource.FromHwnd(hwnd);
            if (_source == null) return;      // 拿不到 WndProc 通道时仅依赖轮询

            _source.AddHook(WndProc);

            try
            {
                var registered = WTSRegisterSessionNotification(hwnd, NOTIFY_FOR_THIS_SESSION);
                if (!registered)
                    AppLog.Warn("Session", "WTS 通知注册失败，依赖轮询兜底", $"win32Error={Marshal.GetLastWin32Error()}");
            }
            catch (Exception ex)
            {
                // 注册失败不影响轮询兜底
                AppLog.Warn("Session", "WTS 通知注册异常，依赖轮询兜底", "impact=lock-detect-delayed", ex);
            }

            Refresh(QueryLocked());
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != WM_WTSSESSION_CHANGE) return IntPtr.Zero;

            switch (wParam.ToInt32())
            {
                case WTS_SESSION_LOCK:
                    Refresh(true);
                    handled = true;
                    break;
                case WTS_SESSION_UNLOCK:
                    // 解锁通知可能早于桌面切换完成，交给轮询做最终校正
                    Refresh(false);
                    handled = true;
                    break;
            }

            return IntPtr.Zero;
        }

        private void Refresh(bool value)
        {
            if (_disposed || _locked == value) return;
            _locked = value;
            LockStateChanged?.Invoke(value);
        }

        /// <summary>
        /// 锁屏判定：输入桌面被 Winlogon 接管时 OpenInputDesktop 必然失败。
        /// 这是判断工作站锁定最轻量、且不需要管理员权限的方式。
        /// </summary>
        public static bool QueryLocked()
        {
            var desktop = OpenInputDesktop(0, false, DESKTOP_SWITCHDESKTOP);
            if (desktop == IntPtr.Zero) return true;

            CloseDesktop(desktop);
            return false;
        }

        private void Detach()
        {
            if (_hwnd != IntPtr.Zero)
            {
                try
                {
                    WTSUnRegisterSessionNotification(_hwnd);
                }
                catch
                {
                    // 忽略
                }
            }

            _source?.RemoveHook(WndProc);
            _source = null;
            _hwnd = IntPtr.Zero;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            _poll.Stop();
            Detach();
            LockStateChanged = null;
        }
    }
}
