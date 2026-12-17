using MbHero.Core.Protocol;

namespace MbHero.Core.Slave;

/// <summary>
/// Lógica del esclavo independiente del transporte: recibe una PDU de petición y genera la respuesta.
/// Se reutiliza en TCP y luego en RTU.
/// </summary>
public sealed class SlaveProcessor
{
    public SlaveProcessor(DataStore store) => Store = store;

    public DataStore Store { get; }

    /// <summary>Si se define, direcciones fuera de [0, AddressLimit) responden excepción 02 (útil para probar maestros).</summary>
    public int AddressLimit { get; set; } = DataStore.Size;

    /// <summary>Retardo artificial de respuesta en ms (para simular equipos lentos y probar timeouts).</summary>
    public int ResponseDelayMs { get; set; }

    /// <summary>Direcciones válidas por área (simula mapas con baches). Sin entrada = todo válido.</summary>
    public AddressMap ValidMap { get; } = new();

    /// <summary>Si es true, ante dirección inválida no responde (como algunos equipos): el maestro verá timeout.</summary>
    public bool SilentOnInvalidAddress { get; set; }

    private DataArea _currentArea;
    private readonly object _procLock = new();

    public ModbusPdu? Process(ModbusPdu req)
    {
        ModbusPdu resp;
        lock (_procLock) resp = ProcessCore(req);
        if (SilentOnInvalidAddress && resp.IsException && resp.ExceptionCode == (byte)ExceptionCode.IllegalDataAddress) return null;
        return resp;
    }

    private ModbusPdu ProcessCore(ModbusPdu req)
    {
        var fc = req.RawFunctionCode;
        var d = req.Data;
        _currentArea = fc is 0x05 or 0x0F ? DataArea.Coils : DataArea.HoldingRegisters;
        try
        {
            switch ((FunctionCode)fc)
            {
                case FunctionCode.ReadCoils:
                case FunctionCode.ReadDiscreteInputs:
                {
                    if (d.Length != 4) return Ex(fc, ExceptionCode.IllegalDataValue);
                    int start = U16(d, 0), qty = U16(d, 2);
                    if (qty < 1 || qty > PduBuilder.MaxReadBits) return Ex(fc, ExceptionCode.IllegalDataValue);
                    var area = fc == 0x01 ? DataArea.Coils : DataArea.DiscreteInputs;
                    _currentArea = area;
                    if (!InRange(start, qty)) return Ex(fc, ExceptionCode.IllegalDataAddress);
                    var packed = PduBuilder.PackBits(Store.ReadBits(area, start, qty));
                    var r = new byte[2 + packed.Length];
                    r[0] = fc; r[1] = (byte)packed.Length; packed.CopyTo(r, 2);
                    return new ModbusPdu(r);
                }
                case FunctionCode.ReadHoldingRegisters:
                case FunctionCode.ReadInputRegisters:
                {
                    if (d.Length != 4) return Ex(fc, ExceptionCode.IllegalDataValue);
                    int start = U16(d, 0), qty = U16(d, 2);
                    if (qty < 1 || qty > PduBuilder.MaxReadRegisters) return Ex(fc, ExceptionCode.IllegalDataValue);
                    var area = fc == 0x03 ? DataArea.HoldingRegisters : DataArea.InputRegisters;
                    _currentArea = area;
                    if (!InRange(start, qty)) return Ex(fc, ExceptionCode.IllegalDataAddress);
                    return new ModbusPdu(RegisterResponse(fc, Store.ReadRegisters(area, start, qty)));
                }
                case FunctionCode.WriteSingleCoil:
                {
                    if (d.Length != 4) return Ex(fc, ExceptionCode.IllegalDataValue);
                    int addr = U16(d, 0), val = U16(d, 2);
                    if (val != 0xFF00 && val != 0x0000) return Ex(fc, ExceptionCode.IllegalDataValue);
                    if (!InRange(addr, 1)) return Ex(fc, ExceptionCode.IllegalDataAddress);
                    Store.WriteBits(DataArea.Coils, addr, new[] { val == 0xFF00 });
                    return new ModbusPdu(req.Bytes.ToArray());
                }
                case FunctionCode.WriteSingleRegister:
                {
                    if (d.Length != 4) return Ex(fc, ExceptionCode.IllegalDataValue);
                    int addr = U16(d, 0);
                    if (!InRange(addr, 1)) return Ex(fc, ExceptionCode.IllegalDataAddress);
                    Store.WriteRegisters(DataArea.HoldingRegisters, addr, new[] { (ushort)U16(d, 2) });
                    return new ModbusPdu(req.Bytes.ToArray());
                }
                case FunctionCode.WriteMultipleCoils:
                {
                    if (d.Length < 6) return Ex(fc, ExceptionCode.IllegalDataValue);
                    int start = U16(d, 0), qty = U16(d, 2), bc = d[4];
                    if (qty < 1 || qty > PduBuilder.MaxWriteBits || bc != (qty + 7) / 8 || d.Length != 5 + bc)
                        return Ex(fc, ExceptionCode.IllegalDataValue);
                    if (!InRange(start, qty)) return Ex(fc, ExceptionCode.IllegalDataAddress);
                    Store.WriteBits(DataArea.Coils, start, PduBuilder.UnpackBits(d[5..], qty));
                    return new ModbusPdu(req.Bytes.AsSpan(0, 5).ToArray());
                }
                case FunctionCode.WriteMultipleRegisters:
                {
                    if (d.Length < 7) return Ex(fc, ExceptionCode.IllegalDataValue);
                    int start = U16(d, 0), qty = U16(d, 2), bc = d[4];
                    if (qty < 1 || qty > PduBuilder.MaxWriteRegisters || bc != qty * 2 || d.Length != 5 + bc)
                        return Ex(fc, ExceptionCode.IllegalDataValue);
                    if (!InRange(start, qty)) return Ex(fc, ExceptionCode.IllegalDataAddress);
                    var vals = new ushort[qty];
                    for (int i = 0; i < qty; i++) vals[i] = (ushort)U16(d, 5 + i * 2);
                    Store.WriteRegisters(DataArea.HoldingRegisters, start, vals);
                    return new ModbusPdu(req.Bytes.AsSpan(0, 5).ToArray());
                }
                case FunctionCode.MaskWriteRegister:
                {
                    if (d.Length != 6) return Ex(fc, ExceptionCode.IllegalDataValue);
                    int addr = U16(d, 0);
                    if (!InRange(addr, 1)) return Ex(fc, ExceptionCode.IllegalDataAddress);
                    Store.MaskWrite(addr, (ushort)U16(d, 2), (ushort)U16(d, 4));
                    return new ModbusPdu(req.Bytes.ToArray());
                }
                case FunctionCode.ReadWriteMultipleRegisters:
                {
                    if (d.Length < 11) return Ex(fc, ExceptionCode.IllegalDataValue);
                    int rStart = U16(d, 0), rQty = U16(d, 2), wStart = U16(d, 4), wQty = U16(d, 6), bc = d[8];
                    if (rQty < 1 || rQty > 125 || wQty < 1 || wQty > 121 || bc != wQty * 2 || d.Length != 9 + bc)
                        return Ex(fc, ExceptionCode.IllegalDataValue);
                    if (!InRange(rStart, rQty) || !InRange(wStart, wQty)) return Ex(fc, ExceptionCode.IllegalDataAddress);
                    var vals = new ushort[wQty];
                    for (int i = 0; i < wQty; i++) vals[i] = (ushort)U16(d, 9 + i * 2);
                    Store.WriteRegisters(DataArea.HoldingRegisters, wStart, vals);
                    return new ModbusPdu(RegisterResponse(fc, Store.ReadRegisters(DataArea.HoldingRegisters, rStart, rQty)));
                }
                default:
                    return Ex(fc, ExceptionCode.IllegalFunction);
            }
        }
        catch (Exception)
        {
            return Ex(fc, ExceptionCode.ServerDeviceFailure);
        }
    }

    private bool InRange(int start, int qty) => start >= 0 && start + qty <= AddressLimit && ValidMap.IsValid(_currentArea, start, qty);
    private static int U16(ReadOnlySpan<byte> d, int o) => d[o] << 8 | d[o + 1];
    private static ModbusPdu Ex(byte fc, ExceptionCode code) => ModbusPdu.Exception((byte)(fc & 0x7F), code);

    private static byte[] RegisterResponse(byte fc, ushort[] regs)
    {
        var r = new byte[2 + regs.Length * 2];
        r[0] = fc; r[1] = (byte)(regs.Length * 2);
        for (int i = 0; i < regs.Length; i++) { r[2 + i * 2] = (byte)(regs[i] >> 8); r[3 + i * 2] = (byte)regs[i]; }
        return r;
    }
}
