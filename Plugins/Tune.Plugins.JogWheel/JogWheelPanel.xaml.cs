using System.Windows.Controls;

namespace Tune.Plugins.JogWheel
{
    /// <summary>
    /// Shows the jog wheel. Its data context is the plugin-owned presenter, never the main view model.
    /// </summary>
    public partial class JogWheelPanel : UserControl
    {
        public JogWheelPanel()
        {
            InitializeComponent();
        }
    }
}
