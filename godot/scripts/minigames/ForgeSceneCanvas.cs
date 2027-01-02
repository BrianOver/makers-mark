using System;
using System.Collections.Generic;
using Godot;

namespace GodotClient.Minigames;

/// <summary>
/// The one forge room both halves of a craft are drawn in (Wave 4, #1011;
/// docs/design/mockups/forge-minigame.jpg): the fire on the left, the billet on the anvil in the
/// middle, the quench trough on the right, and a three-zone heat gauge beside the anvil. Each act's
/// canvas draws its own moving parts on top. Draw-only: it reads the numbers its owner feeds it and
/// decides nothing.
/// </summary>
internal abstract partial class ForgeSceneCanvas : Control
{
    /// <summary>The canvas size the layout numbers below are written for: the drawer at the
    /// 1152x648 floor window. Everything scales from it, so a bigger drawer shows a bigger forge.</summary>
    private static readonly Vector2 DesignSize = new(576f, 400f);

    private const float FloorLine = 0.755f; // where every station's base stands, as a share of the height

    protected static readonly Color TooHotColor = new("ff6b52");
    protected static readonly Color GoodColor = new("ffd75e");
    protected static readonly Color ColdColor = new("7ab8ff");
    private static readonly Color Ink = new(0.07f, 0.05f, 0.08f, 0.95f);

    /// <summary>The good band, in permille of heat: above it is too hot, below it is cold.</summary>
    public int GoodFromPermille;
    public int GoodToPermille = 1000;
    public int HeatPermille;
    public bool IsPumping;

    protected float Anim { get; private set; }

    private Texture2D? _room;
    private Texture2D? _furnace;
    private Texture2D? _bellows;
    private Texture2D? _anvil;
    private Texture2D? _trough;
    private bool _texTried;

    protected ForgeSceneCanvas()
    {
        // The overlay that owns this canvas reads the mouse (a click on the billet is a strike).
        // Stop, a Control's default, would swallow that click here.
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = true;
        TextureFilter = TextureFilterEnum.Nearest;
    }

    /// <summary>Pixels per design pixel.</summary>
    protected static float UnitFor(Vector2 size) => Math.Min(size.X / DesignSize.X, size.Y / DesignSize.Y);

    /// <summary>Where the billet lies on the anvil's face. Static because the overlay aims mouse
    /// clicks at it without reaching into draw state.</summary>
    public static Vector2 BilletOnAnvil(Vector2 size)
    {
        var u = UnitFor(size);
        return new Vector2(size.X * 0.505f + 16f * u, size.Y * FloorLine - 143f * u);
    }

    /// <summary>The middle of the water when the view is on the trough (<see cref="DrawQuenchRoom"/>).</summary>
    protected static Vector2 QuenchWater(Vector2 size)
    {
        var u = UnitFor(size);
        return new Vector2(size.X * 0.40f + 4f * u, size.Y * FloorLine - 136f * u);
    }

    protected void StepScene(float dt, bool frozen)
    {
        if (!frozen)
        {
            Anim += dt;
        }
    }

    private void DrawWalls(Vector2 size)
    {
        EnsureTextures();
        if (_room is not null)
        {
            // Cover the canvas without stretching: crop the sides or the top and bottom evenly.
            var tex = _room.GetSize();
            var cover = Math.Max(size.X / tex.X, size.Y / tex.Y);
            var source = size / cover;
            DrawTextureRectRegion(_room, new Rect2(Vector2.Zero, size), new Rect2((tex - source) / 2f, source));
        }
        else
        {
            DrawRect(new Rect2(Vector2.Zero, size), new Color(0.14f, 0.11f, 0.20f));
        }
    }

    /// <summary>The same room with the view moved along to the trough: the trough fills the middle
    /// and the anvil is at the left edge, where the piece just came from.</summary>
    protected void DrawQuenchRoom(Vector2 size)
    {
        DrawWalls(size);
        var u = UnitFor(size);
        var floor = size.Y * FloorLine;
        DrawStation(_anvil, new Vector2(34f * u, floor), 1.9f * u);
        DrawStation(_trough, new Vector2(size.X * 0.40f, floor + 10f * u), 2.5f * u);
    }

    protected void DrawRoom(Vector2 size)
    {
        DrawWalls(size);
        var u = UnitFor(size);
        var floor = size.Y * FloorLine;

        // Fire: the bellows breathe while they pump and the mouth of the furnace glows with them.
        var furnace = DrawStation(_furnace, new Vector2(150f * u, floor), 1.45f * u);
        var flare = (IsPumping ? 0.42f : 0.20f) + 0.06f * Mathf.Sin(Anim * (IsPumping ? 14f : 4f));
        var mouth = furnace.Position + furnace.Size * new Vector2(0.64f, 0.52f);
        DrawGlow(mouth, (IsPumping ? 70f : 46f) * u, new Color(1f, 0.55f, 0.18f, flare));

        var squeeze = IsPumping ? 0.90f + 0.10f * Mathf.Sin(Anim * 11f) : 1f;
        DrawStation(_bellows, new Vector2(50f * u, floor + 8f * u), 1.05f * u, squeeze);

        DrawStation(_anvil, new Vector2(size.X * 0.505f, floor), 1.9f * u);
        DrawStation(_trough, new Vector2(size.X - 74f * u, floor), 1.45f * u);
    }

    /// <summary>Draw a station with its base centred on <paramref name="foot"/>.</summary>
    private Rect2 DrawStation(Texture2D? texture, Vector2 foot, float scale, float stretchY = 1f)
    {
        var size = (texture?.GetSize() ?? new Vector2(70f, 90f)) * scale * new Vector2(1f, stretchY);
        var rect = new Rect2(foot - new Vector2(size.X / 2f, size.Y), size);
        if (texture is not null)
        {
            DrawTextureRect(texture, rect, false);
        }

        return rect;
    }

    /// <summary>The heat gauge: red above, gold where the work is good, blue below, with an arrow at
    /// the billet's own heat and the three words beside it. No number: the words are what a player
    /// can act on (#1011 rule 4).</summary>
    protected void DrawHeatGauge(Vector2 size, float x)
    {
        var u = UnitFor(size);
        var top = size.Y * 0.245f;
        var bottom = size.Y * FloorLine - 6f * u;
        var w = 20f * u;
        var h = bottom - top;
        float YFor(int permille) => bottom - Math.Clamp(permille, 0, 1000) / 1000f * h;

        DrawRect(new Rect2(x - 5f * u, top - 5f * u, w + 10f * u, h + 10f * u), Ink);
        DrawRect(new Rect2(x - 5f * u, top - 5f * u, w + 10f * u, h + 10f * u), new Color(0.62f, 0.62f, 0.68f), filled: false, width: 2f * u);

        var goodTop = YFor(GoodToPermille);
        var goodBottom = YFor(GoodFromPermille);
        DrawRect(new Rect2(x, top, w, goodTop - top), TooHotColor.Darkened(0.25f));
        DrawRect(new Rect2(x, goodBottom, w, bottom - goodBottom), ColdColor.Darkened(0.35f));
        DrawRect(new Rect2(x, goodTop, w, goodBottom - goodTop), GoodColor);
        var inGood = HeatPermille >= GoodFromPermille && HeatPermille <= GoodToPermille;
        DrawRect(new Rect2(x - 3f * u, goodTop, w + 6f * u, goodBottom - goodTop),
            inGood ? Colors.White : GoodColor.Darkened(0.3f), filled: false, width: 2f * u);

        var y = YFor(HeatPermille);
        DrawRect(new Rect2(x - 2f * u, y - 1.5f * u, w + 4f * u, 3f * u), Colors.White);
        var tip = new Vector2(x - 2f * u, y);
        Vector2[] arrow = { tip, tip + new Vector2(-15f, -10f) * u, tip + new Vector2(-15f, 10f) * u };
        DrawColoredPolygon(new[] { tip + new Vector2(3f, 0f) * u, arrow[1] + new Vector2(-3f, -5f) * u, arrow[2] + new Vector2(-3f, 5f) * u }, Ink);
        DrawColoredPolygon(arrow, GoodColor);

        // The gold band slides as the work goes on, so the words slide with it and keep clear of
        // each other when a zone gets thin.
        var font = LabelSize(u);
        var line = font * 1.15f;
        var goodY = Math.Clamp((goodTop + goodBottom) / 2f, top + line * 1.5f, bottom - line * 1.5f);
        var hotY = Math.Min((top + goodTop) / 2f, goodY - line);
        var coldY = Math.Max((goodBottom + bottom) / 2f, goodY + line);
        var textX = x + w + 12f * u;

        // The words get their own dark strip: drawn straight on the tool wall they vanished into it.
        var widest = GetThemeDefaultFont().GetStringSize("Too hot", HorizontalAlignment.Left, -1, font).X;
        DrawRect(new Rect2(x + w + 5f * u, top - 5f * u, widest + 13f * u, h + 10f * u), new Color(Ink, 0.72f));
        DrawWords("Too hot", new Vector2(textX, hotY), font, TooHotColor.Lightened(0.15f));
        DrawWords("Good", new Vector2(textX, goodY), font, GoodColor.Lightened(0.15f));
        if (bottom - goodBottom > 1f) // a soft quench's band can reach the very bottom: then nothing is too cold
        {
            DrawWords("Cold", new Vector2(textX, coldY), font, ColdColor.Lightened(0.15f));
        }
    }

    private static int LabelSize(float u) => Math.Max(15, Mathf.RoundToInt(17f * u));

    /// <summary>Outlined text, vertically centred on <paramref name="at"/> and starting there.</summary>
    protected void DrawWords(string text, Vector2 at, int fontSize, Color color, bool centred = false)
    {
        var font = GetThemeDefaultFont();
        var width = font.GetStringSize(text, HorizontalAlignment.Left, -1, fontSize).X;
        var origin = new Vector2(centred ? at.X - width / 2f : at.X, at.Y + fontSize * 0.36f);
        DrawStringOutline(font, origin, text, HorizontalAlignment.Left, -1, fontSize, 6, new Color(Ink, color.A));
        DrawString(font, origin, text, HorizontalAlignment.Left, -1, fontSize, color);
    }

    /// <summary>A light that fades to nothing at its edge. Many thin rings, so no edge shows.</summary>
    private void DrawGlow(Vector2 at, float radius, Color color)
    {
        const int rings = 12;
        for (var ring = rings; ring >= 1; ring--)
        {
            DrawCircle(at, radius * ring / rings, new Color(color, color.A / rings * 1.6f));
        }
    }

    /// <summary>The billet as the heat it holds: a glow, the bar itself, and its four shapes from
    /// blank to finished piece.</summary>
    protected void DrawBillet(Texture2D?[] frames, Vector2 at, float shapeFraction, float u, float scale = 2.2f)
    {
        var heat = Math.Clamp(HeatPermille / 1000f, 0f, 1f);
        var body = HeatColor(heat);
        DrawGlow(at, (30f + 26f * heat) * u, new Color(body, 0.55f * heat));

        var tex = frames[shapeFraction >= 0.9f ? 3 : shapeFraction >= 0.65f ? 2 : shapeFraction >= 0.3f ? 1 : 0];
        if (tex is null)
        {
            DrawCircle(at, 6f * u, body);
            return;
        }

        var drawn = tex.GetSize() * scale * u; // the default is as wide as the anvil's face
        DrawTextureRect(tex, new Rect2(at - drawn / 2f, drawn), false, body);
    }

    /// <summary>Cold grey steel, then red, orange, yellow and near white.</summary>
    protected static Color HeatColor(float f) =>
        f < 0.35f ? new Color(0.44f, 0.45f, 0.52f).Lerp(new Color(0.80f, 0.24f, 0.14f), f / 0.35f)
        : f < 0.7f ? new Color(0.80f, 0.24f, 0.14f).Lerp(new Color(1f, 0.62f, 0.20f), (f - 0.35f) / 0.35f)
        : new Color(1f, 0.62f, 0.20f).Lerp(new Color(1f, 0.93f, 0.62f), (f - 0.7f) / 0.3f);

    protected static Texture2D? LoadTex(string name)
    {
        var path = $"res://assets/minigames/{name}.png";
        return ResourceLoader.Exists(path) ? GD.Load<Texture2D>(path) : null;
    }

    private void EnsureTextures()
    {
        if (_texTried)
        {
            return;
        }

        _texTried = true;
        _room = LoadTex("forge_room");
        _furnace = LoadTex("forge_furnace");
        _bellows = LoadTex("forge_bellows");
        _anvil = LoadTex("forge_anvil");
        _trough = LoadTex("forge_trough");
        LoadOwnTextures();
    }

    protected virtual void LoadOwnTextures()
    {
    }
}
