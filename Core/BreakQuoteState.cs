using System;
using System.ComponentModel;

namespace DesktopAssistant.Core
{
    /// <summary>
    /// 休息页金句 + 插画：金句从 476 条库随机取，插画从 6 幅库随机取，同步展示。
    /// 规格：
    /// - 每次进入休息各取一句 + 一幅，金句避开壁纸当日句；
    /// - 点「换一句」两者一起换，金句避开当前句与当日句，插画避开当前幅；
    /// - 退出休息清空，下次进入重新起一轮；
    /// - 均以「日期 + 轮次」派生种子，可复现，不联网。
    /// </summary>
    public sealed class BreakQuoteState : INotifyPropertyChanged
    {
        private readonly RelayCommand _nextCommand;
        private bool _isBreak;
        private int _round;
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

        private void Start()
        {
            _round = 0;
            Pick();
        }

        /// <summary>换一句：轮次 +1，重新派生，跳过当前句与壁纸当日句。</summary>
        private void Next()
        {
            if (!_isBreak) return;
            _round++;
            Pick();
        }

        private void Pick()
        {
            var today = DateTime.Today;
            var dailyQuote = LittlePrinceCalendar.QuoteFor(today);
            _current = QuoteLibrary.RandomFor(today, _round, dailyQuote, _current);

            // 与金句同源派生插画，避开当前幅，换句时同步换图
            var day = (today.Date - new DateTime(2027, 1, 1)).Days;
            _illustrationIndex = IllustrationPicker.ForRound(day, _round, _illustrationIndex);

            OnPropertyChanged(nameof(Quote));
            OnPropertyChanged(nameof(HasQuote));
            OnPropertyChanged(nameof(IllustrationKey));
        }

        private void Clear()
        {
            _current = null;
            _round = 0;
            _illustrationIndex = -1;
            OnPropertyChanged(nameof(Quote));
            OnPropertyChanged(nameof(HasQuote));
            OnPropertyChanged(nameof(IllustrationKey));
        }

        private void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
