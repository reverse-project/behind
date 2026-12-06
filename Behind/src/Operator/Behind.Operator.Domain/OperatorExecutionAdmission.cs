using Behind.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.Domain;

public sealed class OperatorInProcessExecutionDrain
{
    private readonly object _sync = new();
    private readonly TaskCompletionSource _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _closed;
    private int _active;

    public Option<Task<T>> TryTrack<T>(Func<Task<T>> execute)
    {
        ArgumentNullException.ThrowIfNull(execute);

        lock (_sync)
        {
            if (_closed)
            {
                return None;
            }

            _active = checked(_active + 1);
        }

        return Some(Execute(execute));
    }

    public Task CloseAndDrainAsync(CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            _closed = true;
            if (_active == 0)
            {
                _drained.TrySetResult();
            }
        }

        return _drained.Task.WaitAsync(cancellationToken);
    }

    private async Task<T> Execute<T>(Func<Task<T>> execute)
    {
        try
        {
            return await execute().ConfigureAwait(false);
        }
        finally
        {
            lock (_sync)
            {
                _active--;
                if (_closed && _active == 0)
                {
                    _drained.TrySetResult();
                }
            }
        }
    }
}
