using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Tune.ExtendView.Widgets
{
    /// <summary>A self-contained slider carried by plugin packages so they do not reference host controls.</summary>
    public partial class PluginSlider : UserControl
    {
        public static readonly DependencyProperty ValueProperty =
            DependencyProperty.Register(
                nameof(Value),
                typeof(double),
                typeof(PluginSlider),
                new FrameworkPropertyMetadata(
                    0.0,
                    FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                    OnValueRangeChanged));

        public static readonly DependencyProperty MinimumProperty =
            DependencyProperty.Register(
                nameof(Minimum),
                typeof(double),
                typeof(PluginSlider),
                new FrameworkPropertyMetadata(0.0, OnValueRangeChanged));

        public static readonly DependencyProperty MaximumProperty =
            DependencyProperty.Register(
                nameof(Maximum),
                typeof(double),
                typeof(PluginSlider),
                new FrameworkPropertyMetadata(100.0, OnValueRangeChanged));

        public PluginSlider()
        {
            InitializeComponent();
            Loaded += (_, _) => UpdateVisual();
            SizeChanged += (_, _) => UpdateVisual();
        }

        /// <summary>Gets or sets the current value, between the minimum and the maximum.</summary>
        public double Value
        {
            get => (double)GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }

        /// <summary>Gets or sets the value at the left end.</summary>
        public double Minimum
        {
            get => (double)GetValue(MinimumProperty);
            set => SetValue(MinimumProperty, value);
        }

        /// <summary>Gets or sets the value at the right end.</summary>
        public double Maximum
        {
            get => (double)GetValue(MaximumProperty);
            set => SetValue(MaximumProperty, value);
        }

        private double Ratio
        {
            get
            {
                double span = Maximum - Minimum;
                return span <= 0 ? 0 : Math.Clamp((Value - Minimum) / span, 0, 1);
            }
        }

        private static void OnValueRangeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
            ((PluginSlider)d).UpdateVisual();

        private void UpdateVisual()
        {
            if (PART_Root == null || SliderThumb == null)
                return;

            double width = PART_Root.ActualWidth;
            double handleWidth = SliderThumb.ActualWidth;

            if (width <= 0)
                return;

            double inset = handleWidth / 2;
            double travel = Math.Max(0, width - handleWidth);
            double tip = inset + Ratio * travel;

            PART_Rest.Margin = new Thickness(inset, 0, inset, 0);
            PART_Fill.Margin = new Thickness(inset, 0, 0, 0);
            PART_Fill.Width = Math.Max(0, tip - inset);
            SliderThumb.Margin = new Thickness(Math.Max(0, tip - inset), 0, 0, 0);
        }

        private void SetDragging(bool dragging)
        {
            PART_Fill.Opacity = dragging ? 1.0 : 0.6;
            PART_Rest.Opacity = dragging ? 0.3 : 0.15;
        }

        private void OnThumbDragStarted(object sender, DragStartedEventArgs e)
        {
            Focus();
            SetDragging(true);
        }

        private void OnThumbDragCompleted(object sender, DragCompletedEventArgs e) => SetDragging(false);

        private void OnThumbDragDelta(object sender, DragDeltaEventArgs e)
        {
            double travel = Math.Max(1, PART_Root.ActualWidth - SliderThumb.ActualWidth);
            Value = Math.Clamp(Value + e.HorizontalChange / travel * (Maximum - Minimum), Minimum, Maximum);
        }
    }
}
