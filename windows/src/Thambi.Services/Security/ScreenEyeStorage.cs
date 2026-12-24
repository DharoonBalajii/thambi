using Thambi.Core;
using Thambi.Core.Privacy;
using Thambi.Services.Storage;

namespace Thambi.Services.Security;

/// <summary>
/// Where "Thambi can see my screen" is saved on this PC (ScreenEyeStorage.swift on the Mac). The switch
/// is no secret. It is in Credential Manager because an ordinary settings file is much easier for
/// something else to change behind the student's back. A key file (thambi-keys.env) can't bring it
/// either: see <see cref="EnvKeyImporter"/>.
/// </summary>
public sealed class ScreenEyeStorage(ISecretStore secrets, SettingsStore settings, IThambiLog? log = null) : IScreenEyeStorage
{
    private readonly IThambiLog _log = log ?? NullLog.Instance;

    public SecretLookup ReadText()
    {
        try { return secrets.Lookup(SecretKind.ScreenEye); }
        catch (Exception error)
        {
            _log.Warn($"The screen switch could not be read: {error.GetType().Name}");
            return new SecretLookup.Unavailable(0);
        }
    }

    public bool WriteText(string text)
    {
        try
        {
            secrets.Write(SecretKind.ScreenEye, text);
            return true;
        }
        catch (Exception error)
        {
            _log.Warn($"The screen switch was not saved: {error.GetType().Name}");
            return false;
        }
    }

    public bool IsIntroduced
    {
        get => settings.Current.ScreenEyeIntroduced;
        set => Note(s => s with { ScreenEyeIntroduced = value });
    }

    public string? UnsavedOff
    {
        get => settings.Current.ScreenEyeUnsavedOff;
        set => Note(s => s with { ScreenEyeUnsavedOff = value });
    }

    public bool IsClosedLineSaid
    {
        get => settings.Current.ScreenEyeClosedLineSaid;
        set => Note(s => s with { ScreenEyeClosedLineSaid = value });
    }

    /// <summary>A full or locked disk must not keep the switch itself from changing.</summary>
    private void Note(Func<ThambiSettings, ThambiSettings> change)
    {
        try { settings.Update(change); }
        catch (Exception error) { _log.Warn($"A note about the screen switch was not saved: {error.GetType().Name}"); }
    }
}
