using System;
using System.ComponentModel;
using System.Windows.Forms;
using DesktopAssistant.Core;

namespace DesktopAssistant.Services
{
    /// <summary>系统托盘图标与快捷菜单。</summary>
    public sealed class TrayService : IDisposable
    {
        private readonly NotifyIcon _icon;
        private readonly ToolStripMenuItem _runItem;
        private readonly ToolStripMenuItem _breakItem;
        private readonly ToolStripMenuItem _snowToggleItem;
        private readonly ToolStripMenuItem _snowPauseItem;
        private readonly Core.AppState _state;
        private readonly PropertyChangedEventHandler _handler;
        private readonly PropertyChangedEventHandler _snowHandler;

        public event Action? ShowRequested;
        public event Action? ExitRequested;

        public TrayService(Core.AppState state)
        {
            _state = state;

            var menu = new ContextMenuStrip { ShowImageMargin = false };
            menu.Items.Add(new ToolStripMenuItem("打开主界面", null, (_, _) => ShowRequested?.Invoke()));
            menu.Items.Add(new ToolStripSeparator());

            _runItem = new ToolStripMenuItem("暂停计时", null, (_, _) => _state.ToggleRun());
            _breakItem = new ToolStripMenuItem("立马休息一下", null, (_, _) => _state.ToggleModeCommand.Execute(null));
            menu.Items.Add(_runItem);
            menu.Items.Add(_breakItem);

            menu.Items.Add(new ToolStripSeparator());
            // 单击循环切换三种显示时机：休息时 → 所有时间 → 关闭 → 休息时
            _snowToggleItem = new ToolStripMenuItem("飘雪：休息时", null, (_, _) =>
            {
                var snow = _state.Snow;
                snow.SetMode(snow.Mode switch
                {
                    Core.SnowState.ModeBreak => Core.SnowState.ModeAlways,
                    Core.SnowState.ModeAlways => Core.SnowState.ModeOff,
                    _ => Core.SnowState.ModeBreak
                });
            });
            _snowPauseItem = new ToolStripMenuItem("暂停飘雪", null, (_, _) =>
            {
                if (_state.Snow.IsPaused) _state.Snow.Resume();
                else _state.Snow.Pause();
            });
            menu.Items.Add(_snowToggleItem);
            menu.Items.Add(_snowPauseItem);

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("退出", null, (_, _) =>
            {
                AppLog.Info("Tray", "托盘菜单触发退出");
                ExitRequested?.Invoke();
            }));

            _icon = new NotifyIcon
            {
                Icon = IconFactory.AppIcon,
                Text = "桌面助手",
                Visible = true,
                ContextMenuStrip = menu
            };
            _icon.DoubleClick += (_, _) => ShowRequested?.Invoke();
            _icon.BalloonTipClicked += (_, _) => ShowRequested?.Invoke();

            _handler = (_, e) =>
            {
                if (e.PropertyName == nameof(Core.AppState.IsRunning))
                    _runItem.Text = _state.IsRunning ? "暂停计时" : "继续计时";
                else if (e.PropertyName is nameof(Core.AppState.IsBreak) or nameof(Core.AppState.IsDeferring))
                    _breakItem.Text = _state.IsBreak ? "结束休息"
                        : _state.IsDeferring ? "现在休息（已延后）"
                        : "立马休息一下";
            };

            // 托盘的两项飘雪菜单直接订阅 SnowState，避免与计时状态混在一起
            PropertyChangedEventHandler snowHandler = (_, e) =>
            {
                if (e.PropertyName is nameof(Core.SnowState.Mode) or nameof(Core.SnowState.IsActive)
                    or nameof(Core.SnowState.IsPaused))
                    RefreshSnowMenu();
            };
            state.Snow.PropertyChanged += snowHandler;
            _snowHandler = snowHandler;

            state.PropertyChanged += _handler;
            _runItem.Text = state.IsRunning ? "暂停计时" : "继续计时";
            RefreshSnowMenu();
        }

        /// <summary>飘雪菜单显示当前显示时机；关闭时暂停项禁用。</summary>
        private void RefreshSnowMenu()
        {
            var snow = _state.Snow;
            _snowToggleItem.Text = snow.Mode switch
            {
                Core.SnowState.ModeAlways => "飘雪：所有时间",
                Core.SnowState.ModeOff => "飘雪：关闭",
                _ => "飘雪：休息时"
            };
            _snowPauseItem.Text = snow.PauseButtonText;
            _snowPauseItem.Enabled = snow.Enabled;
        }

        public void ShowBalloon(string title, string text, int timeoutMs = 4000)
        {
            try
            {
                _icon.BalloonTipTitle = title;
                _icon.BalloonTipText = text;
                _icon.ShowBalloonTip(timeoutMs);
            }
            catch (Exception ex)
            {
                // 通知不可用时忽略
                AppLog.Debug("Tray", "气泡通知失败", $"title={title}", ex);
            }
        }

        public void Dispose()
        {
            _state.PropertyChanged -= _handler;
            _state.Snow.PropertyChanged -= _snowHandler;
            _icon.Visible = false;
            _icon.Dispose();
        }
    }
}
