using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

// All callbacks run on the main thread. Only the host advances the simulation.
public sealed partial class LanSession : IDisposable
{
    private const int Protocol = 0x5a440914;
    private const byte Hello = 1, Frame = 2, Command = 3, Result = 4, Applied = 5, Resync = 6, Roster = 7;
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
    public TestMap Map { get; } = new();
    public UnitWorld World { get; private set; }
    public event Action FrameApplied;
    public event Action<int, IWorldCommand, CommandResult> Confirmed;

    private LanSession(bool host, UnitRules rules = null, bool economy = false,
        HordeDifficulty difficulty = HordeDifficulty.Maximum)
    {
        IsHost = host;
        if (!host) return;
        World = new UnitWorld(Map, rules: rules);
        if (economy) World.StartEconomy(cooperative: true, difficulty: difficulty);
        else World.StartCooperativeDefense();
        Map.Changed += _changes.Add;
        World.Resolved += OnResult;
    }

    public static LanSession Host(int port, UnitRules rules = null, bool economy = false,
        HordeDifficulty difficulty = HordeDifficulty.Maximum)
    {
        var session = new LanSession(true, rules, economy, difficulty);
        session._listener = new TcpListener(IPAddress.Any, port);
        session._listener.Start(1);
        session.Port = ((IPEndPoint)session._listener.LocalEndpoint).Port;
        return session;
    }

    public static LanSession Join(string ip, int port)
    {
        if (!IPAddress.TryParse(ip, out var address) || address.AddressFamily != AddressFamily.InterNetwork)
            throw new ArgumentException("请输入房主的 IPv4 地址");
        var session = new LanSession(false) { Port = port, _client = new TcpClient() };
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

    private void Receive(BinaryReader reader)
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
                    w.Write(System.Text.Encoding.UTF8.GetBytes(World.Rules.ToJson()));
                });
                Connected = true;
                SendFrame(true);
                break;
            case Roster when !IsHost && World == null:
                if (reader.ReadInt32() != Protocol) throw new InvalidDataException("双方游戏版本不一致");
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
            case Result when !IsHost && Connected:
                int step = reader.ReadInt32();
                var result = (CommandResult)reader.ReadByte();
                var command = LanCommands.Read(reader);
                World.Report(command, result);
                Confirmed?.Invoke(step, command, result);
                break;
            default: throw new InvalidDataException("联机消息与当前状态不匹配");
        }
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
            World.Step();
            SendFrame(false);
            FrameApplied?.Invoke();
        }
        catch (Exception e) when (NetworkFailure(e)) { Disconnect(e); }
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
            }
        });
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
            if (!_resyncRequested) _wire.Send(Resync);
            _resyncRequested = true;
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
            World.Fog.ApplyExploration(history);
        }
        if (World.Tick != tick) throw new InvalidDataException("快照步号不一致");
        if (_resyncRequested && full) Corrections++;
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
