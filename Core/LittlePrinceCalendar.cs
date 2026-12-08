using System;

namespace DesktopAssistant.Core
{
    /// <summary>
    /// 《小王子》日历的数据层：固定范围、固定种子、确定性映射。
    /// 日期负责"哪天"，金句内容由 QuoteLibrary（476 条）提供。
    ///
    /// 数据来源声明：
    /// 1. 2027 全年与种子 20270101、mulberry32 + Fisher–Yates 映射规则来自用户提供的
    ///    《迁移与复现设计文档.html》「数据流」「资源与字体」两节。
    /// 2. 2026 年 12 月为用户要求补入的区间。
    /// 3. 原始网页的 365 条 QUOTES 不在本机；现用 QuoteLibrary 的 476 条整理稿替代，
    ///    其中既有通行译句也有围绕原著意象的原创短句，不声称还原原文件。
    /// 4. 金句池 476 &gt; 覆盖天数 396，故周期内每天一句、互不重复。
    /// </summary>
    public static class LittlePrinceCalendar
    {
        /// <summary>设计文档中的完整年份（2027 全年）保持原样。</summary>
        public const int Year = 2027;

        /// <summary>日历实际覆盖范围：向前补入 2026 年 12 月，向后到 2027 年末。</summary>
        public static readonly DateTime FirstDay = new(2026, 12, 1);
        public static readonly DateTime LastDay = new(Year, 12, 31);
        public static readonly int DayCount = (LastDay - FirstDay).Days + 1;

        /// <summary>2027 年语录映射的基准日：2027-01-01 对应日序号 0。</summary>
        public static readonly DateTime BaseDay = new(Year, 1, 1);

        /// <summary>固定种子（保留原值，供映射与随机派生共用）。</summary>
        public const uint Seed = QuoteLibrary.Seed;

        /// <summary>覆盖范围的展示文案。</summary>
        public static string RangeText => $"{FirstDay:yyyy-MM-dd} ~ {LastDay:yyyy-MM-dd}";

        /// <summary>把任意日期约束到日历覆盖范围内。</summary>
        public static DateTime Clamp(DateTime date)
        {
            var d = date.Date;
            if (d < FirstDay) return FirstDay;
            if (d > LastDay) return LastDay;
            return d;
        }

        /// <summary>相对 2027-01-01 的日序号（从 0 开始）；2026 年 12 月为负数。</summary>
        public static int DayIndex(DateTime date) => (Clamp(date) - BaseDay).Days;

        /// <summary>取该日对应的金句。同一日期恒定，覆盖范围内每天不重复。</summary>
        public static string QuoteFor(DateTime date) => QuoteLibrary.ForDay(DayIndex(date));

        /// <summary>
        /// 休息时段用的换句：以「日期 + 轮次」派生种子，结果可复现。
        /// 可排除当日句与上一条，避免一次休息内重复。
        /// </summary>
        public static string RandomQuoteFor(DateTime date, int round, string? exclude = null, string? exclude2 = null) =>
            QuoteLibrary.RandomFor(date, round, exclude, exclude2);

        /// <summary>农历日期「丙午年·十月三十」，数据来自 .NET 内置农历日历。</summary>
        public static string LunarText(DateTime date) => LunarDate.Text(date);

        /// <summary>中文星期。</summary>
        public static string Weekday(DateTime date) => date.DayOfWeek switch
        {
            DayOfWeek.Monday => "星期一",
            DayOfWeek.Tuesday => "星期二",
            DayOfWeek.Wednesday => "星期三",
            DayOfWeek.Thursday => "星期四",
            DayOfWeek.Friday => "星期五",
            DayOfWeek.Saturday => "星期六",
            _ => "星期日"
        };

        /// <summary>该日期是否在覆盖范围内。</summary>
        public static bool Contains(DateTime date) =>
            date.Date >= FirstDay && date.Date <= LastDay;
    }
}
