using System;

namespace DesktopAssistant.Core
{
    /// <summary>
    /// 壁纸左下角主题场景选择：按日期确定性哈希从 4 个场景中选一个。
    /// 同一天恒定（壁纸重绘、重启都不跳变），跨天变化且不按固定顺序轮流，
    /// 视觉上近似随机但完全可复现、不联网、零存储。
    /// </summary>
    public static class WallpaperThemePicker
    {
        /// <summary>模式常量：auto 按日期派生；其余为手动锁定某场景。</summary>
        public const string ModeAuto = "auto";
        public const string ModeWatch = "watch";
        public const string ModeRose = "rose";
        public const string ModeFox = "fox";
        public const string ModePilot = "pilot";

        private static readonly string[] Keys =
        {
            "Scene.Watch", "Scene.Rose", "Scene.Fox", "Scene.Pilot"
        };

        /// <summary>合法模式；非法或旧值回退到 auto。</summary>
        public static string Normalize(string? mode) =>
            mode == ModeWatch || mode == ModeRose || mode == ModeFox || mode == ModePilot
                ? mode
                : ModeAuto;

        /// <summary>把手动模式映射为场景键；auto 返回空串（由 ForDate 决定）。</summary>
        public static string KeyForMode(string mode) => mode switch
        {
            ModeWatch => Keys[0],
            ModeRose => Keys[1],
            ModeFox => Keys[2],
            ModePilot => Keys[3],
            _ => string.Empty
        };

        /// <summary>按日期取场景资源键。整数哈希混合年月日，相邻日期不规律轮换。</summary>
        public static string ForDate(DateTime date)
        {
            unchecked
            {
                uint h = (uint)(date.Year * 372 + date.Month * 31 + date.Day);
                h += 0x9E3779B9;
                h = (h ^ (h >> 16)) * 0x85EBCA6B;
                h = (h ^ (h >> 13)) * 0xC2B2AE35;
                h ^= h >> 16;
                return Keys[h % (uint)Keys.Length];
            }
        }

        /// <summary>供设置页显示：日期派生场景的中文名。</summary>
        public static string DisplayName(string sceneKey) => sceneKey switch
        {
            "Scene.Rose" => "小王子与玫瑰花",
            "Scene.Fox" => "小王子与狐狸",
            "Scene.Pilot" => "小王子与飞行员",
            _ => "守望星空"
        };
    }
}
