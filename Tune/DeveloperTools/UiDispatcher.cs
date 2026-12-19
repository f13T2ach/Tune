using System.Windows;
using System.Windows.Threading;

namespace Tune.DeveloperTools
{
    /// <summary>Marshals background tool calls onto the interface thread.</summary>
    public interface IUiDispatcher
    {
        /// <summary>Runs a function on the interface thread and returns its result.</summary>
        Task<T> InvokeAsync<T>(Func<T> action);
    }

    /// <summary>The production WPF dispatcher adapter.</summary>
    public sealed class WpfUiDispatcher : IUiDispatcher
    {
        private readonly Dispatcher _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;

        public async Task<T> InvokeAsync<T>(Func<T> action)
        {
            if (_dispatcher.CheckAccess())
                return action();

            return await _dispatcher.InvokeAsync(action);
        }
    }
}
