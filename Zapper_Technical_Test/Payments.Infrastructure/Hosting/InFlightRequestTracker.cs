using System.Diagnostics;

namespace Zapper_Technical_Test.Payments.Infrastructure.Hosting
{
    public sealed record InFlightRequestInfo(
        long RequestId,
        string Method,
        string Path,
        long StartedTimestamp)
    {
        public TimeSpan Elapsed => Stopwatch.GetElapsedTime(StartedTimestamp);
    }

    /// <summary>
    /// Tracks active HTTP requests so the host can drain in-flight work during soft shutdown
    /// and report any remaining requests if a hard shutdown timeout is reached.
    /// </summary>
    public sealed class InFlightRequestTracker
    {
        private readonly object _lock = new();
        private readonly Dictionary<long, InFlightRequestInfo> _active = new();
        private readonly TaskCompletionSource _drainedTcs =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private long _nextId;
        private bool _isShuttingDown;

        public bool IsShuttingDown
        {
            get { lock (_lock) return _isShuttingDown; }
        }

        public int ActiveCount
        {
            get { lock (_lock) return _active.Count; }
        }

        public bool TryBeginRequest(
            string method,
            string path,
            out long requestId,
            bool rejectIfShuttingDown = true)
        {
            lock (_lock)
            {
                if (_isShuttingDown && rejectIfShuttingDown)
                {
                    requestId = 0;
                    return false;
                }

                requestId = ++_nextId;
                _active.Add(requestId, new InFlightRequestInfo(
                    requestId,
                    method,
                    path,
                    Stopwatch.GetTimestamp()));
                return true;
            }
        }

        public void EndRequest(long requestId)
        {
            lock (_lock)
            {
                _active.Remove(requestId);
                if (_isShuttingDown && _active.Count == 0)
                {
                    _drainedTcs.TrySetResult();
                }
            }
        }

        public void BeginShutdown()
        {
            lock (_lock)
            {
                _isShuttingDown = true;
                if (_active.Count == 0)
                {
                    _drainedTcs.TrySetResult();
                }
            }
        }

        public async Task<bool> WaitForDrainAsync(CancellationToken cancellationToken)
        {
            Task waitTask;
            lock (_lock)
            {
                _isShuttingDown = true;
                if (_active.Count == 0)
                {
                    _drainedTcs.TrySetResult();
                    return true;
                }

                waitTask = _drainedTcs.Task;
            }

            try
            {
                await waitTask.WaitAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        public IReadOnlyList<InFlightRequestInfo> GetSnapshot()
        {
            lock (_lock)
            {
                return _active.Values.ToArray();
            }
        }
    }
}
