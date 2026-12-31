using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

// The host decides each step. Random-map guests only replay steps received from the host.
public sealed partial class LanSession : IDisposable
{
    private const int Protocol = 0x5a44091d;
    private const byte Hello = 1, Frame = 2, Command = 3, Result = 4, Applied = 5, Resync = 6, Roster = 7, Step = 8;
    private const int MaxStepCommands = 4096;
    private readonly List<IWorldCommand> _stepCommands = new();
    private readonly List<TerrainChange> _changes = new();
    private TcpListener _listener;
    private TcpClient _client;
    private Task _connecting;
    private LanWire _wire;
    private bool _disposed, _resyncRequested;
    private long _lastMessage = System.Environment.TickCount64;
    private int _receivedTick = -1;

    public int Port { get; private set; }
    public bool IsHost { get; }
    public bool Connected { get; private set; }
    public string Error { get; private set; }
    public long BytesSent => _wire?.BytesSent ?? 0;
    public long BytesReceived => _wire?.BytesReceived ?? 0;
    public int AcknowledgedTick { get; private set; } = -1;
    public int RemoteSequence { get; private set; }
    public int Corrections { get; private set; }
    public TestMap Map { get; private set; }
    internal byte ThemeId { get; private set; }
    internal CoopLayout Layout => Map?.BattleLayout?.Layout ?? CoopLayout.Shared;
    public UnitWorld World { get; private set; }
    public event Action FrameApplied;
    public event Action<int, IWorldCommand, CommandResult> Confirmed;

    private LanSession(TestMap map = null, UnitRules rules = null, bool economy = false,
        HordeDifficulty difficulty = HordeDifficulty.Maximum)
    {
        IsHost = map != null;
        if (!IsHost) return;
        Map = map;
        World = new UnitWorld(Map, rules: rules);
        if (economy) World.StartEconomy(cooperative: true, difficulty: difficulty);
        else World.StartCooperativeDefense();
        Map.Changed += _changes.Add;
        World.Resolved += OnResult;
    }

    public static LanSession Host(int port, UnitRules rules = null, bool economy = false,
        HordeDifficulty difficulty = HordeDifficulty.Maximum)
    {
        return new LanSession(new TestMap(), rules, economy, difficulty).Listen(port);
    }

    internal static LanSession HostRandom(int port, UnitRules rules, int seed, int side, byte themeId,
        HordeDifficulty difficulty, CoopLayout layout = CoopLayout.Shared)
    {
        if (themeId > 2) throw new ArgumentOutOfRangeException(nameof(themeId));
        if (difficulty is not (HordeDifficulty.Standard or HordeDifficulty.Maximum))
            throw new ArgumentOutOfRangeException(nameof(difficulty));
        var map = new TestMap(RandomMapGenerator.GenerateCooperative(seed, side, layout));
        var session = new LanSession(map, rules, true, difficulty) { ThemeId = themeId };
        session.World.EnableFog();
        return session.Listen(port);
    }

    private LanSession Listen(int port)
    {
        _listener = new TcpListener(IPAddress.Any, port);
        _listener.Start(1);
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        return this;
    }

    public static LanSession Join(string ip, int port)
    {
        if (!IPAddress.TryParse(ip, out var address) || address.AddressFamily != AddressFamily.InterNetwork)
            throw new ArgumentException("请输入房主的 IPv4 地址");
        var session = new LanSession { Port = port, _client = new TcpClient() };
        session._connecting = session._client.ConnectAsync(address, port);
        return session;
    }

    public void Pump()
    {
        if (_disposed) return;
        try
        {
            if (_listener != null)
            {
                if (!_listener.Pending()) return;
                _client = _listener.AcceptTcpClient();
                _listener.Stop();
                _listener = null;
                _wire = new LanWire(_client.Client);
                _lastMessage = System.Environment.TickCount64;
            }
            if (World?.MatchFinished != true && System.Environment.TickCount64 - _lastMessage > 10000)
                throw new IOException("连接超时，本局已停止");
            if (_connecting != null)
            {
                if (!_connecting.IsCompleted) return;
                _connecting.GetAwaiter().GetResult();
                _connecting = null;
                _wire = new LanWire(_client.Client);
                _wire.Send(Hello, w => w.Write(Protocol));
            }
            _wire.Pump(Receive, IsHost ? 512 : int.MaxValue);
        }
        catch (Exception e) when (NetworkFailure(e)) { Disconnect(e); }
    }

    private bool Receive(BinaryReader reader)
    {
        _lastMessage = System.Environment.TickCount64;
        byte type = reader.ReadByte();
        switch (type)
        {
            case Hello when IsHost && !Connected:
                if (reader.ReadInt32() != Protocol) throw new InvalidDataException("双方游戏版本不一致");
                _wire.Send(Roster, w =>
                {
                    w.Write(Protocol);
                    w.Write(Map.RandomEconomy ? Map.BuildArea.Size.X : 0);
                    if (Map.RandomEconomy)
                    {
                        w.Write(Map.BattleLayout.Seed);
                        w.Write(ThemeId);
                        w.Write((byte)Layout);
                    }
                    w.Write(System.Text.Encoding.UTF8.GetBytes(World.Rules.ToJson()));
                });
                Connected = true;
                SendFrame(true);
                break;
            case Roster when !IsHost && World == null:
                if (reader.ReadInt32() != Protocol) throw new InvalidDataException("双方游戏版本不一致");
                int side = reader.ReadInt32();
                if (side == 0) Map = new TestMap();
                else
                {
                    int seed = reader.ReadInt32();
                    ThemeId = reader.ReadByte();
                    var layout = (CoopLayout)reader.ReadByte();
                    if (side is < RandomMapGenerator.MinSide or > RandomMapGenerator.MaxSide || ThemeId > 2 ||
                        layout is not (CoopLayout.Shared or CoopLayout.Separate))
                        throw new InvalidDataException("房主地图设置无效");
                    // Recreate decorative features, resource sites and the town from the same seed.
                    // The full frame below remains authoritative for cells and world state.
                    try { Map = new TestMap(RandomMapGenerator.GenerateCooperative(seed, side, layout)); }
                    catch (InvalidOperationException e) { throw new InvalidDataException("无法生成房主地图", e); }
                }
                long size = reader.BaseStream.Length - reader.BaseStream.Position;
                if (size is <= 0 or > UnitRules.MaxBytes) throw new InvalidDataException("房主配置大小无效");
                string json = System.Text.Encoding.UTF8.GetString(reader.ReadBytes((int)size));
                World = new UnitWorld(Map, rules: UnitRules.Parse(json));
                break;
            case Command when IsHost && Connected:
                var input = LanCommands.Read(reader);
                if (World.MatchFinished) break;
                RemoteSequence = input.Sequence;
                World.Submit(input);
                break;
            case Applied when IsHost && Connected:
                int tick = reader.ReadInt32();
                if (tick < AcknowledgedTick || tick > World.Tick) throw new InvalidDataException("无效的确认步号");
                AcknowledgedTick = tick;
                break;
            case Resync when IsHost && Connected:
                SendFrame(true);
                break;
            case Frame when !IsHost && World != null:
                ReceiveFrame(reader);
                break;
            case Step when !IsHost && Connected && Map.RandomEconomy:
                ReceiveStep(reader);
                break;
            case Result when !IsHost && Connected:
                int step = reader.ReadInt32();
                var result = (CommandResult)reader.ReadByte();
                var command = LanCommands.Read(reader);
                World.Report(command, result);
                Confirmed?.Invoke(step, command, result);
                break;
            default: throw new InvalidDataException("联机消息与当前状态不匹配");
        }
        // Spread queued heavy steps across render frames after a network stall.
        return !IsHost && Map?.RandomEconomy == true && type is Step or Frame;
    }

    public void Submit(IWorldCommand command)
    {
        if (!Connected || World.MatchFinished) return;
        if (IsHost)
        {
            if (command.PlayerId != 1) throw new ArgumentException("房主只能发送玩家 1 的指令");
            World.Submit(command);
            return;
        }
        try { _wire.Send(Command, w => LanCommands.Write(w, command)); }
        catch (Exception e) when (NetworkFailure(e)) { Disconnect(e); }
    }

    private void OnResult(IWorldCommand command, CommandResult result)
    {
        // Include rejected orders too. They consume sequence numbers in the simulation.
        if (Map.RandomEconomy) _stepCommands.Add(command);
        if (command.PlayerId == 1)
        {
            Confirmed?.Invoke(World.Tick, command, result);
            return;
        }
        _wire.Send(Result, w =>
        {
            w.Write(World.Tick);
            w.Write((byte)result);
            LanCommands.Write(w, command);
        });
    }

    public void StepHost()
    {
        if (!IsHost || !Connected || World.MatchFinished) return;
        try
        {
            _stepCommands.Clear();
            World.Step();
            if (!Map.RandomEconomy) SendFrame(false);
            else if (_changes.Count != 0 || _stepCommands.Count > MaxStepCommands)
                SendFrame(true);
            else
                SendStep();
            FrameApplied?.Invoke();
        }
        catch (Exception e) when (NetworkFailure(e)) { Disconnect(e); }
    }

    private void SendStep()
    {
        _wire.Send(Step, w =>
        {
            w.Write(World.Tick);
            w.Write(World.LanStateStamp());
            w.Write7BitEncodedInt(_stepCommands.Count);
            foreach (var command in _stepCommands)
            {
                w.Write((byte)command.PlayerId);
                LanCommands.Write(w, command);
            }
        });
    }

    private void ReceiveStep(BinaryReader reader)
    {
        int tick = reader.ReadInt32();
        if (_resyncRequested || tick <= _receivedTick || tick != _receivedTick + 1 || World.MatchFinished)
        {
            reader.BaseStream.Position = reader.BaseStream.Length;
            if (tick > _receivedTick) RequestCorrection();
            return;
        }
        ulong expected = reader.ReadUInt64();
        int count = reader.Read7BitEncodedInt();
        if (count is < 0 or > MaxStepCommands) throw new InvalidDataException("联机指令数量无效");
        for (int i = 0; i < count; i++)
        {
            int player = reader.ReadByte();
            if (player is not (1 or 2)) throw new InvalidDataException("联机玩家无效");
            World.Submit(LanCommands.ReadForPlayer(reader, player));
        }
        World.ReplayHostStep();
        if (World.Tick != tick || World.LanStateStamp() != expected)
        {
            RequestCorrection();
            return;
        }
        AcceptFrame(tick);
    }

    private void RequestCorrection()
    {
        if (!_resyncRequested) _wire.Send(Resync);
        _resyncRequested = true;
    }

    private void SendFrame(bool full)
    {
        _wire.Send(Frame, w =>
        {
            w.Write(Protocol);
            w.Write(World.Tick);
            Map.WriteTerrain(w, full ? null : _changes);
            World.WriteSnapshot(w);
            // Normal steps reconstruct sight locally. Only full corrections need exploration history.
            if (full)
            {
                w.Write(World.Fog != null);
                if (World.Fog != null) w.Write(World.Fog.Pixels);
                if (Map.RandomEconomy) World.WriteLanContinuation(w);
            }
        }, compress: Map.RandomEconomy);
        _changes.Clear();
    }

    private void ReceiveFrame(BinaryReader reader)
    {
        if (reader.ReadInt32() != Protocol) throw new InvalidDataException("双方游戏版本不一致");
        int tick = reader.ReadInt32();
        if (tick <= _receivedTick)
        {
            reader.BaseStream.Position = reader.BaseStream.Length;
            return;
        }
        if (!Map.ReadTerrain(reader, out bool full))
        {
            reader.BaseStream.Position = reader.BaseStream.Length;
            RequestCorrection();
            return;
        }
        if (!Connected && !full) throw new InvalidDataException("缺少初始地图");
        if (full) World.Fog?.InvalidateOccluders();
        World.ReadSnapshot(reader);
        if (full && reader.ReadBoolean())
        {
            World.EnableFog();
            var history = reader.ReadBytes(World.Fog.Pixels.Length);
            if (history.Length != World.Fog.Pixels.Length) throw new InvalidDataException("探索记录不完整");
            World.Fog.RestoreExploration(history);
        }
        if (full && Map.RandomEconomy) World.ReadLanContinuation(reader);
        if (World.Tick != tick) throw new InvalidDataException("快照步号不一致");
        if (_resyncRequested && full) Corrections++;
        AcceptFrame(tick);
    }

    private void AcceptFrame(int tick)
    {
        _resyncRequested = false;
        _receivedTick = tick;
        Connected = true;
        _wire.Send(Applied, w => w.Write(tick));
        FrameApplied?.Invoke();
    }

    private static bool NetworkFailure(Exception e) =>
        e is SocketException or IOException or InvalidDataException or FormatException;

    private void Disconnect(Exception e)
    {
        Error = e is SocketException ? "无法连接或连接已中断，请检查地址、端口和房主状态。" : e.Message;
        Dispose();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Connected = false;
        _listener?.Stop();
        _wire?.Dispose();
        _client?.Dispose();
    }
}
