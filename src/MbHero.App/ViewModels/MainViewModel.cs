using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MbHero.App.Localization;
using MbHero.App.Services;
using MbHero.Core.Diagnostics;
using MbHero.Core.Profiles;
using Microsoft.Win32;

namespace MbHero.App.ViewModels;

public sealed record MenuEntry(string Header, object? Parameter);

public sealed partial class MainViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private string? _profilePath;

    public MainViewModel()
    {
        _settings = ((App)Application.Current).Settings;
        var monitor = new TrafficMonitor();
        Traffic = new TrafficViewModel(monitor);
        Master = new MasterViewModel(monitor);
        Slave = new SlaveViewModel(monitor);
        Tools = new ToolsViewModel(monitor, Master);
        SerialBus = new SerialBusViewModel(Master, () => SelectedTab = 0);
        Scanner = new ScannerViewModel(Master, () => SelectedTab = 0);
        Trend = new TrendViewModel(Master);
        Logger = new DataLoggerViewModel(Master, _settings.LogFolder);
        Traffic.AnalyzeRequested += hex => { Tools.LoadFrame(hex); SelectedTab = ToolsTab; };
        SerialBus.AnalyzeRequested += hex => { Tools.LoadFrame(hex); SelectedTab = ToolsTab; };
        _fontSize = _settings.FontSize;

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        timer.Tick += (_, _) =>
        {
            Master.Stats.Update(Master.Statistics.Snapshot());
            if (Slave.Statistics != null) Slave.Stats.Update(Slave.Statistics.Snapshot());
        };
        timer.Start();

        if (_settings.LastSession is { } last)
        {
            try { _ = Master.ApplyProfileAsync(last); Master.SetStatus(Loc.T("Sesión anterior restaurada.")); } catch { /* sesión inválida */ }
        }
        if (_settings.LastSimulation is { Slaves.Count: > 0 } sim)
        {
            try { Slave.LoadFile(sim); } catch { /* simulación inválida */ }
        }
        RefreshMenus();
    }

    private const int ToolsTab = 8;

    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private double _fontSize;
    [ObservableProperty] private string _profileName = "";

    public string Title => $"MB-Hero {typeof(MainViewModel).Assembly.GetName().Version?.ToString(3)}{(ProfileName.Length > 0 ? " - " + ProfileName : "")} - Modbus TCP/RTU";
    partial void OnProfileNameChanged(string value) => OnPropertyChanged(nameof(Title));
    partial void OnFontSizeChanged(double value) => _settings.FontSize = value;

    public TrafficViewModel Traffic { get; }
    public MasterViewModel Master { get; }
    public SlaveViewModel Slave { get; }
    public ToolsViewModel Tools { get; }
    public ScannerViewModel Scanner { get; }
    public SerialBusViewModel SerialBus { get; }
    public TrendViewModel Trend { get; }
    public DataLoggerViewModel Logger { get; }

    public ObservableCollection<MenuEntry> RecentItems { get; } = new();
    public ObservableCollection<MenuEntry> TemplateItems { get; } = new();
    public ObservableCollection<MenuEntry> FavoriteItems { get; } = new();
    public string CurrentTheme => _settings.Theme;
    public string CurrentLanguage => _settings.Language;

    private void RefreshMenus()
    {
        RecentItems.Clear();
        foreach (var p in _settings.RecentProfiles.Where(File.Exists)) RecentItems.Add(new MenuEntry(p, p));
        TemplateItems.Clear();
        foreach (var t in Templates.All()) TemplateItems.Add(new MenuEntry(t.Name, t));
        FavoriteItems.Clear();
        foreach (var f in _settings.Favorites) FavoriteItems.Add(new MenuEntry($"{f.Name}  (FC{f.Function:00} {f.Start} x{f.Quantity})", f));
    }

    /// <summary>Guardar ajustes y sesión al cerrar.</summary>
    public void OnClosing()
    {
        _settings.LastSession = Master.ToProfile(ProfileName.Length > 0 ? ProfileName : "Sesión");
        _settings.LogFolder = Logger.Folder;
        try { _settings.LastSimulation = Slave.ToFile(); } catch { /* sin simulación */ }
        _settings.Save();
    }

    // ---- Perfiles ----
    [RelayCommand]
    private async Task NewProfileAsync()
    {
        await Master.ApplyProfileAsync(new DeviceProfile { Name = "Nuevo", Blocks = { new BlockProfile { Name = "Lectura 1" } } });
        _profilePath = null;
        ProfileName = "";
    }

    [RelayCommand]
    private async Task OpenProfileAsync()
    {
        Directory.CreateDirectory(AppSettings.ProfilesFolder);
        var dlg = new OpenFileDialog { Filter = "Perfil MB-Hero (*.json)|*.json|Todos (*.*)|*.*", InitialDirectory = AppSettings.ProfilesFolder };
        if (dlg.ShowDialog() == true) await LoadProfileFileAsync(dlg.FileName);
    }

    [RelayCommand]
    private async Task OpenRecentAsync(object? path)
    {
        if (path is string p) await LoadProfileFileAsync(p);
    }

    private async Task LoadProfileFileAsync(string path)
    {
        try
        {
            var p = DeviceProfile.Load(path);
            await Master.ApplyProfileAsync(p);
            _profilePath = path;
            ProfileName = p.Name;
            _settings.AddRecent(path);
            RefreshMenus();
            SelectedTab = 0;
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "MB-Hero", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    [RelayCommand]
    private void SaveProfile()
    {
        if (_profilePath == null) { SaveProfileAs(); return; }
        Save(_profilePath);
    }

    [RelayCommand]
    private void SaveProfileAs()
    {
        Directory.CreateDirectory(AppSettings.ProfilesFolder);
        var dlg = new SaveFileDialog
        {
            Filter = "Perfil MB-Hero (*.mbhero.json)|*.mbhero.json",
            InitialDirectory = AppSettings.ProfilesFolder,
            FileName = (ProfileName.Length > 0 ? ProfileName : "equipo") + ".mbhero.json",
        };
        if (dlg.ShowDialog() == true) Save(dlg.FileName);
    }

    [RelayCommand]
    private void SaveAsTemplate()
    {
        Directory.CreateDirectory(AppSettings.TemplatesFolder);
        var dlg = new SaveFileDialog
        {
            Filter = "Plantilla MB-Hero (*.mbhero.json)|*.mbhero.json",
            InitialDirectory = AppSettings.TemplatesFolder,
            FileName = (ProfileName.Length > 0 ? ProfileName : "equipo") + ".mbhero.json",
        };
        if (dlg.ShowDialog() != true) return;
        Master.ToProfile(Path.GetFileName(dlg.FileName).Replace(".mbhero.json", "")).Save(dlg.FileName);
        RefreshMenus();
        Master.SetStatus(Loc.T("Plantilla guardada:") + " " + dlg.FileName);
    }

    private void Save(string path)
    {
        try
        {
            var name = ProfileName.Length > 0 ? ProfileName : Path.GetFileName(path).Replace(".mbhero.json", "").Replace(".json", "");
            Master.ToProfile(name).Save(path);
            _profilePath = path;
            ProfileName = name;
            _settings.AddRecent(path);
            RefreshMenus();
            Master.SetStatus(Loc.T("Perfil guardado:") + " " + path);
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "MB-Hero", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    [RelayCommand]
    private async Task LoadTemplateAsync(object? item)
    {
        if (item is not TemplateItem t) return;
        try
        {
            var p = t.Create();
            await Master.ApplyProfileAsync(p);
            _profilePath = null;
            ProfileName = p.Name;
            SelectedTab = 0;
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "MB-Hero", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    // ---- Mapas ----
    [RelayCommand]
    private void ImportMap()
    {
        var dlg = new OpenFileDialog { Filter = "Mapa Modbus (*.csv;*.xlsx;*.txt)|*.csv;*.xlsx;*.txt|Todos (*.*)|*.*" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var oneBased = MessageBox.Show(Loc.T("¿Las direcciones del archivo están en base 1 (la primera es 1, no 0)?\n\nLas direcciones estilo 40001 / 30001 se convierten automáticamente."),
                "MB-Hero", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
            var map = MapImporter.ImportFile(dlg.FileName, oneBased);
            if (map.Entries.Count == 0) { MessageBox.Show(Loc.T("No se encontraron registros en el archivo."), "MB-Hero"); return; }
            var replace = MessageBox.Show(Loc.T("¿Reemplazar las lecturas actuales? (No = agregar)"), "MB-Hero", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
            Master.ApplyMap(map, maxGap: 4, replace);
            var msg = $"{map.Entries.Count} registros importados en {Master.Blocks.Count} lectura(s).";
            if (map.Warnings.Count > 0) msg += "\n\nAvisos:\n" + string.Join("\n", map.Warnings.Take(15)) + (map.Warnings.Count > 15 ? "\n..." : "");
            MessageBox.Show(msg, "MB-Hero", MessageBoxButton.OK, MessageBoxImage.Information);
            SelectedTab = 0;
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "MB-Hero", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    [RelayCommand]
    private void ExportMap()
    {
        var map = Master.CurrentMap();
        if (map.Count == 0) { MessageBox.Show(Loc.T("No hay filas con etiqueta para exportar. Active 'Configuración' en una lectura y escriba etiquetas."), "MB-Hero"); return; }
        var dlg = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = (ProfileName.Length > 0 ? ProfileName : "mapa") + "_mapa.csv" };
        if (dlg.ShowDialog() != true) return;
        File.WriteAllText(dlg.FileName, MapImporter.ExportCsv(map, false), System.Text.Encoding.UTF8);
    }

    // ---- Lecturas y favoritos ----
    [RelayCommand] private void NewRead() { Master.AddBlock(); SelectedTab = 0; }
    [RelayCommand] private void CloseRead() => Master.RemoveBlockCommand.Execute(null);
    [RelayCommand] private async Task ReadCurrentAsync() { if (Master.SelectedBlock is { } b) await b.ReadAsync(); }
    [RelayCommand] private void PollCurrent() => Master.SelectedBlock?.TogglePollCommand.Execute(null);
    [RelayCommand] private void ToggleConnect() => Master.ToggleConnectCommand.Execute(null);

    [RelayCommand]
    private void AddFavorite()
    {
        if (Master.SelectedBlock is not { } b) return;
        _settings.Favorites.Add(b.ToProfile());
        _settings.Save();
        RefreshMenus();
        Master.SetStatus($"'{b.Name}' {Loc.T("agregado a favoritos.")}");
    }

    [RelayCommand]
    private async Task OpenFavoriteAsync(object? item)
    {
        if (item is not BlockProfile f) return;
        Master.AddBlock().ApplyProfile(f);
        SelectedTab = 0;
        if (Master.IsConnected && Master.SelectedBlock is { } b) await b.ReadAsync();
    }

    [RelayCommand]
    private void ClearFavorites()
    {
        _settings.Favorites.Clear();
        _settings.Save();
        RefreshMenus();
    }

    // ---- Vista ----
    [RelayCommand]
    private void SetTheme(string theme)
    {
        if (_settings.Theme == theme) return;
        _settings.Theme = theme;
        _settings.Save();
        OnPropertyChanged(nameof(CurrentTheme));
        AskRestart(Loc.T("El tema se aplica al reiniciar MB-Hero."));
    }

    [RelayCommand]
    private void SetLanguage(string lang)
    {
        if (_settings.Language == lang) return;
        _settings.Language = lang;
        _settings.Save();
        OnPropertyChanged(nameof(CurrentLanguage));
        AskRestart(lang == "en" ? "Language will change when MB-Hero restarts." : "El idioma cambia al reiniciar MB-Hero.");
    }

    /// <summary>Ofrece reiniciar ahora: guarda la sesión, cierra y vuelve a abrir el .exe.</summary>
    private static void AskRestart(string message)
    {
        if (MessageBox.Show(message + "\n\n" + Loc.T("¿Reiniciar ahora? Las conexiones abiertas se cierran."), "MB-Hero",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        var exe = Environment.ProcessPath;
        if (exe == null) return;
        Application.Current.MainWindow?.Close();
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true });
        Application.Current.Shutdown();
    }

    [RelayCommand] private void FontLarger() => FontSize = Math.Min(22, FontSize + 1);
    [RelayCommand] private void FontSmaller() => FontSize = Math.Max(10, FontSize - 1);
    [RelayCommand] private void FontReset() => FontSize = 13;
    [RelayCommand] private void GoTab(string index) { if (int.TryParse(index, out var i)) SelectedTab = i; }

    [RelayCommand]
    private void ShowShortcuts() => MessageBox.Show(Loc.Language == "en"
        ? "F9  Connect / disconnect\nF5  Read current\nShift+F5  Read all\nF6  Poll current\nCtrl+N  New read\nCtrl+W  Close read\nCtrl+D  Add read to favorites\nCtrl+O  Open profile\nCtrl+S  Save profile\nCtrl+I  Import map\nCtrl+L  Clear traffic monitor\nCtrl+1..9  Go to tab\nCtrl + / Ctrl -  Font size\nCtrl+0  Reset font size\nEnter  Apply the value of a text box\nSlave: Ctrl+Enter or F2  Edit value"
        : "F9  Conectar / desconectar\nF5  Leer lectura actual\nShift+F5  Leer todas\nF6  Sondeo de la lectura actual\nCtrl+N  Nueva lectura\nCtrl+W  Cerrar lectura\nCtrl+D  Lectura actual a favoritos\nCtrl+O  Abrir perfil\nCtrl+S  Guardar perfil\nCtrl+I  Importar mapa\nCtrl+L  Limpiar monitor de tráfico\nCtrl+1..9  Ir a pestaña\nCtrl + / Ctrl -  Tamaño de letra\nCtrl+0  Restablecer tamaño de letra\nEnter  Aplicar el valor de un cuadro de texto\nEsclavo: Ctrl+Enter o F2  Editar valor",
        "MB-Hero");

    [RelayCommand]
    private void ShowAbout()
    {
        var version = typeof(MainViewModel).Assembly.GetName().Version?.ToString(3);
        var text = Loc.Language == "en"
            ? $"MB-Hero v{version}\n\n" +
              "Modbus TCP / RTU diagnostic tool made with Claude.\nIt may contain errors. Share and use with discretion.\n\n" +
              "Requirements:\n" +
              "• Windows 10 or 11, 64-bit. Nothing else to install (.NET is included in the .exe).\n" +
              "• Modbus RTU: the driver of your USB/RS-485 converter (FTDI, CH340, CP210x, Prolific...).\n" +
              "• Slave over TCP: allow the port in Windows Firewall if the master is on another PC.\n\n" +
              $"Settings file (theme, language, recent files, last session):\n{AppSettings.FilePath}\n" +
              "It sits next to the .exe when that folder is writable; otherwise in %LOCALAPPDATA%\\MB-Hero."
            : $"MB-Hero v{version}\n\n" +
              "Herramienta de diagnóstico Modbus TCP / RTU hecha con Claude.\nPuede contener errores. Compartir y usar con discreción.\n\n" +
              "Requisitos:\n" +
              "• Windows 10 u 11 de 64 bits. No hace falta instalar nada más (.NET va incluido en el .exe).\n" +
              "• Modbus RTU: el driver del conversor USB/RS-485 (FTDI, CH340, CP210x, Prolific...).\n" +
              "• Esclavo por TCP: permitir el puerto en el Firewall de Windows si el maestro está en otra PC.\n\n" +
              $"Archivo de ajustes (tema, idioma, recientes, última sesión):\n{AppSettings.FilePath}\n" +
              "Se guarda junto al .exe si esa carpeta permite escribir; si no, en %LOCALAPPDATA%\\MB-Hero.";
        MessageBox.Show(text, Loc.T("Acerca de MB-Hero"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    [RelayCommand]
    private void OpenSettingsFolder()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{AppSettings.BaseFolder}\"") { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "MB-Hero"); }
    }

    [RelayCommand] private void Exit() => Application.Current.MainWindow?.Close();
}
