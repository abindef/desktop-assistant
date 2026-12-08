using System;
using System.Collections.Generic;
using System.Linq;

namespace DesktopAssistant.Core
{
    /// <summary>
    /// 二十四节气数据层：日期 + 该节气的注意事项/特点文案。
    ///
    /// 数据来源声明（重要）：
    /// 1. 节气公历日期来自香港天文台「二十四节气的日期及时间资料」（2026 年表）
    ///    与便民查询网 jieqi.bmcx.com（2027、2028 年表）；2027 年的十二个中气
    ///    另与香港天文台《二零二七年二十四節氣》PDF 交叉核对一致。
    ///    日期是天文事实，不从格式推导、不猜测。
    /// 2. 「冬至」的提醒文案逐字取自用户提供的参考截图：
    ///    「阴极阳生，吃顿热饭，静养待春」。
    /// 3. 其余 23 条提醒文案不属于可查询的事实数据，原台历网页 index.html 的
    ///    TERMS 表不在本机。为不猜测原文件内容，这里依据通行节气养生常识整理，
    ///    与语录池同样属于「重建稿」，不声称还原原始 TERMS 的逐字内容。
    ///    若日后拿到原 TERMS，只需替换 <see cref="Tips"/> 数组，查询逻辑无需改动。
    /// </summary>
    public static class SolarTerms
    {
        /// <summary>一个节气实例（某年某月某日）。</summary>
        public sealed class Term
        {
            public DateTime Date { get; init; }
            public string Name { get; init; } = "";
            public string Tip { get; init; } = "";
        }

        /// <summary>
        /// 按时间顺序排列的节气实例。覆盖 2026-11 到 2028-01，
        /// 保证日历范围（2026-12-01 ~ 2027-12-31）内任意一天都能找到
        /// 所属节气与下一节气，包括跨年边界。
        /// </summary>
        // 延迟初始化：必须等下方 Tips / Names / 日期表全部静态初始化完成后再构建，
        // 否则字段声明顺序会导致 BuildTimeline 读到 null 并抛 TypeInitializationException。
        private static Term[]? _timeline;
        private static Term[] Timeline => _timeline ??= BuildTimeline();

        /// <summary>某天的节气信息：名称、第几天、距下一节气天数、注意事项。</summary>
        public sealed class Snapshot
        {
            public string Name { get; init; } = "";
            public int DayNumber { get; init; }
            public string DayText => $"第 {DayNumber} 天";
            public string NextName { get; init; } = "";
            public int DaysToNext { get; init; }
            public string CountdownText => string.IsNullOrEmpty(NextName)
                ? ""
                : $"距{NextName} {DaysToNext} 天";
            public string Tip { get; init; } = "";
        }

        /// <summary>取该日所属节气；落在节气当天算「第 1 天」。</summary>
        public static Snapshot For(DateTime date)
        {
            var day = date.Date;
            var index = -1;
            for (var i = 0; i < Timeline.Length; i++)
            {
                if (Timeline[i].Date > day) break;
                index = i;
            }

            // 早于时间线首项（不应发生，返回首项兜底）
            if (index < 0) index = 0;

            var current = Timeline[index];
            var next = index + 1 < Timeline.Length ? Timeline[index + 1] : null;

            return new Snapshot
            {
                Name = current.Name,
                DayNumber = (day - current.Date).Days + 1,
                NextName = next?.Name ?? "",
                DaysToNext = next is null ? 0 : (next.Date - day).Days,
                Tip = current.Tip
            };
        }

        // ------------------------------------------------ 数据
        /// <summary>
        /// 24 条提醒文案，顺序为：小寒、大寒、立春、雨水、惊蛰、春分、
        /// 清明、谷雨、立夏、小满、芒种、夏至、小暑、大暑、立秋、处暑、
        /// 白露、秋分、寒露、霜降、立冬、小雪、大雪、冬至。
        /// 冬至一条来自用户参考图，其余为通行常识整理稿（见类注释）。
        /// </summary>
        private static readonly string[] Tips =
        {
            "冷气积久，添衣保暖，早睡晚起", // 小寒
            "岁末极寒，温补固本，静候春回", // 大寒
            "东风解冻，少酸多甘，舒展筋骨", // 立春
            "冰雪消融，春捂防寒，健脾祛湿", // 雨水
            "春雷始鸣，清肝理气，早睡早起", // 惊蛰
            "昼夜均分，平和情志，多吃春菜", // 春分
            "气清景明，清淡饮食，踏青舒肝", // 清明
            "雨生百谷，祛湿健脾，少食生冷", // 谷雨
            "万物并秀，养心安神，午间小憩", // 立夏
            "麦粒渐满，清热利湿，忌食生冷", // 小满
            "有芒之谷，晚睡早起，补充水分", // 芒种
            "日长之至，养心解暑，晚睡早起", // 夏至
            "温风始至，消暑祛湿，饮食清淡", // 小暑
            "炎热至极，防暑降温，多饮温水", // 大暑
            "凉风有信，润肺养阴，少辛多酸", // 立秋
            "暑气渐止，早睡早起，防秋燥",   // 处暑
            "露凝而白，添衣保暖，润肺养阴", // 白露
            "昼夜再均，养阴润燥，平和情志", // 秋分
            "露气寒冷，护足保暖，多喝温水", // 寒露
            "霜华初降，平补肝脾，注意保暖", // 霜降
            "万物收藏，早睡晚起，温补御寒", // 立冬
            "虹藏不见，温阳益肾，调畅情志", // 小雪
            "积雪盈尺，防寒保暖，适度进补", // 大雪
            "阴极阳生，吃顿热饭，静养待春"  // 冬至（用户参考图原文）
        };

        // 各年节气公历日期，顺序与 Tips 一致。
        // 2026：香港天文台 2026 年表；2027：便民查询网 + 香港天文台 2027 PDF 交叉核对；
        // 2028：便民查询网 2028 年表（仅取覆盖跨年边界所需的小寒、大寒）。
        private static readonly (int Month, int Day)[] Dates2026 =
        {
            (1,5),(1,20),(2,4),(2,18),(3,5),(3,20),
            (4,5),(4,20),(5,5),(5,21),(6,5),(6,21),
            (7,7),(7,23),(8,7),(8,23),(9,7),(9,23),
            (10,8),(10,23),(11,7),(11,22),(12,7),(12,22)
        };

        private static readonly (int Month, int Day)[] Dates2027 =
        {
            (1,5),(1,20),(2,4),(2,19),(3,6),(3,21),
            (4,5),(4,20),(5,6),(5,21),(6,6),(6,21),
            (7,7),(7,23),(8,8),(8,23),(9,8),(9,23),
            (10,8),(10,23),(11,7),(11,22),(12,7),(12,22)
        };

        private static readonly (int Month, int Day)[] Dates2028 =
        {
            (1,6),(1,20),(2,4),(2,19),(3,5),(3,20),
            (4,4),(4,19),(5,5),(5,20),(6,5),(6,21),
            (7,6),(7,22),(8,7),(8,22),(9,7),(9,22),
            (10,8),(10,23),(11,7),(11,22),(12,6),(12,21)
        };

        private static readonly string[] Names =
        {
            "小寒","大寒","立春","雨水","惊蛰","春分",
            "清明","谷雨","立夏","小满","芒种","夏至",
            "小暑","大暑","立秋","处暑","白露","秋分",
            "寒露","霜降","立冬","小雪","大雪","冬至"
        };

        private static Term[] BuildTimeline()
        {
            var list = new List<Term>();

            // 2026 年只需要覆盖 11 月起的边界；2028 年只需要 1 月的跨年项，
            // 但整年写入更省心且不影响查询，故三年全量加入。
            AddYear(list, 2026, Dates2026);
            AddYear(list, 2027, Dates2027);
            AddYear(list, 2028, Dates2028);

            return list.OrderBy(t => t.Date).ToArray();
        }

        private static void AddYear(List<Term> list, int year, (int Month, int Day)[] dates)
        {
            for (var i = 0; i < namesLength; i++)
            {
                list.Add(new Term
                {
                    Date = new DateTime(year, dates[i].Month, dates[i].Day),
                    Name = Names[i],
                    Tip = Tips[i]
                });
            }
        }

        private const int namesLength = 24;
    }
}
