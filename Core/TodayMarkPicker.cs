using System;

namespace DesktopAssistant.Core
{
    /// <summary>
    /// 今天角标：从趣味符号池中按日期确定性选择。
    /// 同一天恒定（壁纸静态渲染不会因重绘而跳变），跨天轮换且分布不规律，视觉上近似随机。
    /// 角标是装饰性点缀，不承载状态含义；日期数字与「今天」徽章仍是唯一信息源。
    /// </summary>
    public static class TodayMarkPicker
    {
        // 符号 + 语义色组：nature 自然 / sport 运动 / celebration 庆祝 / face 表情 / calm 静物。
        // WPF 离屏渲染下彩色 emoji 会退化为单色字形，因此用色组模拟符号本身的颜色倾向。
        private static readonly (string Mark, string Tone)[] Symbols =
        {
            ("♥", "celebration"), ("★", "calm"), ("✨", "calm"), ("🌟", "calm"),
            ("🌈", "nature"), ("🌻", "nature"), ("🍀", "nature"), ("☀", "nature"),
            ("🌙", "nature"), ("☁", "nature"), ("🏀", "sport"), ("⚽", "sport"),
            ("🎾", "sport"), ("🚩", "celebration"), ("🎈", "celebration"), ("🎉", "celebration"),
            ("🎨", "calm"), ("🎵", "calm"), ("📚", "calm"), ("☕", "calm"),
            ("🌳", "nature"), ("🌱", "nature"), ("🌸", "nature"), ("🦋", "nature"),
            ("🐱", "calm"), ("🐶", "calm"), ("😄", "face"), ("😊", "face"),
            ("🥰", "face"), ("😌", "face"), ("💡", "calm"), ("🎁", "celebration")
        };

        /// <summary>
        /// 按日期取角标符号。用整数散列混合年月日，避免相邻日期规律交替；同一天恒定。
        /// </summary>
        public static string ForDate(DateTime date) => Symbols[IndexFor(date)].Mark;

        /// <summary>
        /// 与 ForDate 使用同一索引，返回该符号的语义色组键；视图据此选择前景色。
        /// </summary>
        public static string ToneFor(DateTime date) => Symbols[IndexFor(date)].Tone;

        private static int IndexFor(DateTime date)
        {
            unchecked
            {
                uint h = (uint)(date.Year * 10000 + date.Month * 100 + date.Day);
                h += 0x9E3779B9;
                h = (h ^ (h >> 16)) * 0x85EBCA6B;
                h = (h ^ (h >> 13)) * 0xC2B2AE35;
                h ^= h >> 16;
                return (int)(h % Symbols.Length);
            }
        }
    }
}
