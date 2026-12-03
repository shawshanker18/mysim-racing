using Godot;

/// Tyre marks: a sliding wheel appends a quad to one ImmediateMesh, in world space, so the line you
/// took stays painted on the road. When the buffer fills the old trail is dropped and a new one
/// starts, which is what keeps this at a single draw call.
public partial class SkidMarks : MeshInstance3D
{
    const int MaxQuads = 5000;

    Car _car;
    ImmediateMesh _mesh;
    int _quads;
    readonly Vector3[] _last = new Vector3[4];
    readonly bool[] _had = new bool[4];

    public int Written => _quads;
    public Vector3 FirstMark, LastMark;

    public static SkidMarks For(Car car)
    {
        var marks = new SkidMarks
        {
            _car = car,
            Name = "SkidMarks",
            TopLevel = true,                       // vertices are laid out in world space
            CastShadow = ShadowCastingSetting.Off,
            ExtraCullMargin = 8192f,
            _mesh = new ImmediateMesh(),
        };
        marks.Mesh = marks._mesh;
        marks.MaterialOverride = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(1, 1, 1, 0.82f),
            Roughness = 0.95f,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        car.AddChild(marks);
        return marks;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_car == null || !_car.Ready || _mesh == null) return;
        var mat = MaterialOverride;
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
            if (len < 0.015f) continue;
            if (len > 0.6f) { _last[i] = p; continue; }

            if (_quads >= MaxQuads) { _mesh.ClearSurfaces(); _quads = 0; FirstMark = p; }
            if (_quads == 0) FirstMark = _last[i];
            LastMark = p;

            Vector3 along = seg / len;
            Vector3 up = w.Normal.LengthSquared() > 0.1f ? w.Normal.Normalized() : Vector3.Up;
            Vector3 across = along.Cross(up).Normalized() * (w.Front ? 0.31f : 0.35f) * 0.5f;
            Vector3 a = _last[i] + up * 0.02f, b = p + up * 0.02f;
            var shade = w.Grip < 0.8f ? new Color(0.42f, 0.36f, 0.26f) : new Color(0.03f, 0.03f, 0.035f);

            _mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles, mat);
            _mesh.SurfaceSetColor(shade);
            foreach (var v in new[] { a - across, a + across, b + across, a - across, b + across, b - across })
            {
                _mesh.SurfaceSetNormal(up);
                _mesh.SurfaceSetUV(new Vector2(v.X * 0.5f + v.Z * 0.5f, 0f));
                _mesh.SurfaceAddVertex(v);
            }
            _mesh.SurfaceEnd();

            _quads++;
            _last[i] = p;
        }
    }
}
