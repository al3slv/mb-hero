using CommunityToolkit.Mvvm.ComponentModel;

namespace MbHero.App.ViewModels;

/// <summary>Fila de la tabla de datos (maestro o esclavo).</summary>
public partial class RegisterRow : ObservableObject
{
    public RegisterRow(int address, string displayAddress) { Address = address; DisplayAddress = displayAddress; }

    /// <summary>Dirección de protocolo (0-based).</summary>
    public int Address { get; }
    public string DisplayAddress { get; }

    [ObservableProperty] private ushort _raw;
    [ObservableProperty] private bool _bit;
    [ObservableProperty] private string _value = "";
    [ObservableProperty] private string _hex = "";
    [ObservableProperty] private bool _changed;

    /// <summary>Lo invoca la UI al editar el valor (esclavo / escritura rápida).</summary>
    public Action<RegisterRow, string>? ValueEdited;
    public Action<RegisterRow, bool>? BitEdited;
    internal bool Suppress;

    partial void OnValueChanged(string value)
    {
        if (!Suppress) ValueEdited?.Invoke(this, value);
    }

    partial void OnBitChanged(bool value)
    {
        if (!Suppress) BitEdited?.Invoke(this, value);
    }
}
