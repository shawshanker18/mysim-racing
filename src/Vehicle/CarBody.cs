using Godot;
using System;
using System.Collections.Generic;

/// Original GT-car body generated from profile curves: a lofted shell (superellipse sections
/// with fender bulges and wheel-arch openings), a fastback glasshouse, aero parts and lights.
/// Car frame: -Z forward, +X right, +Y up, origin at hub height (ground at y = -0.34).
public static class CarBody
{
    const int Ring = 56, Stations = 96;
    const float Nose = -2.38f, Tail = 2.28f;
    static readonly float[] ArchZ = { -1.35f, 1.35f };
    const float ArchR = 0.368f;

    static float S(float a, float b, float x) => Mathf.SmoothStep(a, b, x);
    static float Bump(float x, float c, float w) => Mathf.Exp(-(x - c) * (x - c) / (w * w));

    // ---- profile curves over t in [0,1] (nose -> tail) ----
    static float HalfWidth(float t) =>
        0.72f + 0.22f * S(0f, 0.16f, t) + 0.07f * Bump(t, 0.79f, 0.1f) - 0.04f * Bump(t, 0.5f, 0.12f) - 0.1f * S(0.93f, 1f, t);
    static float Hood(float t) =>
        -0.1f + 0.3f * S(0f, 0.3f, t) + 0.06f * S(0.62f, 0.85f, t) - 0.03f * S(0.94f, 1f, t);
    static float Fender(float t) =>
        0.17f * Bump(t, 0.21f, 0.085f) + 0.13f * Bump(t, 0.79f, 0.09f);
    static float Bottom(float t) => -0.25f + 0.07f * (1 - S(0f, 0.08f, t)) + 0.04f * S(0.9f, 1f, t);

    static Vector3 Point(float t, float theta)
    {
        float z = Mathf.Lerp(Nose, Tail, t);
        float hw = HalfWidth(t);
        float c = Mathf.Cos(theta), s = Mathf.Sin(theta);
        // section squareness: rounder over the nose and tail, crisper along the doors
        float n = 2.9f + 1.5f * S(0.02f, 0.26f, t) - 0.7f * S(0.9f, 1f, t);
        float x = hw * Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), 2f / n);
        float bot = Bottom(t);
        float side = Mathf.Abs(x) / hw;
        float top = Hood(t) + Fender(t) * S(0.45f, 0.92f, side) + 0.008f * Bump(side, 0.9f, 0.05f);
        float mid = bot + 0.42f * (top - bot);
        float y = s >= 0 ? mid + (top - mid) * Mathf.Pow(s, 2f / n) : mid - (mid - bot) * Mathf.Pow(-s, 2f / n);
        // side intake and fender vent: recess the skin, so the dark mesh sits in the body
        float flank = Bump(s, 0f, 0.32f);
        float carve = 0.032f * Bump(t, 0.665f, 0.055f) * flank + 0.014f * Bump(t, 0.315f, 0.045f) * Bump(s, 0.30f, 0.22f);
        x -= Mathf.Sign(x) * carve * Mathf.Clamp(Mathf.Abs(x) / Mathf.Max(hw, 0.01f), 0f, 1f);
        // wheel-arch openings: lift the lower flanks onto the arch circle
        foreach (float az in ArchZ)
        {
            float dz = z - az;
            if (Mathf.Abs(dz) < ArchR && side > 0.58f && s < 0.35f)
            {
                float arch = Mathf.Sqrt(ArchR * ArchR - dz * dz) - 0.02f;
                float k = S(0.58f, 0.92f, side);
                y = Mathf.Max(y, Mathf.Lerp(y, arch, k));
            }
        }
        return new Vector3(x, y, z);
    }

    static void Loft(SurfaceTool st, Func<float, float, Vector3> f, int rings, int stations, float u0, float u1, float t0, float t1, Func<float, bool> band = null)
    {
        for (int i = 0; i < stations; i++)
            for (int j = 0; j < rings; j++)
            {
                float ta = Mathf.Lerp(t0, t1, i / (float)stations), tb = Mathf.Lerp(t0, t1, (i + 1) / (float)stations);
                float ua = Mathf.Lerp(u0, u1, j / (float)rings), ub = Mathf.Lerp(u0, u1, (j + 1) / (float)rings);
                if (band != null && !band((ua + ub) / 2)) continue;
                Vector3 a = f(ta, ua), b = f(tb, ua), c = f(tb, ub), d = f(ta, ub);
                // outward winding: Godot front faces are clockwise
                foreach (var (p, uv) in new[] { (a, new Vector2(ua, ta)), (c, new Vector2(ub, tb)), (b, new Vector2(ua, tb)), (a, new Vector2(ua, ta)), (d, new Vector2(ub, ta)), (c, new Vector2(ub, tb)) })
                {
                    st.SetUV(new Vector2(uv.X / Mathf.Tau, uv.Y));
                    st.AddVertex(p);
                }
            }
    }

    static void Cap(SurfaceTool st, float t, bool front)
    {
        Vector3 centre = Vector3.Zero;
        for (int j = 0; j < Ring; j++) centre += Point(t, j * Mathf.Tau / Ring);
        centre /= Ring;
        for (int j = 0; j < Ring; j++)
        {
            Vector3 a = Point(t, j * Mathf.Tau / Ring), b = Point(t, (j + 1) * Mathf.Tau / Ring);
            foreach (var p in front ? new[] { centre, a, b } : new[] { centre, b, a })
            {
                st.SetUV(new Vector2(0.5f, t));
                st.AddVertex(p);
            }
        }
    }

    // ---- glasshouse ----
    static Vector3 Cabin(float t, float theta)
    {
        // t: 0 at the windscreen base, 1 at the tail of the fastback
        float z = Mathf.Lerp(-0.62f, 1.62f, t);
        float baseY = Hood(Mathf.InverseLerp(Nose, Tail, z)) - 0.02f;
        float roof = 0.70f;
        float h = t < 0.3f ? Mathf.Lerp(baseY, roof, S(0f, 0.3f, t)) : Mathf.Lerp(roof, baseY + 0.02f, S(0.45f, 1f, t));
        float hw = 0.7f - 0.08f * S(0.5f, 1f, t);
        float c = Mathf.Cos(theta), s = Mathf.Max(0, Mathf.Sin(theta));
        const float n = 3.2f;
        float y = baseY + (h - baseY) * Mathf.Pow(s, 2f / n);
        float k = (y - baseY) / Mathf.Max(0.01f, h - baseY);
        float x = hw * (1 - 0.22f * k) * Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), 2f / n);
        return new Vector3(x, y, z);
    }

    static Material Livery(Color paint, Color stripePaint)
    {
        const int W = 256;
        var img = Image.CreateEmpty(W, 4, true, Image.Format.Rgb8);
        for (int x = 0; x < W; x++)
        {
            float u = x / (float)W; // 0.25 = top centre of the loft
            bool stripe = Mathf.Abs(u - 0.25f) is > 0.012f and < 0.03f;
            var c = stripe ? stripePaint : paint;
            for (int y = 0; y < 4; y++) img.SetPixel(x, y, c);
        }
        img.GenerateMipmaps();
        return new StandardMaterial3D
        {
            AlbedoTexture = ImageTexture.CreateFromImage(img),
            Metallic = 0.78f, Roughness = 0.34f, Clearcoat = 1f, ClearcoatRoughness = 0.03f,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
    }

    static readonly System.Collections.Generic.Dictionary<string, ArrayMesh> Meshes = new();
    static readonly System.Collections.Generic.Dictionary<string, BoxMesh> Boxes = new();

    /// Geometry is shared between cars: only the materials differ, so a full grid of AI cars
    /// costs one body build instead of one per car.
    /// Shared carbon: the body's many small carbon parts are batched into one mesh per car,
    /// because draw calls cost more than triangles here.
    static readonly StandardMaterial3D Carbon = new() { AlbedoColor = new Color(0.03f, 0.03f, 0.035f), Roughness = 0.35f, Metallic = 0.3f };

    sealed class Part { public Vector3 Size, Pos, Rot; }
    static List<Part> _carbonParts;

    static MeshInstance3D Mesh(string key, Action<SurfaceTool> fill, Material m)
    {
        if (!Meshes.TryGetValue(key, out var mesh))
        {
            var st = new SurfaceTool();
            st.Begin(Godot.Mesh.PrimitiveType.Triangles);
            fill(st);
            st.Index();
            st.GenerateNormals();
            st.GenerateTangents();
            mesh = st.Commit();
            Meshes[key] = mesh;
        }
        if (m is BaseMaterial3D bm) bm.CullMode = BaseMaterial3D.CullModeEnum.Disabled; // closed shells; avoids winding mistakes
        return new MeshInstance3D { Mesh = mesh, MaterialOverride = m };
    }

    static void Box(Node3D parent, Vector3 size, Vector3 pos, Material m, Vector3 rot = default)
    {
        if (ReferenceEquals(m, Carbon))
        {
            (_carbonParts ??= new List<Part>()).Add(new Part { Size = size, Pos = pos, Rot = rot });
            return;
        }
        string key = $"{size.X:F2}x{size.Y:F2}x{size.Z:F2}";
        if (!Boxes.TryGetValue(key, out var mesh)) Boxes[key] = mesh = new BoxMesh { Size = size };
        parent.AddChild(new MeshInstance3D { Mesh = mesh, Position = pos, RotationDegrees = rot, MaterialOverride = m });
    }

    static void BoxInto(SurfaceTool st, Part p)
    {
        var xf = new Transform3D(Basis.FromEuler(p.Rot * Mathf.DegToRad(1f)), p.Pos);
        var h = p.Size * 0.5f;
        Vector3[] c =
        {
            new(-h.X, -h.Y, -h.Z), new(h.X, -h.Y, -h.Z), new(h.X, h.Y, -h.Z), new(-h.X, h.Y, -h.Z),
            new(-h.X, -h.Y, h.Z), new(h.X, -h.Y, h.Z), new(h.X, h.Y, h.Z), new(-h.X, h.Y, h.Z),
        };
        int[] faces =
        {
            0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 4, 7, 0, 7, 3,
            1, 2, 6, 1, 6, 5, 0, 1, 5, 0, 5, 4, 3, 7, 6, 3, 6, 2,
        };
        foreach (int i in faces) { st.SetUV(Vector2.Zero); st.AddVertex(xf * c[i]); }
    }

    /// Lenses and light bars share one mesh per colour, so detailing the lights costs no draws.
    sealed class Glow { public Color Colour; public float Energy; public readonly List<Part> Parts = new(); }
    static Dictionary<string, Glow> _glows;

    static void AddGlow(string key, Color c, float energy, Part p)
    {
        _glows ??= new Dictionary<string, Glow>();
        if (!_glows.TryGetValue(key, out var glow)) _glows[key] = glow = new Glow { Colour = c, Energy = energy };
        glow.Parts.Add(p);
    }

    static void FlushGlows(Node3D root)
    {
        if (_glows == null) return;
        foreach (var (key, g) in _glows)
            root.AddChild(Mesh("glow_" + key, st => { foreach (var p in g.Parts) BoxInto(st, p); }, Materials.Glow(g.Colour, g.Energy)));
        _glows = null;
    }

    static void FlushCarbon(Node3D root)
    {
        if (_carbonParts == null || _carbonParts.Count == 0) return;
        var parts = _carbonParts;
        _carbonParts = null;
        root.AddChild(Mesh("carbon_parts", st => { foreach (var p in parts) BoxInto(st, p); }, Carbon));
    }

    public static Node3D Build(Color paint) => Build(paint, new Color(0.95f, 0.95f, 0.95f));

    public static Node3D Build(Color paint, Color stripe)
    {
        var root = new Node3D { Name = "Body" };
        var carbon = Carbon;
        // glass is a tinted film over a cockpit you can actually see, not a black hole
        var glass = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.10f, 0.13f, 0.16f, 0.62f), Roughness = 0.05f, Metallic = 0.1f,
            Clearcoat = 1f, ClearcoatRoughness = 0.02f, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        };

        root.AddChild(Mesh("shell", st => Loft(st, Point, Ring, Stations, 0, Mathf.Tau, 0, 1), Livery(paint, stripe)));
        root.AddChild(Mesh("caps", st => { Cap(st, 0, true); Cap(st, 1, false); }, carbon)); // nose intake and rear panel
        // glasshouse with a painted roof panel
        Func<float, bool> roofBand = u => Mathf.Sin(u) > 0.93f;
        root.AddChild(Mesh("cabin", st => Loft(st, Cabin, 44, 48, 0, Mathf.Pi, 0, 1, u => !roofBand(u)), glass));
        root.AddChild(Mesh("roof", st => Loft(st, Cabin, 44, 48, 0, Mathf.Pi, 0.06f, 0.92f, roofBand), Livery(paint, stripe)));
        // cockpit: tub, dash, seat and wheel, dark enough to read as an interior through the film
        var cabin = new StandardMaterial3D { AlbedoColor = new Color(0.07f, 0.07f, 0.08f), Roughness = 0.85f };
        root.AddChild(Mesh("cockpit", st =>
        {
            BoxInto(st, new Part { Size = new Vector3(1.06f, 0.34f, 1.55f), Pos = new Vector3(0, 0.10f, 0.42f) });
            BoxInto(st, new Part { Size = new Vector3(1.16f, 0.10f, 0.26f), Pos = new Vector3(0, 0.31f, -0.44f), Rot = new Vector3(-12, 0, 0) });
            BoxInto(st, new Part { Size = new Vector3(0.52f, 0.10f, 0.44f), Pos = new Vector3(0, 0.16f, 0.30f) });               // cushion
            BoxInto(st, new Part { Size = new Vector3(0.50f, 0.52f, 0.10f), Pos = new Vector3(0, 0.40f, 0.60f), Rot = new Vector3(14, 0, 0) }); // backrest
            BoxInto(st, new Part { Size = new Vector3(0.14f, 0.26f, 0.10f), Pos = new Vector3(0, 0.60f, 0.62f), Rot = new Vector3(14, 0, 0) });  // headrest
            BoxInto(st, new Part { Size = new Vector3(0.62f, 0.05f, 0.08f), Pos = new Vector3(0, 0.44f, 0.80f) });                // roll hoop
        }, cabin));
        root.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.15f, BottomRadius = 0.15f, Height = 0.028f, RadialSegments = 24 },
            Position = new Vector3(0, 0.33f, -0.30f), RotationDegrees = new Vector3(-62, 0, 0), MaterialOverride = carbon,
        });
        // a thin dark surround, not a chrome hoop: through clear glass a bright band reads as a bar
        var trim = new StandardMaterial3D { AlbedoColor = new Color(0.16f, 0.17f, 0.19f), Metallic = 0.5f, Roughness = 0.45f };
        root.AddChild(Mesh("trim", st => Loft(st, Cabin, 44, 48, 0, Mathf.Pi, 0, 1, u => Mathf.Abs(Mathf.Sin(u) - 0.93f) < 0.018f), trim));

        // aero
        // the splitter follows the nose in five short chords instead of one flat plank
        for (int k = -2; k <= 2; k++)
        {
            float u = k * 0.38f;
            Box(root, new Vector3(0.42f, 0.022f, 0.34f - Mathf.Abs(k) * 0.05f), new Vector3(u, -0.243f + Mathf.Abs(k) * 0.016f, -2.28f + Mathf.Abs(k) * 0.035f),
                carbon, new Vector3(0, k * 5f, 0));
        }
        Box(root, new Vector3(1.5f, 0.12f, 0.1f), new Vector3(0, -0.14f, -2.36f), carbon);                    // intake
        Box(root, new Vector3(1.6f, 0.05f, 0.55f), new Vector3(0, -0.22f, 2.05f), carbon, new Vector3(-9, 0, 0)); // diffuser
        for (int f = -2; f <= 2; f++) Box(root, new Vector3(0.02f, 0.14f, 0.5f), new Vector3(f * 0.3f, -0.19f, 2.05f), carbon);
        Box(root, new Vector3(1.80f, 0.03f, 0.30f), new Vector3(0, 0.655f, 2.05f), carbon, new Vector3(-7, 0, 0));   // main plane
        Box(root, new Vector3(1.62f, 0.022f, 0.14f), new Vector3(0, 0.705f, 2.20f), carbon, new Vector3(-26, 0, 0)); // flap
        foreach (int s in new[] { -1, 1 })
        {
            Box(root, new Vector3(0.02f, 0.20f, 0.40f), new Vector3(s * 0.90f, 0.665f, 2.10f), carbon);          // endplate
            Box(root, new Vector3(0.035f, 0.22f, 0.10f), new Vector3(s * 0.40f, 0.55f, 2.02f), carbon, new Vector3(10, 0, 0)); // pylon
            Box(root, new Vector3(0.14f, 0.08f, 0.1f), new Vector3(s * 0.83f, 0.44f, -0.62f), carbon);         // mirror
            Box(root, new Vector3(0.12f, 0.02f, 0.02f), new Vector3(s * 0.75f, 0.42f, -0.6f), carbon);
            // headlight: a dark bezel with two lenses and a daytime strip sitting inside it
            Box(root, new Vector3(0.44f, 0.11f, 0.07f), new Vector3(s * 0.55f, 0.02f, -2.30f), carbon, new Vector3(0, s * 12, 0));
            AddGlow("lens", new Color(0.96f, 0.98f, 1f), 2.2f, new Part { Size = new Vector3(0.17f, 0.055f, 0.03f), Pos = new Vector3(s * 0.47f, 0.015f, -2.345f), Rot = new Vector3(0, s * 12, 0) });
            AddGlow("lens", new Color(0.96f, 0.98f, 1f), 2.2f, new Part { Size = new Vector3(0.10f, 0.045f, 0.03f), Pos = new Vector3(s * 0.67f, 0.02f, -2.325f), Rot = new Vector3(0, s * 12, 0) });
            AddGlow("lens", new Color(0.72f, 0.86f, 1f), 2.8f, new Part { Size = new Vector3(0.34f, 0.012f, 0.026f), Pos = new Vector3(s * 0.55f, 0.072f, -2.335f), Rot = new Vector3(0, s * 12, 0) });
            Box(root, new Vector3(0.44f, 0.14f, 0.05f), new Vector3(s * 0.55f, 0.20f, 2.24f), carbon);          // tail bezel
            AddGlow("tail", new Color(0.92f, 0.06f, 0.03f), 1.4f, new Part { Size = new Vector3(0.40f, 0.045f, 0.03f), Pos = new Vector3(s * 0.55f, 0.20f, 2.265f) });
            Box(root, new Vector3(0.02f, 0.05f, 0.14f), new Vector3(s * 0.60f, 0.72f, 2.16f), carbon);           // wing gurney
        }
        // body detail: skirts, intakes, vents, ducts and the small hardware that makes a car read as a car
        foreach (int sd in new[] { -1, 1 })
        {
            Box(root, new Vector3(0.045f, 0.07f, 1.24f), new Vector3(sd * 0.90f, -0.20f, 0.10f), carbon);                        // sill blade
            // dark mesh sitting in the sculpted recess, positioned from the skin itself
            Vector3 intake = Point(0.665f, sd > 0 ? 0f : Mathf.Pi);
            Box(root, new Vector3(0.014f, 0.125f, 0.28f), intake - new Vector3(sd * 0.004f, 0f, 0f), carbon);
            Vector3 vent = Point(0.315f, sd > 0 ? 0.30f : Mathf.Pi - 0.30f);
            Box(root, new Vector3(0.012f, 0.05f, 0.13f), vent - new Vector3(sd * 0.004f, 0f, 0f), carbon);
            Box(root, new Vector3(0.24f, 0.012f, 0.44f), new Vector3(sd * 0.40f, 0.315f, -1.34f), carbon);                      // hood vent
            Box(root, new Vector3(0.025f, 0.09f, 0.20f), new Vector3(sd * 0.80f, -0.13f, -2.00f), carbon, new Vector3(0, 0, sd * 16)); // canard
            Box(root, new Vector3(0.05f, 0.08f, 0.12f), new Vector3(sd * 0.74f, -0.16f, -1.26f), carbon);                       // brake duct
                    }
        AddGlow("tail", new Color(0.92f, 0.06f, 0.03f), 1.4f, new Part { Size = new Vector3(1.02f, 0.016f, 0.015f), Pos = new Vector3(0, 0.30f, 2.265f) }); // light bar
        Box(root, new Vector3(0.05f, 0.05f, 0.08f), new Vector3(0.62f, 0.14f, 2.24f), carbon);                                   // tow hook
        Box(root, new Vector3(0.02f, 0.014f, 0.36f), new Vector3(-0.40f, 0.66f, -0.62f), carbon, new Vector3(0, 20, 0));        // wiper
        Box(root, new Vector3(0.05f, 0.05f, 0.20f), new Vector3(0, 0.695f, 1.05f), carbon);                                     // shark fin
        for (int e = -1; e <= 1; e += 2)                                                                                         // twin exhausts
            root.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.058f, Height = 0.14f, RadialSegments = 18 },
                Position = new Vector3(e * 0.17f, -0.145f, 2.28f),
                RotationDegrees = new Vector3(90, 0, 0),
                MaterialOverride = carbon,
            });
        FlushCarbon(root);
        FlushGlows(root);
        return root;
    }

    /// Tyre (rounded sidewalls) + rim (dish and five spokes) + brake disc, axis along X.
    public static Node3D Wheel(float radius, float width, out Node3D spinPart, Node3D steerPart) =>
        Wheel(radius, width, out spinPart, steerPart, new Color(0.66f, 0.68f, 0.71f));

    public static Node3D Wheel(float radius, float width, out Node3D spinPart, Node3D steerPart, Color rim)
    {
        var tyreMat = new StandardMaterial3D { AlbedoColor = new Color(0.018f, 0.018f, 0.02f), Roughness = 0.95f };
        var rimMat = new StandardMaterial3D { AlbedoColor = rim, Metallic = 0.9f, Roughness = 0.25f };
        var discMat = new StandardMaterial3D { AlbedoColor = new Color(0.35f, 0.33f, 0.32f), Metallic = 0.8f, Roughness = 0.5f };
        var spin = new Node3D { Name = "Spin" };
        // lathe the tyre section around the X axis
        var profile = new System.Collections.Generic.List<Vector2>();
        float hw = width / 2, rIn = radius * 0.72f;
        for (int k = 0; k <= 12; k++)
        {
            float a = -Mathf.Pi / 2 + k * Mathf.Pi / 12;
            profile.Add(new Vector2(Mathf.Lerp(rIn, radius, 0.5f) + (radius - rIn) * 0.5f * Mathf.Cos(a) * 1.0f, hw * Mathf.Sin(a) * 0.98f));
        }
        spin.AddChild(Mesh($"tyre{width:F2}", st => Lathe(st, profile, 44), tyreMat));
        // rim lip and an open face: the gaps between the spokes show the dark disc behind,
        // which is what makes a wheel read as a wheel instead of a solid silver plate
        var dish = new System.Collections.Generic.List<Vector2> { new(rIn * 1.01f, hw * 0.78f), new(rIn * 0.92f, hw * 0.54f), new(rIn * 0.58f, hw * 0.38f) };
        // one mesh for the whole rim: dish, hub and five spokes are the same material, so they cost
        // a single draw instead of seven and the wheel stays a four-instance object
        spin.AddChild(Mesh($"rim{width:F2}", st =>
        {
            Lathe(st, dish, 36);
            float hubX = hw * 0.34f, hubR = rIn * 0.20f, hubH = 0.025f;
            Lathe(st, new System.Collections.Generic.List<Vector2>
            {
                new(0f, hubX + hubH), new(hubR, hubX + hubH), new(hubR, hubX - hubH), new(0f, hubX - hubH),
            }, 18);
            for (int k = 0; k < 5; k++)
            {
                float a = k * Mathf.Tau / 5;
                BoxInto(st, new Part
                {
                    Size = new Vector3(0.045f, rIn * 1.02f, 0.085f),
                    Pos = new Vector3(hw * 0.4f, Mathf.Cos(a) * rIn * 0.48f, Mathf.Sin(a) * rIn * 0.48f),
                    Rot = new Vector3(Mathf.RadToDeg(a), 0, 0),
                });
            }
        }, rimMat));
        spin.AddChild(new MeshInstance3D { Name = "Disc", Mesh = new CylinderMesh { TopRadius = rIn * 0.88f, BottomRadius = rIn * 0.88f, Height = 0.03f, RadialSegments = 28 }, MaterialOverride = discMat, RotationDegrees = new Vector3(0, 0, 90), Position = new Vector3(-hw * 0.2f, 0, 0) });
        steerPart.AddChild(spin);
        // caliper does not spin
        var caliper = Materials.Flat(new Color(0.85f, 0.1f, 0.05f), 0.4f);
        caliper.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
        Box(steerPart, new Vector3(0.07f, 0.16f, 0.1f), new Vector3(-hw * 0.2f, rIn * 0.65f, -0.05f), caliper);
        spinPart = spin;
        return steerPart;
    }

    static void Lathe(SurfaceTool st, System.Collections.Generic.List<Vector2> profile, int seg)
    {
        for (int i = 0; i < seg; i++)
            for (int k = 0; k + 1 < profile.Count; k++)
            {
                float a0 = i * Mathf.Tau / seg, a1 = (i + 1) * Mathf.Tau / seg;
                Vector3 P(Vector2 p, float a) => new(p.Y, p.X * Mathf.Cos(a), p.X * Mathf.Sin(a));
                Vector3 p00 = P(profile[k], a0), p01 = P(profile[k], a1), p10 = P(profile[k + 1], a0), p11 = P(profile[k + 1], a1);
                foreach (var p in new[] { p00, p11, p10, p00, p01, p11 }) { st.SetUV(new Vector2(i / (float)seg, k / (float)profile.Count)); st.AddVertex(p); }
            }
    }
}
