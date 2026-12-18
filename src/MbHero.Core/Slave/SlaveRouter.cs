namespace MbHero.Core.Slave;

/// <summary>
/// Reparte las peticiones entre varios esclavos simulados según el Unit ID / dirección.
/// Un esclavo con comodín responde a los IDs que no tengan un esclavo propio.
/// </summary>
public sealed class SlaveRouter
{
    private readonly object _lock = new();
    private Dictionary<byte, SlaveProcessor> _byId = new();
    private SlaveProcessor? _wildcard;
    private List<SlaveProcessor> _all = new();

    /// <summary>Reemplaza la tabla. ids vacío = comodín (responde a todos los IDs libres).</summary>
    public void Set(IEnumerable<(IReadOnlyCollection<byte> Ids, SlaveProcessor Processor)> slaves)
    {
        var map = new Dictionary<byte, SlaveProcessor>();
        SlaveProcessor? wild = null;
        var all = new List<SlaveProcessor>();
        foreach (var (ids, p) in slaves)
        {
            all.Add(p);
            if (ids.Count == 0) { wild ??= p; continue; }
            foreach (var id in ids)
                if (!map.TryAdd(id, p)) throw new InvalidOperationException($"El Unit ID {id} está asignado a más de un esclavo.");
        }
        lock (_lock) { _byId = map; _wildcard = wild; _all = all; }
    }

    public SlaveProcessor? Resolve(byte unitId)
    {
        lock (_lock) return _byId.TryGetValue(unitId, out var p) ? p : _wildcard;
    }

    public IReadOnlyList<SlaveProcessor> All { get { lock (_lock) return _all.ToList(); } }

    public string Describe()
    {
        lock (_lock)
        {
            var ids = string.Join(",", _byId.Keys.OrderBy(x => x));
            return _wildcard != null ? (ids.Length > 0 ? ids + " + resto" : "todos") : ids;
        }
    }
}
