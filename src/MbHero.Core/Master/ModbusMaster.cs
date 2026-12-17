using System.Diagnostics;
using MbHero.Core.Diagnostics;
using MbHero.Core.Protocol;
using MbHero.Core.Transport;

namespace MbHero.Core.Master;

/// <summary>Maestro (cliente) Modbus independiente del transporte.</summary>
public sealed class ModbusMaster
{
    public ModbusMaster(IModbusTransport transport, CommStatistics? stats = null)
    {
        Transport = transport;
        Statistics = stats ?? new CommStatistics();
    }

    public IModbusTransport Transport { get; }
    public CommStatistics Statistics { get; }
    /// <summary>Reintentos adicionales ante timeout (no ante excepciones Modbus).</summary>
    public int Retries { get; set; }

    /// <summary>Intervalo mínimo entre peticiones (ms), compartido por todas las lecturas: evita saturar el equipo.</summary>
    public int MinRequestIntervalMs { get; set; }
    private readonly SemaphoreSlim _throttle = new(1, 1);
    private readonly Stopwatch _sinceLast = Stopwatch.StartNew();

    public async Task<bool[]> ReadCoilsAsync(byte unit, ushort start, ushort qty, CancellationToken ct = default)
    {
        var req = PduBuilder.ReadRequest(FunctionCode.ReadCoils, start, qty);
        return PduParser.ParseBits(req, await ExecuteAsync(unit, req, ct));
    }

    public async Task<bool[]> ReadDiscreteInputsAsync(byte unit, ushort start, ushort qty, CancellationToken ct = default)
    {
        var req = PduBuilder.ReadRequest(FunctionCode.ReadDiscreteInputs, start, qty);
        return PduParser.ParseBits(req, await ExecuteAsync(unit, req, ct));
    }

    public async Task<ushort[]> ReadHoldingRegistersAsync(byte unit, ushort start, ushort qty, CancellationToken ct = default)
    {
        var req = PduBuilder.ReadRequest(FunctionCode.ReadHoldingRegisters, start, qty);
        return PduParser.ParseRegisters(req, await ExecuteAsync(unit, req, ct));
    }

    public async Task<ushort[]> ReadInputRegistersAsync(byte unit, ushort start, ushort qty, CancellationToken ct = default)
    {
        var req = PduBuilder.ReadRequest(FunctionCode.ReadInputRegisters, start, qty);
        return PduParser.ParseRegisters(req, await ExecuteAsync(unit, req, ct));
    }

    public async Task WriteSingleCoilAsync(byte unit, ushort address, bool value, CancellationToken ct = default)
    {
        var req = PduBuilder.WriteSingleCoil(address, value);
        PduParser.ValidateWriteEcho(req, await ExecuteAsync(unit, req, ct));
    }

    public async Task WriteSingleRegisterAsync(byte unit, ushort address, ushort value, CancellationToken ct = default)
    {
        var req = PduBuilder.WriteSingleRegister(address, value);
        PduParser.ValidateWriteEcho(req, await ExecuteAsync(unit, req, ct));
    }

    public async Task WriteMultipleCoilsAsync(byte unit, ushort start, IReadOnlyList<bool> values, CancellationToken ct = default)
    {
        var req = PduBuilder.WriteMultipleCoils(start, values);
        PduParser.ValidateWriteEcho(req, await ExecuteAsync(unit, req, ct));
    }

    public async Task WriteMultipleRegistersAsync(byte unit, ushort start, IReadOnlyList<ushort> values, CancellationToken ct = default)
    {
        var req = PduBuilder.WriteMultipleRegisters(start, values);
        PduParser.ValidateWriteEcho(req, await ExecuteAsync(unit, req, ct));
    }

    /// <summary>Envía una PDU arbitraria (modo experto) y devuelve la respuesta cruda.</summary>
    public Task<ModbusPdu> SendRawAsync(byte unit, ModbusPdu req, CancellationToken ct = default) => ExecuteAsync(unit, req, ct);

    private async Task<ModbusPdu> ExecuteAsync(byte unit, ModbusPdu req, CancellationToken ct)
    {
        if (MinRequestIntervalMs <= 0) return await ExecuteCoreAsync(unit, req, ct);
        await _throttle.WaitAsync(ct);
        try
        {
            var wait = MinRequestIntervalMs - _sinceLast.ElapsedMilliseconds;
            if (wait > 0) await Task.Delay((int)wait, ct);
            return await ExecuteCoreAsync(unit, req, ct);
        }
        finally
        {
            _sinceLast.Restart();
            _throttle.Release();
        }
    }

    private async Task<ModbusPdu> ExecuteCoreAsync(byte unit, ModbusPdu req, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var resp = await Transport.SendAsync(unit, req, ct)
                           ?? throw new ModbusProtocolException("Sin respuesta (broadcast).");
                var ms = sw.Elapsed.TotalMilliseconds;
                if (resp.IsException) Statistics.RecordException(ms);
                else if (resp.FunctionCode != req.FunctionCode) Statistics.RecordProtocolError();
                else Statistics.RecordSuccess(ms);
                return resp;
            }
            catch (ModbusTimeoutException)
            {
                Statistics.RecordTimeout();
                if (attempt >= Retries) throw;
            }
            catch (ModbusProtocolException)
            {
                Statistics.RecordProtocolError();
                throw;
            }
            catch (ModbusException)
            {
                Statistics.RecordConnectionError();
                throw;
            }
        }
    }
}
