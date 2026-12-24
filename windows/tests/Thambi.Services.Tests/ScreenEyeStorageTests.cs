using Thambi.Core;
using Thambi.Core.Privacy;
using Thambi.Services.Security;
using Thambi.Services.Storage;

namespace Thambi.Services.Tests;

/// <summary>Where "Thambi can see my screen" is saved: the switch in the secret store, small notes about
/// it in the settings. The rules are tested in ScreenEyeTests.cs of the Core tests.</summary>
public sealed class ScreenEyeStorageTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly MemorySecrets _secrets = new();

    public void Dispose() => _folder.Dispose();

    private SettingsStore Settings() => new(_folder.File("settings.json"));

    private ScreenEyeControl Start() => new(new ScreenEyeStorage(_secrets, Settings()));

    [Fact]
    public void TheSwitch_IsInTheSecretStore_AndSurvivesARestart()
    {
        using (var eye = Start())
        {
            Assert.True(eye.IsOpenNow());
            Assert.Equal("on", _secrets.Values[SecretKind.ScreenEye]);
            Assert.True(Settings().Current.ScreenEyeIntroduced);
            eye.StudentTurnedOff(forAnHour: false);
            eye.ClosedLineWasSaid();
        }
        Assert.Equal("off", _secrets.Values[SecretKind.ScreenEye]);
        using var again = Start();
        Assert.True(again.IsClosed);
        Assert.True(again.IsClosedLineSaid);
    }

    [Fact]
    public void RemovedFromTheSecretStore_IsOff()
    {
        using (Start()) { }
        _secrets.Values.Clear();
        using var eye = Start();
        Assert.True(eye.IsClosed);
    }

    [Fact]
    public void TheSettingsFile_CannotTurnItOn()
    {
        _secrets.Write(SecretKind.ScreenEye, "off");
        File.WriteAllText(_folder.File("settings.json"), """{"screenEyeIntroduced":false,"screenEyeUnsavedOff":"on","screenEye":"on"}""");
        using var eye = Start();
        Assert.True(eye.IsClosed);
        Assert.Equal("off", _secrets.Values[SecretKind.ScreenEye]);
    }

    private sealed class BrokenSecrets : ISecretStore
    {
        public string? Read(SecretKind kind) => throw new InvalidOperationException("Credential Manager is unavailable");
        public void Write(SecretKind kind, string value) => throw new InvalidOperationException("Credential Manager is unavailable");
        public void Delete(SecretKind kind) { }
    }

    [Fact]
    public void WithoutASecretStore_ItIsOff_AndAnOffIsStillKept()
    {
        var settings = Settings();
        settings.Update(s => s with { ScreenEyeIntroduced = true });
        using (var eye = new ScreenEyeControl(new ScreenEyeStorage(new BrokenSecrets(), settings)))
        {
            Assert.True(eye.IsClosed);
            eye.StudentTurnedOn();
            Assert.False(eye.IsClosed);
            eye.StudentTurnedOff(forAnHour: false);
        }
        Assert.Equal("off", Settings().Current.ScreenEyeUnsavedOff);
        // The secret store works again and still says "on": the student's last word counts.
        _secrets.Write(SecretKind.ScreenEye, "on");
        using var again = Start();
        Assert.True(again.IsClosed);
        Assert.Equal("off", _secrets.Values[SecretKind.ScreenEye]);
        Assert.Null(Settings().Current.ScreenEyeUnsavedOff);
    }

    [Fact]
    public void AVeryLongNote_IsStillAnOff()
    {
        var settings = Settings();
        settings.Update(s => s with { ScreenEyeUnsavedOff = new string('x', 5_000) });
        Assert.Equal("off", settings.Current.ScreenEyeUnsavedOff);
    }
}
