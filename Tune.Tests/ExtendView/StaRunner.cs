using System.Runtime.ExceptionServices;

namespace Tune.Tests.ExtendView
{
    /// <summary>Runs WPF-facing assertions on a dedicated single-threaded apartment thread.</summary>
    internal static class StaRunner
    {
        /// <summary>Runs a function on an STA thread and rethrows its original exception.</summary>
        public static T Run<T>(Func<T> action)
        {
            T? result = default;
            Exception? error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    result = action();
                }
                catch (Exception ex)
                {
                    error = ex;
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            thread.Join();

            if (error != null)
                ExceptionDispatchInfo.Capture(error).Throw();

            return result!;
        }

        /// <summary>Runs an action on an STA thread and rethrows its original exception.</summary>
        public static void Run(Action action) => Run(() =>
        {
            action();
            return true;
        });
    }
}
