using System.Collections.Concurrent;

namespace ElementIV.Serial;

/// <summary>
/// One thread on which everything to do with the amp happens, one piece at a time. Code that runs
/// here and waits for something (a reply, a pause) carries on here afterwards, so nothing in it
/// ever runs at the same moment as anything else in it and it needs no locks. Bytes that arrive,
/// timers that fire and requests from the user interface are all handed to this thread.
/// </summary>
public sealed class AmpLoop : SynchronizationContext, IDisposable
{
    private readonly BlockingCollection<(SendOrPostCallback Work, object? State)> _work = [];
    private readonly Thread _thread;

    public AmpLoop()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Element IV" };
        _thread.Start();
    }

    public bool IsCurrent => Thread.CurrentThread == _thread;

    public override void Post(SendOrPostCallback d, object? state)
    {
        try { _work.Add((d, state)); }
        catch (InvalidOperationException) { } // the loop has ended; there is nobody left to tell
    }

    public void Post(Action work) => Post(static state => ((Action)state!)(), work);

    /// <summary>Runs <paramref name="work"/> on the loop; the task ends when it does, wherever it is awaited from.</summary>
    public Task<T> Run<T>(Func<Task<T>> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(async void () =>
        {
            try { done.TrySetResult(await work()); }
            catch (Exception problem) { done.TrySetException(problem); }
        });
        return done.Task;
    }

    public Task Run(Func<Task> work) => Run(async () =>
    {
        await work();
        return true;
    });

    public void Dispose() => _work.CompleteAdding();

    private void Run()
    {
        SetSynchronizationContext(this);
        foreach (var (work, state) in _work.GetConsumingEnumerable()) work(state);
    }
}
