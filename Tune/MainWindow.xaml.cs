using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using System.Windows;
using System.Windows.Input;
using Tune.Appearance;
using Tune.ExtendView.Contracts;
using Tune.ExtendView.Hosting;
using Tune.ExtendView.WebHosting;
using Tune.Helpers.Windows;
using Tune.Models.Messages;

namespace Tune
{
    public partial class MainWindow : Window
    {
        private readonly ExtendViewPluginManager? _pluginManager;
        private readonly WebView2DebugService? _webViewDebug;
        private UIElement? _hostPageBeforePluginNavigation;
        private bool _isInPluginApplication;
        private string? _currentPluginId;
        private string? _currentPluginPageId;

        public MainWindow()
        {
            InitializeComponent();
            WindowBlurHelper.ApplyBlur(this, useAcrylic: true);
            WeakReferenceMessenger.Default.Register<NavigationMessage>(this, OnNavigationMessage);
            WeakReferenceMessenger.Default.Register<PluginApplicationNavigationMessage>(this, OnPluginNavigationMessage);
            WeakReferenceMessenger.Default.Register<PluginApplicationExitMessage>(this, OnPluginExitMessage);

            _pluginManager = App.Services?.GetRequiredService<ExtendViewPluginManager>();
            _webViewDebug = App.Services?.GetRequiredService<WebView2DebugService>();
            if (_pluginManager != null)
                _pluginManager.PagesChanged += OnPluginPagesChanged;

            NavigateTo(typeof(Main));
        }

        private void OnNavigationMessage(object recipient, NavigationMessage message)
        {
            ClearPluginNavigationState();
            NavigateTo(Resolve(message.Kind));
        }

        private void OnPluginNavigationMessage(object recipient, PluginApplicationNavigationMessage message)
        {
            if (_pluginManager == null)
                return;

            ExtendViewRuntimePage? owner = _pluginManager.ActivePages.FirstOrDefault(page =>
                string.Equals(page.PluginId, message.PluginId, StringComparison.Ordinal));
            ExtendViewApplicationPage? target = owner?.ApplicationPages.FirstOrDefault(page =>
                string.Equals(page.Id, message.PageId, StringComparison.Ordinal));

            if (owner == null || target == null)
                return;

            if (!_isInPluginApplication)
            {
                _hostPageBeforePluginNavigation = PageContainer.Content as UIElement;
                _isInPluginApplication = true;
            }

            _currentPluginId = owner.PluginId;
            _currentPluginPageId = target.Id;
            PageContainer.Content = target.View;
        }

        private void OnPluginExitMessage(object recipient, PluginApplicationExitMessage message)
        {
            if (!_isInPluginApplication)
                return;
            if (message.PluginId != null &&
                !string.Equals(message.PluginId, _currentPluginId, StringComparison.Ordinal))
            {
                return;
            }

            ExitPluginApplicationNavigation();
        }

        private void OnPluginPagesChanged(object? sender, EventArgs e)
        {
            if (!_isInPluginApplication || _pluginManager == null)
                return;

            bool stillAvailable = _pluginManager.ActivePages.Any(page =>
                string.Equals(page.PluginId, _currentPluginId, StringComparison.Ordinal) &&
                page.ApplicationPages.Any(application => string.Equals(application.Id, _currentPluginPageId, StringComparison.Ordinal)));

            if (!stillAvailable)
                ExitPluginApplicationNavigation();
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Escape && _isInPluginApplication)
            {
                ExitPluginApplicationNavigation();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.F12 && _webViewDebug?.IsDebugEnabled == true)
            {
                _ = OpenCurrentWebViewDevToolsAsync();
                e.Handled = true;
                return;
            }

            base.OnPreviewKeyDown(e);
        }

        private async Task OpenCurrentWebViewDevToolsAsync()
        {
            try
            {
                if (_webViewDebug != null)
                    await _webViewDebug.OpenDevToolsAsync();
            }
            catch
            {
                // F12 is a no-op when the current ExView and application page are both native.
            }
        }

        /// <summary>Leaves plugin application navigation and restores the built-in page that launched it.</summary>
        public void ExitPluginApplicationNavigation()
        {
            if (!_isInPluginApplication)
                return;

            UIElement? previous = _hostPageBeforePluginNavigation;
            ClearPluginNavigationState();

            if (previous != null)
                PageContainer.Content = previous;
        }

        private void ClearPluginNavigationState()
        {
            _isInPluginApplication = false;
            _hostPageBeforePluginNavigation = null;
            _currentPluginId = null;
            _currentPluginPageId = null;
        }

        /// <summary>
        /// The only place that knows which type draws which page, so the view models stay free of
        /// any view type.
        /// </summary>
        private static Type Resolve(PageKind kind) => kind switch
        {
            PageKind.Playlists => typeof(PlaylistsPage),
            PageKind.CurrentPlaylist => typeof(CurrentPlaylist),
            PageKind.Settings => typeof(SettingsPage),
            PageKind.SoundEffect => typeof(SoundEffect),
            _ => typeof(Main)
        };

        private void NavigateTo(Type pageType)
        {
            if (App.Services?.GetRequiredService(pageType) is UIElement page)
            {
                PageContainer.Content = page;
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            if (_pluginManager != null)
                _pluginManager.PagesChanged -= OnPluginPagesChanged;
            WeakReferenceMessenger.Default.Unregister<NavigationMessage>(this);
            WeakReferenceMessenger.Default.Unregister<PluginApplicationNavigationMessage>(this);
            WeakReferenceMessenger.Default.Unregister<PluginApplicationExitMessage>(this);
            base.OnClosed(e);
        }
    }
}
