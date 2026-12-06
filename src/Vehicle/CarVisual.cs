using Godot;

/// Car look: sculpted body (CarBody) and wheels that follow the physics wheels.
/// Paint, stripe and rim colour are the garage's three choices.
public partial class CarVisual : Node3D
{
    Car _car;
    Node3D[] _steer, _spin;
    StandardMaterial3D[] _disc;
    Color _rim;

    public static readonly Color[] Paints =
    {
        new(0.04f, 0.2f, 0.62f), new(0.75f, 0.06f, 0.05f), new(0.92f, 0.92f, 0.9f), new(0.05f, 0.05f, 0.06f),
        new(0.95f, 0.55f, 0.05f), new(0.1f, 0.45f, 0.25f), new(0.5f, 0.52f, 0.56f), new(0.9f, 0.8f, 0.1f),
        new(0.4f, 0.1f, 0.5f), new(0.1f, 0.6f, 0.75f), new(0.6f, 0.15f, 0.2f), new(0.2f, 0.2f, 0.22f),
    };

    public static readonly Color[] Stripes =
    {
        new(0.95f, 0.95f, 0.95f), new(0.05f, 0.05f, 0.06f), new(0.9f, 0.8f, 0.1f),
        new(0.75f, 0.06f, 0.05f), new(0.04f, 0.2f, 0.62f), new(0.72f, 0.74f, 0.76f),
    };

    public static readonly Color[] Rims =
    {
        new(0.72f, 0.74f, 0.78f), new(0.16f, 0.16f, 0.18f), new(0.78f, 0.6f, 0.22f),
        new(0.9f, 0.9f, 0.92f), new(0.2f, 0.55f, 0.75f),
    };

    public static CarVisual For(Car car, int paint = 0, int stripe = 0, int rim = 0)
    {
        var v = new CarVisual { _car = car, Name = "Visual", _rim = Rims[rim % Rims.Length] };
        car.AddChild(v);
        v.AddChild(CarBody.Build(Paints[paint % Paints.Length], Stripes[stripe % Stripes.Length]));
        return v;
    }

    public override void _Ready()
    {
        var s = _car.S;
        _steer = new Node3D[4];
        _spin = new Node3D[4];
        _disc = new StandardMaterial3D[4];
        for (int i = 0; i < 4; i++)
        {
            var steer = new Node3D();
            AddChild(steer);
            CarBody.Wheel(s.WheelRadius, _car.Wheels[i].Front ? 0.29f : 0.33f, out _spin[i], steer, _rim);
            if (_car.Wheels[i].Left) steer.Scale = new Vector3(-1, 1, 1); // rim face outward on both sides
            _steer[i] = steer;
            // each wheel builds its own disc material, so the glow can differ corner to corner
            var disc = _spin[i].GetNodeOrNull<MeshInstance3D>("Disc");
            _disc[i] = disc?.MaterialOverride as StandardMaterial3D;
        }
        SkidMarks.For(_car);   // what the tyres leave behind outlives the frame
        TyreSmoke.For(_car);
    }

    public override void _Process(double delta)
    {
        if (!_car.Ready) return;
        for (int i = 0; i < 4; i++)
        {
            var w = _car.Wheels[i];
            float len = Mathf.Clamp(w.SuspLength, 0, _car.S.RestLength);
            _steer[i].Position = w.Mount - Vector3.Up * len;
            _steer[i].Rotation = new Vector3(0, w.Steer, 0);
            _spin[i].Rotation = new Vector3(-w.SpinAngle, 0, 0);

            // brakes glow out of their own temperature: dull red around 400 C, orange near 800
            var mat = _disc[i];
            if (mat == null) continue;
            float heat = w.BrakeTemp;
            bool lit = heat > 0.35f;
            mat.EmissionEnabled = lit;
            if (lit)
            {
                float k = Mathf.Clamp((heat - 0.35f) / 0.9f, 0f, 1f);
                mat.Emission = new Color(1f, 0.26f, 0.05f).Lerp(new Color(1f, 0.66f, 0.26f), k);
                mat.EmissionEnergyMultiplier = 0.6f + 2.6f * k;
            }
        }
    }
}
