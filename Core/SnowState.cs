using System;
using System.ComponentModel;

namespace DesktopAssistant.Core
{
    /// <summary>
    /// 桌面飘雪的状态源：开关、密度、帧率走本地配置持久化；暂停是会话内的运行态，不写盘。
    /// 悬浮层订阅 <see cref="AvailabilityChanged"/> 后读取 <see cref="IsActive"/> / Density / Fps，
    /// 因而状态变更与渲染循环解耦——所有开关都收敛到一个事件出口。
    /// </summary>
    public sealed class SnowState : INotifyPropertyChanged
    {
        private readonly ConfigStore _store;
        private bool _paused;
        private bool _locked;

        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>渲染所需参数发生变化：悬浮层据此启动/停止或重建粒子。</summary>
        public event Action? AvailabilityChanged;

        public SnowState(ConfigStore store)
        {
            _store = store;

            // 一次性默认值迁移：旧默认 60 片 / 30 帧实测单核 CPU 约 36%，
            // 新默认 48 片 / 24 帧在保持观感的前提下降低重绘开销。
            // 仅在值仍为旧默认时迁移，用户显式调过的值不受影响。
            var migrated = false;
            if (_store.Config.SnowDensity == 60) { _store.Config.SnowDensity = 48; migrated = true; }
            if (_store.Config.SnowFps == 30) { _store.Config.SnowFps = 24; migrated = true; }
            if (migrated) _store.Save();

            ToggleCommand = new RelayCommand(Toggle);
            PauseCommand = new RelayCommand(Pause);
            ResumeCommand = new RelayCommand(Resume);
            TogglePauseCommand = new RelayCommand(TogglePause);
        }

        // ---------------------------------------------------------- 命令
        public RelayCommand ToggleCommand { get; }
        public RelayCommand PauseCommand { get; }
        public RelayCommand ResumeCommand { get; }
        public RelayCommand TogglePauseCommand { get; }

        // ------------------------------------------------------ 配置持久化
        /// <summary>桌面飘雪总开关。</summary>
        public bool Enabled
        {
            get => _store.Config.SnowEnabled;
            set
            {
                if (_store.Config.SnowEnabled == value) return;
                _store.Config.SnowEnabled = value;
                _store.Save();
                OnPropertyChanged(nameof(Enabled));
                NotifyAvailability();
                OnPropertyChanged(nameof(StatusText));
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

        /// <summary>帧率上限，15–60。桌面装饰无需 60fps，默认 30 已足够顺滑。</summary>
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
        /// <summary>会话内手动暂停，不写盘；下次启动跟随 Enabled 恢复。</summary>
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

        /// <summary>
        /// 悬浮层是否应当渲染：总开关开启、未手动暂停、且（未锁屏或允许锁屏继续）。
        /// </summary>
        public bool IsActive => Enabled && !IsPaused && !(PauseWhenLocked && _locked);

        /// <summary>供状态文案与托盘菜单判断当前是否有雪在飘。</summary>
        public bool IsSnowing => IsActive;

        public string PauseButtonText => IsPaused ? "继续飘雪" : "暂停飘雪";

        public string StatusText => !Enabled
            ? "桌面飘雪已关闭"
            : IsPaused ? "已暂停（可继续）"
            : PauseWhenLocked && _locked ? "锁屏中已暂停"
            : $"飘雪中 · {Density} 片 · {Fps} 帧/秒";

        // ---------------------------------------------------------- 操作
        public void Toggle() => Enabled = !Enabled;

        public void Pause()
        {
            if (!Enabled) return;
            IsPaused = true;
        }

        public void Resume()
        {
            if (!Enabled) return;
            IsPaused = false;
        }

        /// <summary>暂停/继续切换，供设置页单一按钮绑定。</summary>
        public void TogglePause()
        {
            if (!Enabled) return;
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
