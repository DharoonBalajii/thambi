using Thambi.Core.Audio;

namespace Thambi.Core.Tests;

/// <summary>Which microphone Thambi listens with, and when it may listen while it speaks.</summary>
public class MicrophoneTests
{
    private const string Array = "{DFF21BE5-F70F-11D0-B917-00A0C9223196}";
    private const string Plain = "{DFF21BE1-F70F-11D0-B917-00A0C9223196}";

    private static readonly MicrophoneFacts Lid = new("lid", "Microphone Array", "HDAUDIO", 4, Array);
    private static readonly MicrophoneFacts Jack = new("jack", "A microphone", "HDAUDIO", 4, Plain);
    private static readonly MicrophoneFacts Headset = new("headset", "Headset", "BTHHFENUM", 5, null);
    private static readonly MicrophoneFacts Desk = new("desk", "Desk microphone", "USB", 4, Plain);
    private static readonly MicrophoneFacts Program = new("program", "Virtual cable", "ROOT", 4, Plain);

    [Fact]
    public void Kinds_ComeFromWhatWindowsSays()
    {
        Assert.True(Lid.IsBuiltIn);
        Assert.True(Jack.IsBuiltIn);
        Assert.False(Headset.IsBuiltIn);
        Assert.True(Headset.IsBluetooth);
        Assert.True((Headset with { Enumerator = "BthEnum" }).IsBluetooth);
        Assert.False(Desk.IsBuiltIn);
        Assert.False(Desk.IsBluetooth);
        Assert.False(Program.IsBuiltIn);
        // Windows said nothing about it: neither.
        var unknown = new MicrophoneFacts("x", "x", null, null, null);
        Assert.False(unknown.IsBuiltIn);
        Assert.False(unknown.IsBluetooth);
        // A headset in the jack of the PC is worn, not built in.
        Assert.False((Jack with { FormFactor = 5 }).IsBuiltIn);
    }

    [Theory]
    [InlineData(@"{1}.BTHHFENUM\BTHHFPAUDIO\8&1", "BTHHFENUM")]
    [InlineData(@"{1}.USB\VID_046D&PID_0825", "USB")]
    [InlineData(@"HDAUDIO\FUNC_01", "HDAUDIO")]
    [InlineData("nothing like it", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void TheBus_IsReadFromThePathWhenItIsNotNamed(string? path, string? bus) => Assert.Equal(bus, MicrophoneFacts.BusOf(path));

    [Fact]
    public void TheLidsMicrophones_ComeFirst()
    {
        var list = MicrophoneList.From([Jack, Desk, Lid], "desk");
        Assert.Equal(["lid", "jack", "desk"], list.Devices.Select(d => d.Id));
        Assert.Equal("lid", list.BuiltIn?.Id);
        Assert.Equal("desk", list.SystemDefault?.Id);
    }

    [Fact]
    public void Automatic_LeavesABluetoothHeadsetAlone()
    {
        Assert.Equal("lid", MicrophoneList.From([Lid, Headset], "headset").Preferred("", MicrophoneChoice.Automatic)?.Id);
        Assert.Null(MicrophoneList.From([Lid, Headset], "headset").Preferred("", MicrophoneChoice.SystemDefault));
        Assert.Null(MicrophoneList.From([Lid, Desk], "desk").Preferred(null, MicrophoneChoice.Automatic));
        // Only the headset is there, so it is used.
        var alone = MicrophoneList.From([Headset], "headset");
        Assert.Null(alone.Preferred("", MicrophoneChoice.Automatic));
        Assert.Equal("headset", alone.InUse("", MicrophoneChoice.Automatic)?.Id);
        Assert.Null(MicrophoneList.Empty.InUse("", MicrophoneChoice.Automatic));
    }

    [Fact]
    public void AChosenOne_FallsBackWhenUnpluggedAndComesBack()
    {
        Assert.Equal("desk", MicrophoneList.From([Lid, Headset, Desk], "headset").Preferred("desk", MicrophoneChoice.Automatic)?.Id);
        Assert.Equal("lid", MicrophoneList.From([Lid, Headset], "headset").Preferred("desk", MicrophoneChoice.Automatic)?.Id);
        Assert.Equal("lid", MicrophoneList.From([Lid], "lid").InUse("desk", MicrophoneChoice.Automatic)?.Id);
        Assert.Equal("desk", MicrophoneList.From([Lid, Desk], "lid").Preferred("desk", MicrophoneChoice.Automatic)?.Id);
        // A headset chosen by name is what the student wants.
        Assert.Equal("headset", MicrophoneList.From([Lid, Headset], "lid").Preferred("headset", MicrophoneChoice.Automatic)?.Id);
    }

    [Fact]
    public void OneThatWouldNotOpen_IsNotTriedAgain()
    {
        var list = MicrophoneList.From([Lid, Desk], "desk");
        Assert.Null(list.Preferred("lid", MicrophoneChoice.Automatic, failedId: "lid"));
        Assert.Equal("lid", list.Preferred("", MicrophoneChoice.Automatic, failedId: "desk")?.Id);
        Assert.Equal("lid", list.Preferred("desk", MicrophoneChoice.SystemDefault, failedId: "desk")?.Id);
        Assert.Null(MicrophoneList.From([Lid], "lid").Preferred("", MicrophoneChoice.Automatic, failedId: "lid"));
        Assert.Null(MicrophoneList.From([Lid, Headset], "headset").Preferred("", MicrophoneChoice.Automatic, failedId: "lid"));
    }

    [Fact]
    public void TheLog_NamesNoDevice()
    {
        var list = MicrophoneList.From([Lid, Headset, Desk], "headset");
        Assert.Equal("the one chosen in Settings", list.LogLabel(list.With("desk"), "desk"));
        Assert.Equal("built-in microphone instead of a Bluetooth headset", list.LogLabel(list.With("lid"), ""));
        Assert.Equal("system input", list.LogLabel(null, ""));
        Assert.Equal("no microphone found", MicrophoneList.Empty.LogLabel(null, ""));
    }
}

/// <summary>"Interrupt by talking". The numbers are those of BargeInDetector on the Mac.</summary>
public class BargeInTests
{
    /// <summary>Feeds pieces of a tenth of a second and says after how many the voice stopped; 0 for never.</summary>
    private static int StoppedAfter(params double[] levels)
    {
        var detector = new BargeInDetector();
        for (var index = 0; index < levels.Length; index++)
            if (detector.Process(levels[index], 0.1)) return index + 1;
        return 0;
    }

    private static double[] Quiet(int count) => Enumerable.Repeat(0.01, count).ToArray();
    private static double[] Loud(int count) => Enumerable.Repeat(0.2, count).ToArray();

    [Fact]
    public void Talking_StopsTheVoiceOnceItGoesOn()
    {
        Assert.Equal(12, StoppedAfter([.. Quiet(8), .. Loud(6)]));
        Assert.Equal(0, StoppedAfter(Quiet(50)));
    }

    [Fact]
    public void ACough_DoesNot()
    {
        Assert.Equal(0, StoppedAfter([.. Quiet(8), .. Loud(2), .. Quiet(8), .. Loud(2), .. Quiet(8)]));
    }

    [Fact]
    public void AShortDip_IsPartOfTheSameWords()
    {
        // One quiet tenth of a second is forgiven, two are not.
        Assert.Equal(13, StoppedAfter([.. Quiet(8), .. Loud(2), .. Quiet(1), .. Loud(2)]));
        Assert.Equal(0, StoppedAfter([.. Quiet(8), .. Loud(2), .. Quiet(2), .. Loud(2)]));
    }

    [Fact]
    public void TheFirstMoment_DoesNotCount()
    {
        var detector = new BargeInDetector();
        Assert.False(detector.Process(1, 0.25));
        Assert.False(detector.Process(1, 0.125));
        Assert.Equal(0.035, detector.SpeechLevelThreshold);
        Assert.Equal(0.35, detector.RequiredSpeechSeconds);
        Assert.Equal(0.18, detector.AllowedGapSeconds);
        Assert.Equal(0.5, detector.SettleSeconds);
    }

    [Fact]
    public void Headphones_OrEchoCancelling_AreNeeded()
    {
        var own = new InputDevice("lid", "Lid", IsBuiltIn: true, IsBluetooth: false);
        Assert.Equal(BargeInSound.Works, BargeInRules.SoundFor(own, isWorn: true, takesEchoOut: false));
        Assert.Equal(BargeInSound.Works, BargeInRules.SoundFor(own, isWorn: false, takesEchoOut: true));
        Assert.Equal(BargeInSound.NeedsHeadphones, BargeInRules.SoundFor(own, isWorn: false, takesEchoOut: false));
        Assert.Equal(BargeInSound.BluetoothMicrophone, BargeInRules.SoundFor(own with { IsBluetooth = true }, isWorn: true, takesEchoOut: true));
        Assert.Equal(BargeInSound.NoMicrophone, BargeInRules.SoundFor(null, isWorn: true, takesEchoOut: true));
    }

    [Theory]
    [InlineData(1u, false)]
    [InlineData(3u, true)]
    [InlineData(5u, true)]
    [InlineData(null, false)]
    public void WhatIsWorn_IsNotHeardByTheMicrophone(uint? formFactor, bool isWorn) => Assert.Equal(isWorn, BargeInRules.IsWorn(formFactor));

    [Fact]
    public void TheMicrophone_OpensOnlyWhileTheVoiceSpeaks()
    {
        Assert.True(BargeInRules.MayOpen(isOn: true, isPrivate: false, isSpeaking: true, isListening: false));
        Assert.False(BargeInRules.MayOpen(isOn: false, isPrivate: false, isSpeaking: true, isListening: false));
        Assert.False(BargeInRules.MayOpen(isOn: true, isPrivate: true, isSpeaking: true, isListening: false));
        Assert.False(BargeInRules.MayOpen(isOn: true, isPrivate: false, isSpeaking: false, isListening: false));
        Assert.False(BargeInRules.MayOpen(isOn: true, isPrivate: false, isSpeaking: true, isListening: true));
    }

    [Fact]
    public void Settings_SaysWhyItCannotWork()
    {
        Assert.Null(BargeInRules.Problem(BargeInSound.Works, isPrivate: false));
        Assert.Contains("headphones", BargeInRules.Problem(BargeInSound.NeedsHeadphones, isPrivate: false));
        Assert.Contains("private mode", BargeInRules.Problem(BargeInSound.Works, isPrivate: true));
        Assert.NotNull(BargeInRules.Problem(BargeInSound.NoMicrophone, isPrivate: false));
        Assert.NotNull(BargeInRules.Problem(BargeInSound.BluetoothMicrophone, isPrivate: false));
    }
}
