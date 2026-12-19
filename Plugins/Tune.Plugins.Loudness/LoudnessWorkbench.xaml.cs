using System.Windows;
using System.Windows.Controls;
using Tune.ExtendView.Contracts;

namespace Tune.Plugins.Loudness
{
    /// <summary>A native full-page meter workbench contributed through the plugin application-page contract.</summary>
    public partial class LoudnessWorkbench : UserControl
    {
        public LoudnessWorkbench()
        {
            InitializeComponent();
        }

        /// <summary>Gets or sets the navigation handle scoped to this plugin.</summary>
        public IPluginNavigation? Navigation { get; set; }

        private void OnBackClick(object sender, RoutedEventArgs e) => Navigation?.ExitApplicationPage();
    }
}
