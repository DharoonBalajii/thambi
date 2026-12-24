using System.Text.Json;
using Thambi.Core.Privacy;
using static Thambi.Core.Privacy.PrivateMode;

namespace Thambi.Core.Tests;

/// <summary>Private mode, against the table the Mac is tested with.</summary>
public class PrivateModeTests
{
    private static readonly JsonElement Table = DoorTables.Read("private-mode.json");

    private static Item ItemOf(string? id) => Items.Single(item => Id(item) == id);

    private static List<string> Ids(IEnumerable<Item> items) => Items.Where(item => items.Contains(item)).Select(Id).ToList();

    private static List<string> Ids(JsonElement names) => Ids(names.EnumerateArray().Select(name => ItemOf(name.GetString())).ToList());

    [Fact]
    public void SavedText_IsReadTheSameOnBothSides()
    {
        foreach (var row in DoorTables.Rows(Table, "texts"))
        {
            var text = row.GetProperty("text").GetString();
            var (state, wasDamaged) = PrivateMode.Read(text);
            Assert.True(row.GetProperty("isOn").GetBoolean() == state.IsOn, $"\"{text}\" is on: {state.IsOn}");
            Assert.True(row.GetProperty("damaged").GetBoolean() == wasDamaged, $"\"{text}\" is damaged: {wasDamaged}");
            Assert.Equal(Ids(row.GetProperty("before")), Ids(state.Before ?? new HashSet<Item>()));

            var (again, damagedAgain) = PrivateMode.Read(TextFor(state));
            Assert.False(damagedAgain);
            Assert.Equal(state.IsOn, again.IsOn);
            Assert.Equal(TextFor(state), TextFor(again));
        }
    }

    /// <summary>The settings behind the switches, as the app has them.</summary>
    private sealed class Device(IEnumerable<Item> open, string? saved)
    {
        public HashSet<Item> Open { get; } = [.. open];
        public string? Saved { get; private set; } = saved;
        /// <summary>Something was switched on while the door still said no.</summary>
        public bool OpenedTooEarly { get; private set; }
        /// <summary>Someone was told before everything was done.</summary>
        public bool ToldTooEarly { get; private set; }
        public int Told { get; private set; }
        public PrivateModeControl Control { get; private set; } = new(() => null, _ => { });
        private int _changing;

        /// <summary>A launch of Thambi with the settings as they are.</summary>
        public void Start()
        {
            Control = new PrivateModeControl(() => Saved, text => Saved = text);
            Control.Changed += () =>
            {
                Told++;
                if (_changing > 0) ToldTooEarly = true;
            };
            Control.Start(Items.ToDictionary(item => item, item => new PrivateModeControl.Part(() => Open.Contains(item), isOpen => Change(item, isOpen))));
        }

        /// <summary>What the pages do, whoever asks them: say so first, then switch.</summary>
        private void Change(Item item, bool isOpen)
        {
            _changing++;
            if (!isOpen) Open.Remove(item);
            else
            {
                Control.Opened(item);
                if (PrivateMode.Read(Saved).State.IsOn) OpenedTooEarly = true;
                Open.Add(item);
            }
            _changing--;
        }

        public void Take(string step)
        {
            switch (step)
            {
                case "start": Start(); break;
                case "switch on": Control.SetOn(true); break;
                case "switch off": Control.SetOn(false); break;
                default:
                    var words = step.Split(' ');
                    Control.Set(ItemOf(words[1]), words[0] == "open");
                    break;
            }
        }
    }

    [Fact]
    public void Stories_EndTheSameOnBothSides()
    {
        foreach (var story in DoorTables.Rows(Table, "stories"))
        {
            var device = new Device(story.GetProperty("open").EnumerateArray().Select(name => ItemOf(name.GetString())), DoorTables.Text(story, "saved"));
            var steps = DoorTables.Rows(story, "steps");
            if (steps[0].GetProperty("do").GetString() != "start") device.Start();
            for (var i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                var name = $"{story.GetProperty("name").GetString()}, step {i + 1}";
                device.Take(step.GetProperty("do").GetString()!);

                var isOn = step.GetProperty("isOn").GetBoolean();
                Assert.True(isOn == device.Control.IsOn && isOn == PrivateMode.Read(device.Saved).State.IsOn, $"{name}: on or off");
                Assert.True(Ids(step.GetProperty("open")).SequenceEqual(Ids(device.Open)), $"{name}: open is {string.Join(", ", Ids(device.Open))}");
                if (step.TryGetProperty("saved", out var saved)) Assert.True(saved.GetString() == device.Saved, $"{name}: saved is {device.Saved}");
                var notice = DoorTables.Text(step, "notice")?.Replace("{device}", "PC", StringComparison.Ordinal);
                Assert.True(notice == device.Control.Notice, $"{name}: said {device.Control.Notice}");
                Assert.False(device.OpenedTooEarly, $"{name}: nothing starts before the door is open");
                Assert.False(device.ToldTooEarly, $"{name}: nobody is told halfway");
            }
        }
    }

    [Fact]
    public void ThePageKnowsWhatPrivateModeCannotCloseYet()
    {
        var control = new PrivateModeControl(() => null, _ => { });
        control.Start(new Dictionary<Item, PrivateModeControl.Part> { [Item.CrashReports] = new(() => true, _ => { }) });
        Assert.True(control.Controls(Item.CrashReports));
        Assert.False(control.Controls(Item.ScreenEye));
        Assert.False(control.IsOpen(Item.ScreenEye));
    }

    [Fact]
    public void ADiskThatIsFull_LeavesPrivateModeAsItWas_AndSaysSo()
    {
        var saved = "off";
        var isFull = true;
        var isOpen = true;
        var control = new PrivateModeControl(() => saved, text => saved = isFull ? throw new IOException("full") : text);
        control.Start(new Dictionary<Item, PrivateModeControl.Part> { [Item.CrashReports] = new(() => isOpen, open => isOpen = open) });

        control.SetOn(true);
        Assert.False(control.IsOn);
        Assert.True(isOpen);
        Assert.Equal(CouldNotSave, control.Notice);

        isFull = false;
        control.SetOn(true);
        Assert.True(control.IsOn);
        Assert.False(isOpen);
        Assert.Null(control.Notice);
    }

    [Fact]
    public void OnePartThatFails_DoesNotKeepTheOthersOpen()
    {
        string? saved = null;
        var isOpen = true;
        var control = new PrivateModeControl(() => saved, text => saved = text);
        control.Start(new Dictionary<Item, PrivateModeControl.Part>
        {
            [Item.CloudHearing] = new(() => true, _ => throw new UnauthorizedAccessException()),
            [Item.PhoneSync] = new(() => isOpen, open => isOpen = open),
        });
        control.SetOn(true);
        Assert.True(control.IsOn);
        Assert.False(isOpen);
        Assert.Equal(CouldNotSave, control.Notice);
    }

    [Fact]
    public async Task TheWindowAndTheTray_CanPressAtTheSameTime()
    {
        var device = new Device(Items, "off");
        device.Start();
        var presses = Enumerable.Range(0, 8).Select(press => Task.Run(() =>
        {
            for (var i = 0; i < 50; i++) device.Control.SetOn((press + i) % 2 == 0);
        }));
        await Task.WhenAll(presses);
        device.Control.SetOn(false);
        // Whatever the order was, switching off put everything back.
        Assert.Equal(Ids(Items), Ids(device.Open));
        device.Control.SetOn(true);
        Assert.Empty(device.Open);
    }

    [Fact]
    public void ANotice_StaysUntilItIsRead()
    {
        var device = new Device([Item.PhoneSync], "off");
        device.Start();
        device.Control.SetOn(true);
        device.Control.Set(Item.CrashReports, open: true);
        Assert.NotNull(device.Control.Notice);
        var told = device.Told;
        device.Control.DismissNotice();
        Assert.Null(device.Control.Notice);
        Assert.Equal(told + 1, device.Told);
    }

    [Fact]
    public void PrivateMode_SpeaksPlainly()
    {
        foreach (var text in new[] { PrivateMode.Title, Explanation, StillWorks, ScreenStillSent, CouldNotRead, CouldNotSave }) DoorTables.AssertPlain(text);
        foreach (var item in Items) DoorTables.AssertPlain(EndedNotice(item, State.On(Items)));
    }
}
