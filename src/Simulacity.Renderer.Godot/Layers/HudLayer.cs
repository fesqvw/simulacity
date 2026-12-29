using System.Globalization;
using Godot;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView.Layers;

/// <summary>
/// Text over the picture: the time and counts, the colour key, the controls and the connection. F1 shows or
/// hides the controls and I the whole of it. It never takes the mouse, which belongs to the camera.
/// </summary>
public partial class HudLayer : RenderLayer
{
    // The size the panels are laid out for. A bigger or smaller window scales them, within limits.
    private const float DesignWidth = 1280;
    private const float DesignHeight = 720;
    private const float LeastScale = 0.7f;
    private const float MostScale = 2.5f;

    private static readonly Color Bright = new(1, 1, 1);
    private static readonly Color Dim = new(0.72f, 0.76f, 0.82f);
    private static readonly Color Warning = new(1f, 0.78f, 0.35f);

    private readonly Control _root = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _heading = Text(Bright, 24);
    private readonly Label _playback = Text(Dim);
    private readonly Label _progress = Text(Dim);
    private readonly Label _counts = Text(Bright);
    private readonly Label _lowest = Text(Dim, 12);
    private readonly Label _highest = Text(Dim, 12);
    private readonly Label _heights = Text(Bright);
    private readonly Label _speedLimits = Text(Bright);
    private readonly VBoxContainer _busLines = Column(2);
    private string _shownLines = string.Empty;
    private readonly Label _banner = Text(Warning, 20);
    private readonly TextureRect _gradient = new()
    {
        CustomMinimumSize = new Vector2(160, 12),
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        MouseFilter = Control.MouseFilterEnum.Ignore,
    };

    private readonly VBoxContainer _heightKey = Column(2);
    // The credit for the map's data (decision 0056). It is not part of the text that I hides.
    private readonly Label _attribution = Text(Bright, 13);
    private readonly Label _controlsHint = Text(Dim);
    private readonly GridContainer _controls = new() { Columns = 2, MouseFilter = Control.MouseFilterEnum.Ignore };
    private PanelContainer _status = null!;
    private PanelContainer _key = null!;
    private PanelContainer _help = null!;
    private PanelContainer _connectionPanel = null!;
    private bool _connected;
    private bool _showControls = true;

    protected override void OnInitialized()
    {
        var canvas = new CanvasLayer { Name = "Canvas" };
        var margins = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        foreach (string side in (string[])["left", "top", "right", "bottom"])
        {
            margins.AddThemeConstantOverride($"margin_{side}", 12);
        }

        margins.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(margins);
        canvas.AddChild(_root);
        _attribution.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0));
        _attribution.AddThemeConstantOverride("outline_size", 4);
        _attribution.HorizontalAlignment = HorizontalAlignment.Right;
        _attribution.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomRight, Control.LayoutPresetMode.Minsize, 4);
        _attribution.GrowHorizontal = Control.GrowDirection.Begin;
        _attribution.GrowVertical = Control.GrowDirection.Begin;
        canvas.AddChild(_attribution);
        AddChild(canvas);

        _status = Panel(Control.SizeFlags.ShrinkBegin, Control.SizeFlags.ShrinkBegin, _heading, _playback, _progress, _counts);
        _key = Panel(Control.SizeFlags.ShrinkEnd, Control.SizeFlags.ShrinkBegin, BuildKey());
        BuildControls();
        _help = Panel(Control.SizeFlags.ShrinkBegin, Control.SizeFlags.ShrinkEnd, _controlsHint, _controls);
        _connectionPanel = Panel(Control.SizeFlags.ShrinkCenter, Control.SizeFlags.ShrinkEnd, _banner);
        foreach (PanelContainer panel in (PanelContainer[])[_status, _key, _help, _connectionPanel])
        {
            margins.AddChild(panel);
        }

        GetViewport().SizeChanged += Rescale;
        Rescale();
        Refresh();
    }

    public override void _ExitTree() => GetViewport().SizeChanged -= Rescale;

    public override void _Process(double delta)
    {
        // A run that stops sends nothing more, so this can't wait for a snapshot.
        if (Context.Latest is { } update)
        {
            _playback.Text = HudText.Playback(update.Current, RenderContext.Now - update.ArrivedAt);
        }
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is InputEventKey { Pressed: true, Echo: false } key)
        {
            switch (key.Keycode)
            {
                case Key.F1:
                    _showControls = !_showControls;
                    Refresh();
                    break;
                case Key.I:
                    Context.Options.Text = !Context.Options.Text;
                    break;
            }
        }
    }

    public override void Apply(SnapshotUpdate update) => Refresh();

    public override void OptionsChanged() => Refresh();

    public override void ConnectionChanged(bool connected)
    {
        _connected = connected;
        Refresh();
    }

    private static Label Text(Color colour, int size = 14)
    {
        var label = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeColorOverride("font_color", colour);
        label.AddThemeFontSizeOverride("font_size", size);
        return label;
    }

    private static VBoxContainer Column(int separation)
    {
        var column = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", separation);
        return column;
    }

    private static PanelContainer Panel(Control.SizeFlags across, Control.SizeFlags down, params Control[] contents)
    {
        var style = new StyleBoxFlat { BgColor = new Color(0.06f, 0.08f, 0.11f, 0.78f) };
        style.SetCornerRadiusAll(6);
        style.SetContentMarginAll(10);
        var panel = new PanelContainer
        {
            SizeFlagsHorizontal = across,
            SizeFlagsVertical = down,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        panel.AddThemeStyleboxOverride("panel", style);
        VBoxContainer column = Column(2);
        foreach (Control content in contents)
        {
            column.AddChild(content);
        }

        panel.AddChild(column);
        return panel;
    }

    private static HBoxContainer Swatch(System.Numerics.Vector4 colour, string name)
    {
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 8);
        row.AddChild(new ColorRect
        {
            Color = Meshes.ToGodot(colour),
            CustomMinimumSize = new Vector2(14, 14),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        Label label = Text(Bright);
        label.Text = name;
        row.AddChild(label);
        return row;
    }

    private static HBoxContainer Entry(string what, string looks)
    {
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 16);
        Label left = Text(Bright);
        left.Text = what;
        left.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        Label right = Text(Dim);
        right.Text = looks;
        row.AddChild(left);
        row.AddChild(right);
        return row;
    }

    private static Label Title(string text)
    {
        Label label = Text(Dim, 12);
        label.Text = text;
        return label;
    }

    private Control BuildKey()
    {
        VBoxContainer key = Column(2);
        // Kinds are told apart by shape; colours vary within a kind.
        key.AddChild(Title("BUILDINGS"));
        key.AddChild(Entry("Residential", "pitched roof"));
        key.AddChild(Entry("Commercial", "flat roof, awning"));
        key.AddChild(Entry("Industrial", "saw-tooth roof"));
        key.AddChild(Title("VEHICLES"));
        key.AddChild(Entry("Lit tail lights", "slowing or stopped"));
        key.AddChild(Title("GROUND"));
        key.AddChild(Swatch(HeightPalette.Water, "Water"));
        key.AddChild(_heights);
        _heightKey.AddChild(_gradient);
        var ends = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        _lowest.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        ends.AddChild(_lowest);
        ends.AddChild(_highest);
        _heightKey.AddChild(ends);
        key.AddChild(_heightKey);
        key.AddChild(_speedLimits);
        key.AddChild(_busLines);
        return key;
    }

    private void BuildControls()
    {
        (string What, string How)[] controls =
        [
            ("Move", "WASD, arrows or left drag"),
            ("Turn and tilt", "Q E, R V or right drag"),
            ("Zoom", "+ - or mouse wheel"),
            ("Fit the map", "F"),
            ("Height colours", "H"),
            ("Speed limits", "L"),
            ("Line routes", "T"),
            ("Underground", "U"),
            ("Hide all text", "I"),
            ("Quit", "Esc"),
        ];
        _controls.AddThemeConstantOverride("h_separation", 16);
        _controls.AddThemeConstantOverride("v_separation", 0);
        foreach ((string what, string how) in controls)
        {
            Label left = Text(Dim);
            left.Text = what;
            Label right = Text(Bright);
            right.Text = how;
            _controls.AddChild(left);
            _controls.AddChild(right);
        }
    }

    private void Rescale()
    {
        Vector2 size = GetViewport().GetVisibleRect().Size;
        float scale = Math.Clamp(Math.Min(size.X / DesignWidth, size.Y / DesignHeight), LeastScale, MostScale);
        _root.Scale = new Vector2(scale, scale);
        _root.Size = size / scale;
    }

    private void Refresh()
    {
        _root.Visible = Context.Options.Text;
        SnapshotUpdate? update = Context.Latest;
        _attribution.Text = update?.Current.Attribution ?? string.Empty;
        _status.Visible = _key.Visible = update is not null;
        _controls.Visible = _showControls;
        _controlsHint.Text = _showControls ? "CONTROLS  (F1 hides)" : "F1: controls";

        // Before the first picture the message is all there is, so it goes in the middle.
        _connectionPanel.Visible = !_connected || update is null;
        _connectionPanel.SizeFlagsVertical = update is null ? Control.SizeFlags.ShrinkCenter : Control.SizeFlags.ShrinkEnd;
        _banner.Text = update is null
            ? "Waiting for the simulator..."
            : "Connection lost. Showing the last picture and waiting for the simulator...";

        if (update is null)
        {
            return;
        }

        _heading.Text = HudText.Heading(update.Current);
        _playback.Text = HudText.Playback(update.Current, RenderContext.Now - update.ArrivedAt);
        _progress.Text = HudText.Progress(update.Current);
        _counts.Text = string.Join('\n', HudText.Counts(update.Current));
        _speedLimits.Text = $"Speed limits: {(Context.Options.SpeedLimits ? "shown" : "hidden")} (L)";

        ShowLines(update.Current.Transit);
        bool heights = Context.Options.HeightColours;
        _heights.Text = $"Height colours: {(heights ? "on" : "off")} (H)";
        _heightKey.Visible = heights;
        if (heights)
        {
            ShowHeights(update.Terrain.Lowest, update.Terrain.Highest);
        }
    }

    // Each bus line's colour, name and stops.
    private void ShowLines(Simulacity.Contracts.TransitSnapshot transit)
    {
        Dictionary<int, string> names = transit.Stops.ToDictionary(stop => stop.Id, stop => stop.Name);
        (int Colour, string Text)[] lines =
        [
            .. transit.Lines.Select(line => (
                line.Colour,
                $"{line.Name}: {string.Join(" - ", line.Stops[0].Select(id => names.GetValueOrDefault(id, "?")))}"
                    + (line.Suspended is null ? string.Empty : " (suspended)")
                    + $"\n    {line.Waiting} waiting, {line.Carried} carried, {line.LeftBehind} left behind")),
        ];
        string shown = lines.Length == 0 ? string.Empty
            : $"{Context.Options.BusRoutes};{string.Join(';', lines)}";
        _busLines.Visible = lines.Length > 0;
        if (shown == _shownLines)
        {
            return;
        }

        _shownLines = shown;
        foreach (Node child in _busLines.GetChildren())
        {
            _busLines.RemoveChild(child);
            child.QueueFree();
        }

        _busLines.AddChild(Title($"{(Context.Latest?.Current.Transit.Lines.Any(line => line.Mode != Simulacity.Contracts.TransitModeSnapshot.Bus) == true ? "" : "BUS ")}LINES  (routes {(Context.Options.BusRoutes ? "shown" : "hidden")}, T)"));
        foreach ((int colour, string text) in lines)
        {
            _busLines.AddChild(Swatch(TransitGeometry.Colour(colour), text));
        }
    }

    // The colours the terrain has from the lowest ground on the map to the highest.
    private void ShowHeights(double lowest, double highest)
    {
        string low = string.Create(CultureInfo.InvariantCulture, $"{lowest:0.#} m");
        string high = string.Create(CultureInfo.InvariantCulture, $"{highest:0.#} m");
        if (_gradient.Texture is not null && _lowest.Text == low && _highest.Text == high)
        {
            return;
        }

        _lowest.Text = low;
        _highest.Text = high;
        const int Steps = 64;
        Image image = Image.CreateEmpty(Steps, 1, false, Image.Format.Rgba8);
        for (int i = 0; i < Steps; i++)
        {
            double height = lowest + ((highest - lowest) * i / (Steps - 1));
            image.SetPixel(i, 0, Meshes.ToGodot(HeightPalette.At(height, lowest, highest)));
        }

        _gradient.Texture = ImageTexture.CreateFromImage(image);
    }
}
