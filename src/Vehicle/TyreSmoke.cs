using Godot;

/// Tyre effects: one smoke emitter per wheel that fires when the tyre is actually sliding, and a
/// second sandy emitter that fires when the wheel is rolling over something loose. Both are pinned
/// to the contact patch, so a lock-up, a power slide or a trip through the grass reads instantly.
public partial class TyreSmoke : Node3D
{
    Car _car;
    CpuParticles3D[] _puffs, _dust;

    /// A soft round puff, built in code so clouds need no asset: a radial falloff cubed, which
    /// keeps the quad invisible at the edges instead of showing a card.
    static ImageTexture SoftPuff()
    {
        const int N = 32;
        var img = Image.CreateEmpty(N, N, false, Image.Format.Rgba8);
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                // reach zero well inside the quad so no square edge can ever show
                float a = Mathf.Clamp(1f - Mathf.Sqrt(dx * dx + dy * dy) * 1.9f, 0f, 1f);
                img.SetPixel(x, y, new Color(1, 1, 1, a * a * a));
            }
        return ImageTexture.CreateFromImage(img);
    }

    static StandardMaterial3D Cloud(ImageTexture tex, Color tint) => new()
    {
        AlbedoColor = tint,
        AlbedoTexture = tex,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };

    static CpuParticles3D Emitter(string name, Material mat, float size, int amount, float life, float spread, float rise) => new()
    {
        Name = name,
        Mesh = new QuadMesh { Size = new Vector2(size, size), Material = mat },
        Amount = amount,
        Lifetime = life,
        LocalCoords = false,
        Emitting = false,
        EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere,
        EmissionSphereRadius = 0.16f,
        Direction = Vector3.Up,
        Spread = spread,
        Gravity = new Vector3(0, rise, 0),
        InitialVelocityMin = 0.5f,
        InitialVelocityMax = 2.4f,
        AngularVelocityMin = -60f,
        AngularVelocityMax = 60f,
        ScaleAmountMin = 0.5f,
        ScaleAmountMax = 1.7f,
        DampingMin = 0.4f,
        DampingMax = 1.2f,
    };

    public static TyreSmoke For(Car car)
    {
        var fx = new TyreSmoke { _car = car, Name = "TyreSmoke", TopLevel = true };
        var tex = SoftPuff();
        var smokeMat = Cloud(tex, new Color(0.88f, 0.88f, 0.86f, 0.34f));
        // dust is the same puff, just bigger, browner, and it hangs rather than climbs
        var dustMat = Cloud(tex, new Color(0.74f, 0.65f, 0.48f, 0.26f));
        fx._puffs = new CpuParticles3D[4];
        fx._dust = new CpuParticles3D[4];
        for (int i = 0; i < 4; i++)
        {
            fx._puffs[i] = Emitter($"Puff{i}", smokeMat, 0.95f, 30, 1.15f, 55f, 1.1f);
            fx._dust[i] = Emitter($"Dust{i}", dustMat, 2.6f, 20, 2.1f, 70f, 0.45f);
            fx.AddChild(fx._puffs[i]);
            fx.AddChild(fx._dust[i]);
        }
        car.AddChild(fx);
        return fx;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_car == null || !_car.Ready || _puffs == null) return;
        float speed = Mathf.Abs(_car.ForwardSpeed);
        for (int i = 0; i < 4; i++)
        {
            var w = _car.Wheels[i];
            bool ground = w.HasGround && w.Load > 400f;
            bool loose = w.Grip < 0.8f;   // grass, sand, gravel: anything the road manager marks down
            float slip = Mathf.Max(Mathf.Abs(w.Kappa) * 3f, Mathf.Abs(w.Alpha));
            // rubber smoke only on tarmac; loose surfaces throw dust instead
            bool smoking = ground && !loose && slip > 0.30f;
            bool dusty = ground && loose && speed > 3.5f;
            _puffs[i].Emitting = smoking;
            _dust[i].Emitting = dusty;
            if (smoking) _puffs[i].GlobalPosition = w.ContactPoint + Vector3.Up * 0.06f;
            if (dusty) _dust[i].GlobalPosition = w.ContactPoint + Vector3.Up * 0.14f;
        }
    }
}
