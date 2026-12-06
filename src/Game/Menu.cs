using Godot;
using System;

/// Front end: single player, online, the garage and settings. Esc toggles it during a race.
public partial class Menu : CanvasLayer
{
    public NetSession Net;
    public Race Race;

    Label _status, _players, _garageCaption;
    LineEdit _code;
    Button _start;
    SubViewport _preview;
    Camera3D _previewCam;
    Node3D _spun;
    bool _framed;

    public override void _Ready()
    {
        Layer = 2;
        ProcessMode = ProcessModeEnum.Always; // the front end has to work while the race is paused
        var root = new Control { AnchorRight = 1, AnchorBottom = 1 };
        AddChild(root);
        root.AddChild(new ColorRect { Color = new Color(0.02f, 0.03f, 0.05f, 0.72f), AnchorRight = 1, AnchorBottom = 1 });

        _panel = new PanelContainer { AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.5f, AnchorBottom = 0.5f, OffsetLeft = -520, OffsetRight = 520, OffsetTop = -330, OffsetBottom = 330 };
        _panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.055f, 0.065f, 0.085f, 0.97f),
            BorderColor = new Color(1, 1, 1, 0.10f),
            BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
            CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10, CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10,
        });
        root.AddChild(_panel);
        var margin = new MarginContainer();
        foreach (var side in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride($"margin_{side}", 26);
        _panel.AddChild(margin);
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 10);
        margin.AddChild(column);

        var title = new Label { Text = "MySim Racing", HorizontalAlignment = HorizontalAlignment.Center };
        title.AddThemeFontSizeOverride("font_size", 44);
        column.AddChild(title);
        var subtitle = new Label { Text = "Yas Marina · GT class · 480 hp", HorizontalAlignment = HorizontalAlignment.Center };
        subtitle.AddThemeColorOverride("font_color", new Color(0.68f, 0.72f, 0.78f));
        column.AddChild(subtitle);

        _tabs = new TabContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        column.AddChild(_tabs);
        var tabs = _tabs;
        tabs.AddChild(RacePage());
        tabs.AddChild(GaragePage());
        tabs.AddChild(OnlinePage());
        tabs.AddChild(SettingsPage());

        Net.Status += s => _status.Text = s;
        Net.PlayerJoined += _ => Refresh();
        Net.PlayerLeft += _ => Refresh();
        Race.Started += () => { Visible = false; GetTree().Paused = false; };
        Refresh();
    }

    PanelContainer _panel;
    TabContainer _tabs;

    /// For screenshot runs: show one of the pages (0 race, 1 garage, 2 online, 3 settings).
    public void ShowTab(int index) { if (_tabs != null) _tabs.CurrentTab = index; }

    // ---- race ----
    Control RacePage()
    {
        var page = new VBoxContainer { Name = "Race" };
        page.AddThemeConstantOverride("separation", 8);
        page.AddChild(Header("Single player"));
        page.AddChild(Text("Race a grid of AI cars, or take the circuit on your own.", 0.66f));

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 26);
        row.AddChild(Spin("Laps", 1, 50, 5, v => _lapsValue = (int)v));
        row.AddChild(Spin("Opponents", 0, 7, 3, v => _botsValue = (int)v));
        page.AddChild(row);

        var paceRow = new HBoxContainer();
        paceRow.AddThemeConstantOverride("separation", 8);
        paceRow.AddChild(new Label { Text = "AI pace" });
        _pace = new OptionButton { CustomMinimumSize = new Vector2(120, 34) };
        _pace.AddItem("Rookie");
        _pace.AddItem("Pro");
        _pace.AddItem("Ace");
        _pace.Selected = Settings.AiPace <= 0.88f ? 0 : Settings.AiPace <= 0.97f ? 1 : 2;
        _pace.ItemSelected += i =>
        {
            Settings.AiPace = i switch { 0 => 0.85f, 1 => 0.95f, _ => 1f };
            Settings.Save();
        };
        paceRow.AddChild(_pace);
        page.AddChild(paceRow);

        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 12);
        buttons.AddChild(Btn("Start race", () =>
        {
            Race.AiPace = Settings.AiPace;
            Race.StartSingle(_botsValue, _lapsValue);
            Visible = false;
            GetTree().Paused = false;
        }));
        buttons.AddChild(Btn("Practice", () => { Race.StartPractice(); Visible = false; GetTree().Paused = false; }));
        page.AddChild(buttons);

        page.AddChild(Header("Controls"));
        page.AddChild(Text("W / S or up / down: throttle and brake   ·   A / D or left / right: steer\nSpace: handbrake   ·   C: camera   ·   R: reset to the road   ·   Esc: this menu", 0.6f));
        page.AddChild(new Control { SizeFlagsVertical = Control.SizeFlags.ExpandFill });
        return page;
    }

    int _lapsValue = 5, _botsValue = 3;

    // ---- garage ----
    Control GaragePage()
    {
        var page = new VBoxContainer { Name = "Garage" };
        page.AddThemeConstantOverride("separation", 8);
        page.AddChild(Header("Garage"));
        page.AddChild(Text("Pick a paint, a stripe and a rim colour. The car in this preview is the car you race.", 0.66f));

        var split = new HBoxContainer();
        split.AddThemeConstantOverride("separation", 18);
        page.AddChild(split);

        _preview = new SubViewport { Size = new Vector2I(440, 250), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        var frame = new SubViewportContainer { Stretch = true, CustomMinimumSize = new Vector2(440, 250) };
        frame.AddChild(_preview);
        split.AddChild(frame);
        BuildPreviewStage();

        var choices = new VBoxContainer { CustomMinimumSize = new Vector2(320, 0) };
        choices.AddThemeConstantOverride("separation", 6);
        split.AddChild(choices);
        choices.AddChild(Text("Paint", 0.8f));
        choices.AddChild(SwatchGrid(CarVisual.Paints, () => Settings.Paint, i => Settings.Paint = i, 6));
        choices.AddChild(Text("Stripe", 0.8f));
        choices.AddChild(SwatchGrid(CarVisual.Stripes, () => Settings.Stripe, i => Settings.Stripe = i, 6));
        choices.AddChild(Text("Rims", 0.8f));
        choices.AddChild(SwatchGrid(CarVisual.Rims, () => Settings.Rim, i => Settings.Rim = i, 5));
        _garageCaption = Text("", 0.7f);
        choices.AddChild(_garageCaption);

        choices.AddChild(Text("Setup", 0.8f));
        choices.AddChild(Slider("Brake bias", 0.50f, 0.72f, 0.01f,
            () => Settings.BrakeBias, v => Settings.BrakeBias = v, v => $"{v * 100:F0}% front"));
        choices.AddChild(Slider("Roll stiffness", 0.40f, 0.72f, 0.01f,
            () => Settings.ArbBalance, v => Settings.ArbBalance = v, v => $"{v * 100:F0}% front"));
        choices.AddChild(Slider("Downforce", 0.70f, 1.30f, 0.05f,
            () => Settings.Downforce, v => Settings.Downforce = v, v => $"x{v:F2}"));
        choices.AddChild(Text("Applied to your car the next time a session starts.", 0.6f));

        RefreshGarage();
        // the tab is shorter than the page once the setup sliders are in it, so scroll rather than
        // hiding the bottom of the setup behind the panel edge
        var scroll = new ScrollContainer { Name = "Garage", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        page.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(page);
        return scroll;
    }

    void BuildPreviewStage()
    {
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.015f, 0.017f, 0.022f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.5f, 0.55f, 0.62f),
            AmbientLightEnergy = 0.55f,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled,
            GlowEnabled = true,
        };
        _preview.AddChild(new WorldEnvironment { Environment = env });
        _preview.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-42, -38, 0), LightEnergy = 1.8f, ShadowEnabled = true });
        _preview.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-20, 150, 0), LightEnergy = 0.5f });

        // aim with an explicit transform: LookAt needs a settled global transform, and this node
        // is still being built when the preview is created
        var eye = new Vector3(5.4f, 2.4f, 5.6f);
        _previewCam = new Camera3D { Fov = 40, Near = 0.05f };
        _preview.AddChild(_previewCam);
        _previewCam.Transform = new Transform3D(Basis.Identity, eye).LookingAt(new Vector3(0, 0.45f, 0), Vector3.Up);

        _preview.AddChild(new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(40, 40) },
            Position = new Vector3(0, 0, 0),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.05f, 0.055f, 0.065f), Roughness = 0.7f, Metallic = 0.1f },
        });

        _spun = new Node3D { Position = Vector3.Up * 0.34f };
        _preview.AddChild(_spun);
    }

    void RefreshGarage()
    {
        if (_spun == null) return;
        foreach (var child in _spun.GetChildren()) { _spun.RemoveChild(child); child.QueueFree(); }
        _spun.AddChild(CarBody.Build(CarVisual.Paints[Settings.Paint % CarVisual.Paints.Length], CarVisual.Stripes[Settings.Stripe % CarVisual.Stripes.Length]));

        var s = new CarSpec();
        for (int i = 0; i < 4; i++)
        {
            bool front = i < 2, left = i % 2 == 0;
            var steer = new Node3D
            {
                Position = new Vector3((left ? -1 : 1) * (front ? s.TrackFront : s.TrackRear) / 2, 0, (front ? -1 : 1) * s.Wheelbase / 2),
            };
            CarBody.Wheel(s.WheelRadius, front ? 0.29f : 0.33f, out _, steer, CarVisual.Rims[Settings.Rim % CarVisual.Rims.Length]);
            if (left) steer.Scale = new Vector3(-1, 1, 1);
            _spun.AddChild(steer);
        }
        if (_garageCaption != null)
            _garageCaption.Text = $"Paint {Settings.Paint + 1}/{CarVisual.Paints.Length}  ·  stripe {Settings.Stripe + 1}/{CarVisual.Stripes.Length}  ·  rims {Settings.Rim + 1}/{CarVisual.Rims.Length}";
    }

    /// A labelled slider: name on the left, the value it is writing on the right, so a change can
    /// be read at a glance without a value popup opening over the car preview.
    VBoxContainer Slider(string label, float min, float max, float step, Func<float> get, Action<float> set, Func<float, string> show)
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 2);
        var head = new HBoxContainer();
        var name = Text(label, 0.7f);
        name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(name);
        // no wrapping: a value label that wraps turns "60% front" into a vertical ribbon
        var value = new Label { Text = "", AutowrapMode = TextServer.AutowrapMode.Off, HorizontalAlignment = HorizontalAlignment.Right };
        value.AddThemeColorOverride("font_color", new Color(1, 1, 1, 0.7f));
        head.AddChild(value);
        box.AddChild(head);
        var slider = new HSlider { MinValue = min, MaxValue = max, Step = step, Value = get(), CustomMinimumSize = new Vector2(0, 14) };
        void Refresh() => value.Text = show(get());
        Refresh();
        slider.ValueChanged += v => { set((float)v); Refresh(); Settings.Save(); };
        box.AddChild(slider);
        return box;
    }

    Control SwatchGrid(Color[] colors, Func<int> get, Action<int> set, int perRow)
    {
        var grid = new GridContainer { Columns = perRow };
        grid.AddThemeConstantOverride("h_separation", 6);
        grid.AddThemeConstantOverride("v_separation", 6);
        var group = new ButtonGroup();
        for (int i = 0; i < colors.Length; i++)
        {
            int idx = i;
            var b = new Button { ToggleMode = true, ButtonGroup = group, CustomMinimumSize = new Vector2(44, 30), TooltipText = $"Option {i + 1}" };
            var normal = new StyleBoxFlat { BgColor = colors[i], CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 };
            var chosen = new StyleBoxFlat { BgColor = colors[i].Lightened(0.18f), BorderColor = Colors.White, BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2, CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 };
            b.AddThemeStyleboxOverride("normal", normal);
            b.AddThemeStyleboxOverride("hover", normal);
            b.AddThemeStyleboxOverride("pressed", chosen);
            b.ButtonPressed = i == get();
            b.Pressed += () => { set(idx); Settings.Save(); RefreshGarage(); };
            grid.AddChild(b);
        }
        return grid;
    }

    // ---- online ----
    Control OnlinePage()
    {
        var page = new VBoxContainer { Name = "Online" };
        page.AddThemeConstantOverride("separation", 8);
        page.AddChild(Header("Online race"));
        page.AddChild(Text("Host a peer-to-peer race on your network, or join with a code or IP address.", 0.66f));
        page.AddChild(Btn("Host online race", () => { if (Net.Host() == Error.Ok) Refresh(); }));
        _code = new LineEdit { PlaceholderText = "Join code or IP address" };
        page.AddChild(_code);
        page.AddChild(Btn("Join", () => Net.Join(_code.Text)));
        _start = Btn("Start race", () => { Race.Laps = _lapsValue; Race.HostStart(); });
        page.AddChild(_start);
        _players = Text("", 0.9f);
        page.AddChild(_players);
        _status = Text("", 0.7f);
        page.AddChild(_status);
        page.AddChild(new Control { SizeFlagsVertical = Control.SizeFlags.ExpandFill });
        return page;
    }

    // ---- settings ----
    Control SettingsPage()
    {
        var page = new VBoxContainer { Name = "Settings" };
        page.AddThemeConstantOverride("separation", 8);
        page.AddChild(Header("Graphics"));
        _q = new OptionButton();
        foreach (var name in Enum.GetNames(typeof(Settings.Quality))) _q.AddItem(name);
        _q.Selected = (int)Settings.Current;
        _q.ItemSelected += i =>
        {
            Settings.Apply((Settings.Quality)(int)i, GetViewport(), Main.WorldEnv, Main.Sun);
            Settings.Save();
        };
        page.AddChild(_q);
        page.AddChild(Text("Low scales the 3D view down and drops shadows and reflections, for phones.\nUltra adds screen-space reflections and indirect light.", 0.6f));
        page.AddChild(new Control { SizeFlagsVertical = Control.SizeFlags.ExpandFill });
        page.AddChild(Btn("Quit", () => GetTree().Quit()));
        return page;
    }

    OptionButton _q;
    OptionButton _pace;

    // ---- helpers ----
    static Label Header(string text)
    {
        var l = new Label { Text = text };
        l.AddThemeFontSizeOverride("font_size", 24);
        return l;
    }

    static Label Text(string text, float alpha)
    {
        var l = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        l.AddThemeColorOverride("font_color", new Color(1, 1, 1, alpha));
        return l;
    }

    static HBoxContainer Spin(string label, int min, int max, int value, Action<double> onChanged)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        row.AddChild(new Label { Text = label });
        var box = new SpinBox { MinValue = min, MaxValue = max, Value = value, CustomMinimumSize = new Vector2(96, 34) };
        box.ValueChanged += v => onChanged(v);
        row.AddChild(box);
        return row;
    }

    static Button Btn(string text, Action onPress)
    {
        var b = new Button { Text = text, CustomMinimumSize = new Vector2(0, 40) };
        b.Pressed += onPress;
        return b;
    }

    void Refresh()
    {
        bool online = Net.Active;
        _start.Visible = online && Multiplayer.IsServer();
        _players.Text = online ? $"Players: {Multiplayer.GetPeers().Length + 1}" : "Not connected";
    }

    public override void _Process(double delta)
    {
        if (_spun != null) _spun.Rotation = new Vector3(0, _spun.Rotation.Y + (float)delta * 0.4f, 0);
        if (!_framed && _previewCam != null && _previewCam.IsInsideTree())
        {
            _previewCam.LookAt(new Vector3(0, 0.45f, 0), Vector3.Up);
            _framed = true;
        }
    }

    /// Esc pauses a race and opens the front end; behind the menu the world stops, so you never
    /// come back to a car that has driven into a wall while you were reading the settings.
    void Toggle()
    {
        Visible = !Visible;
        GetTree().Paused = Visible && Race != null && (Race.State == global::Race.Phase.Racing || Race.State == global::Race.Phase.Countdown);
        Refresh();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Keycode: Key.Escape }) Toggle();
    }
}
