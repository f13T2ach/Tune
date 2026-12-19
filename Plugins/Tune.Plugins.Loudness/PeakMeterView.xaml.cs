using System.Windows;
using System.Windows.Controls;
using Tune.ExtendView.Contracts;
using Tune.ExtendView.Widgets;

namespace Tune.Plugins.Loudness
{
    /// <summary>Hosts the level meter and binds it to the plugin-local view model.</summary>
    public partial class PeakMeterView : UserControl
    {
        public PeakMeterView()
        {
            InitializeComponent();
        }

        /// <summary>Gets or sets the plugin-scoped navigation handle used by the local LAB action.</summary>
        public IPluginNavigation? Navigation { get; set; }

        /// <summary>Hides the ExView shortcut when this meter is embedded in the already-open Lab page.</summary>
        public bool ShowLabShortcut
        {
            get => LabButton.Visibility == Visibility.Visible;
            set => LabButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnOpenLabClick(object sender, RoutedEventArgs e)
        {
            if (sender is LampButton lab)
                lab.IsChecked = true;

            Navigation?.OpenApplicationPage("workbench");
        }
    }
}
