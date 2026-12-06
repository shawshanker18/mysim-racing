using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

/// Race flow. Offline practice, a single-player grid against the AI, or online where the host
/// starts the race and keeps the standings. Each peer drives its own car; laps are timed locally.
public partial class Race : Node3D
{
    public TrackBuilder Track;
    public ChaseCamera Cam;
    public Hud Hud;
    public int Laps = 5;
    public int AiOpponents;               // bots on the grid in a single-player race
    public float AiPace = 1f;             // 0.85 rookie, 0.95 pro, 1.0 ace
    public enum Phase { Menu, Countdown, Racing, Finished }
    public Phase State = Phase.Menu;
    public float Countdown;
    public string Standings = "";
    public event Action Started;
    public Car Local { get; private set; }
    /// Every car on the circuit, so a driver can see the traffic around it.
    public IEnumerable<Car> All => _cars.GetChildren().OfType<Car>();
    public bool Ai;                       // local car driven by the AI (bots, tests, attract mode)
    AiDriver _ai;

    Node3D _cars;
    LapTimer _timer;
    PlayerController _pc;
    readonly Dictionary<long, (int lap, float best, float total, bool done)> _table = new();

    sealed class Entry
    {
        public Car Car;
        public LapTimer Timer;
        public bool Bot;
        public string Name;
    }

    readonly List<Entry> _field = new();
    float _standingsClock;

    public override void _Ready()
    {
        _cars = new Node3D { Name = "Cars" };
        AddChild(_cars);
        Multiplayer.PeerDisconnected += id => _cars.GetNodeOrNull($"Car_{id}")?.QueueFree();
    }

    /// Solo, no opponents, unlimited laps.
    public void StartPractice()
    {
        AiOpponents = 0;
        Begin(new[] { (long)Multiplayer.GetUniqueId() }, 0);
    }

    /// Single player against a grid of AI cars.
    public void StartSingle(int bots, int laps)
    {
        AiOpponents = Mathf.Max(0, bots);
        Begin(new[] { (long)Multiplayer.GetUniqueId() }, Mathf.Max(1, laps));
    }

    /// Host only: start a race with everyone connected.
    public void HostStart()
    {
        if (!Multiplayer.IsServer()) return;
        var ids = Multiplayer.GetPeers().Select(p => (long)p).Prepend(1L).ToArray();
        Rpc(MethodName.Begin, ids, Laps);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void Begin(long[] ids, int laps)
    {
        foreach (var c in _cars.GetChildren()) { _cars.RemoveChild(c); c.QueueFree(); }
        _timer?.QueueFree();
        _pc?.QueueFree();
        _ai?.QueueFree();
        _ai = null; _pc = null; _timer = null;
        _field.Clear();
        Laps = laps;
        _table.Clear();
        long me = Multiplayer.GetUniqueId();
        for (int i = 0; i < ids.Length; i++) Spawn(ids[i], i, ids[i] == me);
        int bots = ids.Length == 1 ? AiOpponents : 0; // a grid of bots is a single-player thing
        for (int i = 0; i < bots; i++) Spawn(-1 - i, ids.Length + i, false, true);
        State = ids.Length > 1 ? Phase.Countdown : Phase.Racing;
        Countdown = ids.Length > 1 ? 3f : 0f;
        Standings = "";
        Started?.Invoke();
    }

    void Spawn(long id, int slot, bool local, bool bot = false)
    {
        var car = new Car { Name = bot ? $"Bot_{slot}" : $"Car_{id}" };
        if (!bot) Settings.ApplySetup(car.S); // the driver's setup, before the car is built
        _cars.AddChild(car);
        car.SetMultiplayerAuthority(bot ? 1 : (int)id);
        car.Place(Track.PoseAt(-(6 + 5 * slot), 0.4f, slot % 2 == 0 ? 3f : -3f));
        CarVisual.For(car,
            bot ? slot + 1 : Settings.Paint,
            bot ? slot % CarVisual.Stripes.Length : Settings.Stripe,
            bot ? slot % CarVisual.Rims.Length : Settings.Rim);
        EngineAudio.For(car);

        if (bot)
        {
            // a little spread across the road so the grid does not drive as one block
            car.AddChild(new AiDriver { Car = car, Track = Track, Race = this, Offset = ((slot % 3) - 1) * 1.1f, Pace = AiPace });
            var botTimer = new LapTimer { Car = car, Track = Track, Name = "LapTimer" };
            car.AddChild(botTimer);
            _field.Add(new Entry { Car = car, Timer = botTimer, Bot = true, Name = $"Bot {slot}" });
            return;
        }

        car.AddChild(new NetCarSync { Name = "Sync" });
        if (!local) { car.FreezeMode = RigidBody3D.FreezeModeEnum.Kinematic; car.Freeze = true; return; }

        Local = car;
        if (!Ai) { _pc = new PlayerController { Car = car }; AddChild(_pc); }
        _timer = new LapTimer { Car = car, Track = Track, Name = "LapTimer" };
        _timer.LapDone += OnLap;
        AddChild(_timer);
        _field.Add(new Entry { Car = car, Timer = _timer, Bot = false, Name = "You" });
        Cam.Target = car;
        Cam.Snap();
        Hud.Car = car;
        Hud.Laps = _timer;
        Hud.Race = this;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (State == Phase.Countdown)
        {
            Countdown -= (float)delta;
            if (Countdown <= 0) { State = Phase.Racing; if (_timer != null) _timer.Reset(); }
        }
        if (Ai && _ai == null && Local != null && State == Phase.Racing) { _ai = new AiDriver { Car = Local, Track = Track }; AddChild(_ai); }
        if (_pc != null) _pc.SetPhysicsProcess(State != Phase.Countdown);
        if (State == Phase.Countdown && Local != null) Local.In = new CarInput { Brake = 1 };
        bool running = State == Phase.Racing;
        foreach (var e in _field) e.Timer.SetPhysicsProcess(running);
        if (!running || _field.Count < 2) return;
        _standingsClock += (float)delta;
        if (_standingsClock < 0.25f) return;
        _standingsClock = 0f;
        UpdateStandings();
        if (Laps > 0 && _timer != null && _timer.Lap > Laps) State = Phase.Finished;
    }

    /// Single-player order: laps done, then progress around the lap.
    void UpdateStandings()
    {
        int n = Track.Centre.Length;
        var order = _field.OrderByDescending(e => (e.Timer.Lap - 1) * n + e.Timer.Index).ToList();
        Standings = string.Join("\n", order.Select((e, i) =>
        {
            int lap = Laps > 0 ? Mathf.Min(e.Timer.Lap, Laps) : e.Timer.Lap;
            return $"{i + 1}. {e.Name}  lap {lap}  best {LapTimer.Fmt(e.Timer.Best)}";
        }));
    }

    void OnLap(int lap, float time)
    {
        if (Multiplayer.MultiplayerPeer is ENetMultiplayerPeer) RpcId(1, MethodName.ReportLap, lap, time);
        else ReportLap(lap, time);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void ReportLap(int lap, float time)
    {
        if (!Multiplayer.IsServer()) return;
        long id = Multiplayer.GetRemoteSenderId();
        if (id == 0) id = 1;
        _table.TryGetValue(id, out var e);
        e = (lap, e.best <= 0 ? time : Mathf.Min(e.best, time), e.total + time, lap >= Laps);
        _table[id] = e;
        var order = _table.OrderByDescending(x => x.Value.lap).ThenBy(x => x.Value.total).ToList();
        string text = string.Join("\n", order.Select((x, i) =>
            $"{i + 1}. P{x.Key % 1000:000}  lap {x.Value.lap}{(x.Value.done ? " FIN" : "")}  best {LapTimer.Fmt(x.Value.best)}"));
        if (Multiplayer.MultiplayerPeer is ENetMultiplayerPeer) Rpc(MethodName.SetStandings, text);
        else SetStandings(text);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void SetStandings(string text)
    {
        Standings = text;
        if (_timer != null && _timer.Lap > Laps && State == Phase.Racing && Multiplayer.MultiplayerPeer is ENetMultiplayerPeer) State = Phase.Finished;
    }
}
