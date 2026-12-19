using CommunityToolkit.Mvvm.Messaging;
using Tune.ExtendView.Contracts;
using Tune.Models.Messages;

namespace Tune.ExtendView.Hosting
{
    /// <summary>Creates plugin-scoped navigation handles that ask the shell to switch pages.</summary>
    public sealed class PluginNavigationService : IPluginNavigationFactory
    {
        public IPluginNavigation Create(string pluginId) => new ScopedNavigation(pluginId);

        private sealed class ScopedNavigation : IPluginNavigation
        {
            private readonly string _pluginId;

            public ScopedNavigation(string pluginId)
            {
                _pluginId = pluginId;
            }

            public void OpenApplicationPage(string pageId)
            {
                if (string.IsNullOrWhiteSpace(pageId))
                    return;

                WeakReferenceMessenger.Default.Send(new PluginApplicationNavigationMessage(_pluginId, pageId));
            }

            public void ExitApplicationPage() =>
                WeakReferenceMessenger.Default.Send(new PluginApplicationExitMessage(_pluginId));
        }
    }

    /// <summary>Creates navigation scoped to one plugin so it cannot open another plugin's pages.</summary>
    public interface IPluginNavigationFactory
    {
        IPluginNavigation Create(string pluginId);
    }
}
