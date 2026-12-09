using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using DesktopAssistant.Core;

namespace DesktopAssistant.Windows
{
    /// <summary>
    /// 雪花粒子画布：单个 FrameworkElement 用 DrawingContext 批量绘制，
    /// 不生成数百个 UIElement，布局与命中测试开销为零。
    /// 位置更新与绘制解耦，由宿主窗口按目标帧率驱动。
    /// </summary>
    public sealed class SnowCanvas : FrameworkElement
    {
        private sealed class Flake
        {
            public double BaseX;      // 摆动的水平中心
            public double X;          // 当前水平位置
            public double Y;          // 当前垂直位置
            public double Radius;     // 半径 1.1–3.7
            public double Speed;      // 下落速度 px/s，随半径增大
            public double SwayAmp;    // 横向摆幅
            public double SwayFreq;   // 摆动角频率
            public double Phase;      // 摆动相位
            public int Bucket;        // 透明度分档
        }

        // 冻结的半透明白色笔刷分档，避免每帧为每片雪花分配对象
        private static readonly SolidColorBrush[] SnowBrushes = BuildBrushes();

        private static SolidColorBrush[] BuildBrushes()
        {
            byte[] alphas = { 58, 88, 118, 150, 182, 214 };
            var arr = new SolidColorBrush[alphas.Length];
            for (var i = 0; i < alphas.Length; i++)
            {
                var b = new SolidColorBrush(Color.FromArgb(alphas[i], 255, 255, 255));
                b.Freeze();
                arr[i] = b;
            }
            return arr;
        }

        private readonly List<Flake> _flakes = new();
        private readonly Random _random = new();

        internal int Count => _flakes.Count;

        /// <summary>按数量与可视区域重建粒子；首次分布铺满全屏，避免"从顶部一起落下"。</summary>
        internal void Rebuild(int count, double width, double height)
        {
            _flakes.Clear();
            if (width <= 0 || height <= 0) return;

            for (var i = 0; i < count; i++)
                _flakes.Add(NewFlake(width, height, spawnAnywhere: true));
        }

        /// <summary>按目标帧率推进一次物理：垂直匀速 + 水平正弦摆动，越界后从顶部重生。</summary>
        internal void Step(double dt, double width, double height)
        {
            if (width <= 0 || height <= 0) return;
            foreach (var f in _flakes)
            {
                f.Phase += f.SwayFreq * dt;
                f.Y += f.Speed * dt;
                f.X = f.BaseX + Math.Sin(f.Phase) * f.SwayAmp;

                if (f.Y - f.Radius > height)
                {
                    var fresh = NewFlake(width, height, spawnAnywhere: false);
                    f.BaseX = fresh.BaseX;
                    f.Y = fresh.Y;
                    f.Radius = fresh.Radius;
                    f.Speed = fresh.Speed;
                    f.SwayAmp = fresh.SwayAmp;
                    f.SwayFreq = fresh.SwayFreq;
                    f.Phase = fresh.Phase;
                    f.Bucket = fresh.Bucket;
                    f.X = f.BaseX;
                }
            }
        }

        private Flake NewFlake(double width, double height, bool spawnAnywhere)
        {
            var radius = 1.1 + _random.NextDouble() * 2.6;              // 1.1–3.7
            var baseX = _random.NextDouble() * width;
            return new Flake
            {
                BaseX = baseX,
                X = baseX,
                Y = spawnAnywhere ? _random.NextDouble() * height : -radius * 2,
                Radius = radius,
                Speed = 16 + radius * 11 + _random.NextDouble() * 12,   // 约 28–69 px/s
                SwayAmp = 6 + _random.NextDouble() * 22,                // 6–28 px
                SwayFreq = 0.4 + _random.NextDouble() * 0.9,            // 0.4–1.3 rad/s
                Phase = _random.NextDouble() * Math.PI * 2,
                Bucket = Math.Clamp((int)Math.Round((radius - 1.0) * 1.6 + _random.NextDouble() * 1.5 - 0.5), 0, 5)
            };
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            var w = ActualWidth;
            var h = ActualHeight;
            if (w <= 0 || h <= 0) return;

            // 水平越界时把雪花拉回可视区，避免窗口尺寸变化后短暂不可见
            foreach (var f in _flakes)
            {
                if (f.BaseX < 0 || f.BaseX > w) f.BaseX = _random.NextDouble() * w;
            }

            foreach (var f in _flakes)
            {
                dc.DrawEllipse(SnowBrushes[f.Bucket], null, new Point(f.X, f.Y), f.Radius, f.Radius);
            }
        }
    }

    /// <summary>
    /// 桌面飘雪悬浮层：覆盖虚拟桌面的透明窗，鼠标穿透、不抢焦点、不进任务栏。
    /// 层级为非置顶——位于壁纸与桌面图标之上、普通应用窗口之下，
    /// 因此只在"看见桌面"时飘雪，打开应用后被自然遮住，不干扰工作。
    /// </summary>
    public partial class SnowWindow : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        private readonly SnowState _state;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private bool _animating;
        private bool _allowClose;
        private double _lastFrame;
        private double _width;
        private double _height;
        private int _builtCount = -1;
        private double _builtWidth = -1;
        private double _builtHeight = -1;

        public SnowWindow(SnowState state)
        {
            _state = state;
            InitializeComponent();

            Closing += (_, e) => e.Cancel = !_allowClose;
            _state.AvailabilityChanged += ApplyState;
            SourceInitialized += OnSourceInitialized;
        }

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
        private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
        private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        private static int GetExStyle(IntPtr hwnd) => IntPtr.Size == 8
            ? GetWindowLongPtr64(hwnd, GWL_EXSTYLE).ToInt32()
            : GetWindowLong32(hwnd, GWL_EXSTYLE);

        private static void SetExStyle(IntPtr hwnd, int value)
        {
            if (IntPtr.Size == 8) SetWindowLongPtr64(hwnd, GWL_EXSTYLE, new IntPtr(value));
            else SetWindowLong32(hwnd, GWL_EXSTYLE, value);
        }

        private void OnSourceInitialized(object? sender, EventArgs e)
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                var ex = GetExStyle(hwnd);
                ex |= WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                SetExStyle(hwnd, ex);
            }
            catch
            {
                // 样式设置失败不影响绘制，最坏情况是可点击但不响应（窗口无内容交互）
            }
        }

        /// <summary>启动时按配置应用一次初始状态。</summary>
        public void ApplyInitial() => ApplyState();

        /// <summary>状态变化时重算：关闭则隐藏，开启则显示并按运行态决定动画或定格。</summary>
        private void ApplyState()
        {
            if (!_state.Enabled)
            {
                StopAnimation();
                if (IsVisible) Hide();
                return;
            }

            CoverVirtualScreen();
            RebuildIfNeeded();

            if (!IsVisible) Show();
            if (_state.IsActive) StartAnimation();
            else
            {
                StopAnimation();                 // 暂停/锁屏：定格最后一帧
                Canvas.InvalidateVisual();
            }
        }

        private void CoverVirtualScreen()
        {
            Left = SystemParameters.VirtualScreenLeft;
            Top = SystemParameters.VirtualScreenTop;
            Width = _width = Math.Max(200, SystemParameters.VirtualScreenWidth);
            Height = _height = Math.Max(200, SystemParameters.VirtualScreenHeight);
        }

        private void RebuildIfNeeded()
        {
            if (_builtCount == _state.Density
                && Math.Abs(_builtWidth - _width) < 1
                && Math.Abs(_builtHeight - _height) < 1) return;

            Canvas.Rebuild(_state.Density, _width, _height);
            _builtCount = _state.Density;
            _builtWidth = _width;
            _builtHeight = _height;
            Canvas.InvalidateVisual();
        }

        private void StartAnimation()
        {
            if (_animating) return;
            _animating = true;
            _lastFrame = _clock.Elapsed.TotalMilliseconds;
            CompositionTarget.Rendering += OnRendering;
        }

        private void StopAnimation()
        {
            if (!_animating) return;
            _animating = false;
            CompositionTarget.Rendering -= OnRendering;
        }

        /// <summary>
        /// 按 Fps 节流：只有累计时间达到一帧间隔才推进物理并请求重绘。
        /// dt 上限 0.1 秒，避免窗口最小化/系统卡顿后雪花瞬间"瞬移"到底部。
        /// </summary>
        private void OnRendering(object? sender, EventArgs e)
        {
            var now = _clock.Elapsed.TotalMilliseconds;
            var interval = 1000.0 / Math.Clamp(_state.Fps, 15, 60);
            if (now - _lastFrame < interval) return;

            var dt = Math.Min((now - _lastFrame) / 1000.0, 0.1);
            _lastFrame = now;

            Canvas.Step(dt, _width, _height);
            Canvas.InvalidateVisual();
        }

        /// <summary>程序退出时强制关闭，绕过 Closing 取消。</summary>
        public void ForceClose()
        {
            StopAnimation();
            _state.AvailabilityChanged -= ApplyState;
            _allowClose = true;
            if (IsVisible) Close();
        }
    }
}
