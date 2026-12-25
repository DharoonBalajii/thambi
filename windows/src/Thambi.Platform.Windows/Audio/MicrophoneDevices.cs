using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using Thambi.Core;
using Thambi.Core.Audio;

namespace Thambi.Platform.Windows.Audio;

/// <summary>
/// The microphones connected to this PC, kept up to date by Windows itself: nothing is asked over
/// and over. Listing them opens none of them. Names are for the student's eyes only and never go
/// into the log.
///
/// Windows' own objects for sound devices are made new for each look, on the thread that looks:
/// they don't travel between threads.
/// </summary>
public sealed class MicrophoneDevices : IDisposable
{
    /// <summary>DEVPKEY_Device_EnumeratorName in devpkey.h. NAudio has no name for it.</summary>
    private static readonly PropertyKey EnumeratorName = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 24);

    /// <summary>Plugging in one headset comes as a handful of messages.</summary>
    private const int SettleMilliseconds = 400;

    private readonly IThambiLog _log;
    private readonly object _gate = new();
    private readonly System.Threading.Timer _settled;
    private readonly Listener _listener;
    private readonly MMDeviceEnumerator? _watched;
    private readonly bool _isWatching;
    private MicrophoneList? _list;
    private bool _isDisposed;

    /// <summary>Make and dispose of it on the same thread (the window's).</summary>
    public MicrophoneDevices(IThambiLog? log = null)
    {
        _log = log ?? NullLog.Instance;
        _settled = new System.Threading.Timer(_ => Settled(), null, Timeout.Infinite, Timeout.Infinite);
        _listener = new Listener(SomethingChanged);
        try
        {
            _watched = new MMDeviceEnumerator();
            _isWatching = _watched.RegisterEndpointNotificationCallback(_listener) == 0;
        }
        catch (Exception error)
        {
            // Windows' sound service is off. The list is then read each time it is needed.
            _log.Warn($"Sound devices are not watched: {error.GetType().Name}");
        }
        // Ready before the talk keys are held for the first time.
        _ = Task.Run(LookAgain);
    }

    /// <summary>A sound device came, went or became the one Windows uses. Raised on a background thread.</summary>
    public event Action? Changed;

    public MicrophoneList Current
    {
        get
        {
            lock (_gate)
            {
                if (_list is { } known && _isWatching) return known;
            }
            return LookAgain();
        }
    }

    public MicrophoneList LookAgain()
    {
        var list = Read();
        lock (_gate) _list = list;
        return list;
    }

    /// <summary>One device by Windows' id, for the thread that asks.</summary>
    internal static MMDevice Open(string id)
    {
        using var enumerator = new MMDeviceEnumerator();
        return enumerator.GetDevice(id);
    }

    /// <summary>True when what plays the voice is worn: headphones or a headset.</summary>
    internal bool IsVoiceInTheEars()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return false;
            using var output = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return BargeInRules.IsWorn(Value(output, PropertyKeys.PKEY_AudioEndpoint_FormFactor) as uint?);
        }
        catch (Exception error)
        {
            _log.Warn($"The sound output could not be looked at: {error.GetType().Name}");
            return false;
        }
    }

    private MicrophoneList Read()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var found = new List<MicrophoneFacts>();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            {
                using (device)
                {
                    // One that is being unplugged this moment must not hide the others.
                    try { found.Add(FactsOf(device)); }
                    catch (Exception error) { _log.Warn($"A microphone could not be read: {error.GetType().Name}"); }
                }
            }
            string? usual = null;
            if (enumerator.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Console))
            {
                using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
                usual = device.ID;
            }
            return MicrophoneList.From(found, usual);
        }
        catch (Exception error)
        {
            _log.Warn($"The microphones could not be listed: {error.GetType().Name}");
            return MicrophoneList.Empty;
        }
    }

    private static MicrophoneFacts FactsOf(MMDevice device) => new(device.ID, device.FriendlyName,
        Value(device, EnumeratorName) as string ?? MicrophoneFacts.BusOf(Value(device, PropertyKeys.PKEY_Device_ControllerDeviceId) as string),
        Value(device, PropertyKeys.PKEY_AudioEndpoint_FormFactor) as uint?,
        Value(device, PropertyKeys.PKEY_AudioEndpoint_JackSubType) as string);

    /// <summary>One property of a device; null when it has none, or one of a kind NAudio does not read.</summary>
    private static object? Value(MMDevice device, PropertyKey key)
    {
        try { return device.Properties[key]?.Value; }
        catch (Exception) { return null; }
    }

    /// <summary>Called by Windows on a thread of its own, which must get back at once.</summary>
    private void SomethingChanged()
    {
        lock (_gate)
        {
            if (!_isDisposed) _settled.Change(SettleMilliseconds, Timeout.Infinite);
        }
    }

    private void Settled()
    {
        lock (_gate)
        {
            if (_isDisposed) return;
        }
        LookAgain();
        Changed?.Invoke();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_isDisposed) return;
            _isDisposed = true;
        }
        // Outside the lock: Windows waits here for a message that is on its way.
        try { _watched?.UnregisterEndpointNotificationCallback(_listener); }
        catch (Exception) { /* the sound service is gone, and its messages with it */ }
        _watched?.Dispose();
        _settled.Dispose();
    }

    /// <summary>What Windows calls when sound devices change.</summary>
    private sealed class Listener(Action changed) : IMMNotificationClient
    {
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) => changed();
        public void OnDeviceAdded(string pwstrDeviceId) => changed();
        public void OnDeviceRemoved(string deviceId) => changed();
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) => changed();
        /// <summary>Volume and the like: nothing Thambi decides by.</summary>
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }
}
