namespace Tune.Models.Messages
{
    /// <summary>Requests that the shell mount an application page owned by an installed plugin.</summary>
    public sealed record PluginApplicationNavigationMessage(string PluginId, string PageId);

    /// <summary>Requests that the shell leave plugin application navigation and restore its previous page.</summary>
    public sealed record PluginApplicationExitMessage(string? PluginId = null);
}
