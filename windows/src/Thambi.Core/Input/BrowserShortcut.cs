namespace Thambi.Core.Input;

/// <summary>Own a physical Enter press through key-up, even when focus or Ctrl changes.</summary>
public sealed class BrowserShortcut
{
    private bool _held;
    private bool _claimed;

    public bool HandleEnter(bool down, bool injected, bool controlOnly, Func<bool> tryQueue)
    {
        if (injected) return false;
        if (!down)
        {
            var consumed = _claimed;
            _held = _claimed = false;
            return consumed;
        }
        if (_held) return _claimed;
        _held = true;
        return _claimed = controlOnly && tryQueue();
    }
}
