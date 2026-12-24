using System.Text.Json;
using Thambi.Core;
using Thambi.Core.Privacy;

namespace Thambi.Services.Net;

/// <summary>
/// When each purpose was last used, to the minute, for the "What leaves this PC" page. No addresses,
/// no counts, nothing about what was sent. It has a small file of its own: the settings file tells
/// the whole app about every change, and this one changes with almost every request.
/// </summary>
public sealed class NetworkUseLog
{
    private readonly string _path;
    private readonly TimeProvider _time;
    private readonly IThambiLog _log;
    private readonly object _gate = new();
    private Dictionary<string, JsonElement>? _saved;
    private bool _isClosed;

    public NetworkUseLog(string path, TimeProvider? time = null, IThambiLog? log = null)
    {
        _path = path;
        _time = time ?? TimeProvider.System;
        _log = log ?? NullLog.Instance;
        _saved = Load(path);
    }

    /// <summary>Never throws: a note that can't be written must not stop an answer.</summary>
    public void Mark(NetworkDoor.Purpose purpose)
    {
        lock (_gate)
        {
            if (_isClosed || NetworkDoor.Remembering(purpose, _time.GetUtcNow(), _saved) is not { } changed) return;
            var json = JsonSerializer.Serialize(changed);
            _saved = Read(json);
            var temporary = $"{_path}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllText(temporary, json);
                File.Move(temporary, _path, overwrite: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"Last used could not be saved: {error.GetType().Name}");
            }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    public DateTimeOffset? LastUsed(NetworkDoor.Purpose purpose) { lock (_gate) return NetworkDoor.LastUsed(purpose, _saved); }

    /// <summary>"Erase everything" is running: a request that is still finishing must not write this
    /// file again after it is deleted.</summary>
    public void Close() { lock (_gate) _isClosed = true; }

    private static Dictionary<string, JsonElement>? Load(string path)
    {
        try { return File.Exists(path) ? Read(File.ReadAllText(path)) : null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Values that are no time at all are left for the rule to drop.</summary>
    private static Dictionary<string, JsonElement>? Read(string json)
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json); }
        catch (JsonException) { return null; }
    }
}
