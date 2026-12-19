using System.Windows.Controls;
using Tune.ExtendView.Contracts;
using Tune.ExtendView.Hosting;

namespace Tune.Tests.ExtendView.Hosting
{
    /// <summary>Replaces WebView2 controls in headless tests while preserving manifest-driven pages.</summary>
    internal sealed class FakeWebViewPluginRenderer : IWebViewPluginRenderer
    {
        public List<WebViewPluginRenderRequest> Requests { get; } = new();

        public ExtendViewPage CreatePage(WebViewPluginRenderRequest request)
        {
            Requests.Add(request);
            var view = new Border { Tag = request.Manifest.Id + "::view" };
            ExtendViewApplicationPage[] pages = (request.Manifest.Web?.ApplicationPages ?? Array.Empty<ExtendViewWebPageManifest>())
                .Select(page => new ExtendViewApplicationPage(
                    page.Id,
                    page.Title,
                    new Border { Tag = request.Manifest.Id + "::" + page.Id }))
                .ToArray();

            return new ExtendViewPage(
                request.Manifest.Id,
                request.Manifest.PageTitle,
                view,
                applicationPages: pages);
        }
    }
}
