using System.IO;
using Tune.ExtendView.Contracts;
using Tune.ExtendView.Hosting;

namespace Tune.ExtendView.WebHosting
{
    /// <summary>Builds native WPF host controls for the entry and application pages of a web package.</summary>
    public sealed class WebView2PluginRenderer : IWebViewPluginRenderer
    {
        private readonly WebView2EnvironmentProvider _environments;
        private readonly WebView2DebugService _debug;
        private readonly DeveloperTools.DeveloperToolsService _developerTools;

        public WebView2PluginRenderer(
            WebView2EnvironmentProvider environments,
            WebView2DebugService debug,
            DeveloperTools.DeveloperToolsService developerTools)
        {
            _environments = environments;
            _debug = debug;
            _developerTools = developerTools;
        }

        public ExtendViewPage CreatePage(WebViewPluginRenderRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            ExtendViewWebManifest web = request.Manifest.Web
                ?? throw new InvalidDataException("The web package has no web section.");

            // Fail before adding a store entry when the machine cannot render WebView2 at all.
            _environments.GetRuntimeVersion();

            var view = new WebView2PluginHost(
                request.Manifest,
                "view",
                request.Manifest.PageTitle,
                isApplicationPage: false,
                web.Entry,
                Path.GetFullPath(request.PackageDirectory),
                request.Context,
                _environments,
                _debug,
                _developerTools);

            ExtendViewApplicationPage[] applicationPages = web.ApplicationPages
                .Select(page => new ExtendViewApplicationPage(
                    page.Id,
                    page.Title,
                    new WebView2PluginHost(
                        request.Manifest,
                        page.Id,
                        page.Title,
                        isApplicationPage: true,
                        page.Entry,
                        Path.GetFullPath(request.PackageDirectory),
                        request.Context,
                        _environments,
                        _debug,
                        _developerTools)))
                .ToArray();

            return new ExtendViewPage(
                request.Manifest.Id,
                request.Manifest.PageTitle,
                view,
                applicationPages: applicationPages);
        }
    }
}
