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
        private static readonly string[] Marks =
        {
            "♥", "★", "✨", "🌟", "🌈", "🌻", "🍀", "☀",
            "🌙", "☁", "🏀", "⚽", "🎾", "🚩", "🎈", "🎉",
            "🎨", "🎵", "📚", "☕", "🌳", "🌱", "🌸", "🦋",
            "🐱", "🐶", "😄", "😊", "🥰", "😌", "💡", "🎁"
        };

        /// <summary>
        /// 按日期取角标符号。用整数散列混合年月日，避免相邻日期规律交替；同一天恒定。
        /// </summary>
        public static string ForDate(DateTime date)
        {
            unchecked
            {
                uint h = (uint)(date.Year * 10000 + date.Month * 100 + date.Day);
                h += 0x9E3779B9;
                h = (h ^ (h >> 16)) * 0x85EBCA6B;
                h = (h ^ (h >> 13)) * 0xC2B2AE35;
                h ^= h >> 16;
                return Marks[h % Marks.Length];
            }
        }
    }
}
