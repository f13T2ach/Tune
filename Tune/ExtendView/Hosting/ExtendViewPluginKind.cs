namespace Tune.ExtendView.Hosting
{
    /// <summary>The implementation technology of an installed ExtendView plugin package.</summary>
    public enum ExtendViewPluginKind
    {
        /// <summary>A managed assembly implementing the native plugin contract.</summary>
        Native,

        /// <summary>A packaged web application rendered by WebView2.</summary>
        WebView2
    }

    /// <summary>Describes the web entry points inside a WebView2 plugin package.</summary>
    public sealed record ExtendViewWebManifest(
        string Entry,
        IReadOnlyList<ExtendViewWebPageManifest> ApplicationPages);

    /// <summary>One full application page served from a WebView2 plugin package.</summary>
    public sealed record ExtendViewWebPageManifest(string Id, string Title, string Entry);

    /// <summary>A validated renderer request for a WebView2 plugin package.</summary>
    public sealed record WebViewPluginRenderRequest(
        ExtendViewManifest Manifest,
        string PackageDirectory,
        Tune.ExtendView.Contracts.IExtendViewContext Context);

    /// <summary>Creates the host controls for a WebView2 plugin; replaceable in headless tests.</summary>
    public interface IWebViewPluginRenderer
    {
        /// <summary>Builds the plugin's ExtendView and optional application pages.</summary>
        Tune.ExtendView.Contracts.ExtendViewPage CreatePage(WebViewPluginRenderRequest request);
    }
}
