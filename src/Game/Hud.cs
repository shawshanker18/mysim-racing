using Godot;

/// Speed, gear, rpm, lap timer, countdown, standings and the tyre temperature panel.
public partial class Hud : CanvasLayer
{
    public Car Car;
    public LapTimer Laps;
    public Race Race;
    Label _left, _right, _centre, _table;
    Label[] _tyres;
    static readonly string[] Corners = { "FL", "FR", "RL", "RR" };

    public override void _Ready()
    {
        _left = new Label { Position = new Vector2(40, 40) };
        _right = new Label { AnchorLeft = 1, AnchorRight = 1, OffsetLeft = -460, OffsetRight = -40, OffsetTop = 40, HorizontalAlignment = HorizontalAlignment.Right };
        _centre = new Label { AnchorLeft = 0.5f, AnchorRight = 0.5f, OffsetLeft = -300, OffsetRight = 300, OffsetTop = 200, HorizontalAlignment = HorizontalAlignment.Center };
        _table = new Label { Position = new Vector2(40, 260) };
        foreach (var l in new[] { _left, _right, _centre, _table })
        {
            l.AddThemeFontSizeOverride("font_size", l == _centre ? 96 : l == _table ? 24 : 34);
            l.AddThemeColorOverride("font_outline_color", Colors.Black);
            l.AddThemeConstantOverride("outline_size", 8);
            AddChild(l);
        }

        // tyre temperatures: the one readout a driver can actually act on, so it lives at the
        // bottom of the screen next to the pedals rather than up with the lap times
        _tyres = new Label[4];
        var row = new HBoxContainer
        {
            AnchorTop = 1, AnchorBottom = 1, OffsetTop = -64, OffsetBottom = -24,
            OffsetLeft = 40, OffsetRight = 640, Alignment = BoxContainer.AlignmentMode.Center,
        };
        row.AddThemeConstantOverride("separation", 26);
        AddChild(row);
        for (int i = 0; i < 4; i++)
        {
            _tyres[i] = new Label();
            _tyres[i].AddThemeFontSizeOverride("font_size", 22);
            _tyres[i].AddThemeColorOverride("font_outline_color", Colors.Black);
            _tyres[i].AddThemeConstantOverride("outline_size", 6);
            row.AddChild(_tyres[i]);
        }
    }

    public override void _Process(double delta)
    {
        if (Car == null) return;
        string gear = Car.Gear < 0 ? "R" : Car.Gear == 0 ? "N" : Car.Gear.ToString();
        _left.Text = $"{Mathf.Abs(Car.ForwardSpeed) * 3.6f:F0} km/h\nGear {gear}\n{Car.Rpm:F0} rpm";
        if (Laps != null)
        {
            int total = Race?.Laps ?? 0;
            string lap = total > 0 ? $"Lap {Mathf.Min(Laps.Lap, total)}/{total}" : $"Lap {Laps.Lap}";
            _right.Text = $"{lap}\n{LapTimer.Fmt(Laps.Current)}\nBest {LapTimer.Fmt(Laps.Best)}";
        }
        _centre.Text = Race == null ? "" : Race.State switch
        {
            Race.Phase.Countdown => Mathf.CeilToInt(Race.Countdown).ToString(),
            Race.Phase.Finished => "FINISHED",
            _ => "",
        };
        _table.Text = Race?.Standings ?? "";

        if (_tyres != null)
        {
            var t = Car.S.Tyre;
            for (int i = 0; i < 4; i++)
            {
                float temp = Car.Wheels[i].Temp;
                float wear = Car.Wheels[i].Wear;
                // tread only shows once it is worth knowing about, so a fresh set keeps the HUD quiet
                string tread = wear < 0.9f ? $" {wear * 100:F0}%" : "";
                _tyres[i].Text = $"{Corners[i]} {Mathf.Lerp(40, 145, (temp - 0.35f) / 0.95f):F0}°{tread}";
                _tyres[i].AddThemeColorOverride("font_color", temp > 1.15f ? new Color(1f, 0.22f, 0.15f)
                    : temp > t.PeakTemp ? new Color(1f, 0.72f, 0.2f)
                    : temp < t.WarmTemp ? new Color(0.55f, 0.78f, 1f)
                    : new Color(0.6f, 1f, 0.62f));
            }
        }
    }
}
