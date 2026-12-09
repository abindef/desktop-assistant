using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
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
            public double Radius;     // 六角雪花的半径，按档位取值
            public double Speed;      // 下落速度 px/s，随半径增大
            public double SwayAmp;    // 横向摆幅
            public double SwayFreq;   // 摆动角频率
            public double Phase;      // 摆动相位
            public int Bucket;        // 景深档位：决定透明度、线宽与雪花大小
            public TranslateTransform Transform = new(); // 每片独立，避免共享变换在渲染时串位
        }

        // 4 档景深：小雪花多、大雪花少，兼顾层次与绘制成本
        private const int TierCount = 4;
        // 半径放大到 3–9px：原先 2–4.7px 太小，六角枝晶糊成小星号，看不出雪花形态。
        // 放大后主臂与侧枝才有足够像素呈现，视觉上接近 ❄️ 的星状结晶。
        private static readonly double[] TierRadii = { 3.0, 4.6, 6.6, 9.2 };
        private static readonly byte[] TierAlphas = { 70, 120, 175, 225 };
        private static readonly double[] TierThickness = { 0.85, 1.0, 1.15, 1.35 };
        // 经典星状雪晶：每条主臂带两对 60° 侧枝，位置/长度按半径比例缩放。
        // 最小档只画主臂（像素不足画侧枝反而糊成一团），最大档加次级枝与臂尖分叉。
        private static readonly double[] BranchAt = { 0.34, 0.60 };
        private const double BranchLengthFactor = 0.27;
        private const double BranchAngle = Math.PI / 3.0;

        // 冻结的笔刷与几何体：每帧只做 DrawGeometry，不重复构造路径
        private static readonly Pen[] SnowPens = BuildPens();
        private static readonly StreamGeometry[] FlakeGeometries = BuildGeometries();

        private static Pen[] BuildPens()
        {
            var arr = new Pen[TierCount];
            for (var i = 0; i < TierCount; i++)
            {
                var brush = new SolidColorBrush(Color.FromArgb(TierAlphas[i], 255, 255, 255));
                brush.Freeze();
                var pen = new Pen(brush, TierThickness[i])
                {
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round,
                    LineJoin = PenLineJoin.Round
                };
                pen.Freeze();
                arr[i] = pen;
            }
            return arr;
        }

        /// <summary>
        /// 经典星状雪晶（stellar dendrite）：6 条主臂呈 60° 对称，每条主臂在 0.34/0.60
        /// 半径处各带一对 60° 侧枝，形似 ❄️。最大档再叠加侧枝上的次级小枝与臂尖 Y 分叉，
        /// 让大雪花有蕨叶状细节。全部按半径比例缩放，一次构造、全局冻结复用。
        /// </summary>
        private static StreamGeometry[] BuildGeometries()
        {
            var arr = new StreamGeometry[TierCount];
            for (var tier = 0; tier < TierCount; tier++)
            {
                var r = TierRadii[tier];
                var branchLen = r * BranchLengthFactor;
                var geometry = new StreamGeometry();
                using (var ctx = geometry.Open())
                {
                    for (var arm = 0; arm < 6; arm++)
                    {
                        var a = arm * Math.PI / 3.0;
                        var dx = Math.Cos(a);
                        var dy = Math.Sin(a);

                        // 主臂：从中心到尖端
                        ctx.BeginFigure(new Point(0, 0), false, false);
                        ctx.LineTo(new Point(dx * r, dy * r), true, false);

                        // 最小档像素不足，画侧枝反而糊成一团，只保留主臂
                        if (tier == 0) continue;

                        // 每臂两对 60° 侧枝
                        foreach (var t in BranchAt)
                        {
                            var bx = dx * r * t;
                            var by = dy * r * t;
                            for (var side = -1; side <= 1; side += 2)
                            {
                                var ba = a + side * BranchAngle;
                                var mx = bx + Math.Cos(ba) * branchLen;
                                var my = by + Math.Sin(ba) * branchLen;
                                ctx.BeginFigure(new Point(bx, by), false, false);
                                ctx.LineTo(new Point(mx, my), true, false);

                                // 最大档：侧枝末端再生一对次级小枝，形成蕨叶质感
                                if (tier == TierCount - 1)
                                {
                                    var subLen = branchLen * 0.5;
                                    var sa1 = ba - BranchAngle * 0.6;
                                    var sa2 = ba + BranchAngle * 0.6;
                                    ctx.BeginFigure(new Point(mx, my), false, false);
                                    ctx.LineTo(new Point(mx + Math.Cos(sa1) * subLen,
                                                         my + Math.Sin(sa1) * subLen), true, false);
                                    ctx.BeginFigure(new Point(mx, my), false, false);
                                    ctx.LineTo(new Point(mx + Math.Cos(sa2) * subLen,
                                                         my + Math.Sin(sa2) * subLen), true, false);
                                }
                            }
                        }

                        // 最大档：臂尖 Y 形分叉
                        if (tier == TierCount - 1)
                        {
                            var ex = dx * r;
                            var ey = dy * r;
                            var tipLen = r * 0.20;
                            for (var side = -1; side <= 1; side += 2)
                            {
                                var ta = a + side * BranchAngle * 0.7;
                                ctx.BeginFigure(new Point(ex, ey), false, false);
                                ctx.LineTo(new Point(ex + Math.Cos(ta) * tipLen,
                                                     ey + Math.Sin(ta) * tipLen), true, false);
                            }
                        }
                    }
                }
                geometry.Freeze();
                arr[tier] = geometry;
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

        /// <summary>
        /// 按目标帧率推进一次物理：垂直匀速 + 水平正弦摆动，越界后从顶部重生。
        /// 水平越界检查前置到物理步，绘制循环只负责画，减少每帧分支。
        /// </summary>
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
                    f.X = fresh.X;
                    f.Transform = fresh.Transform;
                    continue;
                }

                // 窗口尺寸变化后把水平中心拉回可视区，避免雪花短暂不可见
                if (f.BaseX < 0 || f.BaseX > width)
                    f.BaseX = _random.NextDouble() * width;

                f.Transform.X = f.X;
                f.Transform.Y = f.Y;
            }
        }

        private Flake NewFlake(double width, double height, bool spawnAnywhere)
        {
            // 平方分布让小雪花占多数，保留近大远小的层次
            var u = _random.NextDouble();
            var bucket = Math.Clamp((int)(u * u * TierCount), 0, TierCount - 1);
            var radius = TierRadii[bucket];
            var baseX = _random.NextDouble() * width;
            var y = spawnAnywhere ? _random.NextDouble() * height : -radius * 2;
            return new Flake
            {
                BaseX = baseX,
                X = baseX,
                Y = y,
                Radius = radius,
                Speed = 16 + radius * 11 + _random.NextDouble() * 12,   // 约 38–80 px/s
                SwayAmp = 6 + _random.NextDouble() * 22,                // 6–28 px
                SwayFreq = 0.4 + _random.NextDouble() * 0.9,            // 0.4–1.3 rad/s
                Phase = _random.NextDouble() * Math.PI * 2,
                Bucket = bucket,
                Transform = new TranslateTransform(baseX, y)
            };
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            if (ActualWidth <= 0 || ActualHeight <= 0) return;

            foreach (var f in _flakes)
            {
                dc.PushTransform(f.Transform);
                dc.DrawGeometry(null, SnowPens[f.Bucket], FlakeGeometries[f.Bucket]);
                dc.Pop();
            }
        }
    }

    /// <summary>
    /// 桌面飘雪悬浮层：覆盖虚拟桌面的透明窗，鼠标穿透、不抢焦点、不进任务栏。
    /// 层级为非置顶——位于壁纸与桌面图标之上、普通应用窗口之下，
    /// 因此只在"看见桌面"时飘雪，打开应用后被自然遮住，不干扰工作。
    /// 优化：被最大化应用窗口完全遮挡时停止渲染循环，回到桌面再恢复。
    /// </summary>
    public partial class SnowWindow : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        private readonly SnowState _state;
        private readonly bool _forceRender;          // 开发测量用：忽略遮挡暂停
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly DispatcherTimer _renderTimer = new(DispatcherPriority.Render);
        private readonly DispatcherTimer _watchTimer = new(DispatcherPriority.ApplicationIdle)
        {
            Interval = TimeSpan.FromSeconds(1)
        };

        private bool _animating;
        private bool _occluded;
        private bool _allowClose;
        private double _lastFrame;
        private double _width;
        private double _height;
        private int _builtCount = -1;
        private double _builtWidth = -1;
        private double _builtHeight = -1;

        public SnowWindow(SnowState state, bool forceRender = false)
        {
            _state = state;
            _forceRender = forceRender;
            InitializeComponent();

            _renderTimer.Tick += OnRenderTick;
            _watchTimer.Tick += OnWatchTick;
            Closing += (_, e) => e.Cancel = !_allowClose;
            _state.AvailabilityChanged += ApplyState;
            SourceInitialized += OnSourceInitialized;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
        private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
        private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder className, int maxCount);

        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);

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
            catch (Exception ex)
            {
                // 样式设置失败不影响绘制，最坏情况是可点击但不响应（窗口无内容交互）
                AppLog.Warn("Snow", "悬浮窗扩展样式设置失败", "impact=window-flags", ex);
            }
        }

        /// <summary>
        /// 桌面是否可见：前台是桌面类、或窗口未最大化、或最大化窗口未覆盖整个虚拟桌面时，
        /// 雪花至少部分可见，应继续渲染。多显示器下单一最大化窗口通常不覆盖全部屏幕。
        /// </summary>
        private bool IsDesktopVisible()
        {
            if (_forceRender) return true;
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return true;

            var sb = new StringBuilder(64);
            GetClassName(fg, sb, sb.Capacity);
            var cls = sb.ToString();
            if (cls is "Progman" or "WorkerW" or "SHELLDLL_DefView") return true;
            if (!IsZoomed(fg)) return true;

            if (!GetWindowRect(fg, out var r)) return true;
            var w = r.Right - r.Left;
            var h = r.Bottom - r.Top;
            return !(w >= _width * 0.95 && h >= _height * 0.95);
        }

        /// <summary>启动时按配置应用一次初始状态。</summary>
        public void ApplyInitial() => ApplyState();

        /// <summary>
        /// 状态变化时重算。三态语义：
        /// off 完全隐藏；break 在工作阶段也隐藏（开销归零），仅休息时置顶显示于遮罩之上；
        /// always 保持非置顶桌面层行为。
        /// </summary>
        private void ApplyState()
        {
            // 「休息时」模式在工作阶段直接隐藏，不渲染也不占分层窗位图
            if (_state.Mode == Core.SnowState.ModeOff
                || (_state.Mode == Core.SnowState.ModeBreak && !_state.IsBreak))
            {
                StopAnimation();
                _watchTimer.Stop();
                if (IsVisible) Hide();
                return;
            }

            AppLog.Debug("Snow", "ApplyState 开始", $"mode={_state.Mode} isBreak={_state.IsBreak} active={_state.IsActive}");
            CoverVirtualScreen();
            RebuildIfNeeded();

            // 休息遮罩是 Topmost；「休息时」模式的浮层必须同处置顶，否则会被遮罩盖住
            Topmost = _state.Mode == Core.SnowState.ModeBreak;
            AppLog.Debug("Snow", "Topmost 已设置", $"topmost={Topmost}");

            if (!IsVisible) Show();
            AppLog.Debug("Snow", "窗口已显示", $"visible={IsVisible}");

            // 遮挡暂停只适用于「所有时间」：休息时桌面本就被遮罩覆盖，不能据此停渲染
            _occluded = _state.Mode == Core.SnowState.ModeAlways && !IsDesktopVisible();
            _watchTimer.Start();
            if (_state.IsActive && !_occluded) StartAnimation();
            else
            {
                StopAnimation();                 // 暂停/锁屏/遮挡：定格最后一帧
                Canvas.InvalidateVisual();
            }
        }

        private void OnWatchTick(object? sender, EventArgs e)
        {
            if (_state.Mode == Core.SnowState.ModeOff
                || (_state.Mode == Core.SnowState.ModeBreak && !_state.IsBreak))
            {
                StopAnimation();
                _watchTimer.Stop();
                if (IsVisible) Hide();
                return;
            }

            var occluded = _state.Mode == Core.SnowState.ModeAlways && !IsDesktopVisible();
            if (occluded == _occluded) return;
            _occluded = occluded;

            if (occluded) StopAnimation();
            else if (_state.IsActive) StartAnimation();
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
            _renderTimer.Interval = TimeSpan.FromMilliseconds(1000.0 / Math.Clamp(_state.Fps, 15, 60));
            _renderTimer.Start();
            AppLog.Debug("Snow", "渲染开始", $"mode={_state.Mode} density={_state.Density} fps={_state.Fps}");
        }

        private void StopAnimation()
        {
            if (!_animating) return;
            _animating = false;
            _renderTimer.Stop();
            AppLog.Debug("Snow", "渲染停止", $"flakes={_builtCount}");
        }

        /// <summary>
        /// 由 DispatcherTimer 按目标帧率驱动，取代 CompositionTarget.Rendering：
        /// 后者在显示器刷新率下每帧回调（60/120/144Hz），即使节流跳过绘制也产生空回调。
        /// dt 上限 0.1 秒，避免窗口最小化/系统卡顿后雪花瞬间"瞬移"到底部。
        /// </summary>
        private void OnRenderTick(object? sender, EventArgs e)
        {
            var now = _clock.Elapsed.TotalMilliseconds;
            var dt = Math.Min((now - _lastFrame) / 1000.0, 0.1);
            _lastFrame = now;

            Canvas.Step(dt, _width, _height);
            Canvas.InvalidateVisual();
        }

        /// <summary>程序退出时强制关闭，绕过 Closing 取消。</summary>
        public void ForceClose()
        {
            StopAnimation();
            _watchTimer.Stop();
            _state.AvailabilityChanged -= ApplyState;
            _allowClose = true;
            if (IsVisible) Close();
        }
    }
}
