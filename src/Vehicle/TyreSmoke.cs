using Godot;

/// Tyre smoke: one particle emitter per wheel, pinned to the contact patch and switched on when
/// that tyre is actually sliding. Cheap, and it makes a lock-up or a power slide read instantly.
public partial class TyreSmoke : Node3D
{
    Car _car;
    CPUParticles3D[] _puffs;

    public static TyreSmoke For(Car car)
    {
        var smoke = new TyreSmoke { _car = car, Name = "TyreSmoke", TopLevel = true };
        var mat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.86f, 0.86f, 0.84f, 0.45f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
            VertexColorUseAsAlbedo = true,
        };
        smoke._puffs = new CPUParticles3D[4];
        for (int i = 0; i < 4; i++)
        {
            var p = new CPUParticles3D
            {
                Name = $"Puff{i}",
                Mesh = new QuadMesh { Size = new Vector2(1.1f, 1.1f), Material = mat },
                Amount = 26,
                Lifetime = 0.9,
                LocalCoords = false,
                Emitting = false,
                EmissionShape = CPUParticles3D.EmissionShapeEnum.Sphere,
                EmissionSphereRadius = 0.16f,
                Direction = Vector3.Up,
                Spread = 55f,
                Gravity = new Vector3(0, 1.1f, 0),
                InitialVelocityMin = 0.5f,
                InitialVelocityMax = 2.4f,
                AngularVelocityMin = -60f,
                AngularVelocityMax = 60f,
                ScaleAmountMin = 0.35f,
                ScaleAmountMax = 0.9f,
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
            if (hot)
            {
                p.GlobalPosition = w.ContactPoint + Vector3.Up * 0.06f;
                p.Amount = (int)Mathf.Clamp(8f + slip * 40f, 8f, 34f);
                p.Color = w.Grip < 0.8f ? new Color(0.72f, 0.66f, 0.5f, 0.4f) : new Color(0.88f, 0.88f, 0.86f, 0.42f);
            }
        }
    }
}
