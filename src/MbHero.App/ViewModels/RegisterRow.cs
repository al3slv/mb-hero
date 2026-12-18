using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MbHero.Core.Protocol;

namespace MbHero.App.ViewModels;

/// <summary>Un bit de la vista de 16 bits de un registro.</summary>
public partial class BitItem : ObservableObject
{
    private readonly RegisterRow _row;
    public BitItem(RegisterRow row, int index) { _row = row; Index = index; }
    public int Index { get; }
    [ObservableProperty] private bool _value;
    internal bool Suppress;
    partial void OnValueChanged(bool value) { if (!Suppress) _row.BitToggled(Index, value); }
}

/// <summary>Fila de la tabla de datos (maestro o esclavo).</summary>
public partial class RegisterRow : ObservableObject
{
    public RegisterRow(int address, string displayAddress, string areaPrefix = "")
    {
        Address = address; DisplayAddress = displayAddress; AreaPrefix = areaPrefix;
    }

    /// <summary>Dirección de protocolo (0-based).</summary>
    public int Address { get; }
    public string DisplayAddress { get; }
    public string AreaPrefix { get; }

    [ObservableProperty] private ushort _raw;
    [ObservableProperty] private bool _bit;
    [ObservableProperty] private string _value = "";
    [ObservableProperty] private string _hex = "";
    [ObservableProperty] private string _binary = "";
    [ObservableProperty] private string _signed = "";
    [ObservableProperty] private bool _changed;
    [ObservableProperty] private bool _readOnlyBits;

    // Configuración (etiquetas, escala, unidad)
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Title))] private string _label = "";
    [ObservableProperty] private string _unit = "";
    /// <summary>Comportamiento simulado (solo esclavo).</summary>
    [ObservableProperty] private string _sim = "";
    [ObservableProperty] private Option<DataFormat>? _rowFormat;
    [ObservableProperty] private double _scale = 1;
    [ObservableProperty] private double _offset;
    [ObservableProperty] private int _decimals = -1;

    // Estadística
    [ObservableProperty] private double? _numeric;
    [ObservableProperty] private double? _min;
    [ObservableProperty] private double? _max;
    [ObservableProperty] private int _changes;
    [ObservableProperty] private DateTime? _lastChange;

    // Tendencia / panel
    [ObservableProperty] private bool _inTrend;
    [ObservableProperty] private bool _inPanel;
    [ObservableProperty] private double _gaugeMin;
    [ObservableProperty] private double _gaugeMax = 100;
    [ObservableProperty] private double? _alarmLow;
    [ObservableProperty] private double? _alarmHigh;
    [ObservableProperty] private bool _inAlarm;
    [ObservableProperty] private double _gaugePercent;

    public string Title => string.IsNullOrWhiteSpace(Label) ? $"{AreaPrefix}{DisplayAddress}" : Label;
    public bool HasScaling => Scale != 1 || Offset != 0 || Decimals >= 0;

    private ObservableCollection<BitItem>? _bits;
    public ObservableCollection<BitItem> Bits => _bits ??= new ObservableCollection<BitItem>(Enumerable.Range(0, 16).Reverse().Select(i => new BitItem(this, i)));

    /// <summary>Lo invoca la UI al editar el valor (esclavo / escritura en tabla).</summary>
    public Action<RegisterRow, string>? ValueEdited;
    public Action<RegisterRow, bool>? BitEdited;
    /// <summary>Se editó un bit de la vista de 16 bits: nuevo valor de registro.</summary>
    public Action<RegisterRow, ushort>? RegisterBitsEdited;
    /// <summary>Cambió formato/escala: hay que recalcular.</summary>
    public event Action<RegisterRow>? ConfigChanged;
    public event Action<RegisterRow>? PanelChanged;
    public event Action<RegisterRow>? AlarmChanged;
    internal bool Suppress;

    partial void OnValueChanged(string value) { if (!Suppress) ValueEdited?.Invoke(this, value); }
    partial void OnBitChanged(bool value) { if (!Suppress) BitEdited?.Invoke(this, value); }
    partial void OnRowFormatChanged(Option<DataFormat>? value) => ConfigChanged?.Invoke(this);
    partial void OnScaleChanged(double value) => ConfigChanged?.Invoke(this);
    partial void OnOffsetChanged(double value) => ConfigChanged?.Invoke(this);
    partial void OnDecimalsChanged(int value) => ConfigChanged?.Invoke(this);
    partial void OnInPanelChanged(bool value) => PanelChanged?.Invoke(this);
    partial void OnInAlarmChanged(bool value) => AlarmChanged?.Invoke(this);
    partial void OnGaugeMinChanged(double value) => UpdateGauge();
    partial void OnGaugeMaxChanged(double value) => UpdateGauge();
    partial void OnAlarmLowChanged(double? value) => UpdateGauge();
    partial void OnAlarmHighChanged(double? value) => UpdateGauge();

    internal void BitToggled(int index, bool value)
    {
        var v = value ? (ushort)(Raw | (1 << index)) : (ushort)(Raw & ~(1 << index));
        RegisterBitsEdited?.Invoke(this, v);
    }

    /// <summary>Actualiza valor numérico de ingeniería, mín/máx, contador de cambios, bits y alarmas.</summary>
    public void SetNumeric(double? n)
    {
        if (n is double v)
        {
            if (Numeric is double old && old != v) { Changes++; LastChange = DateTime.Now; }
            Min = Min is double mn ? Math.Min(mn, v) : v;
            Max = Max is double mx ? Math.Max(mx, v) : v;
        }
        Numeric = n;
        UpdateGauge();
    }

    public void UpdateBits()
    {
        if (_bits == null) return;
        foreach (var b in _bits)
        {
            b.Suppress = true;
            b.Value = (Raw & (1 << b.Index)) != 0;
            b.Suppress = false;
        }
    }

    private void UpdateGauge()
    {
        if (Numeric is not double v) { InAlarm = false; GaugePercent = 0; return; }
        InAlarm = (AlarmLow is double lo && v < lo) || (AlarmHigh is double hi && v > hi);
        GaugePercent = GaugeMax > GaugeMin ? Math.Clamp(100 * (v - GaugeMin) / (GaugeMax - GaugeMin), 0, 100) : 0;
    }

    public void ResetStats()
    {
        Min = Max = Numeric;
        Changes = 0;
        LastChange = null;
    }
}
