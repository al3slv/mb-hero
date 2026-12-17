using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using MbHero.Core.Diagnostics;

namespace MbHero.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    [ObservableProperty] private int _selectedTab;

    public MainViewModel()
    {
        var monitor = new TrafficMonitor();
        Traffic = new TrafficViewModel(monitor);
        Master = new MasterViewModel(monitor);
        Slave = new SlaveViewModel(monitor);
        Tools = new ToolsViewModel(monitor, Master);
        SerialBus = new SerialBusViewModel(Master, () => SelectedTab = 0);
        Scanner = new ScannerViewModel(Master, () => SelectedTab = 0);
        Trend = new TrendViewModel(Master);

        Traffic.AnalyzeRequested += hex => { Tools.LoadFrame(hex); SelectedTab = 7; };
        SerialBus.AnalyzeRequested += hex => { Tools.LoadFrame(hex); SelectedTab = 7; };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        timer.Tick += (_, _) =>
        {
            Master.Stats.Update(Master.Statistics.Snapshot());
            if (Slave.Statistics != null) Slave.Stats.Update(Slave.Statistics.Snapshot());
        };
        timer.Start();
    }

    public string Title => $"MB-Hero {typeof(MainViewModel).Assembly.GetName().Version?.ToString(3)} - Diagnóstico Modbus";
    public TrafficViewModel Traffic { get; }
    public MasterViewModel Master { get; }
    public SlaveViewModel Slave { get; }
    public ToolsViewModel Tools { get; }
    public ScannerViewModel Scanner { get; }
    public SerialBusViewModel SerialBus { get; }
    public TrendViewModel Trend { get; }
}
