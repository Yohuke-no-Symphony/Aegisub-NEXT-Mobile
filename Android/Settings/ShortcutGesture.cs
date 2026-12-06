using Android.Views;

namespace AegiNext.Mobile.AndroidApp;

internal static class ShortcutGesture
{
    private static readonly IReadOnlyDictionary<string, string> Keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["return"] = "Enter", ["enter"] = "Enter", ["backspace"] = "Back", ["back"] = "Back", ["delete"] = "Delete",
        ["esc"] = "Escape", ["escape"] = "Escape", ["space"] = "Space", ["tab"] = "Tab", ["left"] = "Left", ["right"] = "Right",
        ["up"] = "Up", ["down"] = "Down", ["home"] = "Home", ["end"] = "End", ["pageup"] = "PageUp", ["pagedown"] = "PageDown",
        [","] = "OemComma", ["."] = "OemPeriod", ["="] = "OemPlus", ["-"] = "OemMinus", ["/"] = "OemQuestion",
        [";"] = "OemSemicolon", ["["] = "OemOpenBrackets", ["]"] = "OemCloseBrackets", ["'"] = "OemQuotes", ["\\"] = "OemPipe", ["`"] = "OemTilde"
    };

    internal static string? Normalize(string raw)
    {
        var text = raw.Trim();
        if (text.Length == 0)
        {
            return "";
        }
        if (text.Length > 128 || text.Contains('\r') || text.Contains('\n'))
        {
            return null;
        }
        if (text == "+" || text.EndsWith("++", StringComparison.Ordinal))
        {
            text = text[..^1] + "OemPlus";
        }
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        var modifiers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in parts[..^1])
        {
            var modifier = part.ToLowerInvariant() switch
            {
                "cmdorctrl" or "cmd" or "command" or "meta" => "CmdOrCtrl",
                "ctrl" or "control" => "Control",
                "alt" or "option" or "opt" => "Alt",
                "shift" => "Shift",
                _ => null
            };
            if (modifier is null || !modifiers.Add(modifier))
            {
                return null;
            }
        }
        var name = KeyName(parts[^1]);
        return name is null ? null : Join(name, modifiers.Contains("CmdOrCtrl"), modifiers.Contains("Control"),
            modifiers.Contains("Alt"), modifiers.Contains("Shift"));
    }

    internal static string? FromKey(KeyEvent key, bool controlAsCommand = true)
    {
        var name = key.KeyCode switch
        {
            Keycode.DpadLeft => "Left", Keycode.DpadRight => "Right", Keycode.DpadUp => "Up", Keycode.DpadDown => "Down",
            Keycode.MoveHome => "Home", Keycode.MoveEnd => "End", Keycode.Enter or Keycode.NumpadEnter => "Enter",
            Keycode.Del => "Back", Keycode.ForwardDel => "Delete", Keycode.Comma => "OemComma", Keycode.Period => "OemPeriod",
            Keycode.Equals or Keycode.Plus => "OemPlus", Keycode.Minus => "OemMinus", Keycode.Slash => "OemQuestion",
            Keycode.Semicolon => "OemSemicolon", Keycode.LeftBracket => "OemOpenBrackets", Keycode.RightBracket => "OemCloseBrackets",
            Keycode.Apostrophe => "OemQuotes", Keycode.Backslash => "OemPipe", Keycode.Grave => "OemTilde",
            >= Keycode.Num0 and <= Keycode.Num9 => "D" + (key.KeyCode - Keycode.Num0),
            _ => KeyName(key.KeyCode.ToString())
        };
        return name is null ? null : Join(name, key.IsMetaPressed || key.IsCtrlPressed && controlAsCommand,
            key.IsCtrlPressed && (!controlAsCommand || key.IsMetaPressed), key.IsAltPressed, key.IsShiftPressed);
    }

    private static string? KeyName(string text)
    {
        if (Keys.TryGetValue(text, out var name))
        {
            return name;
        }
        name = Keys.Values.FirstOrDefault(value => string.Equals(value, text, StringComparison.OrdinalIgnoreCase));
        if (name is not null)
        {
            return name;
        }
        if (text.Length == 1 && char.IsAsciiLetter(text[0]))
        {
            return text.ToUpperInvariant();
        }
        if (text.Length == 1 && char.IsAsciiDigit(text[0]) ||
            text.Length == 2 && text[0] is 'd' or 'D' && char.IsAsciiDigit(text[1])) { return "D" + text[^1]; }
        return text.Length > 1 && text[0] is 'f' or 'F' && int.TryParse(text.AsSpan(1), out var function) && function is >= 1 and <= 12
            ? "F" + function : null;
    }

    private static string Join(string name, bool command, bool control, bool alt, bool shift) =>
        (command ? "CmdOrCtrl+" : "") + (control ? "Control+" : "") + (alt ? "Alt+" : "") + (shift ? "Shift+" : "") + name;
}
