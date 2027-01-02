using Godot;

namespace GodotClient.Minigames;

/// <summary>
/// The wooden plaque at the top of a minigame's room (Wave 4, #1011): a few words on the wood, a
/// bar under it, and one line saying what to do now. It hangs over the canvas at a fixed anchor and
/// its line clips, so no text that changes can move the picture.
/// </summary>
internal sealed class ScenePlaque
{
    public Control Root { get; }
    public Label Title { get; }
    public ProgressBar Bar { get; }
    public Label Line { get; }

    public ScenePlaque(string rootName, string titleName, string barName, string lineName, Color fillColor)
    {
        var column = new VBoxContainer { Name = rootName, MouseFilter = Control.MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 3);
        column.AnchorLeft = 0.2f;
        column.AnchorRight = 0.8f;
        column.OffsetTop = 6f;

        var wood = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
        wood.AddThemeStyleboxOverride("panel", KeyCap.PlaqueStyle());
        Title = new Label { Name = titleName, MouseFilter = Control.MouseFilterEnum.Ignore };
        Title.AddThemeColorOverride("font_color", KeyCap.PlaqueInk);
        Title.AddThemeFontSizeOverride("font_size", 20);
        wood.AddChild(Title);
        column.AddChild(wood);

        Bar = new ProgressBar
        {
            Name = barName,
            MinValue = 0,
            MaxValue = 100,
            Step = 1,
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(0, 18),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        var track = new StyleBoxFlat { BgColor = new Color(0.10f, 0.08f, 0.12f, 0.95f), BorderColor = new Color(0.62f, 0.62f, 0.68f) };
        track.SetBorderWidthAll(2);
        track.SetCornerRadiusAll(3);
        Bar.AddThemeStyleboxOverride("background", track);
        var fill = new StyleBoxFlat { BgColor = fillColor, BorderColor = Colors.Transparent };
        fill.SetBorderWidthAll(2);
        fill.SetCornerRadiusAll(3);
        Bar.AddThemeStyleboxOverride("fill", fill);
        column.AddChild(Bar);

        Line = new Label
        {
            Name = lineName,
            ClipText = true,
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        Line.AddThemeFontSizeOverride("font_size", 18);
        Line.AddThemeColorOverride("font_outline_color", new Color(0.07f, 0.05f, 0.08f));
        Line.AddThemeConstantOverride("outline_size", 6);
        var backing = new StyleBoxFlat { BgColor = new Color(0.07f, 0.05f, 0.08f, 0.72f) };
        backing.SetCornerRadiusAll(4);
        Line.AddThemeStyleboxOverride("normal", backing);
        column.AddChild(Line);
        Root = column;
    }

    /// <summary>Cancel, in the bottom right corner of the room on every minigame.</summary>
    public static Button CornerCancel(string name)
    {
        var cancel = new Button { Name = name, Text = "Cancel" };
        cancel.AnchorLeft = cancel.AnchorRight = 1f;
        cancel.AnchorTop = cancel.AnchorBottom = 1f;
        cancel.OffsetLeft = cancel.OffsetRight = -8f;
        cancel.OffsetTop = cancel.OffsetBottom = -8f;
        cancel.GrowHorizontal = Control.GrowDirection.Begin;
        cancel.GrowVertical = Control.GrowDirection.Begin;
        return cancel;
    }
}
