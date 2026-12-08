using System;
using System.Runtime.InteropServices;

namespace DesktopAssistant.Services
{
    /// <summary>
    /// 键鼠活动检测与工作站锁定。
    /// 以「最后一次输入的时间戳」判断空闲，不做全局钩子，
    /// 因此不会接管输入、不会被安全软件判定为键盘记录行为。
    /// </summary>
    public static class UserActivity
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool LockWorkStation();

        /// <summary>
        /// 最后一次键鼠输入的 tick 值（毫秒，32 位会回绕）。
        /// 返回 null 表示系统查询失败，此时任何「判定离开」的决策都应放弃。
        /// </summary>
        public static uint? TryLastInputTick()
        {
            var info = new LASTINPUTINFO
            {
                cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>(),
                dwTime = 0
            };

            return GetLastInputInfo(ref info) ? info.dwTime : null;
        }

        /// <summary>当前空闲时长（距最后一次键鼠操作）。</summary>
        public static TimeSpan IdleTime()
        {
            var tick = TryLastInputTick();
            if (tick == null) return TimeSpan.Zero;

            var now = unchecked((uint)Environment.TickCount);
            var idleMs = unchecked(now - tick.Value);
            return TimeSpan.FromMilliseconds(idleMs);
        }

        /// <summary>锁定工作站（等效 Win+L）。</summary>
        public static bool LockWorkstation()
        {
            try
            {
                return LockWorkStation();
            }
            catch
            {
                return false;
            }
        }
    }
}
