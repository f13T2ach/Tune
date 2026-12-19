using System.Windows.Controls;
using Tune.Components.Content;

namespace Tune.ExtendView.Hosting
{
    /// <summary>
    /// The only bridge between the ExtendView panel and installed plugins. It copies plugin-owned
    /// views into the page switcher; page navigation stays host chrome and plugin actions stay in
    /// the plugin's own view below that chrome.
    /// </summary>
    public partial class ExtendViewHost : UserControl
    {
        private readonly List<string> _displayedPluginIds = new();
        private ExtendViewPluginManager? _manager;

        public ExtendViewHost()
        {
            InitializeComponent();
        }

        /// <summary>Starts showing the pages owned by the given manager.</summary>
        public void Attach(ExtendViewPluginManager manager)
        {
            if (ReferenceEquals(_manager, manager))
                return;

            if (_manager != null)
                _manager.PagesChanged -= OnPagesChanged;

            _manager = manager ?? throw new ArgumentNullException(nameof(manager));
            _manager.PagesChanged += OnPagesChanged;
            SynchronizePages(preferredPluginId: null, previousIndex: 0);
        }

        private void OnPagesChanged(object? sender, EventArgs e)
        {
            int previousIndex = Switcher.CurrentIndex;
            string? previousId = previousIndex >= 0 && previousIndex < _displayedPluginIds.Count
                ? _displayedPluginIds[previousIndex]
                : null;

            SynchronizePages(previousId, previousIndex);
        }

        private void SynchronizePages(string? preferredPluginId, int previousIndex)
        {
            _displayedPluginIds.Clear();
            Switcher.Pages.Clear();

            if (_manager == null)
                return;

            IReadOnlyList<ExtendViewRuntimePage> pages = _manager.ActivePages;
            int selectedIndex = 0;

            for (int index = 0; index < pages.Count; index++)
            {
                ExtendViewRuntimePage page = pages[index];
                PanelSwitcher.SetPageTitle(page.View, page.Title);
                Switcher.Pages.Add(page.View);
                _displayedPluginIds.Add(page.PluginId);

                if (preferredPluginId != null && string.Equals(page.PluginId, preferredPluginId, StringComparison.Ordinal))
                    selectedIndex = index;
            }

            if (pages.Count > 0)
            {
                bool preferredStillExists = preferredPluginId != null && _displayedPluginIds.Contains(preferredPluginId, StringComparer.Ordinal);
                Switcher.CurrentIndex = preferredStillExists
                    ? selectedIndex
                    : Math.Clamp(previousIndex, 0, pages.Count - 1);
            }
        }
    }
}
