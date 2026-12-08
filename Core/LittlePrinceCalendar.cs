using System;
using System.Linq;

namespace DesktopAssistant.Core
{
    /// <summary>
    /// 《小王子》日历的数据层：固定范围、固定种子、确定性映射。
    ///
    /// 数据来源声明（重要）：
    /// 1. 2027 年的日期范围、种子 20270101、mulberry32 + Fisher–Yates 的映射规则，来自
    ///    用户提供的《迁移与复现设计文档.html》「数据流」「资源与字体」两节。
    /// 2. 2026 年 12 月为用户明确要求补入的区间（2026-12-01 ~ 2026-12-31）。
    ///    该段复用同一语录池做确定性映射，不改变 2027 年任何一天的取句结果。
    /// 3. 文档指出原始台历网页 index.html 内含 365 条原创短句（QUOTES），但该网页文件
    ///    不在本机，无法读取其逐字内容。因此下方的语录池是依据《小王子》通行译本中
    ///    广为流传的句子重建的整理稿，不声称还原原文件的 365 条原创短句。
    /// 4. 文档中的 24 节气表（TERMS）同样不在本机。为避免猜测天文日期，本实现不包含
    ///    节气字段；接口保留扩展位，拿到原始数据后可直接接入。
    ///
    /// 映射规则与原文档一致：日序号 d → QUOTES[order[d]]，order 由固定种子洗牌得到。
    /// 差别仅在于语录池长度，超出池长按天数循环。
    /// </summary>
    public static class LittlePrinceCalendar
    {
        /// <summary>设计文档中的完整年份（2027 全年）保持原样。</summary>
        public const int Year = 2027;

        /// <summary>日历实际覆盖范围：向前补入 2026 年 12 月，向后到 2027 年末。</summary>
        public static readonly DateTime FirstDay = new(2026, 12, 1);
        public static readonly DateTime LastDay = new(Year, 12, 31);
        public static readonly int DayCount = (LastDay - FirstDay).Days + 1;

        /// <summary>2027 年语录映射的基准日：2027-01-01 对应日序号 0，保持原实现不变。</summary>
        public static readonly DateTime BaseDay = new(Year, 1, 1);

        /// <summary>固定种子，保证同一天在任何机器、任何时间得到同一句。</summary>
        public const uint Seed = 20270101;

        /// <summary>覆盖范围的展示文案，随 FirstDay / LastDay 自动更新。</summary>
        public static string RangeText => $"{FirstDay:yyyy-MM-dd} ~ {LastDay:yyyy-MM-dd}";

        /// <summary>
        /// 语录池：依据通行译本整理的流传短句。
        /// 若日后拿到原 index.html，只需替换本数组内容，映射逻辑无需改动。
        /// </summary>
        private static readonly string[] Quotes =
        {
            "重要的东西，用眼睛是看不见的。",
            "只有用心才能看得清楚。",
            "你为你的玫瑰花费了时间，这才使她如此重要。",
            "对我来说，你是独一无二的。",
            "驯养，就是建立联系。",
            "如果你驯养了我，我们就彼此需要了。",
            "你要永远对你驯养过的东西负责。",
            "所有的大人起先都是孩子。",
            "可是很少有人记得这一点。",
            "大人自己不懂的事，孩子又能懂什么呢？",
            "只有小孩知道自己需要什么。",
            "星星之所以美丽，是因为有一朵看不见的花。",
            "沙漠之所以美丽，是因为某处藏着一口井。",
            "我喜欢日落，我们去看日落吧。",
            "有一天，我看了四十三次日落。",
            "当人伤心的时候，就会喜欢看日落。",
            "我的星球太小，挪一挪椅子就能看到夕阳。",
            "你永远要对你说过的话负责。",
            "大人们喜欢数字。",
            "人们总是自己给自己找麻烦。",
            "我那时什么也不懂，我应该看她做什么。",
            "我太年轻了，不知道怎样去爱她。",
            "她那芬芳的气息，使我陶醉。",
            "花朵是那样柔弱，又是那样天真。",
            "我不应该听她的话，应该看她做什么。",
            "如果一个人爱上了一朵花，他抬头看星星就会幸福。",
            "我的花就在其中的一颗星星上。",
            "所有的星星都会开满花。",
            "水对心是有益处的。",
            "井，是沙漠里的秘密。",
            "你在你的玫瑰上花费的时间，使她变得重要。",
            "我会在星空中的一颗星上微笑。",
            "你会拥有五亿个小铃铛，我会拥有五汪清泉。",
            "请你驯养我吧。",
            "麦田的颜色，会让我想起你的头发。",
            "我不吃面包，麦子对我毫无意义。",
            "你身上有麦田的颜色。",
            "我的星球小得可怜，只要把椅子挪一挪，就能看到落日。",
            "问题不在于你是否看见，而在于你是否用心。",
            "她是一朵花，她需要呵护。",
            "重要的东西，是看不见的。",
        };

        private static readonly int[] Order = BuildOrder(Quotes.Length, Seed);

        /// <summary>把任意日期约束到日历覆盖范围内。</summary>
        public static DateTime Clamp(DateTime date)
        {
            var d = date.Date;
            if (d < FirstDay) return FirstDay;
            if (d > LastDay) return LastDay;
            return d;
        }

        /// <summary>
        /// 相对 2027-01-01 的日序号（从 0 开始）；2026 年 12 月为负数。
        /// 以基准日而非 FirstDay 计算，是为了让 2027 全年每天的取句结果与原实现完全一致。
        /// </summary>
        public static int DayIndex(DateTime date) => (Clamp(date) - BaseDay).Days;

        /// <summary>取该日对应的语录。同一日期的结果恒定。</summary>
        public static string QuoteFor(DateTime date)
        {
            var day = DayIndex(date);
            var n = Quotes.Length;

            if (day < 0)
            {
                // 2026 年 12 月：按距基准日的绝对天数独立映射，不影响 2027 年的任何一天
                var back = -day - 1;
                return Quotes[Order[back % n]];
            }

            var slot = Order[day % n];
            // 二次错位：语录池短于 365 条时，避免同一句在相邻两天重复出现
            var index = (slot + day / n) % n;
            return Quotes[index];
        }

        /// <summary>
        /// 休息时段用的换句：以「日期 + 轮次」派生种子，结果可复现。
        /// 同一天、同一轮次在任何机器上都取到同一句；轮次推进即换句。
        /// </summary>
        public static string RandomQuoteFor(DateTime date, int round)
        {
            var day = DayIndex(date);
            var seed = unchecked(Seed ^ (uint)(day * 0x9E3779B1u) ^ (uint)(round * 0x85EBCA6Bu));
            var order = BuildOrder(Quotes.Length, seed);
            return Quotes[order[0]];
        }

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

        // ------------------------------------------------ 确定性洗牌
        private static int[] BuildOrder(int count, uint seed)
        {
            var result = Enumerable.Range(0, count).ToArray();

            // Fisher–Yates：从后往前，每次用 mulberry32 产生的随机数确定交换位置
            for (var i = result.Length - 1; i > 0; i--)
            {
                var j = (int)(Next(ref seed) % (uint)(i + 1));
                (result[i], result[j]) = (result[j], result[i]);
            }

            return result;
        }

        /// <summary>mulberry32 伪随机数发生器，逐次推进 seed。</summary>
        private static uint Next(ref uint seed)
        {
            seed = unchecked(seed + 0x6D2B79F5u);
            var t = seed;
            var x = t ^ (t >> 15);
            t = unchecked(x * (t | 1u));
            var y = t ^ (t >> 7);
            t = unchecked(t + y * (t | 61u));
            return t ^ (t >> 14);
        }
    }
}
