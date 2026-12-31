using Godot;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net.Sockets;

// A stream may split or coalesce packets. Keep partial reads and writes between
// frames, and disconnect instead of growing an unbounded backlog on a slow link.
internal sealed class LanWire : IDisposable
{
    private const int MaxFrame = 4 * 1024 * 1024;
    private const byte Packed = 0x80;
    private readonly Socket _socket;
    private readonly MemoryStream _packet = new();
    private readonly Queue<byte[]> _outgoing = new();
    private int _queued, _sent, _received;
    private byte[] _buffer = new byte[65536];
    private byte[] _scratch = Array.Empty<byte>();
    public long BytesSent { get; private set; }
    public long BytesReceived { get; private set; }

    public LanWire(Socket socket)
    {
        _socket = socket;
        socket.NoDelay = true;
        socket.Blocking = false;
    }

    public void Send(byte type, Action<BinaryWriter> body = null, bool compress = false)
    {
        _packet.SetLength(0);
        using var writer = new BinaryWriter(_packet, System.Text.Encoding.UTF8, true);
        writer.Write(0);
        writer.Write(type);
        body?.Invoke(writer);
        int length = (int)_packet.Length;
        // Large random maps have tens of thousands of idle units. Keep the wire queue
        // bounded while reusing the compression buffer between authoritative frames.
        if (compress)
        {
            int raw = length - 4;
            if (raw > 2 * MaxFrame) throw new IOException("地图快照过大");
            int capacity = BrotliEncoder.GetMaxCompressedLength(raw);
            if (_scratch.Length < capacity) Array.Resize(ref _scratch, capacity);
            if (!BrotliEncoder.TryCompress(_packet.GetBuffer().AsSpan(4, raw), _scratch, out int size, 1, 20))
                throw new IOException("地图快照压缩失败");
            _packet.SetLength(4);
            writer.Write(Packed);
            writer.Write(raw);
            writer.Write(_scratch, 0, size);
            length = (int)_packet.Length;
        }
        if (length > MaxFrame || _queued + length > 2 * MaxFrame)
            throw new IOException("同步数据积压，请检查网络");
        BinaryPrimitives.WriteInt32LittleEndian(_packet.GetBuffer(), length);
        _outgoing.Enqueue(_packet.ToArray());
        _queued += length;
        Flush();
    }

    private void Flush()
    {
        while (_outgoing.TryPeek(out var bytes))
        {
            int n = _socket.Send(bytes, _sent, bytes.Length - _sent, SocketFlags.None, out var error);
            if (error == SocketError.WouldBlock) return;
            if (error != SocketError.Success || n == 0) throw new IOException("对方已断开连接");
            BytesSent += n;
            _queued -= n;
            _sent += n;
            if (_sent != bytes.Length) return;
            _outgoing.Dequeue();
            _sent = 0;
        }
    }

    public void Pump(Func<BinaryReader, bool> receive, int limit)
    {
        Flush();
        for (int i = 0; i < 256; i++)
        {
            if (!_socket.Poll(0, SelectMode.SelectRead)) return;
            int end = _received < 4 ? 4 : BinaryPrimitives.ReadInt32LittleEndian(_buffer);
            if (_received >= 4 && (end < 5 || end > Math.Min(MaxFrame, limit)))
                throw new InvalidDataException("消息长度无效");
            if (_buffer.Length < end) Array.Resize(ref _buffer, end);
            int n = _socket.Receive(_buffer, _received, end - _received, SocketFlags.None);
            if (n == 0) throw new IOException("对方已离开房间或断开连接");
            BytesReceived += n;
            _received += n;
            if (_received < 5 || _received < end) continue;
            _received = 0;
            using var reader = OpenPacket(end, limit);
            bool yieldAfterPacket = receive(reader);
            if (reader.BaseStream.Position != reader.BaseStream.Length) throw new InvalidDataException("消息尾部无效");
            if (yieldAfterPacket) return;
        }
    }

    private BinaryReader OpenPacket(int end, int limit)
    {
        if (_buffer[4] != Packed) return new BinaryReader(new MemoryStream(_buffer, 4, end - 4, false));
        // Clients only send small uncompressed commands, never packed snapshots.
        if (limit != int.MaxValue || end <= 9) throw new InvalidDataException("压缩消息无效");
        int raw = BinaryPrimitives.ReadInt32LittleEndian(_buffer.AsSpan(5));
        if (raw is < 1 or > 2 * MaxFrame) throw new InvalidDataException("地图快照长度无效");
        if (_scratch.Length < raw) Array.Resize(ref _scratch, raw);
        if (!BrotliDecoder.TryDecompress(_buffer.AsSpan(9, end - 9), _scratch.AsSpan(0, raw), out int size) || size != raw)
            throw new InvalidDataException("地图快照解压失败");
        return new BinaryReader(new MemoryStream(_scratch, 0, raw, false));
    }

    public void Dispose()
    {
        _socket.Dispose();
        _packet.Dispose();
    }
}

internal static class LanCommands
{
    private enum Kind : byte { Move, Stop, Hold, Build, Ready, Production, Garrison, Rally }

    // Player identity is never serialized. The host binds this connection to player 2.
    public static void Write(BinaryWriter writer, IWorldCommand command)
    {
        void Ids(int[] ids)
        {
            if (ids.Length > 100) throw new InvalidDataException("选中单位数量无效");
            writer.Write((byte)ids.Length);
            foreach (int id in ids) writer.Write(id);
        }
        writer.Write(command.Sequence);
        switch (command)
        {
            case MoveCommand move:
                writer.Write((byte)Kind.Move);
                Ids(move.UnitIds);
                writer.Write(move.Target.X);
                writer.Write(move.Target.Y);
                writer.Write(move.Append);
                writer.Write((byte)move.Kind);
                if (move.Kind == UnitOrderKind.AttackUnit) writer.Write(move.TargetUnitId);
                break;
            case StopCommand stop:
                writer.Write((byte)Kind.Stop);
                Ids(stop.UnitIds);
                break;
            case HoldCommand hold:
                writer.Write((byte)Kind.Hold);
                Ids(hold.UnitIds);
                break;
            case GarrisonCommand garrison:
                writer.Write((byte)Kind.Garrison);
                Ids(garrison.UnitIds);
                writer.Write(garrison.BuildingId);
                break;
            case BuildCommand build:
                writer.Write((byte)Kind.Build);
                writer.Write((byte)build.Action);
                writer.Write((byte)build.Kind);
                writer.Write(build.Origin.X);
                writer.Write(build.Origin.Y);
                writer.Write(build.BuildingId);
                if (build.Kind is BuildingKind.WoodGate or BuildingKind.StoneGate) writer.Write((byte)build.Direction);
                break;
            case ReadyCommand ready:
                writer.Write((byte)Kind.Ready);
                writer.Write(ready.Wave);
                break;
            case ProductionCommand job:
                writer.Write((byte)Kind.Production);
                writer.Write(job.BuildingId);
                writer.Write((byte)job.Action);
                writer.Write((byte)job.Product);
                break;
            case RallyCommand rally:
                writer.Write((byte)Kind.Rally);
                writer.Write(rally.BuildingId);
                writer.Write(rally.Target.HasValue);
                if (rally.Target is Vector2 point)
                {
                    writer.Write(point.X);
                    writer.Write(point.Y);
                }
                break;
            default: throw new InvalidDataException("未知指令");
        }
    }

    public static IWorldCommand Read(BinaryReader reader) => ReadForPlayer(reader, 2);

    // Replays supply the player recorded by the authority. LAN packets never select an identity.
    internal static IWorldCommand ReadForPlayer(BinaryReader reader, int playerId)
    {
        int[] Ids()
        {
            int count = reader.ReadByte();
            if (count > 100) throw new InvalidDataException("选中单位数量无效");
            var ids = new int[count];
            for (int i = 0; i < count; i++) ids[i] = reader.ReadInt32();
            return ids;
        }
        int seq = reader.ReadInt32();
        MoveCommand ReadMove()
        {
            var ids = Ids();
            var target = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            bool append = reader.ReadBoolean();
            var kind = (UnitOrderKind)reader.ReadByte();
            int targetUnitId = kind == UnitOrderKind.AttackUnit ? reader.ReadInt32() : 0;
            return new MoveCommand(playerId, seq, ids, target, append, kind, targetUnitId);
        }
        BuildCommand ReadBuild()
        {
            var action = (BuildAction)reader.ReadByte();
            var kind = (BuildingKind)reader.ReadByte();
            var origin = new Vector2I(reader.ReadInt32(), reader.ReadInt32());
            int id = reader.ReadInt32();
            var direction = kind is BuildingKind.WoodGate or BuildingKind.StoneGate
                ? (GateDirection)reader.ReadByte() : default;
            if (direction > GateDirection.DiagonalUp) throw new InvalidDataException("门方向无效");
            return new BuildCommand(playerId, seq, action, kind, origin, id, direction);
        }
        return (Kind)reader.ReadByte() switch
        {
            Kind.Move => ReadMove(),
            Kind.Stop => new StopCommand(playerId, seq, Ids()),
            Kind.Hold => new HoldCommand(playerId, seq, Ids()),
            Kind.Garrison => new GarrisonCommand(playerId, seq, Ids(), reader.ReadInt32()),
            Kind.Build => ReadBuild(),
            Kind.Ready => new ReadyCommand(playerId, seq, reader.ReadInt32()),
            Kind.Production => new ProductionCommand(playerId, seq, reader.ReadInt32(),
                (ProductionAction)reader.ReadByte(), (Product)reader.ReadByte()),
            Kind.Rally => new RallyCommand(playerId, seq, reader.ReadInt32(),
                reader.ReadBoolean() ? new Vector2(reader.ReadSingle(), reader.ReadSingle()) : null),
            _ => throw new InvalidDataException("未知指令")
        };
    }
}
