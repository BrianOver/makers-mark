using System;
using System.Collections.Generic;
using Godot;
using GodotClient.Tools;

namespace GodotClient.Ui;

/// <summary>
/// P007 U2 (R11/R12/KTD2/KTD3): a themed widget kit layered on <c>SimPanel</c> — reusable
/// builders every screen composes instead of bare rows — plus <see cref="ArtRect"/>, the single
/// fallback-safe bridge between a sim/art concept and its generated texture. Builders read
/// <see cref="GameTheme"/> constants only (no local color/size literals) and rely on Godot's
/// normal Theme cascade (a builder returns a plain typed Control; whichever ancestor's
/// <c>Theme</c> is <see cref="GameTheme.Build"/>'s result supplies the actual stylebox) rather
/// than stamping a per-node override, so one <c>MainUi.Theme</c> assignment restyles every kit
/// widget in the tree at once.
///
/// <para><see cref="ArtRect"/> mirrors the graceful-degrade contract already proven elsewhere
/// in this codebase (null texture → skip cleanly, never a crash) and <c>SimPanel.AddIcon</c>
/// (null-tolerant): on a
/// manifest hit it returns the real art (a bare <see cref="TextureRect"/>, or that texture
/// stacked over a caption <see cref="Label"/> when the caller passes one); on any miss — asset
/// not generated, unknown id, or the manifest itself absent — it returns a theme-styled
/// placeholder (framed panel + slot/glyph SVG + caption label) so a screen with zero generated
/// art still reads as intentional. Never null, never throws. Sized via
/// <see cref="TextureRect.ExpandMode"/> = <c>IgnoreSize</c> on the real-art path so the
/// REQUESTED <c>size</c> always governs layout, never the source texture's own (typically much
/// larger, ~1024px-square generated-art) pixel dimensions.</para>
/// </summary>
public static class UiKit
{
    /// <summary>Default portrait/art tile edge length (px) — sized for a hero portrait card.</summary>
    public const float PortraitSize = 96f;

    /// <summary>Fallback glyph shown inside an <see cref="ArtRect"/> placeholder when the caller
    /// supplies none — a generic "unknown art" symbol that still reads as intentional.</summary>
    private const string DefaultFallbackGlyph = "rune";

    /// <summary>Minimum width (px) reserved for an <see cref="ArtRect"/> caption on a real-art
    /// hit (R7-class guard — see <see cref="ArtRect"/>'s caption-branch remarks). Sized to fit a
    /// short name/label at <see cref="GameTheme.BodyFontSize"/> without hard-wrapping mid-word,
    /// while still fitting <c>HeroesPanel.RosterCardSize</c>'s card width alongside the themed
    /// panel's own content margins.</summary>
    private const float CaptionMinWidth = 116f;

    /// <summary>The narrowest a caption may render and still be read as a name rather than as the
    /// R7 collapse. <c>LayoutTests.AssertLabelsReadable</c> holds every non-exempt label on a
    /// surface to <c>MinReadableWidth</c> = 100px, so a caption that hugs its own short text
    /// (measured: "Dagger" = 55px, "Torvald" = 58px) reads to that canary as a collapsed label —
    /// correctly, since nothing about the rendered result distinguishes a 56px caption that fits
    /// from a 56px caption that was squeezed. 4px of headroom over the canary's threshold so
    /// container rounding cannot dip a frame back under it.</summary>
    private const float CaptionReadableMinWidth = 104f;

    /// <summary>Semantic tint for a <see cref="StatChip"/>'s value — maps to a fixed
    /// <see cref="GameTheme"/> color so callers never hand-pick a literal.</summary>
    public enum ChipTone
    {
        Neutral,
        Positive,
        Negative,
        Accent,

        /// <summary>Currency-only tone (UI-1) — resolves to <see cref="GameTheme.GoldColor"/>, the
        /// one hue reserved for gold counts/prices so a stat chip never has to fake it with
        /// <see cref="Accent"/>.</summary>
        Gold,
    }

    /// <summary>A titled <see cref="Section"/>: the outer themed panel to add to a parent, and
    /// the inner body VBox callers add rows/cards into.</summary>
    public readonly record struct SectionView(PanelContainer Root, VBoxContainer Body);

    /// <summary>
    /// A <see cref="Disclosure"/>'s parts. <see cref="Root"/> and <see cref="Body"/> mirror
    /// <see cref="SectionView"/> exactly (same node names), so a section can become a disclosure
    /// without any caller that looks one up by name noticing. <see cref="Header"/> is the always-
    /// visible strip: a caller puts the ONE summary fact — and, when the section owns a verb, the
    /// verb itself — there, so a collapsed disclosure never hides a cost or a decision.
    /// <see cref="Summary"/> is the dim line beside the title, and <see cref="Toggle"/> the worded
    /// More/Less button.
    /// </summary>
    public readonly record struct DisclosureView(
        Container Root, VBoxContainer Body, HBoxContainer Header, Label Summary, Button Toggle);

    /// <summary>
    /// Makes <paramref name="overlay"/> actually receive keyboard input, and keep receiving it.
    ///
    /// <para><b>Why this exists.</b> A <see cref="Control"/> only gets key events in
    /// <c>_GuiInput</c> while it HAS FOCUS. Every minigame overlay set
    /// <c>FocusMode = FocusModeEnum.All</c> — one even with the comment "so _GuiInput actually
    /// receives keyboard events" — and then never called <see cref="Control.GrabFocus"/>. Declaring
    /// yourself focus-able is not the same as being focused, so EVERY keyboard control in EVERY
    /// minigame was dead: Space, Shift, the arrow keys, all of it. Found by Brian's playtest
    /// (2026-07-30) reporting the forge could not be completed.</para>
    ///
    /// <para>In the forge that one omission made the craft unwinnable rather than merely awkward:
    /// heat drains continuously and a strike's shape-advance is proportional to current heat, so
    /// with the bellows (Shift) unreachable the heat floors, strikes stop advancing anything, and the
    /// bellows-pump drag actively drifts shape back toward 0 — the "shape keeps resetting to zero"
    /// symptom. A dead modifier key read as a broken game.</para>
    ///
    /// <para><b>Deferred</b> because an overlay claims focus during its own build, while its child
    /// <see cref="Button"/>s are still being added, and often before it is even in the tree (grabbing
    /// focus outside the tree does nothing at all). The deferred call runs once the whole build has
    /// finished, so it wins that race. Guarded on still-valid/in-tree/visible, because an overlay can
    /// be cancelled or freed between building and the deferred callback landing. Call
    /// <see cref="ReclaimKeyboard"/> from the overlay's mouse-press handler to take focus back if a
    /// button steals it mid-session (which also matters because Space on a focused Button presses
    /// the Button instead of striking the billet).</para>
    /// </summary>
    public static void ClaimKeyboard(Control overlay)
    {
        overlay.FocusMode = Control.FocusModeEnum.All;

        Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(overlay) && overlay.IsInsideTree() && overlay.IsVisibleInTree())
            {
                overlay.GrabFocus();
            }
        }).CallDeferred();
    }

    /// <summary>Take keyboard focus back immediately — for an overlay's own mouse-press handler, so
    /// clicking inside it (or on one of its buttons) does not leave the keyboard pointed elsewhere.
    /// Synchronous, unlike <see cref="ClaimKeyboard"/>: by press time the tree is long settled.</summary>
    public static void ReclaimKeyboard(Control overlay)
    {
        if (!overlay.HasFocus())
        {
            overlay.GrabFocus();
        }
    }

    /// <summary>Take the keyboard back on a KEY press or release, for an overlay whose keys arrive through
    /// <c>_GuiInput</c> (which only the focused control receives). Call from the overlay's
    /// <c>_Input</c>, which runs before GUI dispatch, so the very key that found the overlay
    /// unfocused still reaches it.
    ///
    /// <para><b>Why:</b> <see cref="ReclaimKeyboard"/> only covers clicks INSIDE the overlay. A
    /// real-mouse playtest clicked the mentor's "Got it" button (outside the forge overlay) and
    /// from then on Shift and Space did nothing for the rest of the craft: focus sat on a button
    /// that no longer existed. A player cannot know to click the anvil to wake the keys up.</para>
    ///
    /// <para>Releases count too: hold Shift past the tap time, click "Got it", let go of Shift. The
    /// press found the forge focused, the click took focus away, and a press-only check let the
    /// release fall on nothing, so the pump kept running with no key held.</para>
    ///
    /// <para>Leaves focus alone while any visible control has it, so a key never gets taken from a
    /// text field or from a button the player tabbed to.</para></summary>
    public static void ReclaimKeyboardOnKey(Control overlay, InputEvent @event)
    {
        if (@event is not InputEventKey { Echo: false }
            || !overlay.IsVisibleInTree()
            || overlay.HasFocus())
        {
            return;
        }

        // Only when the keyboard is pointed at nothing a player can see: no focus owner, or one
        // that has since been hidden (the dismissed lesson's button). A visible control that holds
        // focus, such as a lesson's "Got it" reached with Tab, or a text field, keeps its key.
        if (overlay.GetViewport()?.GuiGetFocusOwner() is { } owner && owner.IsVisibleInTree())
        {
            return;
        }

        overlay.GrabFocus();
    }

    /// <summary>
    /// Makes every <see cref="Button"/> under <paramref name="root"/> unfocusable, so none of them can
    /// take the keyboard away from an overlay that owns it. Call AFTER the buttons exist.
    ///
    /// <para><b>Why this is necessary and not paranoia.</b> A focused <see cref="Button"/> consumes
    /// Space and Enter to press ITSELF. So in the forge, clicking the on-screen "Bellows (hold Shift)"
    /// button once moved focus to it permanently, and from then on Space pumped the bellows instead of
    /// striking the billet, while Shift reached nothing at all. Brian's second playtest reported exactly
    /// that: "shift doesn't do and space seems to actually be the bellows" — after the first fix had
    /// already made the keyboard work on open.</para>
    ///
    /// <para>The first fix (<see cref="ClaimKeyboard"/>) grabbed focus when the overlay opened, which is
    /// necessary and was not sufficient: the very next click on any control button handed it straight
    /// back. <see cref="ReclaimKeyboard"/> cannot save it either, because a Button consumes the press
    /// and the overlay's own <c>_GuiInput</c> never sees it.</para>
    ///
    /// <para>Removing focus rather than fighting over it is the fix that cannot regress. These buttons
    /// are mouse affordances that duplicate keyboard verbs already handled by the overlay — nothing is
    /// lost by making them mouse-only, and keyboard users are strictly better served by the overlay
    /// keeping the keys. This is also why the buttons' labels name the key: they are a legend as much as
    /// a control.</para>
    /// </summary>
    public static void MakeButtonsMouseOnly(Node root)
    {
        foreach (var child in root.GetChildren())
        {
            if (child is Button button)
            {
                button.FocusMode = Control.FocusModeEnum.None;
            }

            MakeButtonsMouseOnly(child);
        }
    }

    /// <summary>A plain themed card container — cascade-styled (see type remarks); callers add
    /// their own content (art + stat chips + buttons) as children.
    ///
    /// <para><b>MouseFilter = Ignore, not the PanelContainer default (Stop).</b> A card is a
    /// decoration around interactive children (buttons, spin boxes) — same "decoration must
    /// never eat clicks" rule already applied to icons/banners elsewhere in this file — but its
    /// own background, being a Control, defaults to Stop. Left alone, that silently swallows any
    /// input the card's rect covers and does not itself consume, including a mouse-wheel scroll
    /// meant for an ancestor <see cref="ScrollContainer"/>: whenever the wheel lands on a card
    /// instead of a gap between cards, the event is marked handled right there and never climbs
    /// the tree, so the page does not scroll. Measured cause of
    /// <c>DeepPilotPlayTests.CompetentPlayer_ReachesDayEleven_WithRealCrafts</c> reproducibly
    /// failing to reach a Forge recipe below the fold — the fixed wheel-scroll point this
    /// engine-test harness uses landed on <see cref="Section"/>'s own panel (see that method's
    /// note), but any <see cref="Card"/> in any scrollable body has the identical defect, so both
    /// are fixed together. A real player is not universally stuck (dragging the scrollbar thumb
    /// still works, since it is a sibling outside this rect), but the single most natural
    /// scroll gesture silently doing nothing over most of a populated list is exactly the
    /// "control exists, every property looks right, and it is still unreachable" class of bug
    /// this repo already treats as a defect, not a test artifact.</para>
    /// </summary>
    public static PanelContainer Card(string? name = null)
    {
        var card = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        if (name is not null)
        {
            card.Name = name;
        }

        return card;
    }

    /// <summary>
    /// P2-ONBOARD-02 (§11.15): a once-ever teaching caption rendered INSIDE the panel it
    /// describes — the replacement for the four fire-on-open lessons that used to interrupt with a
    /// floating <see cref="MentorBanner"/> the instant a surface opened (a rendered pass found
    /// Bryn's banner covering nearly every first-opened panel; a text census then found the cause
    /// was the copy policy itself — four lessons firing on OPEN into a centred card — not the
    /// layout). The words are unchanged, only their address moves: from a modal toast the player
    /// had to dismiss to a quiet header line they read (or don't) at their own pace. Hidden by
    /// default; the caller sets <see cref="Label.Text"/> and <see cref="CanvasItem.Visible"/> the
    /// ONE time <see cref="TutorialFlow.ConsumeFirstTouch"/> ever returns non-null for that lesson's
    /// id, and never touches it again — this label is built into a STABLE parent (never one that a
    /// panel's own <c>Refresh()</c> clears), so once shown it survives every later rebuild of that
    /// panel for the rest of the campaign, the same "shown once, never re-triggered" contract
    /// <see cref="TutorialFlow.ConsumeFirstTouch"/> already guarantees for the id itself.
    /// </summary>
    public static Label OnceEverCaption(string name = "OnceEverCaption")
    {
        var label = new Label
        {
            Name = name,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            Visible = false,
        };
        label.AddThemeColorOverride("font_color", GameTheme.TextDim);
        return label;
    }

    /// <summary>A titled section: a themed panel wrapping a header <see cref="Label"/> (Coolant,
    /// <see cref="GameTheme.HeaderFontSize"/>) over a body <see cref="VBoxContainer"/> callers
    /// populate with cards/rows.
    ///
    /// <para>Root's <c>MouseFilter</c> is <c>Ignore</c>, not the <see cref="PanelContainer"/>
    /// default (Stop) — see <see cref="Card"/>'s own remarks for why: this exact root swallowing
    /// wheel-scroll meant for an ancestor <see cref="ScrollContainer"/> is the confirmed root
    /// cause fixed alongside it.</para>
    ///
    /// <para>U8 (§11.14.14, container/section tutorial anchors): <see cref="SectionView.Root"/>'s
    /// own <see cref="Node.Name"/> is now derived from <paramref name="title"/> (<see
    /// cref="SectionName"/>), not the one literal "Section" every section used to share. Before
    /// this unit every <see cref="Section"/>-built root in a panel answered to the SAME name —
    /// harmless for a panel with exactly one section, but <see cref="Panels.ShopPanel"/> alone
    /// composes four ("Who Would Buy This", "Your Shelf", "Unshelved Crafts", "Rival Shelf") in
    /// the same scroll, so <c>FindChild("Section", recursive: true)</c> could only ever reach
    /// whichever one happens to sit first in tree order. <c>ForgePanel.BuildUi</c>'s own
    /// "Morning Vendor" section already worked around this by hand-patching
    /// <c>vendorSection.Root.Name = "VendorSection"</c> straight after the call — a fix a caller
    /// has to remember to apply, and every OTHER section in that same panel still did not. Baking
    /// the derivation into this one factory turns "give this section a stable name" from an
    /// opt-in a caller can forget into a contract every section gets whether the caller asked or
    /// not — the substrate <see cref="TutorialAnchorKind.PanelSection"/> anchors (<see
    /// cref="TutorialFlow"/>) point at.</para>
    /// </summary>
    public static SectionView Section(string title)
    {
        var root = new PanelContainer { Name = SectionName(title), MouseFilter = Control.MouseFilterEnum.Ignore };
        var body = new VBoxContainer { Name = "SectionBody" };
        root.AddChild(body);

        var header = new Label { Name = "SectionHeader", Text = title };
        header.AddThemeColorOverride("font_color", GameTheme.HeaderColor);
        header.AddThemeFontSizeOverride("font_size", GameTheme.HeaderFontSize);
        // P007 polish: opt this title into the display-font theme-type variation (never the
        // base "Label" type) — see GameTheme's HeaderFont remarks.
        header.ThemeTypeVariation = GameTheme.HeaderThemeType;
        body.AddChild(header);

        return new SectionView(root, body);
    }

    /// <summary>
    /// U8 (§11.14.14): the naming CONVENTION <see cref="Section"/>'s own root commits to — every
    /// word character of <paramref name="title"/> Title-Cased and concatenated, punctuation and
    /// whitespace dropped, "Section" appended ("Unshelved Crafts" -&gt; "UnshelvedCraftsSection").
    /// Pure and static so a registry row's own hardcoded expectation (<see
    /// cref="TutorialAnchor.ForPanelSection"/>) and this method can independently drift apart —
    /// the whole point (this unit's own conformance test): if a section's <paramref name="title"/>
    /// changes, or the constant string a registry row names never gets updated to match, the
    /// mismatch is a live resolution failure, never a silent rename. A registry row is expected to
    /// spell the string literally rather than call this method itself, the same "pinned twice"
    /// discipline <see cref="TutorialFlow"/>'s own registry/test pairs already use elsewhere —
    /// coupling the row to this method would let a title rename silently drag the row's own
    /// expectation along with it, defeating the one property a naming CONVENTION exists to buy.
    /// </summary>
    public static string SectionName(string title)
    {
        var name = new System.Text.StringBuilder(title.Length + 7);
        var startOfWord = true;
        foreach (var ch in title)
        {
            if (!char.IsLetterOrDigit(ch))
            {
                startOfWord = true;
                continue;
            }

            name.Append(startOfWord ? char.ToUpperInvariant(ch) : ch);
            startOfWord = false;
        }

        return name.Append("Section").ToString();
    }

    /// <summary>Every <see cref="Disclosure"/> toggle's <see cref="Node.Name"/> starts with this —
    /// the handle a property-shaped guard uses to find EVERY disclosure in a panel without a
    /// hand-listed table (the "hand-listed fixtures go green" failure shape this repo has already
    /// shipped once).</summary>
    public const string DisclosureTogglePrefix = "Disclose_";

    /// <summary>The <see cref="Node.Name"/> <see cref="Disclosure"/> gives its toggle button, derived
    /// from the same title <see cref="SectionName"/> derives the root's name from.</summary>
    public static string DisclosureToggleName(string title) => DisclosureTogglePrefix + SectionName(title);

    /// <summary>
    /// The body a <see cref="Disclosure"/> toggle shows and hides, resolved from the toggle itself —
    /// toggle → header row → outer VBox → the "SectionBody" child. Exists so a guard (or any caller
    /// holding only the button) can reach the content without re-deriving this tree shape by hand.
    /// Returns null for a button that is not a disclosure toggle.
    /// </summary>
    public static VBoxContainer? DisclosureBodyFor(Button toggle) =>
        toggle.GetParent()?.GetParent()?.GetNodeOrNull<VBoxContainer>("SectionBody");

    /// <summary>
    /// A <see cref="Section"/> whose body collapses: an always-visible header strip (title, a dim
    /// one-line summary, and a worded More/Less <see cref="Button"/>) over a body that starts
    /// hidden.
    ///
    /// <para><b>Why this exists (owner ruling, 2026-09-14).</b> The drawer is 481px tall — the
    /// window's 648 less the persistent HUD header's 167, which stays visible at all times so the
    /// day clock and the Skip verb never go away while a panel is open. Measured against that
    /// budget the Forge's first craft verb needed 554px: "What This Needs" (129px) and "Modifiers
    /// (Optional)" (92px) rendered above the recipe list and ate 57% of the visible scroll for two
    /// blocks the player reads once and then works past. Moving them was tried and is a dead end in
    /// both directions — below the recipe list is 5909px down, i.e. unreachable, and moving the
    /// needs row down re-breaks <c>TutorialKeepsUpTests</c> (day 1's instructed purchase was the
    /// only reachable verb in the panel). Collapsing keeps the block exactly where it is, adjacent
    /// and one press from open, and costs a header row instead of a screenful.</para>
    ///
    /// <para><b>What a collapsed disclosure may never hide.</b> The seven laws' third and seventh
    /// (a verb reveals the player's stake; skipping's cost is named in copy) mean the decision has
    /// to survive the collapse: the caller puts the shortfall — and the section's own verb, if it
    /// has one — in <see cref="DisclosureView.Header"/>, which never hides. The body carries the
    /// detail, and opening it must show everything the old always-expanded section showed,
    /// refusal reasons included (P2-SCREEN-23).</para>
    ///
    /// <para><b>Worded, not an arrow.</b> P2-SCREEN-06 already retired
    /// <see cref="ObjectiveTracker"/>'s icon-only "▾" for a worded More/Less control in a titled
    /// bar; this follows that precedent rather than re-introducing a glyph whose meaning depends on
    /// the display font having the codepoint.</para>
    ///
    /// <para><b>A row, not a panel.</b> The root is a thin <see cref="MarginContainer"/> where
    /// <see cref="Section"/> uses a themed <see cref="PanelContainer"/>. That is a budget decision
    /// with a measured price: the themed panel's own content margins are 24px, and a collapsed
    /// disclosure is a 35px header row, so framing it spends two thirds as much again on chrome
    /// around one line. Two of them in the Forge's craft view is 48px — the margin that keeps the
    /// craft verb on screen once a purchase makes the feedback line appear
    /// (<c>DeepPilotPlayTests</c>' own scenario, measured at 13px short before this). A frame
    /// around a single row also reads as chrome-on-chrome next to the real sections beside it.</para>
    /// </summary>
    public static DisclosureView Disclosure(string title, bool startExpanded = false)
    {
        var root = new MarginContainer { Name = SectionName(title), MouseFilter = Control.MouseFilterEnum.Ignore };
        root.AddThemeConstantOverride("margin_left", GameTheme.Space4);
        root.AddThemeConstantOverride("margin_right", GameTheme.Space4);
        var outer = new VBoxContainer { Name = "DisclosureOuter" };
        root.AddChild(outer);

        var header = new HBoxContainer { Name = "DisclosureHeader" };
        header.AddThemeConstantOverride("separation", GameTheme.Space8);
        outer.AddChild(header);

        // Same Label shape Section's own header uses — so a screen-text assertion that reads the
        // section title keeps reading the identical string whether it is a Section or a Disclosure.
        var titleLabel = new Label { Name = "SectionHeader", Text = title };
        titleLabel.AddThemeColorOverride("font_color", GameTheme.HeaderColor);
        titleLabel.AddThemeFontSizeOverride("font_size", GameTheme.HeaderFontSize);
        titleLabel.ThemeTypeVariation = GameTheme.HeaderThemeType;
        header.AddChild(titleLabel);

        // Clipped, ellipsized, never wrapping — the SAME treatment ListRow gives its own name
        // column, and for the same reason: a plain Label's minimum width is its whole text, so a
        // long summary (a refusal reason, say) would drag the row — and therefore the panel — past
        // the drawer's 600px and trip
        // HumanPlaytestTests.NoPanel_DemandsMoreWidthThanTheDrawerGivesIt. Callers put the fact that
        // must survive FIRST in the string; the body still carries the full text, which is what the
        // fold guarantees to give back.
        var summary = new Label
        {
            Name = "DisclosureSummary",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            AutowrapMode = TextServer.AutowrapMode.Off,
        };
        summary.AddThemeColorOverride("font_color", GameTheme.TextDim);
        header.AddChild(summary);

        var body = new VBoxContainer { Name = "SectionBody", Visible = startExpanded };

        var toggle = new Button
        {
            Name = DisclosureToggleName(title),
            Text = startExpanded ? "Less" : "More",
            ToggleMode = true,
            ButtonPressed = startExpanded,
            TooltipText = $"Show or hide the {title} detail.",
        };
        toggle.Toggled += on =>
        {
            body.Visible = on;
            toggle.Text = on ? "Less" : "More";
        };
        header.AddChild(toggle);

        outer.AddChild(body);
        return new DisclosureView(root, body, header, summary, toggle);
    }

    /// <summary>A small themed pill: <paramref name="label"/> plus a <paramref name="value"/>
    /// tinted by <paramref name="tone"/> — the gold/atk/def/price readout every card composes.
    /// Both strings render as discoverable <see cref="Label"/> text (see
    /// <c>UiTestSupport.RenderedText</c>).</summary>
    public static Control StatChip(string label, string value, ChipTone tone = ChipTone.Neutral)
    {
        var chip = new PanelContainer { Name = "StatChip" };
        var row = new HBoxContainer { Name = "StatChipRow" };
        chip.AddChild(row);

        var labelNode = new Label { Text = label };
        labelNode.AddThemeColorOverride("font_color", GameTheme.BodyTextColor);
        row.AddChild(labelNode);

        var valueNode = new Label { Name = "Value", Text = value };
        valueNode.AddThemeColorOverride("font_color", ToneColor(tone));
        row.AddChild(valueNode);

        return chip;
    }

    /// <summary>
    /// P2-SCREEN-25: the widest pixel width any of <paramref name="candidates"/> renders at
    /// <paramref name="fontSize"/> — for a caller reserving a live-updating label's width against
    /// every word it can ever hold, so the label's own footprint (and everything laid out beside
    /// it) stops changing size each time the word does. Measured against <see
    /// cref="ThemeDB.FallbackFont"/> deliberately, not <see cref="GameTheme.HeaderFont"/>: <see
    /// cref="GameTheme.Build"/>'s own remark states the base "Label"/"Button" theme types carry NO
    /// font resource override, so the engine fallback face is what a plain <see cref="Label"/>
    /// (a stat chip's Value, a day-timeline segment) actually renders with, in or out of the tree
    /// — using the SAME face this measures keeps the reservation exact rather than an
    /// approximation from a different font's metrics.
    /// </summary>
    public static float WidestTextWidth(IEnumerable<string> candidates, int fontSize)
    {
        var font = ThemeDB.FallbackFont;
        var widest = 0f;
        foreach (var text in candidates)
        {
            widest = Mathf.Max(widest, font.GetStringSize(text, HorizontalAlignment.Left, -1, fontSize).X);
        }

        return widest;
    }

    /// <summary>
    /// P2-HONEST-11 (#685, sim half) proved <c>CombatMath</c> never reads a Trinket's stats —
    /// Weapon feeds Attack, Shield+Armor feed Defense, Trinket feeds neither. This is the ONE
    /// place a trinket's chip row gets built (Forge recipe card, hero roster, shop shelf all call
    /// it) so the visible half can't drift into three different lies: one chip per stamped craft
    /// modifier (<see cref="GameSim.Contracts.Item.Modifiers"/>, family label + display name off
    /// <see cref="GameSim.Crafting.CraftModifiers.Definition"/>) — the trinket's actual
    /// contribution underground — or, carrying none, <see cref="TrinketHonestyPhrase"/>. Never an
    /// Atk/Def chip: that number is real for the other three slots and zero-effect here, and
    /// printing it either way is the exact lie a player reads as "this fights."
    /// </summary>
    public static void TrinketChips(HBoxContainer row, GameSim.Contracts.Item item)
    {
        var any = false;
        foreach (var mod in item.Modifiers)
        {
            var def = GameSim.Crafting.CraftModifiers.Definition(mod.Id);
            row.AddChild(StatChip(
                GameSim.Crafting.CraftModifiers.FamilyLabel(mod.Family), def?.DisplayName ?? mod.Id, ChipTone.Accent));
            any = true;
        }

        if (!any)
        {
            row.AddChild(StatChip("Trinket", TrinketHonestyPhrase));
        }
    }

    /// <summary>
    /// Bare chip-value form of <see cref="GameSim.Heroes.CommissionSystem.SlotHonestyNote"/> for
    /// <see cref="GameSim.Contracts.ItemSlot.Trinket"/> — that method returns a sentence suffix
    /// (<c>" — a favor, not fighting gear"</c>) meant to trail a commission line; a chip wants the
    /// bare phrase. Trimmed at runtime off the live method rather than re-typed, so a card and a
    /// commission thread can never drift into two different phrasings of the same honesty note.
    /// </summary>
    public static readonly string TrinketHonestyPhrase =
        GameSim.Heroes.CommissionSystem.SlotHonestyNote(GameSim.Contracts.ItemSlot.Trinket)
            .TrimStart(' ', '—');

    /// <summary>A tighter <see cref="StatChip"/> for cramped card real estate (U4: the hero
    /// roster card needs 3 chips — Lv/Gold/Deepest — across a ~140px-wide card; the full chip's
    /// <see cref="GameTheme.PanelStyle"/> margins alone (12px/side) ate ~270px across 3). Shrinks
    /// the stylebox's content margins via a per-node stylebox override on a duplicated
    /// <see cref="GameTheme.PanelStyle"/> instance — <see cref="GameTheme"/>'s own margin constant
    /// stays untouched and every OTHER themed panel in the app keeps its normal breathing room.
    /// Text stays at <see cref="GameTheme.LegibilityFloor"/>, never smaller.</summary>
    public static Control StatChipCompact(string label, string value, ChipTone tone = ChipTone.Neutral)
    {
        var chip = new PanelContainer { Name = "StatChipCompact" };
        chip.AddThemeStyleboxOverride("panel", CompactChipStyle());

        var row = new HBoxContainer { Name = "StatChipRow" };
        row.AddThemeConstantOverride("separation", CompactChipSeparation);
        chip.AddChild(row);

        var labelNode = new Label { Text = label };
        labelNode.AddThemeColorOverride("font_color", GameTheme.BodyTextColor);
        labelNode.AddThemeFontSizeOverride("font_size", GameTheme.LegibilityFloor);
        row.AddChild(labelNode);

        var valueNode = new Label { Name = "Value", Text = value };
        valueNode.AddThemeColorOverride("font_color", ToneColor(tone));
        valueNode.AddThemeFontSizeOverride("font_size", GameTheme.LegibilityFloor);
        row.AddChild(valueNode);

        return chip;
    }

    /// <summary>
    /// U7 (top-bar-explains-itself plan): a small themed pill printing a bound key's label (e.g.
    /// <c>"F11"</c>, from <see cref="ShortcutMap.KeyLabel"/>) — reuses <see
    /// cref="StatChipCompact"/>'s tight pill shape/margins so it sits beside a 24-36px HUD button
    /// without dominating it. This is the "render the badge inline on the button, not only on
    /// hover" half of the unit: <see cref="Control.TooltipText"/> still carries the full
    /// what-it-does-plus-key sentence (<see cref="ShortcutMap.Tooltip"/>), but a control with a
    /// real key no longer needs a hover to prove it has one.
    /// </summary>
    public static Control ShortcutBadge(string keyLabel)
    {
        var badge = new PanelContainer { Name = "ShortcutBadge", MouseFilter = Control.MouseFilterEnum.Ignore };
        badge.AddThemeStyleboxOverride("panel", CompactChipStyle());

        var label = new Label
        {
            Name = "ShortcutBadgeLabel",
            Text = keyLabel,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        label.AddThemeColorOverride("font_color", GameTheme.TextDim);
        label.AddThemeFontSizeOverride("font_size", GameTheme.LegibilityFloor);
        badge.AddChild(label);

        return badge;
    }

    /// <summary>Label/value gap (px) inside a <see cref="StatChipCompact"/> row — tighter than
    /// the full <see cref="StatChip"/>'s themed default HBox separation.</summary>
    private const int CompactChipSeparation = 3;

    /// <summary>Content margins (px) for <see cref="StatChipCompact"/> — a fraction of
    /// <see cref="GameTheme.PanelStyle"/>'s own margin, applied as a per-node override so the
    /// global constant it reads stays untouched.</summary>
    private const float CompactChipMarginX = 4f;
    private const float CompactChipMarginY = 2f;

    private static StyleBoxFlat CompactChipStyle()
    {
        var style = (StyleBoxFlat)GameTheme.PanelStyle().Duplicate();
        style.ContentMarginLeft = CompactChipMarginX;
        style.ContentMarginRight = CompactChipMarginX;
        style.ContentMarginTop = CompactChipMarginY;
        style.ContentMarginBottom = CompactChipMarginY;
        return style;
    }

    /// <summary>An <see cref="ArtRect"/> in a bordered card sized for a hero portrait — the
    /// class-tinted frame the roster composes per hero.</summary>
    public static Control PortraitFrame(
        string artKey, float size = PortraitSize, Texture2D? fallbackIcon = null, string? caption = null,
        bool ellipsizeCaption = false)
    {
        var frame = new PanelContainer { Name = "PortraitFrame" };
        frame.AddChild(ArtRect(artKey, new Vector2(size, size), fallbackIcon, caption, ellipsizeCaption));
        return frame;
    }

    /// <summary>
    /// The single fallback-safe art-loader bridge (KTD3): on a manifest hit, a
    /// <see cref="TextureRect"/> (<paramref name="stretchMode"/>,
    /// <see cref="TextureRect.ExpandModeEnum.IgnoreSize"/> so <paramref name="size"/> — not the
    /// source texture's own pixel dimensions — governs the minimum size) carrying the generated
    /// texture, stacked over a centered caption <see cref="Label"/> when <paramref name="caption"/>
    /// is non-null; on any miss, a theme-styled placeholder — a framed panel holding
    /// <paramref name="fallbackIcon"/> (default: a generic rune glyph via
    /// <see cref="IconRegistry.Glyph"/>) plus a caption label. Never null, never throws.
    ///
    /// <para><paramref name="stretchMode"/> (visfix4): every existing caller wants the ORIGINAL
    /// letterbox-and-center behavior (portraits/icons/item art are roughly square, so
    /// <see cref="TextureRect.StretchModeEnum.KeepAspectCentered"/> never crops anything worth
    /// keeping), which is why it stays the default. A wide banner-shaped source — e.g. a
    /// 1024x260 venue backdrop dropped into a square-ish box — is the one shape that default
    /// mishandles: scaled to fit, its height already matches the box before its width does, so it
    /// renders as a thin centered sliver with dead space above and below. Pass
    /// <see cref="TextureRect.StretchModeEnum.KeepAspectCovered"/> for that shape instead — it
    /// scales to fully cover the box and crops the overflow, so the box always shows a real,
    /// full-bleed slice of the art rather than advertising empty space as a broken load.</para>
    /// </summary>
    public static Control ArtRect(
        string artKey, Vector2 size, Texture2D? fallbackIcon = null, string? caption = null,
        bool ellipsizeCaption = false,
        TextureRect.StretchModeEnum stretchMode = TextureRect.StretchModeEnum.KeepAspectCentered)
    {
        if (IconRegistry.TryArt(artKey, out var texture))
        {
            var textureRect = new TextureRect
            {
                Name = "ArtRect",
                Texture = texture,
                CustomMinimumSize = size,
                StretchMode = stretchMode,
                // Central fix for the class of bug LW5 first hit and patched locally (DepthsPanel,
                // PR #119): ExpandMode defaults to KeepSize, whose GetMinimumSize() reports the
                // TEXTURE'S OWN pixel size — every generated asset ships ~1024px square — so
                // GetCombinedMinimumSize() = max(CustomMinimumSize, that native size) silently
                // overrode the requested `size` (a 96px portrait, a 56px item icon, ...), ballooning
                // the tile and squeezing every sibling label to one character per line. IgnoreSize
                // lets `size` alone govern layout, as every caller here already assumes.
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };

            if (caption is null)
            {
                return textureRect;
            }

            // Caption on a real-art HIT (previously silently dropped — only the no-art fallback
            // below ever built a Label, so e.g. the hero roster's PortraitFrame caption never
            // rendered in the normal case where art exists). Stack the art over a centered
            // caption, mirroring the fallback's own art-over-caption shape below.
            //
            // R7-class guard: reserve width beyond the bare art tile for the caption. A square
            // portrait/item tile (e.g. PortraitSize=96) is narrower than a short name needs at
            // GameTheme.BodyFontSize — without this floor a WordSmart label can be squeezed
            // narrow enough to hard-wrap mid-word. KeepAspectCentered still renders the art at
            // its own aspect within the wider cell.
            //
            // P2-SCREEN-27 (owner GPU capture, Tavern hero rows): CaptionMinWidth is a flat
            // floor sized for the WordSmart wrap risk above — nothing an `ellipsizeCaption`
            // caller can ever hit, since CaptionLabel's branch for it sets AutowrapMode.Off with
            // ClipText + TrimEllipsis. Applying it anyway is "the frame is fixed while art
            // varies": a compact 56px tile (TavernPanel's PatronPortraitSize) reserved the SAME
            // 116px a 96px roster portrait does. So an ellipsized caption's floor is what THIS
            // caption's own text needs (<see cref="MeasureLabelWidth"/>) — but BOUNDED AT BOTH
            // ENDS, because measured-and-unbounded is worse than the flat constant in both
            // directions (both measured at GameTheme.BodyFontSize on 2026-09-14):
            //   * below — "Dagger" needs 55px, so a 56px recipe tile's caption rendered 56px
            //     wide and LayoutTests' R7 canary failed it, rightly: a 56px label that fits and
            //     a 56px label that was squeezed are indistinguishable on screen, and this kit
            //     must not emit either. Hence <see cref="CaptionReadableMinWidth"/>.
            //   * above — "Hardened Leather Vest" needs 179px, so one long name in a LIST of
            //     cards would drag that card's art column to 179px while its neighbours sat at
            //     56px, and a column stops being a column. CaptionMinWidth is that column's
            //     width, and ellipsizing past it is exactly what TrimEllipsis is for. (The
            //     "Brunhilde" -> "Brunhi" clipping this PR's first attempt hit came from flooring
            //     at the bare 56px ART width, not from 116px: no hero name measures over 81px.)
            var captionFloor = ellipsizeCaption ? EllipsizedCaptionFloor(caption) : CaptionMinWidth;
            var captioned = new VBoxContainer
            {
                Name = "ArtRectCaptioned",
                CustomMinimumSize = new Vector2(Mathf.Max(size.X, captionFloor), 0),
            };
            captioned.AddChild(textureRect);
            captioned.AddChild(CaptionLabel(caption, ellipsizeCaption));
            return captioned;
        }

        // R7-class guard (same reasoning as the real-art caption branch above): this placeholder
        // ALWAYS renders a caption (`caption ?? artKey`, never suppressed), so a small requested
        // `size` (e.g. a 56px shop-card item icon) left this label just as narrow as the real-art
        // one used to be — playtest findings 2026-07-19 §8's "Pine/Buckle/r",
        // "Soldier/'s/Longs/word" reproduce on exactly this branch (the rival catalog's items
        // carry no committed art, so every rival-shelf card hits this placeholder, not the
        // real-art branch above).
        WarnOnceOnArtMiss(artKey);

        // P2-SCREEN-27: the same bounded floor as the real-art caption branch above, for the
        // same reasons — an ellipsized caption never wraps, so a flat reservation against a
        // WordSmart wrap it cannot hit only inflates the frame past its own art.
        var placeholderCaptionFloor =
            ellipsizeCaption ? EllipsizedCaptionFloor(caption ?? artKey) : CaptionMinWidth;
        var placeholder = new PanelContainer
        {
            Name = "ArtRectFallback",
            CustomMinimumSize = new Vector2(Mathf.Max(size.X, placeholderCaptionFloor), size.Y),
        };
        var body = new VBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };
        placeholder.AddChild(body);

        var icon = new TextureRect
        {
            Name = "FallbackIcon",
            Texture = fallbackIcon ?? IconRegistry.Glyph(DefaultFallbackGlyph),
            CustomMinimumSize = size * 0.5f,
            // P2-SCREEN-29: same LW5/PR #119 class as the real-art branch above — without this,
            // KeepSize's GetMinimumSize() reports the fallback glyph's own pixel size instead of
            // `size * 0.5f`.
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        body.AddChild(icon);

        var label = CaptionLabel(caption ?? artKey, ellipsizeCaption, fallbackName: true);
        body.AddChild(label);

        return placeholder;
    }

    /// <summary>Art keys already reported missing this process — <see cref="ArtRect"/> is rebuilt on
    /// every panel refresh, so without this an absent icon would push one warning per redraw and
    /// bury every other anomaly in the playtest log.</summary>
    private static readonly System.Collections.Generic.HashSet<string> ArtMissWarned =
        new(StringComparer.Ordinal);

    /// <summary>
    /// Announce the one degrade in this file a player actually sees: a requested art id had no
    /// committed pixels, so the caller gets a captioned placeholder box instead of the thing.
    ///
    /// <para>This is the log whose absence let six craftable Tier 8-14 recipes ship with no icon
    /// and no playtest run ever notice — the fallback is deliberately graceful, and graceful with
    /// no message is indistinguishable from working. <see cref="IconRegistry.Art"/> and
    /// <c>TryArt</c> stay silent on purpose: they are also the probe primitive for legitimately
    /// optional lookups (a flat icon has no <c>_n</c> normal map; <c>TownAssets2D.ForHero</c> walks
    /// a fallback ladder on purpose), so warning there would cry wolf. THIS site is the one that
    /// only runs when a real placeholder is about to be drawn.</para>
    ///
    /// <para>Once per key per process, so `EngineLogAnomalies.Scan` sees each distinct missing id
    /// exactly once no matter how many times its panel is redrawn.</para>
    /// </summary>
    private static void WarnOnceOnArtMiss(string artKey)
    {
        if (ArtMissWarned.Add(artKey))
        {
            EngineDistress.Warn(
                $"[UiKit] no committed art for '{artKey}' — drawing a captioned placeholder box in "
                + "its place. The panel still works; the player sees a glyph and a name instead of "
                + "the art.");
        }
    }

    /// <summary>Test-only: forget which art keys have been reported, so a test that asserts the
    /// warning fires is not silenced by an earlier test in the same process having already seen the
    /// same key. Mirrors <see cref="EngineDistress.ResetForTests"/>'s purpose.</summary>
    public static void ResetArtMissWarningsForTests() => ArtMissWarned.Clear();

    /// <summary>Build an <see cref="ArtRect"/> caption label: word-wrapped (never mid-word) by
    /// default, or single-line ellipsized when <paramref name="ellipsize"/> is true — the roster
    /// card's shape (U4), where a long hero name must clip with an ellipsis rather than wrap and
    /// blow out the card's fixed-column height.</summary>
    private static Label CaptionLabel(string text, bool ellipsize, bool fallbackName = false)
    {
        var label = new Label
        {
            Name = fallbackName ? "FallbackCaption" : "Caption",
            Text = text,
            HorizontalAlignment = HorizontalAlignment.Center,
        };

        if (ellipsize)
        {
            label.ClipText = true;
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            label.AutowrapMode = TextServer.AutowrapMode.Off;
        }
        else
        {
            // Word, not WordSmart (R7-class guard): WordSmart falls back to an
            // arbitrary/per-character break when a single word doesn't fit the box — the exact
            // "Soldier's Longsword" -> "Soldier's/Longswor/d" mid-word split the playtest findings
            // quote. Word wraps ONLY at word boundaries, full stop; a caption box narrower than
            // one word overflows slightly rather than fragmenting.
            label.AutowrapMode = TextServer.AutowrapMode.Word;
        }

        return label;
    }

    /// <summary>P2-SCREEN-27: the width an ellipsized caption reserves — what <paramref
    /// name="text"/> actually needs, but never narrower than <see cref="CaptionReadableMinWidth"/>
    /// and never wider than the <see cref="CaptionMinWidth"/> column it sits in. See <see
    /// cref="ArtRect"/>'s own remarks for what each bound is holding off.</summary>
    private static float EllipsizedCaptionFloor(string text) =>
        Mathf.Clamp(MeasureLabelWidth(text), CaptionReadableMinWidth, CaptionMinWidth);

    /// <summary>P2-SCREEN-27: the real, unclipped single-line width <paramref name="text"/> needs
    /// at the theme's default font — <see cref="Control.GetMinimumSize"/> on a plain <see
    /// cref="Label"/> with neither <see cref="Label.ClipText"/> nor autowrap set (both default
    /// off), which is Godot's own text-metrics answer, not a guessed character count. A clipped
    /// or autowrapped Label reports a near-zero minimum instead (it no longer NEEDS room, since
    /// it can shrink to whatever it is given), so this measures with a bare, throwaway probe —
    /// same theme/font every real <see cref="CaptionLabel"/> resolves, since neither sets one of
    /// its own.
    ///
    /// <para><b><see cref="GodotObject.Free"/>, never <c>Dispose</c>/<c>using</c>.</b> Disposing a
    /// C# wrapper around a NON-RefCounted Godot object releases the managed binding and leaves the
    /// native <see cref="Node"/> alive — and a node that was never added to a tree is, by Godot's
    /// own definition, an orphan. Written with <c>using</c> this helper stranded 1040 nodes across
    /// 50 panel rebuilds (<c>PanelRebuildDoesNotLeakNodesTests</c>, measured 2026-09-14), which is
    /// the exact pressure that kills the shared engine-test runtime mid-suite. The probe never
    /// joins a tree, so <see cref="GodotObject.Free"/> is safe here where it would not be inside a
    /// live panel (see <c>PanelGraveyard</c> for why every DETACHED node takes the other
    /// route).</para></summary>
    private static float MeasureLabelWidth(string text)
    {
        var probe = new Label { Text = text };
        try
        {
            return probe.GetMinimumSize().X;
        }
        finally
        {
            probe.Free();
        }
    }

    private static Color ToneColor(ChipTone tone) => tone switch
    {
        ChipTone.Positive => GameTheme.CoolantColor,
        ChipTone.Negative => GameTheme.BloodColor,
        // UI-1: re-pointed to the WarnColor alias (same EmberColor value) so this switch reads
        // against GameTheme's semantic names, not a raw palette pick.
        ChipTone.Accent => GameTheme.WarnColor,
        ChipTone.Gold => GameTheme.GoldColor,
        _ => GameTheme.BodyTextColor,
    };

    // ── UI-2: cozy list/HUD builders ───────────────────────────────────────────────────────────
    // New, additive builders for the HUD + drawer units (next up): a compact icon+value pill,
    // a fixed-column shop/recipe row, and a drawer's title strip. All read GameTheme tokens only
    // — no local color/size literals — and stay null/fallback-safe like every other builder above.

    /// <summary>Icon size (px) inside an <see cref="IconChip"/>.</summary>
    private const float IconChipIconSize = 18f;

    /// <summary>Icon-to-value gap (px) inside an <see cref="IconChip"/>.</summary>
    private const int IconChipGap = 6;

    /// <summary>
    /// A compact icon+value pill (UI-2) — an 18px icon next to a tone-colored value label, sharing
    /// <see cref="StatChipCompact"/>'s tight (4/2) margins so it drops into the same cramped HUD/
    /// card real estate. Unlike <see cref="StatChip"/>/<see cref="StatChipCompact"/> (label +
    /// value text), this is icon + value — the HUD's "gold coin icon, 42" shape, not "Gold: 42".
    /// <paramref name="icon"/> is null-tolerant: a null texture renders as a blank icon slot
    /// rather than throwing (mirrors <see cref="SimPanel"/>'s <c>AddIcon</c>).
    /// </summary>
    public static Control IconChip(Texture2D? icon, string value, ChipTone tone = ChipTone.Neutral)
    {
        var chip = new PanelContainer { Name = "IconChip" };
        chip.AddThemeStyleboxOverride("panel", CompactChipStyle());

        var row = new HBoxContainer { Name = "IconChipRow" };
        row.AddThemeConstantOverride("separation", IconChipGap);
        chip.AddChild(row);

        var iconRect = new TextureRect
        {
            Name = "Icon",
            Texture = icon,
            CustomMinimumSize = new Vector2(IconChipIconSize, IconChipIconSize),
            // P2-SCREEN-29: without ExpandMode, KeepSize's GetMinimumSize() reports the icon
            // texture's own pixel size instead of IconChipIconSize (18px) — see UiKit.ArtRect.
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        row.AddChild(iconRect);

        var valueNode = new Label { Name = "Value", Text = value };
        valueNode.AddThemeColorOverride("font_color", ToneColor(tone));
        valueNode.AddThemeFontSizeOverride("font_size", GameTheme.LegibilityFloor);
        row.AddChild(valueNode);

        return chip;
    }

    /// <summary>Fixed row height (px) for a <see cref="ListRow"/>.</summary>
    public const float ListRowHeight = 32f;

    private const float ListRowIconSize = 24f;
    private const float ListRowPriceWidth = 64f;
    private const float ListRowOwnedWidth = 40f;
    private const float ListRowActionWidth = 72f;

    /// <summary>Whole-row opacity (UI-2) when <see cref="ListRow"/>'s <c>enabled</c> is false —
    /// dims the entire row (icon/name/price/owned/action) rather than fading one column, so a
    /// disabled row reads as "not available right now" at a glance.</summary>
    private const float ListRowDisabledAlpha = 0.55f;

    /// <summary>
    /// A themed shop/recipe/vendor row (UI-2) — one <see cref="HBoxContainer"/> with fixed
    /// columns (icon 24px | name, Bone, fills remaining width and single-line-ellipsizes rather
    /// than wrapping | price 64px right-aligned Gold | owned "×N" 40px dim | optional <paramref
    /// name="inlineExtra"/> | action button 72px) so a whole list of rows lines up into clean
    /// columns instead of each row's own content dictating its width. A 1px Iron hairline
    /// separates rows (a full per-row box reads as one card per item, which is too heavy for a
    /// dense list); hovering swaps the row's own fill to <see cref="GameTheme.SurfaceRaised"/> —
    /// a plain stylebox swap on <c>MouseEntered</c>/<c>MouseExited</c>, not an engine Tween (this
    /// codebase's accumulated-delta-only rule).
    ///
    /// <para>When <paramref name="enabled"/> is false, the whole row dims to
    /// <see cref="ListRowDisabledAlpha"/>, the price tints <see cref="GameTheme.DangerColor"/>,
    /// and <paramref name="action"/> is disabled with <paramref name="whyNot"/> as its tooltip —
    /// the exact <c>SimPanel.GateButton</c> contract (Disabled + player-phrased tooltip),
    /// inlined here since <c>GateButton</c> itself is a <c>SimPanel</c>-protected member this
    /// static kit cannot call directly.</para>
    ///
    /// <para>P2-SCREEN-27: <paramref name="inlineExtra"/> (default null, every existing caller
    /// untouched) is a slot for the ONE live control a row's own action sometimes needs re-gated
    /// against (ForgePanel's per-material quantity SpinBox) — it draws inside THIS row, never as
    /// a second row underneath with no visible tie back to the button it modifies.</para>
    /// </summary>
    public static Control ListRow(
        Texture2D? icon, string name, string price, string owned, Button action, bool enabled,
        string whyNot = "", Control? inlineExtra = null)
    {
        var row = new PanelContainer
        {
            Name = "ListRow",
            CustomMinimumSize = new Vector2(0, ListRowHeight),
        };

        var normalStyle = ListRowStyle(Colors.Transparent);
        var hoverStyle = ListRowStyle(GameTheme.SurfaceRaised);
        row.AddThemeStyleboxOverride("panel", normalStyle);
        row.MouseEntered += () => row.AddThemeStyleboxOverride("panel", hoverStyle);
        row.MouseExited += () => row.AddThemeStyleboxOverride("panel", normalStyle);

        var hbox = new HBoxContainer { Name = "ListRowContent" };
        hbox.AddThemeConstantOverride("separation", GameTheme.Space8);
        row.AddChild(hbox);

        var iconRect = new TextureRect
        {
            Name = "Icon",
            Texture = icon,
            CustomMinimumSize = new Vector2(ListRowIconSize, ListRowIconSize),
            // P2-SCREEN-29: without ExpandMode, KeepSize's GetMinimumSize() reports the icon
            // texture's own pixel size instead of ListRowIconSize (24px) — see UiKit.ArtRect.
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        hbox.AddChild(iconRect);

        // P2-SCREEN-09: the blocker goes IN the label, not just the tooltip below — a disabled
        // row's own name now carries why, so a screenshot (or a glance with no mouse) reads the
        // same fact the tooltip only ever gave to a hover.
        var nameLabel = new Label
        {
            Name = "Name",
            Text = enabled || string.IsNullOrEmpty(whyNot) ? name : $"{name} — {whyNot}",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            AutowrapMode = TextServer.AutowrapMode.Off,
        };
        nameLabel.AddThemeColorOverride("font_color", GameTheme.BoneColor);
        hbox.AddChild(nameLabel);

        var priceLabel = new Label
        {
            Name = "Price",
            Text = price,
            CustomMinimumSize = new Vector2(ListRowPriceWidth, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        priceLabel.AddThemeColorOverride("font_color", enabled ? GameTheme.GoldColor : GameTheme.DangerColor);
        hbox.AddChild(priceLabel);

        var ownedLabel = new Label
        {
            Name = "Owned",
            Text = $"×{owned}",
            CustomMinimumSize = new Vector2(ListRowOwnedWidth, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        ownedLabel.AddThemeColorOverride("font_color", GameTheme.TextDim);
        hbox.AddChild(ownedLabel);

        // P2-SCREEN-27: an optional extra live control (ForgePanel's per-material quantity
        // SpinBox) slots in HERE, between owned and the action button, so a row that needs one
        // more live-editable control stays ONE row — a caller that needs this used to build its
        // own unlabeled second row underneath instead, with nothing tying it back to the button
        // it re-gates.
        if (inlineExtra is not null)
        {
            hbox.AddChild(inlineExtra);
        }

        action.CustomMinimumSize = new Vector2(ListRowActionWidth, 0);
        action.Disabled = !enabled; // SimPanel.GateButton's exact contract, inlined (see remarks)
        action.TooltipText = enabled ? string.Empty : whyNot;
        hbox.AddChild(action);

        if (!enabled)
        {
            row.Modulate = new Color(1f, 1f, 1f, ListRowDisabledAlpha);
        }

        return row;
    }

    /// <summary>A hairline-bottomed row background: <paramref name="bg"/> fill (Transparent for
    /// the resting state, <see cref="GameTheme.SurfaceRaised"/> on hover) plus a fixed 1px Iron
    /// bottom border — never a full box, so a list of rows reads as one continuous list rather
    /// than a stack of separate cards.</summary>
    private static StyleBoxFlat ListRowStyle(Color bg) => new()
    {
        BgColor = bg,
        BorderWidthBottom = 1,
        BorderColor = GameTheme.IronColor,
        ContentMarginLeft = GameTheme.Space8,
        ContentMarginRight = GameTheme.Space8,
        ContentMarginTop = GameTheme.Space4,
        ContentMarginBottom = GameTheme.Space4,
    };

    /// <summary>
    /// Strip height (px) for a <see cref="DrawerHeader"/>.
    ///
    /// <para>Was 40, which is too short for a <see cref="GameTheme.HeaderFontSize"/> display face: the
    /// title's descenders overran the strip and bled into the content slot below it. That overhang was
    /// invisible against an empty dark panel, so instead of being fixed it was worked around per-child —
    /// <c>SceneBanner</c> carried a hand-tuned 14px top inset for exactly this reason. Anything that did
    /// NOT know to compensate simply covered the title: Brian's playtest found the forge's Anvil Map
    /// overlay drawn across the "FORGE" heading and its own close button ("Forge menus don't fit screen
    /// correctly").</para>
    ///
    /// <para>56 clears the face outright, so overlays, banners, and anything added later are clear of the
    /// title by construction rather than by each remembering to dodge it. Fixing the strip and deleting
    /// the compensating inset is one change in one place instead of a growing set of magic numbers that
    /// each drift independently.</para>
    /// </summary>
    public const float DrawerHeaderHeight = 56f;

    /// <summary>On-screen height (px) of a <see cref="SceneBanner"/> — the art is authored at half
    /// this so it lands on a crisp 2x pixel scale.</summary>
    public const float SceneBannerHeight = 140f;

    /// <summary>Top inset (px) for a <see cref="SceneBanner"/>. Now 0: it existed solely to dodge the
    /// drawer title's descenders, and <see cref="DrawerHeaderHeight"/> no longer lets them into the
    /// content slot. Kept as a named dial rather than deleted so a future font swap has one obvious
    /// place to compensate, instead of a bare literal reappearing inside the builder.</summary>
    public const float SceneBannerTopInset = 0f;

    /// <summary>
    /// A painted interior banner for a drawer panel (e.g. the shop's shelves, the tavern's bar):
    /// a nearest-filtered, width-filling strip of generated pixel art that gives an otherwise
    /// list-only panel a sense of place. Null-tolerant like every other art-taking builder here —
    /// an unresolvable id yields <c>null</c> and the caller simply mounts nothing, so a fresh or
    /// headless checkout renders the panel exactly as it did before the art existed.
    /// </summary>
    public static Control? SceneBanner(string artId)
    {
        var art = IconRegistry.Art(artId);
        if (art is null)
        {
            return null;
        }

        var rect = new TextureRect
        {
            Name = $"SceneBanner_{artId}",
            Texture = art,
            CustomMinimumSize = new Vector2(0, SceneBannerHeight),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest, // crisp pixels, never smeared
            MouseFilter = Control.MouseFilterEnum.Ignore,         // decoration must never eat clicks
        };

        // The host stays even at a zero inset: it is what keeps the banner's sizing independent of the
        // panel's own content margins, and it is where a future font compensation would go.
        var host = new MarginContainer { Name = $"SceneBannerHost_{artId}", MouseFilter = Control.MouseFilterEnum.Ignore };
        host.AddThemeConstantOverride("margin_top", (int)SceneBannerTopInset);
        host.AddChild(rect);
        return host;
    }

    private const float DrawerHeaderIconSize = 24f;
    private const float DrawerHeaderCloseSize = 24f;

    /// <summary>
    /// A drawer's title strip (UI-2): a 24px icon, the title in the display/header theme-type
    /// variation (see <see cref="GameTheme.HeaderThemeType"/>), a flexible spacer, and a 24px
    /// "✕" close button wired to <paramref name="onClose"/>. <paramref name="icon"/> is
    /// null-tolerant (blank slot, not a throw) like every other icon-taking builder here.
    /// </summary>
    public static Control DrawerHeader(string title, Texture2D? icon, Action onClose)
    {
        var strip = new PanelContainer
        {
            Name = "DrawerHeader",
            CustomMinimumSize = new Vector2(0, DrawerHeaderHeight),
        };

        var row = new HBoxContainer { Name = "DrawerHeaderRow" };
        row.AddThemeConstantOverride("separation", GameTheme.Space8);
        strip.AddChild(row);

        var iconRect = new TextureRect
        {
            Name = "Icon",
            Texture = icon,
            CustomMinimumSize = new Vector2(DrawerHeaderIconSize, DrawerHeaderIconSize),
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            // Same LW5/PR#119 class as ArtRect above (P2-SCREEN-24): ExpandMode defaults to KeepSize,
            // whose GetMinimumSize() reports the glyph's own pixel size, not DrawerHeaderIconSize.
            // Measured: every glyph under res://assets/icons is authored 64x64 (svg width="64"
            // height="64", svg/scale=1.0 on import — e.g. gold.svg) against a 56px DrawerHeaderHeight
            // strip. GetCombinedMinimumSize() was max(24, 64) = 64, so the tile ran 8px taller than
            // the strip on every drawer, and whatever sits right below at zero inset (SceneBanner, a
            // tab bar) drew over its overhang. The strip is already sized for the title face (see
            // DrawerHeaderHeight's own comment) and 24px clears it with room to spare, so the honest
            // fix is the tile, not a taller strip: IgnoreSize lets DrawerHeaderIconSize alone govern
            // layout, same as ArtRect.
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        row.AddChild(iconRect);

        var titleLabel = new Label
        {
            Name = "Title",
            Text = title,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        titleLabel.AddThemeColorOverride("font_color", GameTheme.HeaderColor);
        titleLabel.AddThemeFontSizeOverride("font_size", GameTheme.HeaderFontSize);
        titleLabel.ThemeTypeVariation = GameTheme.HeaderThemeType;
        row.AddChild(titleLabel);

        var closeButton = new Button
        {
            Name = "Close",
            Text = "✕",
            CustomMinimumSize = new Vector2(DrawerHeaderCloseSize, DrawerHeaderCloseSize),
        };
        closeButton.Pressed += () => onClose();
        row.AddChild(closeButton);

        return strip;
    }
}
