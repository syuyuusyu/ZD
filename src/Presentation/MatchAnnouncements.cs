using System.Collections.Generic;

internal enum Announcement { Construction, Upgrade, UnderAttack }

// Compare committed states by ID. A LAN frame may replace every Building object.
internal sealed class MatchAnnouncements
{
    private const ulong GroupMs = 3000, AttackCooldownMs = 10000;
    private readonly Dictionary<int, (BuildingKind Kind, bool Observer)> _completed = new();
    private int _playerId, _research, _lastTick;
    private ulong _nextConstruction, _nextUpgrade, _nextAttack;
    private bool _construction, _upgrade, _attack;

    internal void Bind(UnitWorld world, int playerId)
    {
        _playerId = playerId;
        _lastTick = world.Tick;
        _completed.Clear();
        ObserveBuildings(world, 0);
        Clear();
    }

    internal void Clear()
    {
        _construction = _upgrade = _attack = false;
        _nextConstruction = _nextUpgrade = _nextAttack = 0;
    }

    internal void Capture(UnitWorld world, UnitView view, ulong nowMs)
    {
        if (_playerId == 0 || world.Tick == _lastTick) return;
        _lastTick = world.Tick;
        ObserveBuildings(world, nowMs);
        if (nowMs < _nextAttack || _attack) return;
        for (int i = 0; i < world.Events.Count; i++)
        {
            var e = world.Events[i];
            if (e.Kind != CombatEventKind.Damage) continue;
            // Lethal hits have already removed the victim from the world.
            if (world.Units.TryGetValue(e.TargetId, out var target)
                ? !target.CanControl(_playerId) : view?.KnownOwner(e.TargetId) != _playerId) continue;
            _attack = true;
            _nextAttack = nowMs + AttackCooldownMs;
            break;
        }
    }

    private void ObserveBuildings(UnitWorld world, ulong nowMs)
    {
        int research = world.ResearchMask(_playerId);
        bool upgraded = (research & ~_research) != 0, built = false;
        _research = research;
        int count = 0;
        foreach (var site in world.BuildingValues)
        {
            if (site.OwnerId != _playerId || !site.Complete) continue;
            count++;
            var state = (site.Definition.Kind, site.HasObserver);
            if (!_completed.TryGetValue(site.Id, out var previous)) built = true;
            else if (previous != state) upgraded = true;
            else continue;
            _completed[site.Id] = state;
        }
        if (_completed.Count > count)
            foreach (int id in _completed.Keys)
                if (!world.Buildings.ContainsKey(id)) _completed.Remove(id);

        // Extend a burst on every completion, even when its first report has finished.
        if (built)
        {
            _construction |= nowMs >= _nextConstruction;
            _nextConstruction = nowMs + GroupMs;
        }
        if (upgraded)
        {
            _upgrade |= nowMs >= _nextUpgrade;
            _nextUpgrade = nowMs + GroupMs;
        }
    }

    internal Announcement? Take()
    {
        if (_attack) { _attack = false; return Announcement.UnderAttack; }
        if (_upgrade) { _upgrade = false; return Announcement.Upgrade; }
        if (_construction) { _construction = false; return Announcement.Construction; }
        return null;
    }
}
