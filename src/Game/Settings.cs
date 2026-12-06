using Godot;

/// Graphics quality presets, saved to user://settings.cfg. Phones default to Low.
public static class Settings
{
    public enum Quality { Low, Medium, High, Ultra }
    const string File = "user://settings.cfg";
    public static Quality Current { get; private set; } = OS.HasFeature("mobile") ? Quality.Low : Quality.High;

    // garage choices, applied to the player's car
    public static int Paint, Stripe, Rim;
    public static float AiPace = 1f;  // 0.85 rookie, 0.95 pro, 1.0 ace

    // garage setup for the player's car. Defaults are the car as designed, so a fresh install
    // drives the same car the physics tests measure.
    public static float BrakeBias = 0.60f;   // front share of brake torque
    public static float ArbBalance = 0.57f;  // front share of roll stiffness
    public static float Downforce = 1f;      // multiplier on ClA

    public static void Load()
    {
        var cfg = new ConfigFile();
        if (cfg.Load(File) != Error.Ok) return;
        Current = (Quality)(int)cfg.GetValue("graphics", "quality", (int)Current);
        Paint = (int)cfg.GetValue("car", "paint", 0);
        Stripe = (int)cfg.GetValue("car", "stripe", 0);
        Rim = (int)cfg.GetValue("car", "rim", 0);
        AiPace = (float)cfg.GetValue("race", "ai_pace", 1f);
        BrakeBias = (float)cfg.GetValue("setup", "brake_bias", BrakeBias);
        ArbBalance = (float)cfg.GetValue("setup", "arb_balance", ArbBalance);
        Downforce = (float)cfg.GetValue("setup", "downforce", Downforce);
    }

    public static void Save()
    {
        var cfg = new ConfigFile();
        cfg.SetValue("graphics", "quality", (int)Current);
        cfg.SetValue("car", "paint", Paint);
        cfg.SetValue("car", "stripe", Stripe);
        cfg.SetValue("car", "rim", Rim);
        cfg.SetValue("race", "ai_pace", AiPace);
        cfg.SetValue("setup", "brake_bias", BrakeBias);
        cfg.SetValue("setup", "arb_balance", ArbBalance);
        cfg.SetValue("setup", "downforce", Downforce);
        cfg.Save(File);
    }

    /// Apply to the running game: viewport AA/scaling, environment effects, shadows, sun.
    public static void Apply(Quality q, Viewport vp, Environment env, DirectionalLight3D sun)
    {
        Current = q;
        vp.Msaa3D = q >= Quality.High ? Viewport.Msaa.Msaa4X : q == Quality.Medium ? Viewport.Msaa.Msaa2X : Viewport.Msaa.Disabled;
        vp.UseTaa = q >= Quality.High;
        vp.Scaling3DMode = q == Quality.Low ? Viewport.Scaling3DModeEnum.Fsr2 : Viewport.Scaling3DModeEnum.Bilinear;
        vp.Scaling3DScale = q == Quality.Low ? 0.67f : 1f;
        env.SsaoEnabled = q >= Quality.Medium;
        env.SsilEnabled = q == Quality.Ultra;
        env.SsrEnabled = q == Quality.Ultra;
        env.GlowEnabled = q >= Quality.Medium;
        env.SdfgiEnabled = false; // ponytail: SDFGI off everywhere until we profile it on real GPUs
        sun.DirectionalShadowMaxDistance = q switch { Quality.Low => 150, Quality.Medium => 300, Quality.High => 450, _ => 700 };
        sun.ShadowEnabled = true;
        RenderingServer.DirectionalShadowAtlasSetSize(q switch { Quality.Low => 2048, Quality.Medium => 4096, _ => 8192 }, true);
        RenderingServer.DirectionalSoftShadowFilterSetQuality(q >= Quality.High ? RenderingServer.ShadowQuality.SoftHigh : RenderingServer.ShadowQuality.SoftLow);
    }

    /// Write the garage setup into a car spec. Called once, before the car enters the tree, so the
    /// suspension and aero are built with the numbers the driver chose.
    public static void ApplySetup(CarSpec s)
    {
        const float RollTotal = 70000f; // N/m of roll stiffness to share between the axles
        s.BrakeBias = Mathf.Clamp(BrakeBias, 0.5f, 0.72f);
        float front = Mathf.Clamp(ArbBalance, 0.40f, 0.72f);
        s.ArbFront = RollTotal * front;
        s.ArbRear = RollTotal * (1f - front);
        s.ClA *= Mathf.Clamp(Downforce, 0.7f, 1.3f);
    }

    /// Prop density multiplier for TrackDressing (crowds, palms, city).
    public static float Density => Current switch { Quality.Low => 0.4f, Quality.Medium => 0.7f, _ => 1f };
}
