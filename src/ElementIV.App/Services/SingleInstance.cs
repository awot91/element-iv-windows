namespace ElementIV.App;

/// <summary>
/// One copy of the app per user. Starting it again does not start a second one; it asks the first
/// to come forward, which is what somebody who cannot find the widget is after.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private const string Name = @"Local\ElementIV.App";

    private static EventWaitHandle? s_comeForward;

    private readonly Mutex _mutex;

    private SingleInstance(Mutex mutex) => _mutex = mutex;

    /// <summary>Raised, on a thread of its own, when another copy was started.</summary>
    public static event Action? ComeForward;

    /// <summary>Null when the app is running already; that copy has then been asked to show itself.</summary>
    public static SingleInstance? Claim()
    {
        var mutex = new Mutex(initiallyOwned: true, Name, out var createdNew);
        if (!createdNew)
        {
            mutex.Dispose();
            if (OperatingSystem.IsWindows() && EventWaitHandle.TryOpenExisting(Name + ".show", out var signal))
                using (signal) signal.Set();
            return null;
        }
        if (OperatingSystem.IsWindows())
        {
            s_comeForward = new EventWaitHandle(false, EventResetMode.AutoReset, Name + ".show");
            new Thread(() =>
            {
                while (s_comeForward.WaitOne()) ComeForward?.Invoke();
            }) { IsBackground = true, Name = "single instance" }.Start();
        }
        return new SingleInstance(mutex);
    }

    public void Dispose()
    {
        _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}
