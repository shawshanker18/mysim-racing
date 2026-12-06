using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

/// Headless physics checks. Run: godot --headless --fixed-fps 240 -- --test
/// Pass bands are sanity bands for a ~480 hp GT car, not lab-validated numbers.
public partial class PhysicsTests : Node3D
{
    readonly List<string> _report = new();
    bool _failed;
    Car _car;
    int _steps, _lastSlide;

    public override async void _Ready()
    {
        var ground = new StaticBody3D();
        ground.AddChild(new CollisionShape3D { Shape = new WorldBoundaryShape3D() }); // endless flat ground
        AddChild(ground);

        _report.Add("== join codes");
        foreach (var ip in new[] { "0.0.0.0", "192.168.1.20", "255.255.255.255", "83.110.7.9" })
            Check(NetSession.Decode(NetSession.Encode(ip)) == ip, $"{ip} -> {NetSession.Encode(ip)} -> back");
        await Run("at rest", AtRest);
        await Run("0-100 km/h and top speed", Accel);
        await Run("100-0 km/h braking", Braking);
        await Run("disc temperature under braking", Discs);
        await Run("tyre wear over a stint", Wear);
        await Run("max lateral grip", Lateral);
        await Run("steady cornering balance", Cornering);
        await Run("tyre warm-up", WarmUp);
        await Run("reverse", Reverse);
        await Run("power out of a bend at 100 km/h", PowerExit);
        await Run("tyre heat cycle", HeatCycle);
        await Run("AI lap of Yas Marina", AiLap);
        await Run("single player grid", Grid);

        foreach (var line in _report) GD.Print(line);
        GD.Print(_failed ? "PHYSICS TESTS: FAIL" : "PHYSICS TESTS: PASS");
        GetTree().Quit(_failed ? 1 : 0);
    }

    async Task Run(string name, Func<Task> test)
    {
        _car?.QueueFree();
        _car = new Car();
        AddChild(_car);
        _car.Place(new Transform3D(Basis.Identity, new Vector3(0, _car.S.WheelRadius + 0.02f, 0)));
        _steps = 0;
        _report.Add($"== {name}");
        try { await test(); }
        catch (Exception e) { Check(false, $"crashed: {e.Message}"); }
    }

    void Check(bool ok, string what)
    {
        _report.Add($"  {(ok ? "PASS" : "FAIL")}  {what}");
        _failed |= !ok;
    }

    async Task Step(int n, Action each = null)
    {
        for (int i = 0; i < n; i++)
        {
            each?.Invoke();
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            _steps++;
            var p = _car.GlobalPosition;
            if (!float.IsFinite(p.X + p.Y + p.Z)) throw new Exception("position is not finite");
        }
    }

    float Dt => 1f / Engine.PhysicsTicksPerSecond;
    float Speed => _car.ForwardSpeed;
    float Heading => Mathf.RadToDeg(Mathf.Atan2(-_car.GlobalBasis.Z.X, -_car.GlobalBasis.Z.Z));

    async Task AtRest()
    {
        await Step(720);
        var p0 = _car.GlobalPosition;
        float maxV = 0;
        await Step(1200, () => maxV = Mathf.Max(maxV, _car.LinearVelocity.Length()));
        float drift = p0.DistanceTo(_car.GlobalPosition);
        _report.Add($"  rest: body y {_car.GlobalPosition.Y * 1000:F1} mm, wheel travel {_car.Wheels[0].Travel * 1000:F1} mm, load {_car.Wheels[0].Load:F0} N");
        Check(drift < 0.02f, $"drift over 5 s {drift * 1000:F1} mm (< 20)");
        Check(maxV < 0.02f, $"max speed while parked {maxV:F4} m/s (< 0.02)");
        var s = _car.S;
        float rearShare = 0.5f + s.CgZ / s.Wheelbase;
        foreach (var w in _car.Wheels)
        {
            float expect = s.Mass * 9.81f * (w.Front ? 1 - rearShare : rearShare) / 2 / (w.Front ? s.SpringFront : s.SpringRear);
            Check(w.Contact && Mathf.Abs(w.Compression - expect) < 0.3f * expect,
                $"{(w.Front ? "front" : "rear")} {(w.Left ? "left" : "right")} static compression {w.Compression * 1000:F1} mm (expect {expect * 1000:F1} +-30%)");
        }
    }

    async Task Accel()
    {
        await Step(240);
        float h0 = Heading, t100 = -1, vmax = 0;
        var p0 = _car.GlobalPosition;
        int start = _steps;
        await Step(240 * 70, () =>
        {
            _car.In = new CarInput { Throttle = 1 };
            if (t100 < 0 && Speed >= 100 / 3.6f) t100 = (_steps - start) * Dt;
            vmax = Mathf.Max(vmax, Speed);
        });
        Check(t100 > 2.8f && t100 < 4.8f, $"0-100 km/h {t100:F2} s (2.8-4.8)");
        Check(vmax * 3.6f > 260 && vmax * 3.6f < 300, $"top speed {vmax * 3.6f:F0} km/h (260-300)");
        Check(Mathf.Abs(Mathf.AngleDifference(Mathf.DegToRad(h0), Mathf.DegToRad(Heading))) < Mathf.DegToRad(1), $"heading change at full throttle {Heading - h0:F2} deg (< 1)");
        Check(_car.Gear == _car.S.Gears.Length, $"reached top gear ({_car.Gear})");
    }

    async Task Braking()
    {
        await Step(240);
        while (Speed < 100 / 3.6f) await Step(1, () => _car.In = new CarInput { Throttle = 1 });
        var p0 = _car.GlobalPosition;
        float h0 = Heading;
        int n = 0;
        while (Speed > 0.1f && n++ < 240 * 10) await Step(1, () => _car.In = new CarInput { Brake = 1 });
        float dist = p0.DistanceTo(_car.GlobalPosition);
        Check(dist > 24 && dist < 45, $"100-0 km/h in {dist:F1} m (24-45)");
        float turned = Mathf.RadToDeg(Mathf.AngleDifference(Mathf.DegToRad(h0), Mathf.DegToRad(Heading)));
        Check(Mathf.Abs(turned) < 3, $"heading change under braking {turned:F2} deg (< 3)");
    }

    /// Brake glow is cosmetic, but its input is not: discs must heat with braking power and shed
    /// that heat in the airflow. If this drifts, the glow starts lying about what the car is doing.
    async Task Discs()
    {
        await Step(240);
        int n = 0;
        while (Speed < 200 / 3.6f && n++ < 240 * 40) await Step(1, () => _car.In = new CarInput { Throttle = 1 });
        float cold = HotDisc;
        Check(cold < 0.20f, $"discs still cold after a run-up: {cold:F2} (< 0.20)");
        n = 0;
        while (Speed > 60 / 3.6f && n++ < 240 * 10) await Step(1, () => _car.In = new CarInput { Brake = 1 });
        float hot = HotDisc;
        Check(hot > 0.55f, $"discs hot enough to glow after a 200 km/h stop: {hot:F2} (> 0.55)");
        Check(hot <= 3f, $"discs inside the model's limit: {hot:F2} (<= 3)");
        for (int i = 0; i < 240 * 10; i++) await Step(1, () => _car.In = new CarInput { Throttle = 0.4f });
        Check(HotDisc < hot - 0.15f, $"discs shed heat in the airflow: {hot:F2} -> {HotDisc:F2}");
    }

    float HotDisc
    {
        get
        {
            float m = 0f;
            foreach (var w in _car.Wheels) m = Mathf.Max(m, w.BrakeTemp);
            return m;
        }
    }

    /// A stint has to leave something behind: sliding scrubs tread, a straight run barely does, and
    /// a worn tyre grips less than a new one.
    async Task Wear()
    {
        await Step(240);
        int n = 0;
        while (Speed < 100 / 3.6f && n++ < 240 * 20) await Step(1, () => _car.In = new CarInput { Throttle = 1 });
        float fresh = _car.Wheels[2].Wear;
        Check(fresh > 0.98f, $"tread survives a straight-line run-up: {fresh:F3} (> 0.98)");
        float newGrip = _car.S.Tyre.WearGrip(fresh);

        await Step(240 * 20, () => _car.In = new CarInput { Throttle = 1, Steer = 0.9f }); // light the rears up
        float worn = _car.Wheels[2].Wear;
        Check(worn < fresh - 0.02f, $"sliding scrubs tread: {fresh:F3} -> {worn:F3} (> 0.02 lost)");
        Check(_car.S.Tyre.WearGrip(worn) < newGrip - 0.003f,
            $"a worn tyre grips less: {newGrip:F3} -> {_car.S.Tyre.WearGrip(worn):F3}");
        _report.Add($"  wear after 20 s of power oversteer: {worn * 100:F0}% left, grip x{_car.S.Tyre.WearGrip(worn):F3}");
    }

    async Task Lateral()
    {
        await Step(240);
        const float target = 30f;
        float steer = 0, maxG = 0;
        bool spun = false;
        await Step(240 * 14, () =>
        {
            float err = target - Speed;
            float t = _steps * Dt;
            if (t > 6) steer = Mathf.Min(1, (t - 6) / 8f);
            _car.In = new CarInput { Throttle = Mathf.Clamp(err * 0.5f, 0, 1), Brake = Mathf.Clamp(-err * 0.2f, 0, 1), Steer = steer };
            var v = _car.LinearVelocity;
            float beta = Mathf.RadToDeg(Mathf.Atan2(v.Dot(_car.GlobalBasis.X), Mathf.Max(0.1f, Speed)));
            if (Mathf.Abs(beta) > 12) spun = true;
            if (!spun) maxG = Mathf.Max(maxG, Mathf.Abs(v.Length() * _car.AngularVelocity.Y) / 9.81f);
        });
        Check(maxG > 1.2f && maxG < 2.2f, $"max lateral acceleration at ~108 km/h {maxG:F2} g (1.2-2.2)");
    }

    /// Steady-state cornering at a fixed speed: how much lateral g each steering angle actually
    /// delivers. This is the car's real understeer gradient, and the number the AI has to plan around.
    async Task Cornering()
    {
        foreach (float s in new[] { 0.06f, 0.12f, 0.18f, 0.24f })
        {
            _car.Place(new Transform3D(Basis.Identity, new Vector3(0, _car.S.WheelRadius + 0.02f, 0)));
            await Step(240);
            int start = _steps;
            float g = 0, yaw = 0;
            int n = 0;
            await Step(240 * 8, () =>
            {
                float err = 100 / 3.6f - _car.ForwardSpeed;
                _car.In = new CarInput { Throttle = Mathf.Clamp(err * 0.5f, 0, 0.35f), Brake = Mathf.Clamp(-err * 0.2f, 0, 1), Steer = s };
                if (_steps - start > 240 * 6)
                {
                    g += Mathf.Abs(_car.LinearVelocity.Length() * _car.AngularVelocity.Y) / 9.81f;
                    yaw += Mathf.RadToDeg(_car.AngularVelocity.Y);
                    n++;
                }
            });
            _report.Add($"  steer {s:F2} ({Mathf.RadToDeg(s * _car.S.MaxSteer):F1} deg at the wheel): {g / Mathf.Max(1, n):F2} g, yaw {yaw / Mathf.Max(1, n):F1} deg/s, v {Speed * 3.6f:F0} km/h");
        }
    }

    /// A cornering tyre belongs in its working window: warm enough, not cooking, full grip.
    async Task WarmUp()
    {
        await Step(240);
        float cold = _car.Wheels[2].Temp;
        await Step(240 * 14, () =>
        {
            float err = 100 / 3.6f - _car.ForwardSpeed;
            _car.In = new CarInput { Throttle = Mathf.Clamp(err * 0.4f, 0f, 0.3f), Brake = Mathf.Clamp(-err * 0.2f, 0f, 1f), Steer = 0.12f };
        });
        float warm = _car.Wheels[2].Temp;
        float grip = _car.S.Tyre.TempGrip(warm);
        Check(warm > _car.S.Tyre.WarmTemp, $"tyres are up to temperature after a corner ({cold:F2} -> {warm:F2})");
        Check(warm < _car.S.Tyre.PeakTemp, $"a corner does not cook them ({warm:F2} < {_car.S.Tyre.PeakTemp:F2})");
        Check(grip > 0.99f, $"working-temperature grip is full ({grip:F2})");
    }

    async Task AiLap()
    {
        var track = new TrackBuilder { Dress = false };
        AddChild(track);
        _car.Place(track.PoseAt(-6, 0.4f));
        var ai = new AiDriver { Car = _car, Track = track };
        AddChild(ai);
        var timer = new LapTimer { Car = _car, Track = track };
        AddChild(timer);
        await Step(2);
        timer.Reset();
        float lap = -1, worstOff = 0, vmax = 0;
        timer.LapDone += (_, t) => lap = t;
        int hint = 0;
        while (lap < 0 && _steps < 240 * 240)
            await Step(1, () =>
            {
                hint = track.Nearest(_car.GlobalPosition, hint, 40);
                float off = (_car.GlobalPosition - track.Centre[hint]).Dot(track.Left[hint]);
                if (Mathf.Abs(off) > worstOff && Mathf.Abs(off) > track.HalfWidth + 1.2f && worstOff <= track.HalfWidth + 1.2f)
                    _report.Add($"  first off-track at idx {hint}/{track.Centre.Length}: v {Speed * 3.6f:F0} km/h, plan {ai.Profile[hint] * 3.6f:F0}, curv {track.Curv[hint]:F4}, steer {_car.In.Steer:F2}, off {off:F1}");
                worstOff = Mathf.Max(worstOff, Mathf.Abs(off));
                vmax = Mathf.Max(vmax, _car.ForwardSpeed);
                var lv = _car.LinearVelocity;
                float beta = Mathf.RadToDeg(Mathf.Atan2(lv.Dot(_car.GlobalBasis.X), Mathf.Max(0.5f, Speed)));
                float yawRate = Mathf.RadToDeg(_car.AngularVelocity.Y);
                if (_steps % 480 == 0) _report.Add($"  t {_steps / 240} s idx {hint} v {Speed * 3.6f:F0} plan {ai.Profile[hint] * 3.6f:F0} off {off:F1} wheel {Mathf.RadToDeg(_car.Wheels[0].Steer):F1} beta {beta:F1} yaw {yawRate:F0} thr {_car.In.Throttle:F2} brk {_car.In.Brake:F2}");
                // a slide is where the AI lap goes wrong, so record the first moments of one in full
                if ((Mathf.Abs(beta) > 6f || Mathf.Abs(yawRate) > 45f) && _steps - _lastSlide > 24)
                {
                    _lastSlide = _steps;
                    string wd = string.Join(" | ", System.Linq.Enumerable.Select(_car.Wheels, x =>
                        $"{(x.Front ? "F" : "R")}{(x.Left ? "L" : "R")} a{Mathf.RadToDeg(x.Alpha):F0} k{x.Kappa:F2} Fz{x.Load:F0} g{x.Grip:F2}"));
                    _report.Add($"  slide t {_steps / 240f:F1} idx {hint} v {Speed * 3.6f:F0} beta {beta:F1} yaw {yawRate:F0} off {off:F1} steer {_car.In.Steer:F2} thr {_car.In.Throttle:F2} brk {_car.In.Brake:F2} :: {wd}");
                }
            });
        ai.QueueFree(); timer.QueueFree(); track.QueueFree();
        for (int i = 0; i < track.Centre.Length; i += 50) _report.Add($"  plan idx {i}: {ai.Profile[i] * 3.6f:F0} km/h, curv {track.Curv[i]:F4}");
        Check(lap > 0, $"completed a lap: {LapTimer.Fmt(lap)} (top speed {vmax * 3.6f:F0} km/h)");
        Check(lap > 105 && lap < 160, "lap time in 1:45-2:40");
        Check(worstOff < track.HalfWidth + 1.2f, $"stayed on the road + kerbs: worst offset {worstOff:F1} m (< {track.HalfWidth + 1.2f:F1})");
    }

    /// A single-player race must put the player and the bots on the grid, and they must all go.
    async Task Grid()
    {
        var track = new TrackBuilder { Dress = false };
        AddChild(track);
        var cam = new ChaseCamera();
        AddChild(cam);
        var hud = new Hud();
        AddChild(hud);
        var race = new Race { Track = track, Cam = cam, Hud = hud, Laps = 2 };
        AddChild(race);
        await Step(2);
        race.StartSingle(3, 2);
        await Step(2);
        var cars = race.GetNode("Cars");
        Check(cars.GetChildCount() == 4, $"grid has the player and 3 bots ({cars.GetChildCount()} cars)");
        var start = new Vector3[cars.GetChildCount()];
        for (int i = 0; i < start.Length; i++) start[i] = ((Car)cars.GetChild(i)).GlobalPosition;
        await Step(240 * 8);
        int botsMoved = 0;
        for (int i = 1; i < start.Length; i++)
            if (((Car)cars.GetChild(i)).GlobalPosition.DistanceTo(start[i]) > 30f) botsMoved++;
        Check(botsMoved == start.Length - 1, $"every bot left the grid ({botsMoved}/{start.Length - 1} drove 30 m)");
        Check(((Car)cars.GetChild(0)).GlobalPosition.DistanceTo(start[0]) < 10f, "the player's car waits for input");
        Check(!string.IsNullOrEmpty(race.Standings), "live standings filled");
        Check(race.Local != null && race.Local == ((Car)cars.GetChild(0)), "local car is the player's entry");
    }

    /// Sliding heats the carcass and cruising cools it: the two halves of the thermal loop that
    /// make a long drift cost you grip on the next corner.
    async Task HeatCycle()
    {
        await Step(240);
        float start = _car.Wheels[3].Temp;
        await Step(240 * 2, () => _car.In = new CarInput { Throttle = 0.6f, Steer = 0.5f });
        float peak = start;
        await Step(240 * 18, () =>
        {
            _car.In = new CarInput { Throttle = 0.9f, Steer = 0.9f };
            peak = Mathf.Max(peak, _car.Wheels[3].Temp);
        });
        Check(peak > start + 0.1f, $"a sliding tyre heats up ({start:F2} -> {peak:F2})");

        await Step(240 * 20, () =>
        {
            float err = 70 / 3.6f - _car.ForwardSpeed;
            _car.In = new CarInput { Throttle = Mathf.Clamp(err * 0.3f, 0f, 0.4f), Brake = Mathf.Clamp(-err * 0.15f, 0f, 1f), Steer = -Mathf.Clamp(_car.AngularVelocity.Y * 0.4f, -0.2f, 0.2f) };
        });
        float cooled = _car.Wheels[3].Temp;
        Check(cooled < peak - 0.05f, $"cruising cools it back down ({peak:F2} -> {cooled:F2})");
    }

    async Task PowerExit()
    {
        await Step(240);
        while (Speed < 100 / 3.6f) await Step(1, () => _car.In = new CarInput { Throttle = 1 });
        float maxBeta = 0;
        int t0 = _steps;
        await Step(240 * 3, () =>
        {
            float t = (_steps - t0) * Dt;
            // 0.13 rad at 100 km/h asks about 1.3 g, just inside the tyre, so this stays a test of
            // traction control and rear stability. Whole-lock power oversteer is a driver skill and
            // legitimately ends in a spin once the tyres are cooked, which no check can assert.
            _car.In = new CarInput { Throttle = 1, Steer = Mathf.Min(0.13f, t * 0.4f) };
            var v = _car.LinearVelocity;
            float beta = Mathf.RadToDeg(Mathf.Atan2(v.Dot(_car.GlobalBasis.X), Mathf.Max(0.5f, Speed)));
            maxBeta = Mathf.Max(maxBeta, Mathf.Abs(beta));
            if ((_steps - t0) % 24 == 0)
            {
                string w = string.Join(" | ", System.Linq.Enumerable.Select(_car.Wheels, x =>
                    $"Fz {x.Load:F0} k {x.Kappa:F3} a {Mathf.RadToDeg(x.Alpha):F1} Fx {x.Fx:F0} Fy {x.Fy:F0}"));
                _report.Add($"  t {t:F1} v {Speed * 3.6f:F0} beta {beta:F1} yaw {_car.AngularVelocity.Y:F2} g{_car.Gear} tc {_car.Tc:F2} :: {w}");
            }
        });
        // a stability band, not a target: the spin solve carries the thermal and wear grip terms,
        // which costs a fraction of a degree of sideslip at the limit
        Check(maxBeta < 6.5f, $"max sideslip under full throttle and 0.13 steer {maxBeta:F1} deg (< 6.5)");
    }

    async Task Reverse()
    {
        await Step(240);
        await Step(240 * 3, () => _car.In = new CarInput { Brake = 1 });
        Check(_car.Gear == -1, $"holding brake at a standstill selects reverse (gear {_car.Gear})");
        Check(Speed < -1, $"reversing at {Speed * 3.6f:F1} km/h (< -3.6)");
    }
}
