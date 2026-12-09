using System;

namespace DesktopAssistant.Core
{
    /// <summary>
    /// 插图选择：按日期确定性轮换 6 幅插画，保证同一天恒定、不同天有序变化。
    /// 返回 Themes/Illustrations.xaml 中的 DataTemplate 资源键。
    /// </summary>
    public static class IllustrationPicker
    {
        public const int Count = 6;

        private static readonly string[] Keys =
        {
            "Ill.PrinceRose",
            "Ill.FoxWheat",
            "Ill.DesertWell",
            "Ill.Sunset",
            "Ill.StarFlower",
            "Ill.Planet"
        };

        /// <summary>按日期取插画资源键。以年内天数派生，同一天固定。</summary>
        public static string ForDate(DateTime date) => Keys[date.DayOfYear % Count];

        /// <summary>按序号取插画资源键（休息聚焦态等场景）。</summary>
        public static string ForIndex(int index) =>
            Keys[((index % Count) + Count) % Count];

        /// <summary>
        /// 休息页插画：以「日期 + 轮次」确定性派生下标，随「换一句」联动切换。
        /// 与金句共用同一派生思路（可复现、不联网），并避开上一幅，
        /// 保证一次休息内相邻两次插画不重复。
        /// </summary>
        /// <param name="day">距基准日的天数（与 QuoteLibrary 同源）。</param>
        /// <param name="round">换句轮次，进入休息为 0，每点一次 +1。</param>
        /// <param name="exclude">上一幅插画下标，首次传 -1。</param>
        public static int ForRound(int day, int round, int exclude = -1)
        {
            var seed = unchecked((uint)(day * 0x9E3779B1) ^ (uint)(round * 0x85EBCA6B) ^ 0x5BD1E995u);
            var start = (int)(seed % (uint)Count);
            for (var i = 0; i < Count; i++)
            {
                var idx = (start + i) % Count;
                if (idx != exclude) return idx;
            }
            return start;
        }

        /// <summary>真随机取一幅，排除当前幅避免「换一句」拿到相同插画。</summary>
        public static int TrueRandom(int exclude = -1)
        {
            if (Count <= 1) return 0;
            for (var attempt = 0; attempt < 8; attempt++)
            {
                var idx = Random.Shared.Next(Count);
                if (idx == exclude) continue;
                return idx;
            }
            return (exclude + 1) % Count;
        }
    }
}
