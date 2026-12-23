using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class DockLayout
{
    internal bool Horizontal
    {
        get; private set;
    }
    internal float Ratio { get; set; } = 0.5f;
    internal DockLayout? First
    {
        get; private set;
    }
    internal DockLayout? Second
    {
        get; private set;
    }
    internal List<string> Panels { get; } = [];
    internal string Active { get; set; } = "";
    internal bool IsGroup => First == null;

    internal static DockLayout Standard()
    {
        return Preset(0.61f, 0.59f, Group("subtitles", "styles", "effects", "assets", "speechAnalysis"));
    }

    internal static DockLayout Timing()
    {
        return Preset(0.46f, 0.59f, Group("subtitles", "styles", "effects", "assets", "speechAnalysis"));
    }

    internal static DockLayout Effects()
    {
        var controls = Group("subtitles", "styles", "effects");
        controls.Active = "effects";
        return Preset(0.66f, 0.48f, controls);
    }

    private static DockLayout Preset(float vertical, float horizontal, DockLayout controls)
    {
        var upper = Split(true, horizontal, Group("preview"), controls);
        return Split(false, vertical, upper, Group("timeline"));
    }

    internal static DockLayout Group(params string[] panels)
    {
        var group = new DockLayout { Active = panels[0] };
        group.Panels.AddRange(panels);
        return group;
    }

    private static DockLayout Split(bool horizontal, float ratio, DockLayout first, DockLayout second)
    {
        return new()
        {
            Horizontal = horizontal,
            Ratio = ratio,
            First = first,
            Second = second
        };
    }

    internal IEnumerable<DockLayout> Groups()
    {
        return IsGroup ? [this] : First!.Groups().Concat(Second!.Groups());
    }

    internal DockLayout? Remove(string panel)
    {
        if (IsGroup)
        {
            Panels.Remove(panel);
            if (Active == panel)
            {
                Active = Panels.FirstOrDefault() ?? "";
            }
            return Panels.Count == 0 ? null : this;
        }
        var first = First!.Remove(panel);
        var second = Second!.Remove(panel);
        if (first == null || second == null)
        {
            return first ?? second;
        }
        First = first;
        Second = second;
        return this;
    }

    internal DockLayout Dock(string panel, DockLayout group, string edge)
    {
        if (!Groups().Contains(group))
        {
            return this;
        }
        if (group.Panels.Contains(panel))
        {
            if (edge == "tab")
            {
                group.Active = panel;
                return this;
            }
            if (group.Panels.Count == 1)
            {
                return this;
            }
        }
        var root = Remove(panel) ?? Group(panel);
        if (edge == "tab")
        {
            group.Panels.Add(panel);
            group.Active = panel;
        }
        else
        {
            var oldGroup = Group(group.Panels.ToArray());
            oldGroup.Active = group.Active;
            group.Panels.Clear();
            var leading = edge is "left" or "top";
            var added = Group(panel);
            group.First = leading ? added : oldGroup;
            group.Second = leading ? oldGroup : added;
            group.Horizontal = edge is "left" or "right";
            group.Ratio = 0.5f;
        }
        return root;
    }

    internal JsonObject Save()
    {
        return IsGroup ? new()
        {
            ["panels"] = WorkbenchData.List(Panels),
            ["active"] = Active
        } :
            new()
            {
                ["horizontal"] = Horizontal,
                ["ratio"] = Ratio,
                ["first"] = First!.Save(),
                ["second"] = Second!.Save()
            };
    }

    internal static DockLayout Read(JsonObject value)
    {
        if (value["panels"] is JsonArray panels)
        {
            var group = Group(panels.Select(p => p!.ToString()).ToArray());
            if (!group.Panels.All(WorkbenchScreen.Names.ContainsKey))
            {
                throw new FormatException("Unknown workbench panel.");
            }
            var active = value.Text("active");
            if (group.Panels.Contains(active))
            {
                group.Active = active;
            }
            return group;
        }
        var ratio = Math.Clamp((float)value.Number("ratio", 0.5), 0.15f, 0.85f);
        return Split(value.Flag("horizontal"), ratio,
            Read((JsonObject)value["first"]!), Read((JsonObject)value["second"]!));
    }
}
