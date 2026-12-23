namespace Tune.Analysis
{
    /// <summary>
    /// Tune's bounded background work stack for audio decoding, DSP, and model execution. Keeping
    /// this queue in the host means a plugin cannot occupy the UI thread or start unbounded native
    /// inference workers by accident.
    /// </summary>
    internal sealed class AnalysisTaskQueue : IDisposable
    {
        private readonly SemaphoreSlim _slots;
        private readonly CancellationTokenSource _lifetime = new();
        private int _disposed;

        public AnalysisTaskQueue(int? maxConcurrency = null)
        {
            int concurrency = maxConcurrency ?? Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
            _slots = new SemaphoreSlim(Math.Max(1, concurrency), Math.Max(1, concurrency));
        }

        public async Task<T> RunAsync<T>(Func<CancellationToken, T> work, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(work);
            if (Volatile.Read(ref _disposed) != 0)
                throw new ObjectDisposedException(nameof(AnalysisTaskQueue));

            using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                _lifetime.Token);

            await _slots.WaitAsync(linked.Token).ConfigureAwait(false);
            try
            {
                linked.Token.ThrowIfCancellationRequested();
                return await Task.Run(() => work(linked.Token), linked.Token).ConfigureAwait(false);
            }
            finally
            {
                _slots.Release();
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                _lifetime.Cancel();
        }
    }
}
