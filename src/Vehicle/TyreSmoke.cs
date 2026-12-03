using Godot;

/// Tyre smoke: one particle emitter per wheel, pinned to the contact patch and switched on when
/// that tyre is actually sliding. Cheap, and it makes a lock-up or a power slide read instantly.
public partial class TyreSmoke : Node3D
{
    Car _car;
    CpuParticles3D[] _puffs;

    /// A soft round puff, built in code so smoke needs no asset: a radial falloff squared, which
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

    public static TyreSmoke For(Car car)
    {
        var smoke = new TyreSmoke { _car = car, Name = "TyreSmoke", TopLevel = true };
        var mat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.88f, 0.88f, 0.86f, 0.34f),
            AlbedoTexture = SoftPuff(),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        smoke._puffs = new CpuParticles3D[4];
        for (int i = 0; i < 4; i++)
        {
            var p = new CpuParticles3D
            {
                Name = $"Puff{i}",
                Mesh = new QuadMesh { Size = new Vector2(0.95f, 0.95f), Material = mat },
                Amount = 30,
                Lifetime = 1.15,
                LocalCoords = false,
                Emitting = false,
                EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere,
                EmissionSphereRadius = 0.16f,
                Direction = Vector3.Up,
                Spread = 55f,
                Gravity = new Vector3(0, 1.1f, 0),
                InitialVelocityMin = 0.5f,
                InitialVelocityMax = 2.4f,
                AngularVelocityMin = -60f,
                AngularVelocityMax = 60f,
                ScaleAmountMin = 0.5f,
                ScaleAmountMax = 1.7f,
                DampingMin = 0.4f,
                DampingMax = 1.2f,
            };
            smoke.AddChild(p);
            smoke._puffs[i] = p;
        }
        car.AddChild(smoke);
        return smoke;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_car == null || !_car.Ready || _puffs == null) return;
        for (int i = 0; i < 4; i++)
        {
            var w = _car.Wheels[i];
            var p = _puffs[i];
            bool ground = w.HasGround && w.Load > 400f;
            float slip = Mathf.Max(Mathf.Abs(w.Kappa) * 3f, Mathf.Abs(w.Alpha));
            bool hot = ground && slip > 0.30f;
            p.Emitting = hot;
            if (hot) p.GlobalPosition = w.ContactPoint + Vector3.Up * 0.06f;
        }
    }
}
