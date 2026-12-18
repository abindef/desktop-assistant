using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DesktopAssistant.Core
{
    public sealed class StatsData
    {
        public string Date { get; set; } = "";
        public int Breaks { get; set; }
        public int Skips { get; set; }
        public int FocusSeconds { get; set; }

        /// <summary>因锁屏（人已离开）而静默跳过的休息次数。</summary>
        public int LockSkips { get; set; }
    }

    public sealed class AppConfig
    {
        public int WorkMinutes { get; set; } = 45;
        public int BreakMinutes { get; set; } = 5;
        public int WarnSeconds { get; set; } = 30;

        /// <summary>是否启用提醒时段限制：仅在时段内提醒，时段外静默并暂停计时。</summary>
        public bool ReminderWindowEnabled { get; set; } = true;

        /// <summary>提醒时段起点（HH:mm，24 小时制）。</summary>
        public string ReminderWindowStart { get; set; } = "09:00";

        /// <summary>提醒时段终点（HH:mm，24 小时制）。</summary>
        public string ReminderWindowEnd { get; set; } = "17:30";

        /// <summary>提醒时段是否仅在工作日（周一至周五）生效。</summary>
        public bool ReminderWeekdaysOnly { get; set; } = true;

        public bool Sound { get; set; } = true;
        public bool FullScreenBreak { get; set; } = true;
        public bool AlwaysOnTop { get; set; }
        public bool AllowSkip { get; set; } = true;
        public bool AutoStart { get; set; }

        /// <summary>锁屏时视为离开工位，不弹遮罩、不发声、不计专注时长。</summary>
        public bool SkipWhenLocked { get; set; } = true;

        /// <summary>休息自然结束后，若 5 秒内无键鼠操作则自动锁屏。</summary>
        public bool AutoLockAfterBreak { get; set; } = true;

        /// <summary>把今天的撕台日历作为桌面壁纸常驻显示。</summary>
        public bool WallpaperCalendar { get; set; } = true;

        /// <summary>休息时壁纸上聚焦显示句子，并按固定间隔换句。</summary>
        public bool WallpaperFocusOnBreak { get; set; } = true;

        /// <summary>「一键设为壁纸」固定的日期（yyyy-MM-dd）；空字符串表示跟随系统今天。</summary>
        public string WallpaperPinnedDate { get; set; } = "";

        /// <summary>
        /// 壁纸月历的展示方式：left（左侧，默认）/ center（居中）/ card（并入纸卡）/ hidden（隐藏）。
        /// 非法或旧值由 WallpaperState 归一化为 left，保证老配置平滑升级。
        /// </summary>
        public string WallpaperMonthLayout { get; set; } = "left";

        /// <summary>
        /// 壁纸左下角主题场景：auto（按日期确定性轮换）/ watch / rose / fox / pilot。
        /// 非法或旧值由 WallpaperState 归一化为 auto，保证老配置平滑升级。
        /// </summary>
        public string WallpaperTheme { get; set; } = "auto";

        // ---------------------------------------------------------- 桌面飘雪
        /// <summary>
        /// 飘雪显示时机：break（休息时，默认）/ always（所有时间）/ off（关闭）。
        /// 由 SnowState 归一化，缺失或非法值一律回退到 break 并写回，保证未设置时默认生效。
        /// </summary>
        public string? SnowMode { get; set; }

        /// <summary>雪花粒子数量，SnowState 归一化到 20–200。默认 48：实测 60 片在透明窗整窗重绘下 CPU 偏高。</summary>
        public int SnowDensity { get; set; } = 48;

        /// <summary>帧率上限，SnowState 归一化到 15–60。默认 24：缓慢飘雪在 24 帧下观感与 30 帧接近，重绘次数减少 20%。</summary>
        public int SnowFps { get; set; } = 24;

        /// <summary>锁屏时暂停渲染，避免在安全桌面空耗 CPU（默认开启）。</summary>
        public bool SnowPauseWhenLocked { get; set; } = true;

        public StatsData Stats { get; set; } = new();
    }

    /// <summary>配置与统计的本地持久化（%APPDATA%\DesktopAssistant\config.json，原子写入）。</summary>
    public sealed class ConfigStore
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never
        };

        public static string DataDirectory { get; } =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DesktopAssistant");

        public string FilePath => Path.Combine(DataDirectory, "config.json");

        public AppConfig Config { get; private set; } = new();

        public ConfigStore()
        {
            MigrateLegacyData();
            Load();
        }

        /// <summary>
        /// 从旧版「休息提醒 / BreakReminder」目录一次性迁移配置、统计与壁纸备份到新目录，
        /// 避免更名后用户丢失既有设置。仅在新目录不存在 config.json 且旧目录存在时执行，
        /// 全程 try/catch，迁移失败不阻塞启动。
        /// </summary>
        private static void MigrateLegacyData()
        {
            try
            {
                var legacy = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BreakReminder");
                if (!Directory.Exists(legacy)) return;
                var currentConfig = Path.Combine(DataDirectory, "config.json");
                if (File.Exists(currentConfig)) return;

                Directory.CreateDirectory(DataDirectory);
                foreach (var file in Directory.GetFiles(legacy, "*", SearchOption.AllDirectories))
                {
                    var relative = Path.GetRelativePath(legacy, file);
                    var target = Path.Combine(DataDirectory, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(file, target, overwrite: false);
                }
            }
            catch (Exception ex)
            {
                // 迁移是兼容逻辑，失败不影响新版本启动
                AppLog.Warn("Config", "旧版配置迁移失败，使用默认配置", "impact=settings-reset", ex);
            }
        }

        public void Load()
        {
            try
            {
                Directory.CreateDirectory(DataDirectory);
                if (!File.Exists(FilePath)) return;
                var json = File.ReadAllText(FilePath);
                var cfg = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (cfg != null)
                {
                    cfg.Stats ??= new StatsData();
                    Config = cfg;
                }
            }
            catch (Exception ex)
            {
                // 配置损坏时回退到默认值，不阻断启动
                AppLog.Warn("Config", "配置读取失败，回退默认值", "impact=settings-reset", ex);
                Config = new AppConfig();
            }

            if (RolloverIfNeeded())
                AppLog.Info("Config", "跨天统计已清零", $"today={DateTime.Now:yyyy-MM-dd}");
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(DataDirectory);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(Config, JsonOptions));
                File.Move(tmp, FilePath, true);
            }
            catch (Exception ex)
            {
                // 写盘失败不影响运行
                AppLog.Warn("Config", "配置写盘失败", "impact=not-persisted", ex);
            }
        }

        /// <summary>跨天清零统计。</summary>
        public bool RolloverIfNeeded()
        {
            var today = DateTime.Now.ToString("yyyy-MM-dd");
            if (Config.Stats.Date == today) return false;
            Config.Stats = new StatsData { Date = today };
            return true;
        }
    }
}
