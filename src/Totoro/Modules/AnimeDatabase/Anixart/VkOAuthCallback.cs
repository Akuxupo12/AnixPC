namespace Totoro.Modules.AnimeDatabase.Anixart;

internal sealed class VkOAuthCallback
{
    private readonly object _lock = new();
    private TaskCompletionSource<Uri>? _pending;

    public Task<Uri> WaitAsync(CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            if (_pending is not null)
                throw new InvalidOperationException("A VK OAuth callback is already pending.");

            _pending = new TaskCompletionSource<Uri>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            return WaitAndClearAsync(_pending, cancellationToken);
        }
    }

    public void Complete(Uri uri)
    {
        TaskCompletionSource<Uri>? pending;

        lock (_lock)
            pending = _pending;

        pending?.TrySetResult(uri);
    }

    private async Task<Uri> WaitAndClearAsync(
        TaskCompletionSource<Uri> pending,
        CancellationToken cancellationToken)
    {
        try
        {
            return await pending.Task.WaitAsync(cancellationToken);
        }
        finally
        {
            lock (_lock)
            {
                if (ReferenceEquals(_pending, pending))
                    _pending = null;
            }
        }
    }
}
