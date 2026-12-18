using System.IO;
using System.Text.Json;
using MbHero.Core.Profiles;
using MbHero.Core.Slave;

namespace MbHero.App.Services;

/// <summary>Ajustes de la aplicación. Se guardan junto al .exe para mantener la app portable.</summary>
public sealed class AppSettings
{
    /// <summary>Clasico, Claro, Oscuro.</summary>
    public string Theme { get; set; } = "Clasico";
    public double FontSize { get; set; } = 13;
    public string Language { get; set; } = "es";
    public List<string> RecentProfiles { get; set; } = new();
    public List<BlockProfile> Favorites { get; set; } = new();
    /// <summary>Última sesión (conexión y lecturas) para restaurar al abrir.</summary>
    public DeviceProfile? LastSession { get; set; }
    public SimulationFile? LastSimulation { get; set; }
    public string? LogFolder { get; set; }

    public static string BaseFolder { get; } = ResolveBaseFolder();
    public static string FilePath => Path.Combine(BaseFolder, "MB-Hero.settings.json");
    public static string ProfilesFolder => Path.Combine(BaseFolder, "Perfiles");
    public static string TemplatesFolder => Path.Combine(BaseFolder, "Plantillas");
    public static string SimulationsFolder => Path.Combine(BaseFolder, "Simulaciones");

    /// <summary>Carpeta del .exe si es escribible; si no (ej. Archivos de programa), %LOCALAPPDATA%\MB-Hero.</summary>
    private static string ResolveBaseFolder()
    {
        var exeDir = AppContext.BaseDirectory;
        try
        {
            var probe = Path.Combine(exeDir, ".mbhero_write_test");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return exeDir;
        }
        catch
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MB-Hero");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), DeviceProfile.Json) ?? new AppSettings();
        }
        catch { /* ajustes corruptos: usar valores por defecto */ }
        return new AppSettings();
    }

    public void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(this, DeviceProfile.Json)); }
        catch { /* sin permisos: se ignora */ }
    }

    public void AddRecent(string path)
    {
        RecentProfiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        RecentProfiles.Insert(0, path);
        if (RecentProfiles.Count > 10) RecentProfiles.RemoveRange(10, RecentProfiles.Count - 10);
    }
}
