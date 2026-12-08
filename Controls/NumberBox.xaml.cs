using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DesktopAssistant.Controls
{
    /// <summary>
    /// 数字输入框：支持键盘输入、上下键与步进按钮，值始终被约束在 [Minimum, Maximum]。
    /// </summary>
    public partial class NumberBox : UserControl
    {
        private bool _syncing;

        public NumberBox()
        {
            InitializeComponent();
            Loaded += (_, _) => SyncText();
        }

        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
            nameof(Value), typeof(int), typeof(NumberBox),
            new FrameworkPropertyMetadata(0,
                FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                OnValueChanged));

        public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
            nameof(Minimum), typeof(int), typeof(NumberBox), new PropertyMetadata(0));

        public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
            nameof(Maximum), typeof(int), typeof(NumberBox), new PropertyMetadata(999));

        public static readonly DependencyProperty StepProperty = DependencyProperty.Register(
            nameof(Step), typeof(int), typeof(NumberBox), new PropertyMetadata(1));

        public int Value
        {
            get => (int)GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }

        public int Minimum
        {
            get => (int)GetValue(MinimumProperty);
            set => SetValue(MinimumProperty, value);
        }

        public int Maximum
        {
            get => (int)GetValue(MaximumProperty);
            set => SetValue(MaximumProperty, value);
        }

        public int Step
        {
            get => (int)GetValue(StepProperty);
            set => SetValue(StepProperty, value);
        }

        private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is NumberBox box)
            {
                box.SyncText();
            }
        }

        private void SyncText()
        {
            if (_syncing) return;
            _syncing = true;
            try
            {
                if (Input != null) Input.Text = Value.ToString();
            }
            finally
            {
                _syncing = false;
            }
        }

        private void Commit()
        {
            if (int.TryParse(Input.Text.Trim(), out var parsed))
            {
                var clamped = Math.Clamp(parsed, Minimum, Maximum);
                SetCurrentValue(ValueProperty, clamped);
                Input.Text = clamped.ToString();
            }
            else
            {
                Input.Text = Value.ToString();
            }
        }

        private void OnCommit(object sender, RoutedEventArgs e) => Commit();

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Enter:
                    Commit();
                    Keyboard.ClearFocus();
                    e.Handled = true;
                    break;
                case Key.Up:
                    StepBy(Step);
                    e.Handled = true;
                    break;
                case Key.Down:
                    StepBy(-Step);
                    e.Handled = true;
                    break;
            }
        }

        private void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            foreach (var ch in e.Text)
            {
                if (!char.IsDigit(ch))
                {
                    e.Handled = true;
                    return;
                }
            }
        }

        private void StepBy(int delta)
        {
            var next = Math.Clamp(Value + delta, Minimum, Maximum);
            SetCurrentValue(ValueProperty, next);
            Input.Text = next.ToString();
        }

        private void OnStepUp(object sender, RoutedEventArgs e) => StepBy(Step);

        private void OnStepDown(object sender, RoutedEventArgs e) => StepBy(-Step);
    }
}
