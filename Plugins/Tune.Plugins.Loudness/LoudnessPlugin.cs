using Tune.ExtendView.Contracts;

namespace Tune.Plugins.Loudness
{
    /// <summary>Builds the loudness page around the read-only metering and limiter contracts.</summary>
    public sealed class LoudnessPlugin : IExtendViewPlugin
    {
        public ExtendViewPage CreatePage(IExtendViewContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            var viewModel = new LoudnessViewModel(context.Levels, context.OutputLimiter);
            var view = new PeakMeterView { DataContext = viewModel, Navigation = context.Navigation };
            var workbench = new LoudnessWorkbench
            {
                DataContext = viewModel,
                Navigation = context.Navigation
            };
            var applicationPages = new[]
            {
                new ExtendViewApplicationPage("workbench", "PEAK METER LAB", workbench)
            };

            return new ExtendViewPage(
                "tune.extendview.loudness",
                "PEAK METER",
                view,
                applicationPages: applicationPages);
        }

        public void Dispose()
        {
        }
    }

    /// <summary>The plugin-local presentation state; it only knows the two contracts it receives.</summary>
    public sealed class LoudnessViewModel
    {
        public LoudnessViewModel(IAudioLevels levels, IAudioOutputLimiter output)
        {
            Levels = levels;
            Output = output;
        }

        public IAudioLevels Levels { get; }

        public IAudioOutputLimiter Output { get; }
    }
}
