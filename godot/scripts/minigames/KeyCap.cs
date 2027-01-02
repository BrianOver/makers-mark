using Godot;

namespace GodotClient.Minigames;

/// <summary>
/// A minigame control drawn as the key that works it (Wave 4, #1011): a keyboard cap with the live
/// key name on it, over a wooden plaque naming what it does. It is still a real button, so a click
/// does the same thing as the key.
/// </summary>
internal static class KeyCap
{
    private static readonly Color CapFace = new("dcdce2");
    private static readonly Color CapSide = new("85858f");
    private static readonly Color CapInk = new("22202a");
    private static readonly Color PlaqueFace = new("e3c08a");
    public static readonly Color PlaqueInk = new("3a2010");
    private static readonly Color PlaqueEdge = new("6e4526");

    public static Button Cap(string name, string key, float width)
    {
        var cap = new Button
        {
            Name = name,
            Text = key,
            CustomMinimumSize = new Vector2(width, 44f),
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
        };
        cap.AddThemeFontSizeOverride("font_size", 20);
        foreach (var state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
        {
            cap.AddThemeColorOverride(state, CapInk);
        }

        cap.AddThemeColorOverride("font_disabled_color", new Color(CapInk, 0.5f));
        cap.AddThemeStyleboxOverride("pressed", CapStyle(CapFace.Darkened(0.12f), down: true));
        cap.AddThemeStyleboxOverride("disabled", CapStyle(CapFace.Darkened(0.35f), down: false));
        SetHeld(cap, false);
        return cap;
    }

    /// <summary>Show the cap pressed in, for a key that is held or latched on.</summary>
    public static void SetHeld(Button cap, bool held)
    {
        var face = held ? new Color("ffc766") : CapFace;
        cap.AddThemeStyleboxOverride("normal", CapStyle(face, held));
        cap.AddThemeStyleboxOverride("hover", CapStyle(face.Lightened(0.4f), held)); // the mouse that latched it is still on it
    }

    /// <summary>The cap with its plaque under it, hung from the bottom of its parent and centred on
    /// <paramref name="anchorX"/> (a share of the parent's width).</summary>
    public static Control OnPlaque(Button cap, string verb, float anchorX)
    {
        var stack = new VBoxContainer { Name = $"{cap.Name}Stack", MouseFilter = Control.MouseFilterEnum.Ignore };
        stack.AddThemeConstantOverride("separation", 3);
        stack.AnchorLeft = stack.AnchorRight = anchorX;
        stack.AnchorTop = stack.AnchorBottom = 1f;
        stack.OffsetBottom = stack.OffsetTop = -6f;
        stack.GrowHorizontal = Control.GrowDirection.Both;
        stack.GrowVertical = Control.GrowDirection.Begin;
        stack.AddChild(cap);

        var plaque = new PanelContainer
        {
            Name = $"{cap.Name}Plaque",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
        };
        plaque.AddThemeStyleboxOverride("panel", PlaqueStyle());
        var label = new Label { Name = "Verb", Text = verb, MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeColorOverride("font_color", PlaqueInk);
        label.AddThemeFontSizeOverride("font_size", 18);
        plaque.AddChild(label);
        stack.AddChild(plaque);
        return stack;
    }

    /// <summary>Change what the plaque under <paramref name="cap"/> says its key does.</summary>
    public static void SetVerb(Button cap, string verb) =>
        cap.GetParent().GetNode<Label>($"{cap.Name}Plaque/Verb").Text = verb;

    public static StyleBoxFlat PlaqueStyle()
    {
        var style = new StyleBoxFlat { BgColor = PlaqueFace, BorderColor = PlaqueEdge };
        style.SetBorderWidthAll(2);
        style.SetCornerRadiusAll(4);
        style.ContentMarginLeft = style.ContentMarginRight = 12f;
        style.ContentMarginTop = style.ContentMarginBottom = 0f;
        return style;
    }

    private static StyleBoxFlat CapStyle(Color face, bool down)
    {
        var style = new StyleBoxFlat { BgColor = face, BorderColor = CapSide };
        style.SetCornerRadiusAll(6);
        style.BorderWidthLeft = style.BorderWidthRight = 2;
        style.BorderWidthTop = 1;
        style.BorderWidthBottom = down ? 3 : 8;
        style.ExpandMarginTop = down ? -4f : 0f;
        style.ContentMarginTop = down ? 6f : 1f;
        style.ContentMarginBottom = down ? 4f : 9f;
        style.ContentMarginLeft = style.ContentMarginRight = 10f;
        return style;
    }
}
