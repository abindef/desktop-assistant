using System;
using System.ComponentModel;
using System.Windows.Forms;

namespace DesktopAssistant.Services
{
    /// <summary>系统托盘图标与快捷菜单。</summary>
    public sealed class TrayService : IDisposable
    {
        private readonly NotifyIcon _icon;
        private readonly ToolStripMenuItem _runItem;
        private readonly ToolStripMenuItem _breakItem;
        private readonly Core.AppState _state;
        private readonly PropertyChangedEventHandler _handler;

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
            menu.Items.Add(new ToolStripMenuItem("退出", null, (_, _) => ExitRequested?.Invoke()));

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
            state.PropertyChanged += _handler;
            _runItem.Text = state.IsRunning ? "暂停计时" : "继续计时";
        }

        public void ShowBalloon(string title, string text, int timeoutMs = 4000)
        {
            try
            {
                _icon.BalloonTipTitle = title;
                _icon.BalloonTipText = text;
                _icon.ShowBalloonTip(timeoutMs);
            }
            catch
            {
                // 通知不可用时忽略
            }
        }

        public void Dispose()
        {
            _state.PropertyChanged -= _handler;
            _icon.Visible = false;
            _icon.Dispose();
        }
    }
}
