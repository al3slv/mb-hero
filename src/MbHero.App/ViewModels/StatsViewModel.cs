using CommunityToolkit.Mvvm.ComponentModel;
using MbHero.Core.Diagnostics;

namespace MbHero.App.ViewModels;

/// <summary>Presenta CommStatistics en la UI (refresco periódico desde el hilo de UI).</summary>
public partial class StatsViewModel : ObservableObject
{
    [ObservableProperty] private string _requests = "0";
    [ObservableProperty] private string _ok = "0";
    [ObservableProperty] private string _exceptions = "0";
    [ObservableProperty] private string _timeouts = "0";
    [ObservableProperty] private string _errors = "0";
    [ObservableProperty] private string _successRate = "-";
    [ObservableProperty] private string _times = "-";

    public void Update(StatsSnapshot s)
    {
        Requests = s.Requests.ToString();
        Ok = s.Ok.ToString();
        Exceptions = s.Exceptions.ToString();
        Timeouts = s.Timeouts.ToString();
        Errors = (s.ProtocolErrors + s.ConnectionErrors).ToString();
        SuccessRate = s.Requests == 0 ? "-" : $"{s.SuccessRate:F1} %";
        Times = s.Requests == 0 ? "-" : $"últ {s.LastMs:F1} / mín {s.MinMs:F1} / prom {s.AvgMs:F1} / máx {s.MaxMs:F1} ms";
    }
}
