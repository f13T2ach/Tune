using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Tune.ExtendView.Widgets
{
    /// <summary>A plugin-owned illuminated toggle button used by the bundled ExtendView plugins.</summary>
    public partial class LampButton : UserControl
    {
        private static readonly Color DefaultFill = Color.FromArgb(38, 0xFF, 0xFF, 0xFF);
        private static readonly Color CheckedFill = Color.FromArgb(255, 0xFF, 0xFF, 0xFF);

        public static readonly DependencyProperty IsCheckedProperty =
            DependencyProperty.Register(
                nameof(IsChecked),
                typeof(bool),
                typeof(LampButton),
                new FrameworkPropertyMetadata(
                    false,
                    FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                    OnIsCheckedChanged));

        public static readonly DependencyProperty TextProperty =
            DependencyProperty.Register(
                nameof(Text),
                typeof(string),
                typeof(LampButton),
                new PropertyMetadata("BUTTON", OnTextChanged));

        public LampButton()
        {
            InitializeComponent();
            Cursor = Cursors.Hand;
            UpdateVisual();
        }

        /// <summary>Raised after a pointer or keyboard press toggles the lamp.</summary>
        public event RoutedEventHandler? Click;

        /// <summary>Gets or sets whether the lamp is lit.</summary>
        public bool IsChecked
        {
            get => (bool)GetValue(IsCheckedProperty);
            set => SetValue(IsCheckedProperty, value);
        }

        /// <summary>Gets or sets the label written on the button.</summary>
        public string Text
        {
            get => (string)GetValue(TextProperty);
            set => SetValue(TextProperty, value);
        }

        private static void OnIsCheckedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
            ((LampButton)d).UpdateVisual();

        private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var control = (LampButton)d;
            if (control.ContentText != null)
                control.ContentText.Text = e.NewValue?.ToString() ?? string.Empty;
        }

        private void UpdateVisual()
        {
            if (BackgroundBorder == null || ContentText == null)
                return;

            BackgroundBorder.Background = new SolidColorBrush(IsChecked ? CheckedFill : DefaultFill);
            ContentText.Foreground = new SolidColorBrush(IsChecked ? Colors.Black : Colors.White);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (!IsEnabled)
                return;

            IsChecked = !IsChecked;
            Click?.Invoke(this, new RoutedEventArgs());
            Focus();
            e.Handled = true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (IsEnabled && (e.Key == Key.Space || e.Key == Key.Enter))
            {
                IsChecked = !IsChecked;
                Click?.Invoke(this, new RoutedEventArgs());
                e.Handled = true;
                return;
            }

            base.OnKeyDown(e);
        }
    }
}
