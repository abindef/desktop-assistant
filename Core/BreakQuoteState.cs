using System;
using System.ComponentModel;

namespace DesktopAssistant.Core
{
    /// <summary>
    /// 休息页金句 + 插画：金句从 476 条库真随机取，插画从 6 幅库真随机取，同步展示。
    /// 规格：
    /// - 每次进入休息独立抽取一句 + 一幅，同一天多次休息结果互不相同；
    /// - 点「换一句」两者一起重抽，仅排除当前值，避免原地重复；
    /// - 退出休息清空，下次进入重新抽；
    /// - 使用 Random.Shared 即时随机，不依赖日期/轮次，不联网。
    /// </summary>
    public sealed class BreakQuoteState : INotifyPropertyChanged
    {
        private readonly RelayCommand _nextCommand;
        private bool _isBreak;
        private string? _current;
        private int _illustrationIndex = -1;

        public event PropertyChangedEventHandler? PropertyChanged;

        public BreakQuoteState()
        {
            _nextCommand = new RelayCommand(Next);
        }

        /// <summary>「换一句」命令。</summary>
        public RelayCommand NextCommand => _nextCommand;

        /// <summary>当前金句；非休息态为空。</summary>
        public string Quote => _current ?? "";

        /// <summary>
        /// 显示用金句：在最靠近中点的中文逗号处断行，避免自动换行把尾字挤成孤行。
        /// 无逗号或断行后任一行不足 4 字则原样返回。与壁纸页共用同一算法。
        /// </summary>
        public string QuoteDisplayText
        {
            get
            {
                var text = Quote;
                if (text.Length == 0) return text;

                var mid = text.Length / 2;
                var best = -1;
                var bestDistance = int.MaxValue;
                for (var i = 0; i < text.Length; i++)
                {
                    if (text[i] != '，') continue;
                    var distance = Math.Abs((i + 1) - mid);
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        best = i;
                    }
                }

                if (best < 0 || best + 1 < 4 || text.Length - best - 1 < 4) return text;
                return text.Insert(best + 1, "\n");
            }
        }

        /// <summary>是否有可展示的金句。</summary>
        public bool HasQuote => !string.IsNullOrEmpty(_current);

        /// <summary>当前插画资源键；非休息态回退到小王子玫瑰。</summary>
        public string IllustrationKey => IllustrationPicker.ForIndex(_illustrationIndex);

        /// <summary>休息态入口，由 AppState 心跳同步。</summary>
        public bool IsBreak
        {
            get => _isBreak;
            set
            {
                if (_isBreak == value) return;
                _isBreak = value;
                if (value) Start();
                else Clear();
                OnPropertyChanged(nameof(IsBreak));
            }
        }

        private void Start() => Pick();

        /// <summary>换一句：真随机重抽，仅排除当前值。</summary>
        private void Next()
        {
            if (!_isBreak) return;
            Pick();
        }

        private void Pick()
        {
            _current = QuoteLibrary.TrueRandom(_current);
            _illustrationIndex = IllustrationPicker.TrueRandom(_illustrationIndex);

            OnPropertyChanged(nameof(Quote));
            OnPropertyChanged(nameof(QuoteDisplayText));
            OnPropertyChanged(nameof(HasQuote));
            OnPropertyChanged(nameof(IllustrationKey));
        }

        private void Clear()
        {
            _current = null;
            _illustrationIndex = -1;
            OnPropertyChanged(nameof(Quote));
            OnPropertyChanged(nameof(QuoteDisplayText));
            OnPropertyChanged(nameof(HasQuote));
            OnPropertyChanged(nameof(IllustrationKey));
        }

        private void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
