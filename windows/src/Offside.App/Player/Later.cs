namespace Offside.App.Player;

/// <summary>Uma ação adiada na thread da interface, que se pode cancelar. O Job do Kotlin.</summary>
public sealed class Later
{
    private CancellationTokenSource? _cancel;

    public bool IsPending => _cancel != null;

    public void Run(long delayMs, Action action)
    {
        Cancel();
        var cancel = new CancellationTokenSource();
        _cancel = cancel;
        _ = Wait(delayMs, action, cancel);
    }

    private async Task Wait(long delayMs, Action action, CancellationTokenSource cancel)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(delayMs), cancel.Token);
        }
        catch (TaskCanceledException)
        {
            return;
        }
        if (_cancel != cancel) return;
        _cancel = null;
        action();
    }

    public void Cancel()
    {
        _cancel?.Cancel();
        _cancel = null;
    }
}
