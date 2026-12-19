using Tune.ExtendView.Contracts;

namespace Tune.Plugins.Spectrum
{
    /// <summary>Creates the spectrum page and binds it only to the metering contract.</summary>
    public sealed class SpectrumPlugin : IExtendViewPlugin
    {
        public ExtendViewPage CreatePage(IExtendViewContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            var view = new SpectrumMeterView { DataContext = context.Levels };
            return new ExtendViewPage("tune.extendview.spectrum", "SPECTRUM", view);
        }

        public void Dispose()
        {
        }
    }
}
