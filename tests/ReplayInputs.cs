using Godot;
using System;
using System.IO;

// A sparse log of inputs only. Equal ticks retain submission order, including rejected attempts.
// The normal LAN payload carries no player ID. The recording adds the trusted seat and tick.
internal sealed class ReplayInputs
{
    private readonly MemoryStream _bytes;
    private readonly BinaryReader _reader;
    private readonly BinaryWriter _writer;
    public int Count { get; private set; }
    public int Length => (int)_bytes.Length;

    public ReplayInputs(byte[] recording = null)
    {
        _bytes = recording == null ? new MemoryStream() : new MemoryStream(recording);
        _reader = new BinaryReader(_bytes);
        if (recording == null) _writer = new BinaryWriter(_bytes);
    }

    public void Save(string path) => File.WriteAllBytes(path, _bytes.ToArray());

    public void Record(string name, UnitWorld source, ReplayMatch match)
    {
        long cursor = _bytes.Position;
        CheckConsumed();
        void Submit(IWorldCommand command)
        {
            _writer.Write(source.Tick + 1);
            _writer.Write(checked((byte)command.PlayerId));
            LanCommands.Write(_writer, command);
            source.Submit(command);
        }
        void Edit(Vector2I cell, TerrainEdit edit)
        {
            // Seat 0 denotes the host's F3 terrain input, kept separate from the command queue.
            _writer.Write(source.Tick + 1);
            _writer.Write((byte)0);
            _writer.Write(cell.X);
            _writer.Write(cell.Y);
            _writer.Write((byte)edit);
            source.EnqueueEdit(cell, edit);
        }
        if (name == "match") match.Issue(source, Submit);
        else ReplayScenarios.Issue(name, source, Submit, Edit);
        _bytes.Position = cursor;
    }

    public void Apply(UnitWorld replica)
    {
        while (_bytes.Position < _bytes.Length)
        {
            int tick = _reader.ReadInt32();
            if (tick > replica.Tick + 1)
            {
                _bytes.Position -= sizeof(int);
                return;
            }
            if (tick <= replica.Tick) throw new InvalidDataException("Out-of-order replay tick");
            byte seat = _reader.ReadByte();
            if (seat == 0)
            {
                var cell = new Vector2I(_reader.ReadInt32(), _reader.ReadInt32());
                var edit = (TerrainEdit)_reader.ReadByte();
                if (!TestMap.Contains(cell) || !Enum.IsDefined(edit)) throw new InvalidDataException("Invalid terrain input");
                replica.EnqueueEdit(cell, edit);
            }
            else if (seat is 1 or 2) replica.Submit(LanCommands.ReadForPlayer(_reader, seat));
            else throw new InvalidDataException("Invalid replay seat");
            Count++;
        }
    }

    public void CheckConsumed()
    {
        if (_bytes.Position != _bytes.Length) throw new InvalidDataException("Unconsumed replay commands");
    }
}
