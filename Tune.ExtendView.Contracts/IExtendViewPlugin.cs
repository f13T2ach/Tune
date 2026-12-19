using System.Windows;

namespace Tune.ExtendView.Contracts
{
    /// <summary>
    /// The entry point of an ExtendView plugin package. Implementations must have a public
    /// parameterless constructor; the host creates one instance for every installed package.
    /// </summary>
    public interface IExtendViewPlugin : IDisposable
    {
        /// <summary>Builds the page this plugin contributes to the ExtendView panel.</summary>
        ExtendViewPage CreatePage(IExtendViewContext context);
    }

    /// <summary>
    /// One page supplied by a plugin. The page owns only its own view and state; it never receives
    /// the host window, its view model, or any concrete host presenter.
    /// </summary>
    public sealed class ExtendViewPage : IDisposable
    {
        private Action? _release;
        private bool _isDisposed;

        public ExtendViewPage(
            string id,
            string title,
            FrameworkElement view,
            Action? release = null,
            IEnumerable<ExtendViewApplicationPage>? applicationPages = null)
        {
            if (string.IsNullOrWhiteSpace(id))
                throw new ArgumentException("A page id is required.", nameof(id));
            if (string.IsNullOrWhiteSpace(title))
                throw new ArgumentException("A page title is required.", nameof(title));

            Id = id;
            Title = title;
            View = view ?? throw new ArgumentNullException(nameof(view));
            _release = release;
            ApplicationPages = (applicationPages ?? Array.Empty<ExtendViewApplicationPage>()).ToArray();

            if (ApplicationPages.Any(page => page == null))
                throw new ArgumentException("Application pages may not contain null entries.", nameof(applicationPages));
            if (ApplicationPages.Select(page => page.Id).Distinct(StringComparer.Ordinal).Count() != ApplicationPages.Count)
                throw new ArgumentException("Application page ids must be unique within a plugin.", nameof(applicationPages));
        }

        /// <summary>Gets the stable identity of the page.</summary>
        public string Id { get; }

        /// <summary>Gets the title shown above the page.</summary>
        public string Title { get; }

        /// <summary>Gets the self-contained WPF view rendered by the host.</summary>
        public FrameworkElement View { get; }

        /// <summary>Gets the optional full application pages this plugin exposes to host navigation.</summary>
        public IReadOnlyList<ExtendViewApplicationPage> ApplicationPages { get; }

        /// <summary>Releases subscriptions owned by the page. Calling it more than once is safe.</summary>
        public void Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;

            Action? release = _release;
            _release = null;
            release?.Invoke();

            (View as IDisposable)?.Dispose();

            foreach (ExtendViewApplicationPage page in ApplicationPages)
                page.Dispose();
        }
    }

    /// <summary>
    /// A full page supplied by a plugin and mounted in the shell's main application area. The view is
    /// owned and data-bound by the plugin just like an ExtendView page.
    /// </summary>
    public sealed class ExtendViewApplicationPage : IDisposable
    {
        private Action? _release;
        private bool _isDisposed;

        public ExtendViewApplicationPage(
            string id,
            string title,
            FrameworkElement view,
            Action? release = null)
        {
            if (string.IsNullOrWhiteSpace(id))
                throw new ArgumentException("An application page id is required.", nameof(id));
            if (string.IsNullOrWhiteSpace(title))
                throw new ArgumentException("An application page title is required.", nameof(title));

            Id = id.Trim();
            Title = title.Trim();
            View = view ?? throw new ArgumentNullException(nameof(view));
            _release = release;
        }

        /// <summary>Gets the page id passed to navigation requests.</summary>
        public string Id { get; }

        /// <summary>Gets the title shown in navigation buttons and metadata.</summary>
        public string Title { get; }

        /// <summary>Gets the view mounted in the application page container.</summary>
        public FrameworkElement View { get; }

        /// <summary>Releases subscriptions and the view once; repeated calls are ignored.</summary>
        public void Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;
            Action? release = _release;
            _release = null;
            release?.Invoke();

            (View as IDisposable)?.Dispose();
        }
    }
}
