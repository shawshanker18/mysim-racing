using Godot;
using System.Linq;

/// Scene root. Modes (after `--`):
///   (none)          drive Yas Marina
///   --test          headless physics tests, exit code = result
///   --shots=<dir>   save preview renders and quit
public partial class Main : Node3D
{
    public static Environment WorldEnv;
    public static DirectionalLight3D Sun;
    TrackBuilder _track;
    ChaseCamera _cam;
    Race _race;
    Car _car => _race?.Local;

    public override async void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        PlayerController.SetupActions(); // idempotent: headless tests drive the same actions
        if (args.Contains("--test")) { AddChild(new PhysicsTests()); return; }
        var netTest = args.FirstOrDefault(a => a.StartsWith("--net-test="));
        if (netTest != null) { await NetTest(netTest["--net-test=".Length..]); return; }

        Settings.Load();
        var env = Env();
        AddChild(new WorldEnvironment { Environment = env });
        AddChild(Sun = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-38, -35, 0),
            LightEnergy = 1.8f,
            ShadowEnabled = true,
            DirectionalShadowMaxDistance = 400,
        });

        WorldEnv = env;
        Settings.Apply(args.Any(a => a.StartsWith("--shots=")) ? Settings.Quality.Ultra : Settings.Current, GetViewport(), env, Sun);
        _track = new TrackBuilder { Name = "Track" };
        AddChild(_track);
        _cam = new ChaseCamera();
        AddChild(_cam);
        var hud = new Hud();
        AddChild(hud);
        _race = new Race { Name = "Race", Track = _track, Cam = _cam, Hud = hud };
        AddChild(_race);

        var shotArg = args.FirstOrDefault(a => a.StartsWith("--shots="));
        if (shotArg != null) { hud.Visible = false; _race.StartPractice(); await Shots(shotArg["--shots=".Length..]); return; }

        var carArg = args.FirstOrDefault(a => a.StartsWith("--car-shots="));
        if (carArg != null) { hud.Visible = false; _race.StartPractice(); await CarShots(carArg["--car-shots=".Length..]); return; }

        var hudArg = args.FirstOrDefault(a => a.StartsWith("--hud-shot="));
        if (hudArg != null) { await HudShot(hudArg["--hud-shot=".Length..]); return; }

        var driftArg = args.FirstOrDefault(a => a.StartsWith("--drift-shot="));
        if (driftArg != null) { await DriftShot(driftArg["--drift-shot=".Length..]); return; }

        var dustArg = args.FirstOrDefault(a => a.StartsWith("--dust-shot="));
        if (dustArg != null) { await DustShot(dustArg["--dust-shot=".Length..]); return; }

        var brakeArg = args.FirstOrDefault(a => a.StartsWith("--brake-shot="));
        if (brakeArg != null) { await BrakeShot(brakeArg["--brake-shot=".Length..]); return; }

        var aerialArg = args.FirstOrDefault(a => a.StartsWith("--aerial-shot="));
        if (aerialArg != null) { await AerialShot(aerialArg["--aerial-shot=".Length..]); return; }

        var net = new NetSession { Name = "Net" };
        AddChild(net);
        var menu = new Menu { Net = net, Race = _race };
        AddChild(menu);
        AddChild(new TouchControls());
        // a hero view down the grid: the menu sits over the start straight, not a plan view
        _cam.Position = _track.PoseAt(-92, 9f).Origin + Vector3.Up * 7.5f;
        _cam.LookAt(_track.PoseAt(-8, 0f).Origin + Vector3.Up * 2.2f, Vector3.Up);

        var menuArg = args.FirstOrDefault(a => a.StartsWith("--menu-shot="));
        if (menuArg != null) await MenuShot(menuArg["--menu-shot=".Length..], menu);
    }

    async System.Threading.Tasks.Task CarShots(string dir)
    {
        DirAccess.MakeDirRecursiveAbsolute(dir);
        var cam = new Camera3D { Far = 12000, Fov = 45 };
        AddChild(cam);
        await ToSignal(GetTree().CreateTimer(3), Timer.SignalName.Timeout);
        var poses = new (string, Vector3, Vector3)[]
        {
            ("car_side", new Vector3(-5.2f, 0.55f, -0.15f), new Vector3(0, 0.12f, 0)),
            ("car_front_quarter", new Vector3(3.4f, 1.25f, -5.4f), new Vector3(0, 0.30f, 0)),
            ("car_rear_quarter", new Vector3(3.8f, 1.45f, 5.2f), new Vector3(0, 0.30f, 0)),
            ("car_top_quarter", new Vector3(3.0f, 4.6f, 3.2f), new Vector3(0, 0.15f, 0)),
        };
        foreach (var (name, offset, aim) in poses)
        {
            cam.GlobalPosition = _car.GlobalTransform * offset;
            cam.LookAt(_car.GlobalTransform * aim, Vector3.Up);
            cam.MakeCurrent();
            for (int f = 0; f < 12; f++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng($"{dir}/{name}.png");
            GD.Print($"shot {name}");
        }
        PrintMeshStats(_car, "car");
        PrintMeshStats(_track, "track");
        GetTree().Quit();
    }

    static void PrintMeshStats(Node root, string label)
    {
        int instances = 0, tris = 0;
        foreach (var n in root.FindChildren("*", "MeshInstance3D", true, false))
        {
            if (n is not MeshInstance3D mi || mi.Mesh == null) continue;
            instances++;
            tris += mi.Mesh.GetFaces().Length / 3;
        }
        GD.Print($"MESH STATS {label}: {instances} instances, {tris} triangles");
    }

    /// Capture the front end for review: the garage preview needs a real frame to prove it draws.
    async System.Threading.Tasks.Task MenuShot(string dir, Menu menu)
    {
        DirAccess.MakeDirRecursiveAbsolute(dir);
        await ToSignal(GetTree().CreateTimer(2), Timer.SignalName.Timeout);
        foreach (var (tab, name) in new[] { (0, "menu_race"), (1, "menu_garage") })
        {
            menu.ShowTab(tab);
            await ToSignal(GetTree().CreateTimer(0.5), Timer.SignalName.Timeout);
            for (int f = 0; f < 8; f++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng($"{dir}/{name}.png");
            GD.Print($"shot {name}");
        }
        GetTree().Quit();
    }

    float _frameTime;
    int _frames;

    /// High preset adapts the 3D resolution to the machine instead of dropping frames.
    public override void _Process(double delta)
    {
        if (_race == null || Settings.Current != Settings.Quality.High) return;
        _frameTime += (float)delta;
        if (++_frames < 60) return;
        float ms = _frameTime / _frames * 1000f;
        _frameTime = 0; _frames = 0;
        var vp = GetViewport();
        float scale = vp.Scaling3DScale;
        if (ms > 22f) vp.Scaling3DScale = Mathf.Max(0.7f, scale - 0.06f);
        else if (ms < 14f) vp.Scaling3DScale = Mathf.Min(1f, scale + 0.04f);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_car == null || _car.Freeze) return;
        bool fell = _car.GlobalPosition.Y < -20;
        if (fell || Input.IsActionJustPressed("reset"))
            _car.Place(_track.PoseAt(_track.Nearest(_car.GlobalPosition, 0, 0)));
    }

    const string SkyPhoto = "res://assets/cc0/sky/kloofendal_48d_partly_cloudy_puresky_4k.hdr";

    static Environment Env() => new()
    {
        BackgroundMode = Environment.BGMode.Sky,
        Sky = new Sky
        {
            SkyMaterial = ResourceLoader.Exists(SkyPhoto)
                ? new PanoramaSkyMaterial { Panorama = GD.Load<Texture2D>(SkyPhoto), EnergyMultiplier = 1f }
                : new ProceduralSkyMaterial { SkyTopColor = new Color(0.22f, 0.42f, 0.75f), SkyHorizonColor = new Color(0.72f, 0.78f, 0.85f), GroundHorizonColor = new Color(0.6f, 0.58f, 0.52f) },
            ProcessMode = Sky.ProcessModeEnum.Quality,
        },
        AmbientLightSource = Environment.AmbientSource.Sky,
        ReflectedLightSource = Environment.ReflectionSource.Sky,
        TonemapMode = Environment.ToneMapper.Filmic,
        SsaoEnabled = true,
        GlowEnabled = true,
        FogEnabled = true,
        FogDensity = 0.00016f,
        FogLightColor = new Color(0.75f, 0.8f, 0.88f),
        FogSkyAffect = 0.1f,
    };

    /// Burn a set of tyre marks, then look down at them: the only honest way to check that what the
    /// physics calls a slide is what the road shows afterwards.
    async System.Threading.Tasks.Task DriftShot(string dir)
    {
        DirAccess.MakeDirRecursiveAbsolute(dir);
        _race.StartPractice();
        for (int i = 0; i < 90; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        Input.ActionPress("throttle", 1f);
        for (int i = 0; i < 240 * 2; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        var car = _race.Local;
        Vector3 arcStart = car.GlobalPosition;
        GD.Print($"drift shot: straight up to {car.ForwardSpeed * 3.6f:F0} km/h");
        Input.ActionPress("steer_left");
        for (int i = 0; i < 240 * 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        // a chase view while the tyres are still sliding, then the whole arc from above
        for (int f = 0; f < 8; f++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng($"{dir}/drift_chase.png");
        Input.ActionRelease("steer_left");
        Input.ActionRelease("throttle");
        for (int i = 0; i < 120; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        GD.Print($"drift shot: slide ended at {car.ForwardSpeed * 3.6f:F0} km/h");

        var marks = car.GetNodeOrNull<SkidMarks>("SkidMarks");
        GD.Print($"drift shot: marks {marks?.Written ?? -1}, first {marks?.FirstMark} last {marks?.LastMark} car {car.GlobalPosition}");

        // straight down over the middle of the arc: a trail 100 m long will not fit in a chase shot
        var mid = (arcStart + car.GlobalPosition) * 0.5f;
        var cam = new Camera3D { Far = 12000, Fov = 70 };
        AddChild(cam);
        cam.Position = mid + Vector3.Up * 42f;
        cam.LookAt(mid, Vector3.Forward);
        cam.MakeCurrent();
        for (int f = 0; f < 16; f++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng($"{dir}/drift_marks.png");
        GD.Print("drift shot");
        GetTree().Quit();
    }

    /// Off the road on grip 0.55 ground, wheels turning: the check that loose surface throws dust
    /// and no rubber smoke, and that neither effect fires when nothing is sliding.
    async System.Threading.Tasks.Task DustShot(string dir)
    {
        DirAccess.MakeDirRecursiveAbsolute(dir);
        _race.StartPractice();
        for (int i = 0; i < 90; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        var car = _race.Local;
        // the road is wide and the verge is not: walk outward until the wheel under the car
        // reports a loose surface, so the shot is honestly off the track and not on the apron
        foreach (float offset in new[] { 18f, 30f, 42f, 56f })
        {
            car.Place(_track.PoseAt(60, 0.9f, offset));
            for (int i = 0; i < 40; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            GD.Print($"dust shot: {offset} m out, grip {car.Wheels[2].Grip:F2} y {car.GlobalPosition.Y:F1}");
            if (car.Wheels[2].Grip < 0.8f) break;
        }
        Input.ActionPress("throttle", 0.7f);
        for (int i = 0; i < 240 * 4; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        GD.Print($"dust shot: {car.ForwardSpeed * 3.6f:F0} km/h grip {car.Wheels[2].Grip:F2} ground {car.Wheels[2].HasGround}");
        for (int f = 0; f < 8; f++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng($"{dir}/dust_chase.png");
        Input.ActionRelease("throttle");
        GD.Print("dust shot");
        GetTree().Quit();
    }

    /// A hard stop from speed, then a look at the front wheel from the outside: the check that the
    /// discs really light up, and that the camera sees it the way a spectator would.
    async System.Threading.Tasks.Task BrakeShot(string dir)
    {
        DirAccess.MakeDirRecursiveAbsolute(dir);
        _race.StartPractice();
        for (int i = 0; i < 90; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        var car = _race.Local;
        Input.ActionPress("throttle", 1f);
        int n = 0;
        // software rendering renders every physics frame, so a run-up is expensive: this reaches a
        // speed that still loads the brakes hard in a fraction of the frames
        while (car.ForwardSpeed < 165 / 3.6f && n++ < 240 * 12) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        GD.Print($"brake shot: {car.ForwardSpeed * 3.6f:F0} km/h, discs {Cold(car):F2}");
        Input.ActionRelease("throttle");
        Input.ActionPress("brake", 1f);
        for (int i = 0; i < 240 * 2; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        GD.Print($"brake shot: {car.ForwardSpeed * 3.6f:F0} km/h on the brakes, discs {Cold(car):F2}");

        // stand outside the front-left wheel the way a photographer would, low and close
        Vector3 hub = car.ToGlobal(car.Wheels[0].Mount);
        var cam = new Camera3D { Far = 12000, Fov = 58 };
        AddChild(cam);
        cam.GlobalPosition = hub - car.GlobalBasis.X * 1.5f + Vector3.Up * 0.42f + car.GlobalBasis.Z * 0.35f;
        cam.LookAt(hub, Vector3.Up);
        cam.MakeCurrent();
        for (int f = 0; f < 16; f++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng($"{dir}/brake_glow.png");
        Input.ActionRelease("brake");
        GD.Print("brake shot");
        GetTree().Quit();
    }

    static float Cold(Car car)
    {
        float m = 0f;
        foreach (var w in car.Wheels) m = Mathf.Max(m, w.BrakeTemp);
        return m;
    }

    /// The dressing at both scales: a plan view of the whole site, and a low look across the run-off
    /// where the scrub and the sand meet the circuit.
    async System.Threading.Tasks.Task AerialShot(string dir)
    {
        DirAccess.MakeDirRecursiveAbsolute(dir);
        var cam = new Camera3D { Far = 12000, Fov = 60 };
        AddChild(cam);
        await ToSignal(GetTree().CreateTimer(4), Timer.SignalName.Timeout); // props settle, textures build
        var b = _track.Bounds();
        float size = Mathf.Max(b.Size.X, b.Size.Z);
        var shots = new (string, Vector3, Vector3)[]
        {
            ("aerial_overview", b.GetCenter() + new Vector3(0, size * 0.75f, size * 0.55f), b.GetCenter()),
            ("aerial_low", P(-120, 34, 6f), P(-60, 20, 1f)),
        };
        foreach (var (name, pos, at) in shots)
        {
            cam.Position = pos;
            cam.LookAt(at, Vector3.Up);
            cam.MakeCurrent();
            for (int f = 0; f < 12; f++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng($"{dir}/{name}.png");
            GD.Print($"shot {name}");
        }
        GetTree().Quit();
    }

    /// One frame of an actual session with the HUD up: the way to see the race readouts without
    /// a human at the wheel.
    async System.Threading.Tasks.Task HudShot(string dir)
    {
        _race.StartPractice();
        for (int i = 0; i < 90; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        Input.ActionPress("throttle", 0.85f);
        for (int i = 0; i < 240 * 5; i++)
        {
            if (i == 60) Input.ActionPress("steer_right");
            if (i == 150) Input.ActionRelease("steer_right");
            if (i == 190) Input.ActionPress("steer_left");
            if (i == 240) Input.ActionRelease("steer_left");
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }
        Input.ActionRelease("throttle");
        for (int f = 0; f < 12; f++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng($"{dir}/hud_race.png");
        GD.Print("hud shot");
        GetTree().Quit();
    }

    async System.Threading.Tasks.Task Shots(string dir)
    {
        DirAccess.MakeDirRecursiveAbsolute(dir);
        var cam = new Camera3D { Far = 12000, Fov = 60 };
        AddChild(cam);
        await ToSignal(GetTree().CreateTimer(4), Timer.SignalName.Timeout); // car settles, textures build
        int n = _track.Centre.Length, hair = _track.TightestCorner();
        var slow = _track.Corners.OrderBy(c => c.ApexSpeed).First();
        var b = _track.Bounds();
        float size = Mathf.Max(b.Size.X, b.Size.Z);
        var shots = new (string, Camera3D, Vector3, Vector3)[]
        {
            ("1_overview", cam, b.GetCenter() + new Vector3(0, size * 0.75f, size * 0.55f), b.GetCenter()),
            ("2_car_chase", _cam, default, default),
            ("3_car_front", cam, _car.GlobalTransform * new Vector3(2.8f, 0.6f, -5.5f), _car.GlobalPosition + Vector3.Up * 0.2f),
            ("4_hairpin", cam, P(hair - 70, _track.Curv[hair] > 0 ? -14 : 14, 9), P(hair, 0, 0)),
            ("5_low_corner", cam, P(hair - 25, 0, 1.1f), P(hair, 0, 1f)),
            ("6_main_straight", cam, P(-160, 0, 1.6f), P(-40, 0, 3f)),
            ("7_grid_and_gantry", cam, P(-70, 4, 6f), P(0, 0, 4f)),
            ("8_corner_outside", cam, P(slow.Apex - 30, slow.Dir * (_track.HalfWidth - 1), 1.8f), P(slow.Apex, -slow.Dir * _track.WallOffset, 2f)),
            ("10_car_side", cam, _car.GlobalTransform * new Vector3(-4.5f, 0.3f, -0.3f), _car.GlobalPosition),
            ("11_car_rear_quarter", cam, _car.GlobalTransform * new Vector3(3.2f, 1.2f, 4.8f), _car.GlobalPosition + Vector3.Up * 0.2f),
            ("9_aerial_low", cam, P(-60, 0, 0) + new Vector3(160, 120, 160), P(-60, 0, 0)),
        };
        foreach (var (name, c, pos, at) in shots)
        {
            if (c == _cam) _cam.Snap();
            else { cam.Position = pos; cam.LookAt(at, Vector3.Up); }
            c.MakeCurrent();
            for (int f = 0; f < 12; f++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng($"{dir}/{name}.png");
            GD.Print($"shot {name}");
        }
        GetTree().Quit();
    }

    /// Two instances on one machine: host and client race with the AI; each checks it sees the other car move.
    async System.Threading.Tasks.Task NetTest(string role)
    {
        _track = new TrackBuilder { Name = "Track", Dress = false };
        AddChild(_track);
        _cam = new ChaseCamera();
        AddChild(_cam);
        var hud = new Hud();
        AddChild(hud);
        _race = new Race { Name = "Race", Track = _track, Cam = _cam, Hud = hud, Ai = true, Laps = 2 };
        AddChild(_race);
        var net = new NetSession { Name = "Net" };
        AddChild(net);
        net.Status += s => GD.Print($"[{role}] {s}");
        bool started = false;
        _race.Started += () => started = true;
        if (role == "host")
        {
            net.Host();
            bool joined = false;
            net.PlayerJoined += _ => joined = true;
            for (int i = 0; i < 240 * 60 && !joined; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            await ToSignal(GetTree().CreateTimer(1), Timer.SignalName.Timeout);
            _race.HostStart();
        }
        else net.Join("127.0.0.1");
        for (int i = 0; i < 240 * 60 && !started; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        if (!started) { GD.Print($"NET TEST {role}: FAIL (race never started)"); GetTree().Quit(1); return; }
        var cars = _race.GetNode("Cars");
        Car other = null;
        foreach (var c in cars.GetChildren()) if (c is Car car && car != _race.Local) other = car;
        if (other == null) { GD.Print($"NET TEST {role}: FAIL (no remote car)"); GetTree().Quit(1); return; }
        await ToSignal(GetTree().CreateTimer(1), Timer.SignalName.Timeout);
        var p0 = other.GlobalPosition;
        await ToSignal(GetTree().CreateTimer(25), Timer.SignalName.Timeout);
        float moved = p0.DistanceTo(other.GlobalPosition), mine = _race.Local.GlobalPosition.DistanceTo(_track.PoseAt(0).Origin);
        bool ok = moved > 100;
        GD.Print($"NET TEST {role}: {(ok ? "PASS" : "FAIL")} remote car moved {moved:F0} m in 25 s (> 100); own car {mine:F0} m from start");
        net.Leave();
        GetTree().Quit(ok ? 0 : 1);
    }

    Vector3 P(int i, float left, float up)
    {
        int n = _track.Centre.Length;
        i = ((i % n) + n) % n;
        return _track.Centre[i] + _track.Left[i] * left + Vector3.Up * up;
    }
}
