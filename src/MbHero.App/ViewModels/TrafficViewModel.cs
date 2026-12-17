using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MbHero.Core.Diagnostics;
using Microsoft.Win32;

namespace MbHero.App.ViewModels;

public sealed class TrafficRow
{
    public TrafficRow(TrafficEntry e) => Entry = e;
    public TrafficEntry Entry { get; }
    public string Time => Entry.Timestamp.ToString("HH:mm:ss.fff");
    public string Channel => Entry.Channel;
    public TrafficDirection Direction => Entry.Direction;
    public string Dir => Entry.Direction switch
    {
        TrafficDirection.Tx => "TX →",
        TrafficDirection.Rx => "RX ←",
        TrafficDirection.Info => "INFO",
        TrafficDirection.Warning => "AVISO",
        _ => "ERROR",
    };
    public string Hex => Entry.Hex;
    public string Summary => Entry.Summary;
    public string Ms => Entry.ElapsedMs is double d ? d.ToString("F1") : "";
}

/// <summary>Monitor de tráfico compartido por maestro, esclavo y herramientas.</summary>
public partial class TrafficViewModel : ObservableObject
{
    private const int MaxRows = 5000;
    private readonly ConcurrentQueue<TrafficEntry> _pending = new();
    private readonly List<TrafficEntry> _all = new();

    public TrafficViewModel(TrafficMonitor monitor)
    {
        Monitor = monitor;
        monitor.EntryAdded += e => _pending.Enqueue(e);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => Flush();
        timer.Start();
    }

    public TrafficMonitor Monitor { get; }
    public ObservableCollection<TrafficRow> Rows { get; } = new();

    [ObservableProperty] private bool _paused;
    [ObservableProperty] private bool _autoScroll = true;
    [ObservableProperty] private bool _onlyProblems;
    [ObservableProperty] private bool _showInfo = true;
    [ObservableProperty] private string _filterText = "";
    [ObservableProperty] private TrafficRow? _selected;
    [ObservableProperty] private int _txCount;
    [ObservableProperty] private int _rxCount;
    [ObservableProperty] private int _problemCount;

    public event Action<TrafficRow>? RowAdded;
    public event Action<string>? AnalyzeRequested;

    [RelayCommand]
    private void AnalyzeSelected()
    {
        if (Selected is { Entry.Data.Length: > 0 }) AnalyzeRequested?.Invoke(Selected.Hex);
    }

    partial void OnOnlyProblemsChanged(bool value) => Rebuild();
    partial void OnShowInfoChanged(bool value) => Rebuild();
    partial void OnFilterTextChanged(string value) => Rebuild();

    private void Flush()
    {
        if (Paused) return;
        TrafficRow? last = null;
        while (_pending.TryDequeue(out var e))
        {
            _all.Add(e);
            if (_all.Count > MaxRows) _all.RemoveAt(0);
            switch (e.Direction)
            {
                case TrafficDirection.Tx: TxCount++; break;
                case TrafficDirection.Rx: RxCount++; break;
                case TrafficDirection.Warning or TrafficDirection.Error: ProblemCount++; break;
            }
            if (!Matches(e)) continue;
            last = new TrafficRow(e);
            Rows.Add(last);
            if (Rows.Count > MaxRows) Rows.RemoveAt(0);
        }
        if (last != null && AutoScroll) RowAdded?.Invoke(last);
    }

    private bool Matches(TrafficEntry e)
    {
        if (OnlyProblems && e.Direction is not (TrafficDirection.Warning or TrafficDirection.Error)) return false;
        if (!ShowInfo && e.Direction == TrafficDirection.Info) return false;
        if (!string.IsNullOrWhiteSpace(FilterText))
        {
            var f = FilterText.Trim();
            if (!e.Channel.Contains(f, StringComparison.OrdinalIgnoreCase)
                && !e.Summary.Contains(f, StringComparison.OrdinalIgnoreCase)
                && !e.Hex.Contains(f, StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    private void Rebuild()
    {
        Rows.Clear();
        foreach (var e in _all.Where(Matches)) Rows.Add(new TrafficRow(e));
    }

    [RelayCommand]
    private void Clear()
    {
        _all.Clear();
        Rows.Clear();
        TxCount = RxCount = ProblemCount = 0;
    }

    [RelayCommand]
    private void Export()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "CSV (*.csv)|*.csv|Texto (*.txt)|*.txt",
            FileName = $"mbhero_trafico_{DateTime.Now:yyyyMMdd_HHmmss}.csv",
        };
        if (dlg.ShowDialog() != true) return;
        var sb = new StringBuilder("Fecha;Hora;Canal;Dirección;Trama;Detalle;ms\r\n");
        foreach (var e in _all)
            sb.Append($"{e.Timestamp:yyyy-MM-dd};{e.Timestamp:HH:mm:ss.fff};{Csv(e.Channel)};{e.Direction};{e.Hex};{Csv(e.Summary)};{e.ElapsedMs:F1}\r\n");
        File.WriteAllText(dlg.FileName, sb.ToString(), Encoding.UTF8);
    }

    private static string Csv(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
}
