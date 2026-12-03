using Godot;

/// Drives a car around the track: speed profile from curvature + braking distance,
/// pure-pursuit steering on the centreline, wheelspin-limited throttle.
public partial class AiDriver : Node
{
    public const float PlanGrip = 1.3f;   // lateral g the speed profile plans for (car does ~1.6)
    public const float PlanDecel = 11f;   // m/s^2 the profile plans to brake with

    public Car Car;
    public TrackBuilder Track;
    public float Grip = PlanGrip;
    public float BrakeDecel = PlanDecel;
    public float SteerGrip = 1.25f;       // lateral g the steering may ask for
    public float SteerGain = 1.35f;       // wheel angle per Ackermann angle: this car understeers
    public float YawDamping = 0.12f;      // steer input per rad/s of yaw rate error
    public float Offset;                  // lateral offset from the centreline (m, + = left)
    public float Pace = 1f;               // fraction of the planned speed this driver dares to use
    public float[] Profile;
    int _index;

    public override void _Ready() => Profile = Track.Profile ?? SpeedProfile(Track, Grip, BrakeDecel);

    public static float[] SpeedProfile(TrackBuilder t, float grip, float decel)
    {
        int n = t.Centre.Length;
        var v = new float[n];
        for (int i = 0; i < n; i++)
        {
            float k = Mathf.Abs(t.Curv[i]);
            v[i] = k < 1e-4f ? 90f : Mathf.Min(90f, Mathf.Sqrt(grip * 9.81f / k));
        }
        for (int pass = 0; pass < 2; pass++) // loop twice so braking wraps over the start line
            for (int i = n - 1; i >= 0; i--)
            {
                int j = (i + 1) % n;
                float ds = t.Centre[i].DistanceTo(t.Centre[j]);
                v[i] = Mathf.Min(v[i], Mathf.Sqrt(v[j] * v[j] + 2 * decel * ds));
            }
        return v;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (Car == null || !Car.Ready) return;
        int n = Track.Centre.Length;
        _index = Track.Nearest(Car.GlobalPosition, _index, 40);
        float v = Car.ForwardSpeed;
        float speed = Mathf.Max(0f, v);

        // pure pursuit: the faster the car, the further ahead it aims, so it does not weave
        float look = Mathf.Max(9f, 0.55f * speed);
        int ahead = Track.Wrap(_index + Mathf.RoundToInt(look / 2f)); // 2 m per centreline point
        Vector3 target = Track.Centre[ahead] + Track.Left[ahead] * Offset;
        Vector3 local = Car.GlobalTransform.AffineInverse() * target;
        float alpha = Mathf.Atan2(local.X, -local.Z); // + = target to the right
        float steerAngle = Mathf.Atan(2f * Car.S.Wheelbase * Mathf.Sin(alpha) / look);

        // never ask the front tyres for more lateral grip than they have; a wider line is cheaper
        // than a spin when the entry was too fast
        float cap = Mathf.Atan(Car.S.Wheelbase * SteerGrip * 9.81f / Mathf.Max(speed * speed, 1f));
        // the cap is a geometric demand (Ackermann); the car needs more angle than that to hold
        // the same line, which is its understeer gradient
        steerAngle = Mathf.Clamp(steerAngle, -cap, cap) * SteerGain;
        float steer = Mathf.Clamp(steerAngle / Car.S.MaxSteer, -1f, 1f);

        // damp the yaw the car is actually doing against the yaw the corner asks for
        float yawErr = Car.AngularVelocity.Y - speed * Track.Curv[ahead];
        steer = Mathf.Clamp(steer + YawDamping * yawErr, -1f, 1f);

        // speed: take the slowest point still ahead of the car, so it brakes for the apex it can
        // see rather than accelerating towards a faster point past it
        int window = Mathf.Max(1, Mathf.RoundToInt(0.35f * speed / 2f));
        float want = Profile[_index];
        for (int k = 1; k <= window; k++) want = Mathf.Min(want, Profile[Track.Wrap(_index + k)]);
        want *= Pace;
        float err = want - speed;
        float throttle = Mathf.Clamp(0.12f + 0.5f * err, 0f, 1f);
        float brake = Mathf.Clamp(-0.25f * err, 0f, 1f);

        // combined-grip budget: power only what the tyres are not already using sideways
        float latUse = Mathf.Clamp(speed * speed * Mathf.Abs(Track.Curv[_index]) / (SteerGrip * 9.81f), 0f, 1f);
        throttle *= Mathf.Sqrt(1f - latUse * latUse);
        float rearSlip = Mathf.Max(Car.Wheels[2].Kappa, Car.Wheels[3].Kappa);
        if (rearSlip > Car.S.Tyre.KappaPeak) throttle *= 0.5f;

        // once it is sideways: stop feeding the slide, settle the car, steer into the direction of travel
        float beta = Mathf.Atan2(Car.LinearVelocity.Dot(Car.GlobalBasis.X), Mathf.Max(1f, speed));
        if (Mathf.Abs(beta) > 0.12f)
        {
            throttle = 0f;
            brake = Mathf.Max(brake, 0.15f);
            float into = Mathf.Clamp((Mathf.Abs(beta) - 0.12f) * 4f, 0f, 1f);
            steer = Mathf.Lerp(steer, Mathf.Sign(beta), into);
        }

        Car.In = new CarInput { Throttle = throttle, Brake = brake, Steer = steer };
    }
}
