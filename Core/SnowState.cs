using System;
using System.ComponentModel;

namespace DesktopAssistant.Core
{
    /// <summary>
    /// 桌面飘雪的状态源：显示时机（三态）、粒子/帧率走本地配置持久化；
    /// 暂停是会话内的运行态，不写盘。悬浮层订阅 <see cref="AvailabilityChanged"/>
    /// 后读取 <see cref="IsActive"/> / Density / Fps，状态变更与渲染循环解耦。
    /// </summary>
    public sealed class SnowState : INotifyPropertyChanged
    {
        /// <summary>显示时机取值；字符串与 config.json 一致，避免枚举序列化兼容负担。</summary>
        public const string ModeBreak = "break";
        public const string ModeAlways = "always";
        public const string ModeOff = "off";

        private readonly ConfigStore _store;
        private string _mode = ModeBreak;
        private bool _paused;
        private bool _locked;
        private bool _isBreak;

        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>渲染所需参数发生变化：悬浮层据此显示/隐藏、启动/停止或重建粒子。</summary>
        public event Action? AvailabilityChanged;

        public SnowState(ConfigStore store)
        {
            _store = store;

            // 默认值传播：字段缺失或非法值一律回退到「休息时」并写回配置，
            // 保证未设置时默认自动生效，且用户下次打开看到的是明确的取值。
            var stored = Normalize(_store.Config.SnowMode);
            if (!string.Equals(stored, _store.Config.SnowMode, StringComparison.Ordinal))
            {
                _store.Config.SnowMode = stored;
                _store.Save();
            }
            _mode = stored;

            // 旧默认 60 片 / 30 帧实测单核 CPU 约 36%，一次性迁移到 48 / 24。
            var migrated = false;
            if (_store.Config.SnowDensity == 60) { _store.Config.SnowDensity = 48; migrated = true; }
            if (_store.Config.SnowFps == 30) { _store.Config.SnowFps = 24; migrated = true; }
            if (migrated) _store.Save();

            ToggleCommand = new RelayCommand(Toggle);
            PauseCommand = new RelayCommand(Pause);
            ResumeCommand = new RelayCommand(Resume);
            TogglePauseCommand = new RelayCommand(TogglePause);
        }

        /// <summary>把任意输入归一化为三态之一；null、空串、非法值均回退到「休息时」。</summary>
        private static string Normalize(string? raw) => raw switch
        {
            ModeAlways => ModeAlways,
            ModeOff => ModeOff,
            _ => ModeBreak
        };

        // ---------------------------------------------------------- 命令
        public RelayCommand ToggleCommand { get; }
        public RelayCommand PauseCommand { get; }
        public RelayCommand ResumeCommand { get; }
        public RelayCommand TogglePauseCommand { get; }

        // ------------------------------------------------------ 配置持久化
        /// <summary>
        /// 显示时机：break=仅休息阶段；always=所有时间；off=完全关闭。
        /// 读取的是归一化后的当前值，写入时同步落盘并通知悬浮层。
        /// </summary>
        public string Mode => _mode;

        public bool IsModeBreak
        {
            get => _mode == ModeBreak;
            set { if (value) SetMode(ModeBreak); }
        }

        public bool IsModeAlways
        {
            get => _mode == ModeAlways;
            set { if (value) SetMode(ModeAlways); }
        }

        public bool IsModeOff
        {
            get => _mode == ModeOff;
            set { if (value) SetMode(ModeOff); }
        }

        /// <summary>切换显示时机；同组 RadioButton 只对被选中项写入 true。</summary>
        public void SetMode(string raw)
        {
            var v = Normalize(raw);
            if (_mode == v) return;
            AppLog.Info("Snow", "显示模式切换", $"from={_mode} to={v}");
            _mode = v;
            _store.Config.SnowMode = v;
            _store.Save();

            OnPropertyChanged(nameof(Mode));
            OnPropertyChanged(nameof(IsModeBreak));
            OnPropertyChanged(nameof(IsModeAlways));
            OnPropertyChanged(nameof(IsModeOff));
            OnPropertyChanged(nameof(Enabled));
            OnPropertyChanged(nameof(StatusText));
            NotifyAvailability();
        }

        /// <summary>兼容旧绑定：非「关闭」即为开启；写入 true 时从「关闭」回到「所有时间」。</summary>
        public bool Enabled
        {
            get => _mode != ModeOff;
            set
            {
                if (value)
                {
                    if (_mode == ModeOff) SetMode(ModeAlways);
                }
                else SetMode(ModeOff);
            }
        }

        /// <summary>雪花粒子数量，20–200。过小没有层次，过大拖慢低配机器。</summary>
        public int Density
        {
            get => _store.Config.SnowDensity;
            set
            {
                var v = Math.Clamp(value, 20, 200);
                if (_store.Config.SnowDensity == v) return;
                _store.Config.SnowDensity = v;
                _store.Save();
                OnPropertyChanged(nameof(Density));
                AvailabilityChanged?.Invoke();   // 需要重建粒子集合
            }
        }

        /// <summary>帧率上限，15–60。桌面装饰无需 60fps，默认 24 已足够顺滑。</summary>
        public int Fps
        {
            get => _store.Config.SnowFps;
            set
            {
                var v = Math.Clamp(value, 15, 60);
                if (_store.Config.SnowFps == v) return;
                _store.Config.SnowFps = v;
                _store.Save();
                OnPropertyChanged(nameof(Fps));
                AvailabilityChanged?.Invoke();   // 渲染节流间隔随之更新
            }
        }

        /// <summary>锁屏时暂停，避免安全桌面上空耗 CPU。</summary>
        public bool PauseWhenLocked
        {
            get => _store.Config.SnowPauseWhenLocked;
            set
            {
                if (_store.Config.SnowPauseWhenLocked == value) return;
                _store.Config.SnowPauseWhenLocked = value;
                _store.Save();
                OnPropertyChanged(nameof(PauseWhenLocked));
                AvailabilityChanged?.Invoke();
            }
        }

        // ---------------------------------------------------------- 运行态
        /// <summary>会话内手动暂停，不写盘；下次启动跟随 Mode 恢复。</summary>
        public bool IsPaused
        {
            get => _paused;
            private set
            {
                if (_paused == value) return;
                _paused = value;
                OnPropertyChanged(nameof(IsPaused));
                NotifyAvailability();
                OnPropertyChanged(nameof(StatusText));
            }
        }

        /// <summary>由 AppState 心跳同步的休息态，决定「休息时」模式是否渲染。</summary>
        public bool IsBreak
        {
            get => _isBreak;
            private set
            {
                if (_isBreak == value) return;
                _isBreak = value;
                NotifyAvailability();
                OnPropertyChanged(nameof(StatusText));
            }
        }

        /// <summary>
        /// 悬浮层是否应当渲染：非关闭；「休息时」要求当前处于休息阶段；
        /// 未手动暂停；且（未锁屏或允许锁屏继续）。
        /// </summary>
        public bool IsActive => _mode != ModeOff
                                && (_mode == ModeAlways || _isBreak)
                                && !_paused
                                && !(PauseWhenLocked && _locked);

        /// <summary>供状态文案与托盘菜单判断当前是否有雪在飘。</summary>
        public bool IsSnowing => IsActive;

        public string PauseButtonText => IsPaused ? "继续飘雪" : "暂停飘雪";

        public string StatusText => _mode switch
        {
            ModeOff => "已关闭，不占用资源",
            ModeAlways when IsPaused => "所有时间 · 已暂停",
            ModeAlways when PauseWhenLocked && _locked => "所有时间 · 锁屏中已暂停",
            ModeAlways => $"所有时间 · {Density} 片 · {Fps} 帧/秒",
            _ when !_isBreak => "休息时 · 专注阶段不渲染",
            _ when IsPaused => "休息时 · 已暂停",
            _ => $"休息时 · {Density} 片 · {Fps} 帧/秒"
        };

        // ---------------------------------------------------------- 操作
        public void Toggle() => Enabled = !Enabled;

        public void Pause()
        {
            if (_mode == ModeOff) return;
            IsPaused = true;
        }

        public void Resume()
        {
            if (_mode == ModeOff) return;
            IsPaused = false;
        }

        /// <summary>暂停/继续切换，供设置页单一按钮绑定。</summary>
        public void TogglePause()
        {
            if (_mode == ModeOff) return;
            IsPaused = !IsPaused;
        }

        /// <summary>由 AppState 转发锁屏状态，影响 IsActive。</summary>
        public void SetLocked(bool locked)
        {
            if (_locked == locked) return;
            _locked = locked;
            AvailabilityChanged?.Invoke();
            OnPropertyChanged(nameof(StatusText));
        }

        /// <summary>由 AppState 心跳转发休息态，驱动「休息时」模式的显示与隐藏。</summary>
        public void SetBreak(bool isBreak) => IsBreak = isBreak;

        private void NotifyAvailability()
        {
            OnPropertyChanged(nameof(IsActive));
            OnPropertyChanged(nameof(IsSnowing));
            OnPropertyChanged(nameof(PauseButtonText));
            AvailabilityChanged?.Invoke();
        }

        private void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
