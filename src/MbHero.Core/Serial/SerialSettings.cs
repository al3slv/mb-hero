using System.IO.Ports;

namespace MbHero.Core.Serial;

/// <summary>Control de dirección para conversores RS-485 sin conmutación automática.</summary>
public enum RtsMode
{
    /// <summary>El conversor conmuta solo (ADDC). Recomendado.</summary>
    None,
    /// <summary>RTS en alto mientras se transmite.</summary>
    HighOnTransmit,
    /// <summary>RTS en bajo mientras se transmite (lógica invertida).</summary>
    LowOnTransmit,
}

/// <summary>Eco local: muchos conversores half-duplex devuelven lo que se transmite.</summary>
public enum EchoMode { Off, On, Auto }

public sealed class SerialSettings
{
    public string PortName { get; set; } = "COM1";
    public int BaudRate { get; set; } = 9600;
    public int DataBits { get; set; } = 8;
    public Parity Parity { get; set; } = Parity.None;
    public StopBits StopBits { get; set; } = StopBits.One;
    public RtsMode Rts { get; set; } = RtsMode.None;
    public bool DtrEnable { get; set; } = true;
    public EchoMode Echo { get; set; } = EchoMode.Auto;

    /// <summary>Bits por carácter: inicio + datos + paridad + parada.</summary>
    public int BitsPerChar => 1 + DataBits + (Parity == Parity.None ? 0 : 1) + (StopBits switch { StopBits.Two => 2, StopBits.OnePointFive => 2, _ => 1 });

    public double CharTimeMs => 1000.0 * BitsPerChar / BaudRate;

    /// <summary>Silencio inter-trama 3.5T. La norma fija 1.75 ms por encima de 19200 baudios.</summary>
    public double InterFrameMs => BaudRate > 19200 ? 1.75 : 3.5 * CharTimeMs;

    public string Describe() =>
        $"{PortName} {BaudRate} {DataBits}{Parity.ToString()[0]}{(StopBits == StopBits.Two ? 2 : 1)}";

    public SerialSettings Clone() => (SerialSettings)MemberwiseClone();
}
