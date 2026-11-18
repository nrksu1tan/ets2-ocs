using System.Globalization;

namespace Ocs.Sii;

public sealed class EventQueueEditor
{
    readonly PayloadEditor _ed;
    readonly BsiiDocument _doc;
    readonly SiiUnit _queue;
    readonly Dictionary<string, long> _times = [];
    readonly HashSet<string> _removed = [];
    readonly List<(string Id, long Time)> _added = [];
    bool _committed;

    public EventQueueEditor(PayloadEditor ed)
    {
        _ed = ed;
        _doc = ed.Source;
        _queue = _doc.ById(_doc.OfType("economy").Single().Get("event_queue"))
            ?? throw new InvalidDataException("economy.event_queue missing");
    }

    public void SetTime(string eventId, long time)
    {
        var u = _doc.ById(eventId) ?? throw new KeyNotFoundException(eventId);
        if (u.GetLong("time") != time) _times[eventId] = time;
    }

    public void Remove(string eventId)
    {
        _ed.RemoveUnit(_doc.ById(eventId) ?? throw new KeyNotFoundException(eventId));
        _removed.Add(eventId);
        _times.Remove(eventId);
    }

    public string Add(long time, string unitLink, int param)
    {
        var template = _doc.OfType("economy_event").First();
        var id = _ed.InsertClone(template, new Dictionary<string, string>
        {
            ["time"] = time.ToString(CultureInfo.InvariantCulture),
            ["unit_link"] = unitLink,
            ["param"] = param.ToString(CultureInfo.InvariantCulture),
        });
        _added.Add((id, time));
        return id;
    }

    public void Commit()
    {
        if (_committed) throw new InvalidOperationException("already committed");
        _committed = true;
        foreach (var (id, t) in _times) _ed.SetInteger(_doc.ById(id)!, "time", t);

        // the game keeps the queue sorted by time
        var ids = _queue.GetArray("data");
        var entries = ids
            .Where(id => !_removed.Contains(id))
            .Select(id => (id, t: _times.TryGetValue(id, out var nt) ? nt : _doc.ById(id)!.GetLong("time")))
            .Concat(_added.Select(a => (id: a.Id, t: a.Time)))
            .Select((x, i) => (x.id, x.t, i))
            .OrderBy(x => x.t).ThenBy(x => x.i)
            .Select(x => x.id)
            .ToList();
        if (!entries.SequenceEqual(ids)) _ed.SetIdArray(_queue, "data", entries);
    }
}
