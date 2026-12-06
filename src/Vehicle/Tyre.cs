using Godot;

/// Pacejka "Magic Formula" tyre with load-sensitive grip and combined slip by normalised slip vector.
/// Slip ratio kappa: + when the wheel spins faster than the road (drive). Slip angle alpha: + gives + lateral force.
public sealed class TyreModel
{
    public float Mu = 1.6f;          // peak friction at nominal load
    public float Relaxation = 0.35f; // metres of travel for lateral force to build

    // thermal: slip power heats the carcass, airflow cools it.
    // Calibrated so that a steady 1.4 g corner settles at the bottom of the working window while a
    // full slide keeps climbing until the carcass is cooked: heat is slip power, cooling is airflow.
    public float HeatGain = 1.2e-4f;   // temperature units per joule of slip power
    public float HeatCap = 16f;        // carcass thermal inertia: a hard slide cooks it slowly
    public float CoolBase = 0.5f, CoolAir = 0.6f;
    // A tyre has an optimum window, not an optimum point: grip is flat from WarmTemp to PeakTemp
    // and only falls once the carcass is colder than that or cooked past PeakTemp. Cars leave the
    // garage on warmers, so in practice only overheating is felt.
    public float ColdTemp = 0.35f, WarmTemp = 0.60f;
    public float PeakTemp = 0.95f, LimitTemp = 1.30f;
    public float ColdGrip = 0.90f, HotGrip = 0.86f;

    public float TempGrip(float t) => t < WarmTemp
        ? Mathf.Lerp(ColdGrip, 1f, Mathf.Clamp((t - ColdTemp) / (WarmTemp - ColdTemp), 0f, 1f))
        : Mathf.Lerp(1f, HotGrip, Mathf.Clamp((t - PeakTemp) / (LimitTemp - PeakTemp), 0f, 1f));
    // wear: 1 is a new set, 0 is a slick. Grip holds up until most of the tread has gone, then
    // falls away, which is what makes the last third of a stint feel different from the first.
    public float WearRate = 1.5e-7f;  // tread lost per joule of slip power
    public float WearGrip(float w) => 0.82f + 0.18f * Mathf.Sqrt(Mathf.Clamp(w, 0f, 1f));

    public float Fz0 = 3200f;        // nominal load, N
    public float LoadSens = 0.12f;   // grip lost per unit of extra relative load
    public float Bx = 12f, Cx = 1.65f, Ex = 0.3f;
    public float By = 10f, Cy = 1.9f, Ey = 0.5f;
    public readonly float KappaPeak, AlphaPeak;

    public TyreModel()
    {
        KappaPeak = Peak(Bx, Cx, Ex);
        AlphaPeak = Peak(By, Cy, Ey);
    }

    public static float Shape(float x, float b, float c, float e)
    {
        float bx = b * x;
        return Mathf.Sin(c * Mathf.Atan(bx - e * (bx - Mathf.Atan(bx))));
    }

    static float Peak(float b, float c, float e)
    {
        float best = 0, at = 0;
        for (float s = 0.0005f; s < 0.8f; s += 0.0005f)
        {
            float f = Shape(s, b, c, e);
            if (f > best) { best = f; at = s; }
        }
        return at;
    }

    public float MuAt(float fz) => Mu * Mathf.Max(0.3f, 1f - LoadSens * (fz / Fz0 - 1f));

    /// (Fx, Fy) in N.
    public Vector2 Force(float kappa, float alpha, float fz)
    {
        if (fz <= 0) return Vector2.Zero;
        float sx = kappa / KappaPeak, sy = alpha / AlphaPeak;
        float rho = Mathf.Sqrt(sx * sx + sy * sy);
        if (rho < 1e-6f) return Vector2.Zero;
        float d = MuAt(fz) * fz;
        return new Vector2(
            d * Shape(rho * KappaPeak, Bx, Cx, Ex) * sx / rho,
            d * Shape(rho * AlphaPeak, By, Cy, Ey) * sy / rho);
    }
}
