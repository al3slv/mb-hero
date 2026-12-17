namespace MbHero.Core.Diagnostics;

/// <summary>Contadores de calidad de comunicación (thread-safe).</summary>
public sealed class CommStatistics
{
    private readonly object _lock = new();
    private long _requests, _ok, _exceptions, _timeouts, _protocolErrors, _connectionErrors;
    private double _minMs = double.MaxValue, _maxMs, _sumMs, _lastMs;
    private long _timed;

    public event Action? Changed;

    public void RecordSuccess(double ms) { lock (_lock) { _requests++; _ok++; AddTime(ms); } Changed?.Invoke(); }
    public void RecordException(double ms) { lock (_lock) { _requests++; _exceptions++; AddTime(ms); } Changed?.Invoke(); }
    public void RecordTimeout() { lock (_lock) { _requests++; _timeouts++; } Changed?.Invoke(); }
    public void RecordProtocolError() { lock (_lock) { _requests++; _protocolErrors++; } Changed?.Invoke(); }
    public void RecordConnectionError() { lock (_lock) { _requests++; _connectionErrors++; } Changed?.Invoke(); }

    private void AddTime(double ms)
    {
        _timed++; _sumMs += ms; _lastMs = ms;
        if (ms < _minMs) _minMs = ms;
        if (ms > _maxMs) _maxMs = ms;
    }

    public void Reset()
    {
        lock (_lock)
        {
            _requests = _ok = _exceptions = _timeouts = _protocolErrors = _connectionErrors = _timed = 0;
            _minMs = double.MaxValue; _maxMs = _sumMs = _lastMs = 0;
        }
        Changed?.Invoke();
    }

    public StatsSnapshot Snapshot()
    {
        lock (_lock)
        {
            return new StatsSnapshot(_requests, _ok, _exceptions, _timeouts, _protocolErrors, _connectionErrors,
                _timed > 0 ? _minMs : 0, _maxMs, _timed > 0 ? _sumMs / _timed : 0, _lastMs);
        }
    }
}

public readonly record struct StatsSnapshot(
    long Requests, long Ok, long Exceptions, long Timeouts, long ProtocolErrors, long ConnectionErrors,
    double MinMs, double MaxMs, double AvgMs, double LastMs)
{
    public double SuccessRate => Requests == 0 ? 0 : 100.0 * Ok / Requests;
}
