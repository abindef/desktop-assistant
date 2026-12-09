using System;
using System.Collections.Generic;

namespace DesktopAssistant.Core
{
    public enum TimerPhase
    {
        Work,
        Break
    }

    public enum TimerEventKind
    {
        Warning,
        WorkFinished,
        BreakFinished
    }

    public readonly record struct TimerEvent(TimerEventKind Kind, double Value);

    /// <summary>
    /// 工作 / 休息两阶段状态机。与界面完全解耦：时间源可注入，便于单测。
    /// 所有判断基于绝对的截止时刻，避免逐帧累加造成的漂移。
    /// </summary>
    public sealed class TimerEngine
    {
        private readonly Func<double> _clock;
        private readonly List<TimerEvent> _events = new(4);   // 复用缓冲区，避免每次心跳分配
        private double _deadline;
        private double _remaining;
        private bool _warned;

        public TimerEngine(double workSeconds, double breakSeconds, double warnSeconds,
                           Func<double>? clock = null)
        {
            WorkSeconds = Math.Max(1, workSeconds);
            BreakSeconds = Math.Max(1, breakSeconds);
            WarnSeconds = Math.Max(0, warnSeconds);
            _clock = clock ?? (() => Environment.TickCount64 / 1000.0);
            _remaining = WorkSeconds;
            _warned = WarnSeconds <= 0;
        }

        public TimerPhase Phase { get; private set; } = TimerPhase.Work;
        public bool Running { get; private set; }
        public double WorkSeconds { get; private set; }
        public double BreakSeconds { get; private set; }
        public double WarnSeconds { get; private set; }

        public double Remaining => Running ? Math.Max(0, _deadline - _clock()) : Math.Max(0, _remaining);

        public double TotalSeconds => Phase == TimerPhase.Work ? WorkSeconds : BreakSeconds;

        public double Progress
        {
            get
            {
                var total = TotalSeconds;
                return total <= 0 ? 0 : Math.Clamp(Remaining / total, 0, 1);
            }
        }

        public void Start()
        {
            if (Running) return;
            if (_remaining <= 0) _remaining = TotalSeconds;
            _deadline = _clock() + _remaining;
            Running = true;
        }

        public void Pause()
        {
            if (!Running) return;
            _remaining = Remaining;
            Running = false;
        }

        public void Toggle()
        {
            if (Running) Pause();
            else Start();
        }

        public void Reset(bool autoStart = true)
        {
            Phase = TimerPhase.Work;
            Running = false;
            _remaining = WorkSeconds;
            _warned = WarnSeconds <= 0;
            if (autoStart) Start();
        }

        public void EnterBreak()
        {
            Enter(TimerPhase.Break, _clock());
            Running = true;
        }

        public void FinishBreak()
        {
            Enter(TimerPhase.Work, _clock());
            Running = true;
        }

        public void SetDurations(double? workSeconds = null, double? breakSeconds = null,
                                 double? warnSeconds = null)
        {
            if (workSeconds.HasValue) WorkSeconds = Math.Max(1, workSeconds.Value);
            if (breakSeconds.HasValue) BreakSeconds = Math.Max(1, breakSeconds.Value);
            if (warnSeconds.HasValue) WarnSeconds = Math.Max(0, warnSeconds.Value);

            if (Remaining > TotalSeconds)
            {
                _remaining = TotalSeconds;
                if (Running) _deadline = _clock() + _remaining;
            }

            if (Phase == TimerPhase.Break || WarnSeconds <= 0)
                _warned = true;
            else if (TotalSeconds - Remaining > WarnSeconds)
                _warned = false;
        }

        private void Enter(TimerPhase phase, double now)
        {
            Phase = phase;
            var total = TotalSeconds;
            _deadline = now + total;
            _remaining = total;
            _warned = phase == TimerPhase.Break || WarnSeconds <= 0;
        }

        /// <summary>
        /// 推进到当前时刻，返回期间发生的事件。
        /// 复用内部缓冲区（每秒调用 5 次），调用方须在下次 Advance 前消费完，不做长期持有。
        /// </summary>
        public IReadOnlyList<TimerEvent> Advance()
        {
            var now = _clock();
            var events = _events;
            events.Clear();
            if (!Running) return events;

            var guard = 0;
            while (Running && now >= _deadline && guard < 4)
            {
                guard++;
                if (Phase == TimerPhase.Work)
                {
                    events.Add(new TimerEvent(TimerEventKind.WorkFinished, 0));
                    Enter(TimerPhase.Break, now);
                }
                else
                {
                    events.Add(new TimerEvent(TimerEventKind.BreakFinished, 0));
                    Enter(TimerPhase.Work, now);
                }
            }

            if (events.Count == 0 && Phase == TimerPhase.Work && !_warned)
            {
                var rem = _deadline - now;
                if (WarnSeconds > 0 && rem > 0 && rem <= WarnSeconds)
                {
                    _warned = true;
                    events.Add(new TimerEvent(TimerEventKind.Warning, rem));
                }
            }

            return events;
        }
    }
}
