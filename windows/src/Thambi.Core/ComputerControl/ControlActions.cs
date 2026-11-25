using System.Text.Json;
using System.Text.RegularExpressions;

namespace Thambi.Core.ComputerControl;

// One step of "do it for me" (ComputerControl.swift). Coordinates are in the screenshot's pixels.

public enum ScrollDirection { Up, Down, Left, Right }

public abstract record ControlAction
{
    public sealed record Click(int X, int Y, string Target, bool IsDouble = false) : ControlAction;
    public sealed record Type(string Text) : ControlAction;
    public sealed record Key(string Combo) : ControlAction;
    public sealed record Scroll(int X, int Y, ScrollDirection Direction, int Amount) : ControlAction;
    public sealed record OpenApp(string Name) : ControlAction;
    public sealed record Wait : ControlAction;
    public sealed record Done(string Say) : ControlAction;
    public sealed record Cannot(string Say) : ControlAction;
    /// <summary>The words were a question, not something to do: answer it the normal way.</summary>
    public sealed record NotATask : ControlAction;

    /// <summary>A click changes the screen in ways only a fresh look can confirm, so it never ends a task unseen.</summary>
    public bool NeedsALookAfter => this is Click or Scroll;
    public bool IsFinal => this is Done or Cannot or NotATask;
}

/// <param name="Why">One line, shown small on the approval card.</param>
/// <param name="Note">The model's memo to itself, handed back on the next step.</param>
/// <param name="Finish">What to say if every step of this reply works, so no second look is needed.</param>
public sealed record ControlDecision(ControlAction Action, string Why = "", string Note = "", string Finish = "");

/// <summary>How often Thambi asks before acting.</summary>
public enum ControlApprovalMode
{
    /// <summary>Every step waits for Enter (the safe default).</summary>
    EveryStep,
    /// <summary>The first step waits; the rest of that task runs on its own, except risky steps.</summary>
    OncePerTask,
    /// <summary>Nothing waits. Risky steps (Send, Delete, Pay...) still ask.</summary>
    Never,
}

/// <summary>A key press, as Windows virtual keys.</summary>
public sealed record ControlKeyCombo(int VirtualKey, bool Control, bool Shift, bool Alt, bool Windows, string DisplayName)
{
    private static readonly Dictionary<string, (int Code, string Name)> Named = MakeNames();

    private static Dictionary<string, (int, string)> MakeNames()
    {
        var names = new Dictionary<string, (int, string)>
        {
            ["return"] = (0x0D, "Enter"), ["enter"] = (0x0D, "Enter"), ["tab"] = (0x09, "Tab"), ["space"] = (0x20, "Space"),
            ["backspace"] = (0x08, "Backspace"), ["delete"] = (0x2E, "Delete"), ["del"] = (0x2E, "Delete"),
            ["escape"] = (0x1B, "Escape"), ["esc"] = (0x1B, "Escape"), ["up"] = (0x26, "Up"), ["down"] = (0x28, "Down"),
            ["left"] = (0x25, "Left"), ["right"] = (0x27, "Right"), ["pageup"] = (0x21, "Page Up"), ["pagedown"] = (0x22, "Page Down"),
            ["home"] = (0x24, "Home"), ["end"] = (0x23, "End"), [";"] = (0xBA, ";"), ["="] = (0xBB, "="), [","] = (0xBC, ","),
            ["-"] = (0xBD, "-"), ["."] = (0xBE, "."), ["/"] = (0xBF, "/"), ["`"] = (0xC0, "`"), ["["] = (0xDB, "["), ["\\"] = (0xDC, "\\"),
            ["]"] = (0xDD, "]"), ["'"] = (0xDE, "'"),
        };
        for (var c = 'a'; c <= 'z'; c++) names[c.ToString()] = (char.ToUpperInvariant(c), char.ToUpperInvariant(c).ToString());
        for (var c = '0'; c <= '9'; c++) names[c.ToString()] = (c, c.ToString());
        for (var f = 1; f <= 12; f++) names["f" + f] = (0x70 + f - 1, "F" + f);
        return names;
    }

    /// <summary>Parses "ctrl+shift+n", "Return", "alt + f4". Null for anything it doesn't know.</summary>
    public static ControlKeyCombo? Parse(string raw)
    {
        var text = raw.ToLowerInvariant().Replace(" ", "");
        var parts = text.Split('+').ToList();
        // "ctrl++" means Control and the plus key, which sits on "=".
        if (text.EndsWith("++", StringComparison.Ordinal)) parts = [.. parts.Where(p => p.Length > 0), "="];
        if (parts.Count == 0 || !Named.TryGetValue(parts[^1], out var key)) return null;
        bool control = false, shift = false, alt = false, windows = false;
        foreach (var modifier in parts.Take(parts.Count - 1))
        {
            switch (modifier)
            {
                case "ctrl" or "control": control = true; break;
                case "shift": shift = true; break;
                case "alt": alt = true; break;
                case "win" or "windows" or "super" or "cmd" or "command": windows = true; break;
                default: return null;
            }
        }
        var names = new List<string>();
        if (windows) names.Add("Windows");
        if (control) names.Add("Ctrl");
        if (alt) names.Add("Alt");
        if (shift) names.Add("Shift");
        names.Add(key.Name);
        return new ControlKeyCombo(key.Code, control, shift, alt, windows, string.Join(" + ", names));
    }

    private bool Is(string name, bool control = false, bool shift = false, bool alt = false) =>
        VirtualKey == Named[name].Code && Control == control && Shift == shift && Alt == alt;

    /// <summary>Shortcuts Thambi never presses: they delete for good, run things, lock, sign out or open system places.</summary>
    public bool IsForbidden =>
        // Windows + anything: Run, Settings, the admin menu, lock, the emoji panel that swallows typing.
        Windows
        // Ctrl + Alt is AltGr on many keyboards, and Thambi's own shortcut.
        || (Control && Alt)
        // Delete without the Recycle Bin, Task Manager, "run as administrator", the Start menu.
        || Is("delete", shift: true) || Is("escape", control: true, shift: true) || Is("enter", control: true, shift: true) || Is("escape", control: true);

    /// <summary>Shortcuts that always ask first, whatever the approval setting.</summary>
    public bool IsRisky =>
        Is("f4", alt: true) || Is("w", control: true) || Is("w", control: true, shift: true) || Is("q", control: true) || Is("enter", control: true)
        || Is("delete") || Is("d", control: true) || Is("delete", control: true) || Is("delete", control: true, shift: true);

    public bool IsEnter => VirtualKey == Named["enter"].Code;
}

/// <summary>What is known about the place an action would land.</summary>
public sealed record ControlTarget
{
    public string? AppName { get; init; }
    /// <summary>The program's file name without ".exe", lower case ("chrome").</summary>
    public string? Process { get; init; }
    /// <summary>"button", "edit" ... in plain words.</summary>
    public string? ElementRole { get; init; }
    public string? ElementLabel { get; init; }
    public bool IsSecureField { get; init; }
    public bool IsOwnApp { get; init; }
    /// <summary>It runs with administrator rights, which Thambi does not have and will not ask for.</summary>
    public bool IsElevated { get; init; }
}

/// <summary>One named control in the front window, with its centre in screenshot pixels.</summary>
public sealed record NamedControl(string Name, int X, int Y, string Role = "");

/// <summary>Reading the model's reply.</summary>
public static class ControlReply
{
    public static ControlDecision? Parse(string reply) => LastObject(reply) is { } payload ? Decision(payload) : null;

    /// <summary>The certain follow-ups attached with "then": keys, typing and single clicks on named controls, four at most.</summary>
    public static IReadOnlyList<ControlAction> FollowUps(string reply)
    {
        var actions = new List<ControlAction>();
        if (LastObject(reply) is not { } payload || !payload.TryGetProperty("then", out var then) || then.ValueKind != JsonValueKind.Array) return actions;
        foreach (var item in then.EnumerateArray().Take(4))
        {
            var action = item.ValueKind == JsonValueKind.Object ? Decision(item)?.Action : null;
            if (action is ControlAction.Type or ControlAction.Key or ControlAction.Click { IsDouble: false, Target.Length: > 0 }) actions.Add(action);
            else break;
        }
        return actions;
    }

    private static ControlDecision? Decision(JsonElement payload)
    {
        string Text(string key) => payload.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : "";
        string Clipped(string key, int limit) => Text(key) is var text && text.Length > limit ? text[..limit] : text;
        int? Number(string key)
        {
            if (!payload.TryGetProperty(key, out var value)) return null;
            var number = value.ValueKind switch
            {
                JsonValueKind.Number => value.GetDouble(),
                JsonValueKind.String when int.TryParse(value.GetString(), out var parsed) => parsed,
                _ => double.NaN,
            };
            return double.IsNaN(number) || Math.Abs(number) > 100_000 ? null : (int)Math.Round(number, MidpointRounding.AwayFromZero);
        }

        var kind = Text("action").ToLowerInvariant();
        ControlAction? action = null;
        switch (kind)
        {
            case "click" or "double_click" or "doubleclick":
                if (Number("x") is >= 0 and var x && Number("y") is >= 0 and var y) action = new ControlAction.Click(x, y, Clipped("target", 80), kind != "click");
                break;
            case "type":
                // Not trimmed: a leading or trailing space or line break can be intended.
                if (payload.TryGetProperty("text", out var typed) && typed.ValueKind == JsonValueKind.String && typed.GetString() is { Length: > 0 } text) action = new ControlAction.Type(text);
                break;
            case "key":
                if (Text("key") is { Length: > 0 } combo) action = new ControlAction.Key(combo);
                break;
            case "scroll":
                if (Enum.TryParse<ScrollDirection>(Text("direction"), ignoreCase: true, out var direction) && !int.TryParse(Text("direction"), out _))
                    action = new ControlAction.Scroll(Number("x") ?? -1, Number("y") ?? -1, direction, Math.Clamp(Number("amount") ?? 3, 1, 10));
                break;
            case "open_app" or "openapp":
                if (Text("app") is { Length: > 0 and <= 60 } app) action = new ControlAction.OpenApp(app);
                break;
            case "wait": action = new ControlAction.Wait(); break;
            case "done": action = new ControlAction.Done(Clipped("say", 240)); break;
            case "cannot": action = new ControlAction.Cannot(Clipped("say", 240)); break;
            case "not_a_task": action = new ControlAction.NotATask(); break;
        }
        return action is null ? null : new ControlDecision(action, Clipped("why", 140), Clipped("note", 240), Clipped("finish", 240));
    }

    /// <summary>If the model corrected itself and wrote more than one object, the last is what it meant.</summary>
    private static JsonElement? LastObject(string text)
    {
        JsonElement? last = null;
        int depth = 0, start = 0;
        bool isInside = false, isEscaped = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (isInside)
            {
                if (isEscaped) isEscaped = false;
                else if (c == '\\') isEscaped = true;
                else if (c == '"') isInside = false;
                continue;
            }
            if (c == '"' && depth > 0) isInside = true;
            else if (c == '{' && depth++ == 0) start = i;
            else if (c == '}' && depth > 0 && --depth == 0)
            {
                try
                {
                    using var document = JsonDocument.Parse(text[start..(i + 1)]);
                    if (document.RootElement.TryGetProperty("action", out var action) && action.ValueKind == JsonValueKind.String) last = document.RootElement.Clone();
                }
                catch (JsonException) { /* not an object after all */ }
            }
        }
        return last;
    }

    /// <summary>The bare name of a control from the model's words: "the 5 button in Calculator" is "5".</summary>
    public static string ControlName(string target)
    {
        var name = Regex.Replace(target.ToLowerInvariant(), @"\s+(in|on|of|at)\s+.*$", "");
        name = Regex.Replace(name, @"\([^)]*\)", " ");
        name = Regex.Replace(name, @"\b(the|button|key|icon|tab|menu item|menu|link|checkbox|field|toolbar)\b", " ");
        name = Regex.Replace(name, "[\"“”'‘’]", "");
        return string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
