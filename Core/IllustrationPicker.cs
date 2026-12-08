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
    }
}
