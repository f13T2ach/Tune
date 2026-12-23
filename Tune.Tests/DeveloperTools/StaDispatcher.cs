using System.Windows.Threading;
using Tune.DeveloperTools;

namespace Tune.Tests.DeveloperTools
{
    /// <summary>Runs UI-dispatcher callbacks on one dedicated WPF STA thread during tests.</summary>
    internal sealed class StaDispatcher : IUiDispatcher, IDisposable
    {
        private readonly Thread _thread;
        private readonly Dispatcher _dispatcher;

        public StaDispatcher()
        {
            using var ready = new ManualResetEventSlim();
            Dispatcher? dispatcher = null;
            _thread = new Thread(() =>
            {
                dispatcher = Dispatcher.CurrentDispatcher;
                ready.Set();
                Dispatcher.Run();
            })
            {
                IsBackground = true,
                Name = "Tune.Tests STA dispatcher"
            };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            ready.Wait();
            _dispatcher = dispatcher!;
        }

        public async Task<T> InvokeAsync<T>(Func<T> action)
        {
            ArgumentNullException.ThrowIfNull(action);
            if (_dispatcher.CheckAccess())
                return action();

            return await _dispatcher.InvokeAsync(action);
        }

        public void Dispose()
        {
            if (_thread.IsAlive)
            {
                _dispatcher.InvokeShutdown();
                _thread.Join(TimeSpan.FromSeconds(3));
            }
        }
    }
}
