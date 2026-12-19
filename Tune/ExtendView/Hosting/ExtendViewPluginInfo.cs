using System.Windows;
using Tune.ExtendView.Contracts;

namespace Tune.ExtendView.Hosting
{
    /// <summary>A snapshot of one plugin shown in the plugin manager.</summary>
    public sealed record ExtendViewPluginInfo(
        string Id,
        string Name,
        string Version,
        string Description,
        string Author,
        string PageTitle,
        int Order,
        bool IsLoaded,
        string? Error)
    {
        /// <summary>Gets the implementation technology of the package.</summary>
        public ExtendViewPluginKind Kind { get; init; } = ExtendViewPluginKind.Native;

        /// <summary>Gets a value indicating whether the user has enabled this package.</summary>
        public bool IsEnabled { get; init; } = true;

        /// <summary>Gets a value indicating whether the active ExtendView page contributes application pages.</summary>
        public bool HasApplicationPages { get; init; }

        /// <summary>Gets a short technology label suitable for the plugin list.</summary>
        public string KindLabel => Kind == ExtendViewPluginKind.WebView2 ? "WebView2" : "Native";

        /// <summary>Gets a concise lifecycle state for display in plugin lists.</summary>
        public string StateLabel => !IsEnabled ? "Disabled" : IsLoaded ? "Active" : Error != null ? "Error" : "Stopped";
    }

    /// <summary>One active ExtendView page, already bound to its plugin-owned view model.</summary>
    public sealed record ExtendViewRuntimePage(
        string PluginId,
        string Title,
        int Order,
        FrameworkElement View)
    {
        /// <summary>Gets the full application pages contributed by the same plugin.</summary>
        public IReadOnlyList<ExtendViewApplicationPage> ApplicationPages { get; init; } =
            Array.Empty<ExtendViewApplicationPage>();
    }

    /// <summary>The outcome of a package installation or plugin removal.</summary>
    public sealed record ExtendViewPluginOperationResult(bool Succeeded, string Message, string? PluginId = null)
    {
        /// <summary>Creates a successful result.</summary>
        public static ExtendViewPluginOperationResult Success(string message, string pluginId) =>
            new(true, message, pluginId);

        /// <summary>Creates a failed result carrying the reason shown to the user.</summary>
        public static ExtendViewPluginOperationResult Failure(string message) =>
            new(false, message);
    }
}
