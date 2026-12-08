using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DesktopAssistant.Services
{
    /// <summary>任务栏闪烁，窗口不在前台时也能引起注意。</summary>
    public static class TaskbarFlasher
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct FLASHWINFO
        {
            public uint cbSize;
            public IntPtr hwnd;
            public uint dwFlags;
            public uint uCount;
            public uint dwTimeout;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FlashWindowEx(ref FLASHWINFO pwfi);

        private const uint FLASHW_ALL = 0x03;
        private const uint FLASHW_TIMERNOFG = 0x0C;

        public static void Flash(Window window, uint count = 3)
        {
            try
            {
                var handle = new WindowInteropHelper(window).Handle;
                if (handle == IntPtr.Zero) return;

                var info = new FLASHWINFO
                {
                    hwnd = handle,
                    dwFlags = FLASHW_ALL | FLASHW_TIMERNOFG,
                    uCount = count,
                    dwTimeout = 0
                };
                info.cbSize = (uint)Marshal.SizeOf(info);
                FlashWindowEx(ref info);
            }
            catch
            {
                // 闪烁失败不影响主流程
            }
        }
    }
}
