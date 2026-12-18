using System;
using System.Globalization;

namespace DesktopAssistant.Core
{
    /// <summary>
    /// 提醒时段判定：仅在工作日（可选）的指定时间区间内允许提醒。
    /// 与界面解耦的纯函数，便于测试；时间字符串统一为 HH:mm，非法值回退到默认，
    /// 且支持跨午夜区间（如 22:00–06:00），避免用户设置后全天静默或全天提醒。
    /// </summary>
    public static class ReminderWindow
    {
        public const string DefaultStart = "09:00";
        public const string DefaultEnd = "17:30";

        /// <summary>把配置里的 HH:mm 解析为当天分钟数；非法时回退到给定默认值。</summary>
        public static int Parse(string? text, string fallback)
        {
            if (TimeSpan.TryParseExact(text, @"hh\:mm", CultureInfo.InvariantCulture, out var t)
                && t >= TimeSpan.Zero && t < TimeSpan.FromHours(24))
                return (int)t.TotalMinutes;

            TimeSpan.TryParseExact(fallback, @"hh\:mm", CultureInfo.InvariantCulture, out var f);
            return (int)f.TotalMinutes;
        }

        /// <summary>把分钟数格式化为 HH:mm。</summary>
        public static string Format(int minutes) =>
            TimeSpan.FromMinutes(Math.Clamp(minutes, 0, 1439)).ToString(@"hh\:mm", CultureInfo.InvariantCulture);

        /// <summary>
        /// 当前时刻是否处于提醒时段内。未启用时一律返回 true（不限制）。
        /// 起止相同视为全天提醒，避免用户误设成零长度区间导致永不提醒。
        /// </summary>
        public static bool IsActive(DateTime now, bool enabled, string? start, string? end, bool weekdaysOnly)
        {
            if (!enabled) return true;
            if (weekdaysOnly && (now.DayOfWeek == DayOfWeek.Saturday || now.DayOfWeek == DayOfWeek.Sunday))
                return false;

            var s = Parse(start, DefaultStart);
            var e = Parse(end, DefaultEnd);
            if (s == e) return true;

            var minute = now.Hour * 60 + now.Minute;
            return s < e
                ? minute >= s && minute < e
                : minute >= s || minute < e;   // 跨午夜
        }
    }
}
