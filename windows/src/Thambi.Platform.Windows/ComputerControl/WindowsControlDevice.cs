using System.Diagnostics;
using System.Windows.Automation;
using Thambi.Core;
using Thambi.Core.ComputerControl;
using Thambi.Core.Pointing;
using Thambi.Platform.Windows.Input;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.ComputerControl;

/// <summary>
/// The screen, the mouse, the keyboard and UI Automation behind "do it for me". Names and labels are
/// read, never what a text field holds. Every UI Automation call is limited in time: a program that
/// does not answer cannot stall a step.
/// </summary>
internal sealed class WindowsControlDevice(IScreenCapturer capturer, int screenshotMaxDimension, IThambiLog log) : IControlDevice
{
    public Task<IReadOnlyList<ScreenCapture>> CaptureAsync(CancellationToken cancellationToken) => capturer.CaptureAllAsync(screenshotMaxDimension, cancellationToken);

    public ControlApp? FrontApp => OpenWindows.AppOf(GetForegroundWindow());

    private static IntPtr WindowAt(PointD point)
    {
        var hwnd = WindowFromPoint(new POINT { X = (int)point.X, Y = (int)point.Y });
        return hwnd == IntPtr.Zero ? hwnd : GetAncestor(hwnd, GA_ROOT);
    }

    public ControlApp? AppAt(PointD point) => OpenWindows.AppOf(WindowAt(point));
    public bool IsCoveredByOwnWindow(PointD point) => AppAt(point)?.IsOwn == true;

    public async Task HandKeyboardBackAsync(CancellationToken cancellationToken)
    {
        if (FrontApp?.IsOwn != true) return;
        var next = OpenWindows.FrontToBack().FirstOrDefault(w => OpenWindows.AppOf(w) is { IsOwn: false });
        if (next == IntPtr.Zero) return;
        SetForegroundWindow(next);
        await Task.Delay(350, cancellationToken).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- UI Automation

    private T Bounded<T>(Func<T> read, T fallback, int milliseconds = 500)
    {
        try
        {
            var task = Task.Run(read);
            return task.Wait(milliseconds) ? task.Result : fallback;
        }
        catch (Exception error)
        {
            log.Info($"Accessibility did not answer: {error.GetBaseException().GetType().Name}");
            return fallback;
        }
    }

    private static readonly Dictionary<int, string> Roles = new()
    {
        [ControlType.Button.Id] = "button", [ControlType.SplitButton.Id] = "button", [ControlType.Edit.Id] = "text field", [ControlType.Document.Id] = "document",
        [ControlType.MenuItem.Id] = "menu item", [ControlType.ComboBox.Id] = "combo box", [ControlType.CheckBox.Id] = "checkbox", [ControlType.RadioButton.Id] = "option",
        [ControlType.Hyperlink.Id] = "link", [ControlType.Text.Id] = "text", [ControlType.Image.Id] = "image", [ControlType.ListItem.Id] = "list item",
        [ControlType.TreeItem.Id] = "tree item", [ControlType.TabItem.Id] = "tab", [ControlType.Slider.Id] = "slider", [ControlType.DataItem.Id] = "row",
    };

    private static readonly HashSet<int> Clickable =
    [
        ControlType.Button.Id, ControlType.SplitButton.Id, ControlType.Edit.Id, ControlType.MenuItem.Id, ControlType.ComboBox.Id, ControlType.CheckBox.Id, ControlType.RadioButton.Id,
        ControlType.Hyperlink.Id, ControlType.ListItem.Id, ControlType.TreeItem.Id, ControlType.TabItem.Id, ControlType.Slider.Id,
    ];

    private static string? Short(string? text)
    {
        var trimmed = text?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed.Length > 60 ? trimmed[..60] : trimmed;
    }

    public ControlElement ElementAt(PointD point) => Bounded(() =>
    {
        var element = AutomationElement.FromPoint(new System.Windows.Point(point.X, point.Y));
        var current = element.Current;
        // The text inside a button answers for the button.
        if (current.ControlType == ControlType.Text && TreeWalker.ControlViewWalker.GetParent(element) is { } parent && Clickable.Contains(parent.Current.ControlType.Id)) current = parent.Current;
        return new ControlElement(Roles.GetValueOrDefault(current.ControlType.Id), Short(current.Name), current.IsPassword);
    }, new ControlElement(null, null), 700);

    /// <summary>When Windows can't say, the answer is yes: typing into a password field is the worse mistake.</summary>
    public bool IsPasswordFocused => Bounded(() => AutomationElement.FocusedElement?.Current.IsPassword ?? false, true);

    public bool IsTextBoxFocused => Bounded(() => AutomationElement.FocusedElement is { } focused
        && focused.Current.ControlType is var type && (type == ControlType.Edit || type == ControlType.Document || type == ControlType.ComboBox), false);

    private static IntPtr WindowOf(ControlApp app)
    {
        var front = GetForegroundWindow();
        return OpenWindows.AppOf(front)?.Id == app.Id ? front : OpenWindows.FrontToBack().FirstOrDefault(w => OpenWindows.AppOf(w)?.Id == app.Id);
    }

    /// <summary>Breadth first through a window, with the properties fetched in one go for each level.</summary>
    private static IEnumerable<AutomationElement> Walk(IntPtr hwnd, int maximumVisited, TimeSpan time, Func<AutomationElement, bool>? mayDescend = null)
    {
        var request = new CacheRequest();
        request.Add(AutomationElement.NameProperty);
        request.Add(AutomationElement.ControlTypeProperty);
        request.Add(AutomationElement.BoundingRectangleProperty);
        request.Add(AutomationElement.IsOffscreenProperty);
        request.Add(AutomationElement.IsPasswordProperty);
        var clock = Stopwatch.StartNew();
        var queue = new Queue<AutomationElement>();
        queue.Enqueue(AutomationElement.FromHandle(hwnd));
        var visited = 0;
        while (queue.Count > 0 && visited < maximumVisited && clock.Elapsed < time)
        {
            var parent = queue.Dequeue();
            AutomationElementCollection children;
            using (request.Activate()) children = parent.FindAll(TreeScope.Children, Condition.TrueCondition);
            foreach (AutomationElement child in children)
            {
                if (visited++ >= maximumVisited) yield break;
                yield return child;
                if (mayDescend?.Invoke(child) ?? true) queue.Enqueue(child);
            }
        }
    }

    public IReadOnlyList<ScreenControl> Controls(ControlApp app, int limit)
    {
        var hwnd = WindowOf(app);
        if (hwnd == IntPtr.Zero) return [];
        return Bounded<IReadOnlyList<ScreenControl>>(() =>
        {
            var controls = new List<ScreenControl>();
            foreach (var element in Walk(hwnd, 600, TimeSpan.FromMilliseconds(600)))
            {
                var current = element.Cached;
                if (current.IsOffscreen || current.IsPassword || !Clickable.Contains(current.ControlType.Id) || Short(current.Name) is not { } name) continue;
                var bounds = current.BoundingRectangle;
                if (bounds.IsEmpty || bounds.Width <= 2 || bounds.Height <= 2) continue;
                controls.Add(new ScreenControl(name, Roles.GetValueOrDefault(current.ControlType.Id, "control"), new PointD(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2)));
                if (controls.Count >= limit) break;
            }
            return controls;
        }, [], 1500);
    }

    /// <summary>The page's own address when the browser offers it, else what its address bar shows.</summary>
    public string? WebAddress(ControlApp app)
    {
        var hwnd = WindowOf(app);
        if (hwnd == IntPtr.Zero) return null;
        return Bounded<string?>(() =>
        {
            string? addressBar = null;
            static string? ValueOf(AutomationElement element) => element.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) ? ((ValuePattern)pattern).Current.Value : null;
            // The page's contents are never walked: only the browser's own frame.
            foreach (var element in Walk(hwnd, 400, TimeSpan.FromMilliseconds(500), e => e.Cached.ControlType != ControlType.Document))
            {
                if (element.Cached.ControlType == ControlType.Document && !element.Cached.IsOffscreen && ValueOf(element) is { Length: > 0 } address && ControlRules.Host(address) is not null) return address;
                if (element.Cached.ControlType == ControlType.Edit && addressBar is null && element.Cached.Name.Contains("address", StringComparison.OrdinalIgnoreCase)) addressBar = ValueOf(element);
            }
            return addressBar;
        }, null, 1200);
    }

    // ---------------------------------------------------------------- opening apps

    private readonly object _appsGate = new();
    private List<InstalledApp>? _apps;

    /// <summary>Everything in the Start menu, desktop programs and Store apps alike. Only names from that list can be opened, never a path.</summary>
    public InstalledApp? FindApp(string name)
    {
        var wanted = name.Trim();
        if (wanted.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) wanted = wanted[..^4];
        if (wanted.Length == 0 || wanted.IndexOfAny(['\\', '/', ':', '"']) >= 0) return null;
        List<InstalledApp> apps;
        lock (_appsGate) apps = _apps ??= Bounded(ReadApps, [], 4000);
        return apps.FirstOrDefault(a => a.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase))
            // "chrome" for "Google Chrome", "word" for "Microsoft Word", when only one app ends that way.
            ?? (apps.Where(a => a.Name.EndsWith(" " + wanted, StringComparison.OrdinalIgnoreCase)).Take(2).ToList() is [var only] ? only : null);
    }

    private static List<InstalledApp> ReadApps()
    {
        var apps = new List<InstalledApp>();
        // The shell's own list of apps; it needs a single-threaded apartment.
        var thread = new Thread(() =>
        {
            try
            {
                if (Type.GetTypeFromProgID("Shell.Application") is not { } type || Activator.CreateInstance(type) is not { } created) return;
                dynamic shell = created;
                foreach (var item in shell.NameSpace("shell:AppsFolder").Items())
                {
                    string title = item.Name, id = item.Path;
                    if (title.Length > 0 && id.Length > 0 && !title.Contains("uninstall", StringComparison.OrdinalIgnoreCase)) apps.Add(new InstalledApp(title, ProcessHint(id), id));
                }
            }
            catch (Exception) { /* no list: nothing can be opened by name, and the task says so */ }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join(3500);
        return apps;
    }

    /// <summary>The program behind a Start menu entry, as far as its id tells, for the blocked list.</summary>
    internal static string? ProcessHint(string id)
    {
        if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return Path.GetFileNameWithoutExtension(id.Replace('\\', '/').Split('/')[^1]).ToLowerInvariant();
        string[][] known =
        [
            ["immersivecontrolpanel", "systemsettings"], ["controlpanel", "control"], ["windowsterminal", "windowsterminal"], ["powershell", "powershell"], ["rundialog", "run"],
            ["sechealthui", "sechealthui"], ["administrativetools", "mmc"], ["microsoft.windows.shell", "run"], ["canonicalgroup", "wsl"], ["linux", "wsl"], [".msc", "mmc"], [".bat", "cmd"], [".cmd", "cmd"],
        ];
        return known.FirstOrDefault(k => id.Contains(k[0], StringComparison.OrdinalIgnoreCase))?[1];
    }

    public async Task<OpenResult> OpenAsync(InstalledApp app, CancellationToken cancellationToken)
    {
        try
        {
            using var started = Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true, ArgumentList = { "shell:AppsFolder\\" + app.Launch } });
        }
        catch (Exception error)
        {
            log.Warn($"Could not open an app: {error.GetType().Name}");
            return OpenResult.Failed;
        }
        for (var attempt = 0; attempt < 10; attempt++)
        {
            await Task.Delay(attempt == 0 ? 600 : 350, cancellationToken).ConfigureAwait(false);
            if (IsWindowOf(GetForegroundWindow(), app))
            {
                await Task.Delay(450, cancellationToken).ConfigureAwait(false);
                return OpenResult.InFront;
            }
            // Windows does not always let a background program bring another one forward: ask again, the allowed way.
            if (attempt is 3 or 6 && OpenWindows.FrontToBack().FirstOrDefault(w => IsWindowOf(w, app)) is var window && window != IntPtr.Zero)
            {
                InputSender.EarnForeground();
                SetForegroundWindow(window);
            }
        }
        return OpenResult.NotInFront;
    }

    private static bool IsWindowOf(IntPtr hwnd, InstalledApp app) => OpenWindows.AppOf(hwnd) is { IsOwn: false } owner
        && (owner.Name.Equals(app.Name, StringComparison.OrdinalIgnoreCase)
            || (app.Process is not null && owner.Process == app.Process)
            || OpenWindows.TitleOf(hwnd).EndsWith(app.Name, StringComparison.OrdinalIgnoreCase));

    // ---------------------------------------------------------------- acting

    public Task ClickAsync(PointD point, bool isDouble, CancellationToken cancellationToken) => InputSender.ClickAsync(point, isDouble, cancellationToken);
    public Task ScrollAsync(PointD point, ScrollDirection direction, int amount, CancellationToken cancellationToken) => InputSender.ScrollAsync(point, direction, amount, cancellationToken);
    public Task<bool> TypeAsync(string text, bool oneKeyAtATime, CancellationToken cancellationToken) => InputSender.TypeAsync(text, oneKeyAtATime, cancellationToken);
    public Task PressAsync(ControlKeyCombo combo, CancellationToken cancellationToken)
    {
        InputSender.Press(combo);
        return Task.CompletedTask;
    }
}
