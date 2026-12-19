using Tune.ExtendView.Contracts;

namespace Tune.Plugins.JogWheel
{
    /// <summary>Creates the jog wheel page and owns the animation state behind it.</summary>
    public sealed class JogWheelPlugin : IExtendViewPlugin
    {
        private WheelPresenter? _presenter;

        public ExtendViewPage CreatePage(IExtendViewContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            _presenter = new WheelPresenter(context.Playback);
            var view = new JogWheelPanel { DataContext = _presenter };

            return new ExtendViewPage("tune.extendview.jogwheel", "DDJ-1000 WHEEL", view);
        }

        public void Dispose()
        {
            _presenter?.Dispose();
            _presenter = null;
        }
    }
}
