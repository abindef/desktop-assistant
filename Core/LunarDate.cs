using System;
using System.Globalization;

namespace DesktopAssistant.Core
{
    /// <summary>
    /// 农历日期展示：基于 .NET 内置 ChineseLunisolarCalendar，不联网、不缓存。
    /// 输出格式「丙午年·十月三十」，干支按农历年（正月）分界，与撕台日历示例一致。
    /// </summary>
    public static class LunarDate
    {
        private static readonly ChineseLunisolarCalendar Calendar = new();

        private static readonly string[] Stems =
            { "甲", "乙", "丙", "丁", "戊", "己", "庚", "辛", "壬", "癸" };

        private static readonly string[] Branches =
            { "子", "丑", "寅", "卯", "辰", "巳", "午", "未", "申", "酉", "戌", "亥" };

        /// <summary>「丙午年·十月三十」形式的完整农历日期。</summary>
        public static string Text(DateTime date)
        {
            var d = date.Date;
            try
            {
                var year = Calendar.GetYear(d);
                var month = Calendar.GetMonth(d);
                var day = Calendar.GetDayOfMonth(d);
                var sexagenary = Calendar.GetSexagenaryYear(d);

                var ganZhi = Stems[Calendar.GetCelestialStem(sexagenary) - 1]
                           + Branches[Calendar.GetTerrestrialBranch(sexagenary) - 1];
                var leap = IsLeapMonth(d, year, month) ? "闰" : string.Empty;

                return $"{ganZhi}年·{leap}{MonthName(month)}月{DayName(day)}";
            }
            catch (ArgumentOutOfRangeException)
            {
                // 内置日历仅支持 1901-2100；越界时退化为公历文案，不阻断界面
                return d.ToString("yyyy年M月d日");
            }
        }

        /// <summary>
        /// 闰月判定：同一月份数字在正常月与闰月各出现一次。
        /// 若日期晚于该月正常月的末日，则落在闰月内。
        /// </summary>
        private static bool IsLeapMonth(DateTime date, int year, int month)
        {
            var leapMonth = Calendar.GetLeapMonth(year, Calendar.Eras[0]);
            if (leapMonth == 0 || month != leapMonth) return false;

            try
            {
                var normalStart = Calendar.ToDateTime(year, month, 1, 0, 0, 0, 0);
                var normalEnd = normalStart.AddDays(Calendar.GetDaysInMonth(year, month) - 1);
                return date > normalEnd;
            }
            catch (ArgumentOutOfRangeException)
            {
                return false;
            }
        }

        /// <summary>中文农历月：正文直接用中文数字，避免与公历阿拉伯数字混排。</summary>
        private static string MonthName(int month) => month switch
        {
            1 => "一", 2 => "二", 3 => "三", 4 => "四", 5 => "五", 6 => "六",
            7 => "七", 8 => "八", 9 => "九", 10 => "十", 11 => "十一", 12 => "十二",
            _ => month.ToString()
        };

        /// <summary>中文农历日：初一至初十、十一至十九、二十、廿一至廿九、三十。</summary>
        private static string DayName(int day) => day switch
        {
            1 => "初一", 2 => "初二", 3 => "初三", 4 => "初四", 5 => "初五",
            6 => "初六", 7 => "初七", 8 => "初八", 9 => "初九", 10 => "初十",
            11 => "十一", 12 => "十二", 13 => "十三", 14 => "十四", 15 => "十五",
            16 => "十六", 17 => "十七", 18 => "十八", 19 => "十九",
            20 => "二十",
            21 => "廿一", 22 => "廿二", 23 => "廿三", 24 => "廿四", 25 => "廿五",
            26 => "廿六", 27 => "廿七", 28 => "廿八", 29 => "廿九",
            30 => "三十",
            _ => day.ToString()
        };
    }
}
