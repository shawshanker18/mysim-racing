using Godot;

/// Tyre marks. A sliding wheel lays quads into a ring buffer in world space, so the line you took
/// stays on the road: black rubber on tarmac, and a lighter scuff everywhere else.
public partial class SkidMarks : MultiMeshInstance3D
{
    const int Max = 6000;

    Car _car;
    int _next;
    public int Written => _next;
    public bool Alive => IsInsideTree() && IsVisibleInTree();
    readonly Vector3[] _last = new Vector3[4];
    readonly bool[] _had = new bool[4];

    public static SkidMarks For(Car car)
    {
        var marks = new SkidMarks
        {
            _car = car,
            Name = "SkidMarks",
            TopLevel = true,             // instances are laid out in world space, not on the car
            CastShadow = ShadowCastingSetting.Off,
            ExtraCullMargin = 4096f,
            Multimesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                Mesh = new QuadMesh { Size = Vector2.One },
                InstanceCount = Max,
            },
        };
        var mm = marks.Multimesh;
        // the instances move, so give the mesh a bounding box the whole circuit fits inside and
        // never let a stale AABB cull a trail that is still on screen
        mm.CustomAabb = new Aabb(new Vector3(-6000, -6000, -6000), new Vector3(12000, 12000, 12000));
        for (int i = 0; i < Max; i++)
        {
            mm.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(Vector3.Zero), Vector3.Zero));
            mm.SetInstanceColor(i, Colors.White);
        }
        marks.MaterialOverride = new ShaderMaterial { Shader = GD.Load<Shader>("res://src/Vehicle/skid.gdshader") };
        car.AddChild(marks);
        return marks;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_car == null || !_car.Ready) return;
        for (int i = 0; i < 4; i++)
        {
            var w = _car.Wheels[i];
            var t = _car.S.Tyre;
            bool sliding = w.HasGround && w.Load > 200f &&
                (Mathf.Abs(w.Alpha) > 0.13f || Mathf.Abs(w.Kappa) > t.KappaPeak * 0.85f);
            if (!sliding)
            {
                _had[i] = false;
                continue;
            }

            Vector3 p = w.ContactPoint;
            if (!_had[i]) { _last[i] = p; _had[i] = true; continue; }
            Vector3 seg = p - _last[i];
            float len = seg.Length();
            if (len < 0.015f) continue;                    // don't flood the buffer while crawling
            if (len > 0.6f) { _last[i] = p; continue; }     // a discontinuity: start a fresh trail

            Vector3 along = seg / len;
            Vector3 up = w.Normal.LengthSquared() > 0.1f ? w.Normal.Normalized() : Vector3.Up;
            Vector3 across = along.Cross(up).Normalized();
            var basis = new Basis(across * (w.Front ? 0.29f : 0.33f), along * Mathf.Max(len, 0.02f), up);
            Multimesh.SetInstanceTransform(_next, new Transform3D(basis, (p + _last[i]) * 0.5f + up * 0.012f));
            Multimesh.SetInstanceColor(_next, w.Grip < 0.8f ? new Color(0.55f, 0.48f, 0.34f) : new Color(0.05f, 0.05f, 0.055f));
            _next = (_next + 1) % Max;
            _last[i] = p;
        }
    }
}
