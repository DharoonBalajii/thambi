using Thambi.Core;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Audio;

/// <summary>
/// Asks Windows not to fall asleep by itself while a lecture is recorded, until this is disposed.
/// The screen stays on too: a laptop with Modern Standby that runs on its battery sleeps soon after its
/// screen goes dark, whatever a program asks. Closing the lid or choosing Sleep still works, as it should.
/// </summary>
internal sealed class StayAwake : IDisposable
{
    private readonly ManualResetEventSlim _isOver = new();

    public StayAwake(IThambiLog log)
    {
        // Windows keeps the wish with the thread that made it, so it gets a thread that does nothing else.
        var thread = new Thread(() =>
        {
            if (SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED) == 0) log.Warn("Windows could not be asked to stay awake.");
            _isOver.Wait();
            SetThreadExecutionState(ES_CONTINUOUS);
        })
        { IsBackground = true, Name = "Thambi stay awake" };
        thread.Start();
    }

    public void Dispose() => _isOver.Set();
}
