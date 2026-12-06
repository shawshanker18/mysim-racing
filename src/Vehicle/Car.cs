using Godot;

public struct CarInput
{
    public float Throttle, Brake, Steer; // 0..1, 0..1, -1 (left) .. +1 (right)
    public bool Handbrake;
}

public sealed class Wheel
{
    public Vector3 Mount;            // body frame
    public bool Front, Left, Driven;
    public float Omega, SpinAngle, Steer;
    public float Compression, PrevCompression, SuspLength;
    public float Travel, TravelVel;   // unsprung mass: distance from the mount to the hub, and its rate
    public bool Contact, HasGround;
    public float GroundDist;          // mount to road, along the suspension
    public Vector3 ContactPoint, Normal;
    public float Load, Kappa, Alpha, Fx, Fy;
    public float Grip = 1f, Drag;   // from the surface under the tyre
    public float DriveTorque, BrakeTorque;
    public float Temp = 0.70f;       // carcass temperature: 0.35 cold, 0.60-0.95 optimum, 1.30 cooked.
                                     // cars leave the garage on tyre warmers, so they start near peak
    public float Wear = 1f;          // tread left: 1 new, 0 a slick. Falls with slip power.
    public float BrakeTemp = 0.05f;  // disc temperature in working units: 0.05 cold, 1.0 hot
                                     // enough to glow. Cosmetic for now, but it comes from real
                                     // braking power, so it lights up where a driver expects.
}

/// Ray-cast suspension car on a rigid body. Forces are applied in _IntegrateForces at the tyre contact points.
public partial class Car : RigidBody3D
{
    public CarSpec S = new();
    public CarInput In;
    public Wheel[] Wheels;
    public int Gear = 1;           // -1 reverse, 0 neutral, 1..n
    public float Rpm;
    public new bool Ready => Wheels != null;
    float _shift, _reverseHold, _tc = 1f;
    public float Tc => _tc;
    PhysicsRayQueryParameters3D _ray;
    const float G = 9.81f, Rho = 1.2f;

    public float ForwardSpeed => LinearVelocity.Dot(-GlobalBasis.Z);

    public override void _Ready()
    {
        Mass = S.Mass;
        CenterOfMassMode = CenterOfMassModeEnum.Custom;
        CenterOfMass = new Vector3(0, S.CgHeight, S.CgZ);
        Inertia = S.Inertia;
        LinearDampMode = DampMode.Replace; LinearDamp = 0;
        AngularDampMode = DampMode.Replace; AngularDamp = 0;
        CustomIntegrator = false;
        ContinuousCd = true;
        CanSleep = false;
        AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(1.9f, 0.62f, 4.4f) }, Position = new Vector3(0, 0.08f, 0) });

        float hz = S.Wheelbase / 2;
        Wheels = new[]
        {
            new Wheel { Mount = new(-S.TrackFront / 2, S.MountHeight, -hz), Front = true, Left = true },
            new Wheel { Mount = new(S.TrackFront / 2, S.MountHeight, -hz), Front = true, Left = false },
            new Wheel { Mount = new(-S.TrackRear / 2, S.MountHeight, hz), Front = false, Left = true, Driven = true },
            new Wheel { Mount = new(S.TrackRear / 2, S.MountHeight, hz), Front = false, Left = false, Driven = true },
        };
        foreach (var w in Wheels) { w.Travel = S.RestLength; w.SuspLength = S.RestLength; }
        Rpm = S.IdleRpm;
    }

    float Ratio => Gear > 0 ? S.Gears[Gear - 1] * S.FinalDrive : Gear < 0 ? -S.ReverseGear * S.FinalDrive : 0;

    void Drivetrain(float dt)
    {
        float v = ForwardSpeed;
        // arcade gear logic: brake at a standstill selects reverse, throttle selects drive
        if (Mathf.Abs(v) < 0.5f && In.Brake > 0.1f && In.Throttle < 0.05f) _reverseHold += dt; else _reverseHold = 0;
        if (Gear > 0 && _reverseHold > 0.4f) Gear = -1;
        if (Gear < 0 && In.Throttle > 0.1f && v > -0.5f) Gear = 1;

        float throttle = Gear < 0 ? In.Brake : In.Throttle;
        if (S.TractionControl)
        {
            // combined slip of the driven wheels: 1.0 = at the tyre's peak (wheelspin and sideways slip together)
            float slip = 0;
            for (int k = 2; k < 4; k++)
            {
                float sx = Mathf.Max(0, Wheels[k].Kappa) / S.Tyre.KappaPeak, sy = Wheels[k].Alpha / S.Tyre.AlphaPeak;
                slip = Mathf.Max(slip, Mathf.Sqrt(sx * sx + sy * sy));
            }
            _tc = slip > 0.95f ? Mathf.Max(0.05f, _tc - dt * 12f) : Mathf.Min(1f, _tc + dt * 2.5f);
            throttle *= _tc;
        }
        float wheelOmega = 0.5f * (Wheels[2].Omega + Wheels[3].Omega);
        float wheelRpm = Mathf.Abs(wheelOmega * Ratio) * 60f / Mathf.Tau;
        Rpm = Mathf.Max(S.IdleRpm, wheelRpm);
        bool clutchSlip = wheelRpm < 3500f && throttle > 0.01f;
        if (clutchSlip) Rpm = Mathf.Max(Rpm, S.IdleRpm + 3000f * throttle);

        if (_shift > 0) _shift -= dt;
        else if (Gear > 0)
        {
            if (Rpm > S.UpshiftRpm && Gear < S.Gears.Length) { Gear++; _shift = S.ShiftTime; }
            else if (Gear > 1 && wheelRpm < S.DownshiftRpm && wheelRpm * S.Gears[Gear - 2] / S.Gears[Gear - 1] < S.UpshiftRpm - 800f) { Gear--; _shift = S.ShiftTime; }
        }

        float te;
        if (_shift > 0 || Gear == 0) te = 0;
        else if (throttle > 0.01f) te = Rpm >= S.Redline ? 0 : S.EngineTorque(Rpm) * throttle;
        else te = wheelRpm > S.IdleRpm ? -S.EngineDrag(Rpm) : 0;
        float axle = te * Ratio * S.Efficiency;
        Wheels[2].DriveTorque = Wheels[3].DriveTorque = axle / 2;

        float brake = Gear < 0 ? In.Throttle : In.Brake;
        foreach (var w in Wheels)
        {
            w.BrakeTorque = brake * S.BrakeTorque * (w.Front ? S.BrakeBias : 1 - S.BrakeBias) / 2;
            if (!w.Front && In.Handbrake) w.BrakeTorque += S.HandbrakeTorque / 2;
            if (S.Abs && brake > 0 && w.Kappa < -1.2f * S.Tyre.KappaPeak) w.BrakeTorque *= 0.3f;
            // Ackermann: the wheel on the inside of the turn follows the tighter radius
            float target = 0f;
            float demand = -In.Steer * S.MaxSteer; // + angle = left
            if (w.Front && Mathf.Abs(demand) > 1e-4f)
            {
                float radius = S.Wheelbase / Mathf.Tan(Mathf.Abs(demand));
                float half = S.TrackFront * 0.5f;
                float inner = Mathf.Atan(S.Wheelbase / Mathf.Max(0.5f, radius - half));
                float outer = Mathf.Atan(S.Wheelbase / Mathf.Max(0.5f, radius + half));
                bool insideIsLeft = demand > 0f;
                target = Mathf.Sign(demand) * (w.Left == insideIsLeft ? inner : outer);
            }
            w.Steer = Mathf.MoveToward(w.Steer, target, S.SteerRate * dt); // a rack cannot teleport
        }
    }

    public override void _IntegrateForces(PhysicsDirectBodyState3D st)
    {
        if (!Ready) return;
        float dt = st.Step;
        var xf = st.Transform;
        Vector3 up = xf.Basis.Y, fwd = -xf.Basis.Z;
        var space = st.GetSpaceState();
        Drivetrain(dt);

        // pass 1: find the road under each wheel. The wheel has its own mass and travel now,
        // so this only locates the surface; the spring and the tyre decide the forces.
        foreach (var w in Wheels)
        {
            Vector3 from = xf * w.Mount, to = from - up * (S.RestLength + S.WheelRadius + 0.06f);
            _ray ??= new PhysicsRayQueryParameters3D { Exclude = new Godot.Collections.Array<Rid> { GetRid() } };
            _ray.From = from; _ray.To = to;
            using var hit = space.IntersectRay(_ray);
            w.HasGround = hit.Count > 0;
            w.Grip = 1f; w.Drag = 0f;
            w.GroundDist = S.RestLength + S.WheelRadius; // nothing under it: hangs at full droop
            if (w.HasGround)
            {
                w.ContactPoint = (Vector3)hit["position"];
                if (hit["collider"].AsGodotObject() is Node c && c.HasMeta("grip"))
                {
                    w.Grip = (float)c.GetMeta("grip");
                    w.Drag = (float)c.GetMeta("drag", 0f);
                }
                w.Normal = (Vector3)hit["normal"];
                w.GroundDist = from.DistanceTo(w.ContactPoint);
            }
        }

        // pass 2: loads, tyres, wheel spin
        for (int i = 0; i < 4; i++)
        {
            var w = Wheels[i];
            var other = Wheels[i ^ 1]; // same axle, other side

            float k = w.Front ? S.SpringFront : S.SpringRear;
            float comp = S.RestLength - w.Travel;   // + = compressed
            float compVel = -w.TravelVel;           // + = compressing
            float c = compVel > 0 ? (w.Front ? S.BumpFront : S.BumpRear) : (w.Front ? S.ReboundFront : S.ReboundRear);
            float arb = (w.Front ? S.ArbFront : S.ArbRear) * (comp - other.Compression);
            float bumpStop = w.Travel < 0 ? -w.Travel * S.BumpStop : 0;
            float spring = Mathf.Max(0f, k * comp + c * compVel + arb + bumpStop);
            w.Load = spring;
            w.Compression = Mathf.Max(0f, comp);
            w.SuspLength = w.Travel;

            // the spring pushes the chassis up at the strut top. Use world up: pushing along the
            // body's own up axis gives a pitched car a horizontal force, and it creeps.
            st.ApplyForce(Vector3.Up * spring, xf * w.Mount - xf.Origin);

            // tyre vertical compliance decides whether the wheel is actually on the road
            float clearance = w.GroundDist - S.WheelRadius;
            float tyreComp = w.HasGround ? w.Travel - clearance : 0f;
            w.Contact = w.HasGround && tyreComp > 0f;
            float tyreForce = w.Contact ? Mathf.Max(0f, tyreComp * S.TyreVertical + w.TravelVel * S.TyreDamper) : 0f;
            w.TravelVel += ((spring + S.UnsprungMass * G - tyreForce) / S.UnsprungMass) * dt;
            w.Travel = Mathf.Clamp(w.Travel + w.TravelVel * dt, -0.04f, S.RestLength + 0.10f);

            if (!w.Contact)
            {
                w.Fx = w.Fy = 0;
                w.Omega += dt * (w.DriveTorque - Mathf.Sign(w.Omega) * w.BrakeTorque) / S.WheelInertia;
                w.Omega *= 0.999f;
                w.SpinAngle += w.Omega * dt;
                continue;
            }

            Vector3 n = w.Normal;
            Vector3 heading = fwd.Rotated(up, w.Steer);
            Vector3 lng = (heading - n * heading.Dot(n)).Normalized();
            Vector3 lat = lng.Cross(n);
            Vector3 vel = st.GetVelocityAtLocalPosition(w.ContactPoint - xf.Origin);
            float vx = vel.Dot(lng), vy = vel.Dot(lat);
            float r = S.WheelRadius;

            // a tyre builds lateral force over a relaxation length, it does not step to its
            // steady value; without this the car snaps at the limit
            float alphaSteady = Mathf.Atan2(-vy, Mathf.Max(Mathf.Abs(vx), 2f));
            float relaxRate = Mathf.Max(Mathf.Abs(vx), 1f) / Mathf.Max(S.Tyre.Relaxation, 0.05f);
            w.Alpha += (alphaSteady - w.Alpha) * (1f - Mathf.Exp(-relaxRate * dt));
            float vk = Mathf.Max(Mathf.Abs(vx), 3f);
            // implicit (linearised backward Euler) wheel spin: stable at any speed
            float k0 = (w.Omega * r - vx) / vk;
            float gripNow = w.Grip * S.Tyre.TempGrip(w.Temp) * S.Tyre.WearGrip(w.Wear);
            float fx0 = gripNow * S.Tyre.Force(k0, w.Alpha, w.Load).X;
            float dFdk = (gripNow * S.Tyre.Force(k0 + 1e-3f, w.Alpha, w.Load).X - fx0) / 1e-3f;
            float iEff = S.WheelInertia + dt * r * Mathf.Max(0, dFdk) * r / vk;
            float omega = w.Omega + dt * (w.DriveTorque - r * fx0) / iEff;
            float brakeStep = dt * w.BrakeTorque / iEff;
            omega = Mathf.Abs(omega) <= brakeStep ? 0 : omega - Mathf.Sign(omega) * brakeStep;
            w.Omega = omega;
            w.SpinAngle += omega * dt;
            w.Kappa = (omega * r - vx) / vk;

            var f = S.Tyre.Force(w.Kappa, w.Alpha, w.Load) * gripNow;
            float m = w.Load / G; // share of mass this corner carries
            float slipVel = omega * r - vx;
            // never push past zero relative velocity in one step (keeps the car still at rest)
            f.X = Mathf.Clamp(f.X, -0.5f * m * Mathf.Abs(slipVel) / dt - 1f, 0.5f * m * Mathf.Abs(slipVel) / dt + 1f);
            f.Y = Mathf.Clamp(f.Y, -0.5f * m * Mathf.Abs(vy) / dt, 0.5f * m * Mathf.Abs(vy) / dt);
            f.X -= (S.RollingResistance + w.Drag) * w.Load * Mathf.Clamp(vx, -1, 1);
            w.Fx = f.X; w.Fy = f.Y;

            // slip power heats the tyre; airflow and rolling cool it
            float slipPower = Mathf.Abs(f.X) * Mathf.Abs(slipVel) + Mathf.Abs(f.Y) * Mathf.Abs(vy);
            float cool = (S.Tyre.CoolBase + S.Tyre.CoolAir * Mathf.Clamp(Mathf.Abs(vx) / 40f, 0f, 1f)) * (w.Temp - 0.35f);
            float heat = slipPower * S.Tyre.HeatGain + 0.02f * Mathf.Clamp(Mathf.Abs(vx) / 30f, 0f, 1f);
            w.Temp = Mathf.Clamp(w.Temp + (heat - cool) * dt / S.Tyre.HeatCap, 0.35f, S.Tyre.LimitTemp);
            // abrasion follows the same slip power that heats the carcass, and a hot tyre grinds
            // away faster than a cold one
            w.Wear = Mathf.Clamp(w.Wear - slipPower * S.Tyre.WearRate * dt * (0.5f + w.Temp), 0.05f, 1f);

            st.ApplyForce(lng * f.X + lat * f.Y, w.ContactPoint - xf.Origin);
        }

        // brake discs: the power the pads are actually absorbing, against ram-air cooling. Purely
        // visual, but the numbers are the real ones, so the glow lands where a driver expects it.
        foreach (var w in Wheels)
        {
            float discPower = Mathf.Abs(w.BrakeTorque * w.Omega);
            // heat in and ram air out are scaled together: the equilibrium is the disc's real
            // working temperature, the smaller pair just makes it take a few seconds to get there,
            // so a glow fades over a slow-down lap instead of snapping off at the pit entry
            float ramAir = 0.36f + 0.03f * Mathf.Abs(w.Omega * S.WheelRadius);
            w.BrakeTemp = Mathf.Clamp(w.BrakeTemp + dt * (discPower / 150000f - (w.BrakeTemp - 0.05f) * ramAir), 0.05f, 3f);
        }

        // limited-slip differential: move the two driven wheels toward each other's speed, capped
        {
            var l = Wheels[2]; var rr = Wheels[3];
            float cap = S.LsdPreload + S.LsdRamp * Mathf.Abs(l.DriveTorque + rr.DriveTorque);
            float want = (l.Omega - rr.Omega) * S.WheelInertia / (2 * dt);
            float t = Mathf.Clamp(want, -cap, cap) * dt / S.WheelInertia;
            l.Omega -= t; rr.Omega += t;
        }

        // aero
        Vector3 v = st.LinearVelocity;
        float vf = v.Dot(fwd);
        st.ApplyCentralForce(-0.5f * Rho * S.CdA * v.Length() * v);
        float down = 0.5f * Rho * S.ClA * vf * vf;
        float hz = S.Wheelbase / 2;
        st.ApplyForce(-up * down * S.AeroBalance, xf.Basis * new Vector3(0, 0, -hz));
        st.ApplyForce(-up * down * (1 - S.AeroBalance), xf.Basis * new Vector3(0, 0, hz));
    }

    /// Put the car at rest at a spot, wheels stopped.
    public void Place(Transform3D at)
    {
        GlobalTransform = at;
        LinearVelocity = AngularVelocity = Vector3.Zero;
        if (Wheels != null) foreach (var w in Wheels) { w.Omega = 0; w.Compression = w.PrevCompression = 0; w.Alpha = w.Kappa = 0; w.Steer = 0; w.Travel = S.RestLength; w.TravelVel = 0; w.Temp = 0.70f; w.Wear = 1f; w.BrakeTemp = 0.05f; }
        Gear = 1;
    }
}
