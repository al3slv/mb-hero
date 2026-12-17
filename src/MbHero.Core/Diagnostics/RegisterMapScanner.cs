using System.Diagnostics;
using MbHero.Core.Master;
using MbHero.Core.Protocol;
using MbHero.Core.Slave;

namespace MbHero.Core.Diagnostics;

public enum MapStatus { Valid, IllegalAddress, OtherException, NoResponse, Error }

/// <summary>Rango contiguo de direcciones con el mismo resultado.</summary>
public sealed record MapRange(DataArea Area, int Start, int End, MapStatus Status, string Detail)
{
    public int Count => End - Start + 1;
}

public sealed record ScanProgress(DataArea Area, int Done, int Total, int Requests, int CurrentStart, int CurrentCount);

public sealed class MapScanOptions
{
    public int Start { get; set; }
    public int End { get; set; } = 9999;
    /// <summary>Tamaño de bloque inicial (máx. 125 registros / 2000 bits).</summary>
    public int BlockSize { get; set; } = 100;
    /// <summary>Resolución mínima: un bloque fallido de este tamaño o menor no se subdivide más (1 = exacto).</summary>
    public int Resolution { get; set; } = 1;
    /// <summary>Pausa entre peticiones para no saturar el equipo.</summary>
    public int DelayMs { get; set; } = 20;
    /// <summary>Por debajo de este tamaño, un bloque fallido se lee de a una dirección en vez de dividir a la mitad.</summary>
    public int LinearThreshold { get; set; } = 16;
    /// <summary>También subdividir ante excepción 03/04 (hay equipos que la usan para direcciones inexistentes).</summary>
    public bool SplitOnOtherExceptions { get; set; } = true;
    /// <summary>Subdividir ante timeout (equipos que no responden a direcciones inválidas).</summary>
    public bool SplitOnTimeout { get; set; } = true;
    /// <summary>Abortar tras N timeouts consecutivos (0 = nunca). Evita escanear horas un equipo desconectado.</summary>
    public int MaxConsecutiveTimeouts { get; set; } = 30;
}

/// <summary>
/// Descubre qué direcciones de un esclavo responden: lee por bloques y, si el equipo
/// responde con excepción (o no responde), subdivide el bloque hasta aislar los baches.
/// </summary>
public sealed class RegisterMapScanner
{
    private readonly ModbusMaster _master;
    private readonly byte _unit;
    private readonly MapScanOptions _o;
    private int _requests, _done, _total, _consecutiveTimeouts;
    private DataArea _area;
    private IProgress<ScanProgress>? _progress;
    private readonly List<MapRange> _ranges = new();

    public RegisterMapScanner(ModbusMaster master, byte unitId, MapScanOptions options)
    {
        _master = master; _unit = unitId; _o = options;
    }

    /// <summary>Valores leídos en direcciones válidas (registros) por área.</summary>
    public Dictionary<DataArea, SortedDictionary<int, ushort>> Values { get; } = new();

    public int Requests => _requests;

    public async Task<IReadOnlyList<MapRange>> ScanAsync(DataArea area, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        _area = area; _progress = progress; _ranges.Clear(); _done = 0; _consecutiveTimeouts = 0;
        Values[area] = new SortedDictionary<int, ushort>();
        int start = Math.Clamp(_o.Start, 0, 65535), end = Math.Clamp(_o.End, start, 65535);
        _total = end - start + 1;
        int max = IsBit(area) ? PduBuilder.MaxReadBits : PduBuilder.MaxReadRegisters;
        int block = Math.Clamp(_o.BlockSize, 1, max);

        for (int s = start; s <= end; s += block)
        {
            int n = Math.Min(block, end - s + 1);
            await ProbeAsync(s, n, ct);
        }
        return Merge(_ranges);
    }

    private async Task ProbeAsync(int start, int count, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var (status, detail) = await ReadAsync(start, count, ct);

        bool split = count > Math.Max(1, _o.Resolution) && status switch
        {
            MapStatus.IllegalAddress => true,
            MapStatus.OtherException => _o.SplitOnOtherExceptions,
            MapStatus.NoResponse => _o.SplitOnTimeout,
            _ => false,
        };

        if (!split)
        {
            _ranges.Add(new MapRange(_area, start, start + count - 1, status, detail));
            _done += count;
            Report(start, count);
            return;
        }

        if (count <= _o.LinearThreshold)
        {
            int step = Math.Max(1, _o.Resolution);
            for (int a = start; a < start + count; a += step)
                await ProbeAsync(a, Math.Min(step, start + count - a), ct);
        }
        else
        {
            int half = count / 2;
            await ProbeAsync(start, half, ct);
            await ProbeAsync(start + half, count - half, ct);
        }
    }

    private async Task<(MapStatus, string)> ReadAsync(int start, int count, CancellationToken ct)
    {
        if (_requests > 0 && _o.DelayMs > 0) await Task.Delay(_o.DelayMs, ct);
        _requests++;
        Report(start, count);
        try
        {
            if (!_master.Transport.IsConnected) await _master.Transport.ConnectAsync(ct);
            switch (_area)
            {
                case DataArea.Coils:
                    Store(start, (await _master.ReadCoilsAsync(_unit, (ushort)start, (ushort)count, ct)).Select(b => (ushort)(b ? 1 : 0)));
                    break;
                case DataArea.DiscreteInputs:
                    Store(start, (await _master.ReadDiscreteInputsAsync(_unit, (ushort)start, (ushort)count, ct)).Select(b => (ushort)(b ? 1 : 0)));
                    break;
                case DataArea.HoldingRegisters:
                    Store(start, await _master.ReadHoldingRegistersAsync(_unit, (ushort)start, (ushort)count, ct));
                    break;
                default:
                    Store(start, await _master.ReadInputRegistersAsync(_unit, (ushort)start, (ushort)count, ct));
                    break;
            }
            _consecutiveTimeouts = 0;
            return (MapStatus.Valid, "Responde");
        }
        catch (ModbusSlaveException ex)
        {
            _consecutiveTimeouts = 0;
            return ex.Code == (byte)ExceptionCode.IllegalDataAddress
                ? (MapStatus.IllegalAddress, "Excepción 02: no existe")
                : (MapStatus.OtherException, ExceptionCodeInfo.Describe(ex.Code));
        }
        catch (ModbusTimeoutException)
        {
            if (_o.MaxConsecutiveTimeouts > 0 && ++_consecutiveTimeouts >= _o.MaxConsecutiveTimeouts)
                throw new ModbusException($"Escaneo detenido: {_consecutiveTimeouts} timeouts seguidos. ¿El equipo dejó de responder? Revise conexión/Unit ID o aumente el límite.");
            return (MapStatus.NoResponse, "Sin respuesta (timeout)");
        }
        catch (ModbusProtocolException ex)
        {
            return (MapStatus.Error, ex.Message);
        }
    }

    private void Store(int start, IEnumerable<ushort> values)
    {
        var dict = Values[_area];
        int i = start;
        foreach (var v in values) dict[i++] = v;
    }

    private void Report(int start, int count) =>
        _progress?.Report(new ScanProgress(_area, _done, _total, _requests, start, count));

    private static bool IsBit(DataArea a) => a is DataArea.Coils or DataArea.DiscreteInputs;

    /// <summary>Une rangos contiguos con el mismo estado.</summary>
    public static List<MapRange> Merge(IEnumerable<MapRange> ranges)
    {
        var result = new List<MapRange>();
        foreach (var r in ranges.OrderBy(r => r.Start))
        {
            if (result.Count > 0)
            {
                var last = result[^1];
                if (last.End + 1 == r.Start && last.Status == r.Status && last.Detail == r.Detail)
                {
                    result[^1] = last with { End = r.End };
                    continue;
                }
            }
            result.Add(r);
        }
        return result;
    }
}
