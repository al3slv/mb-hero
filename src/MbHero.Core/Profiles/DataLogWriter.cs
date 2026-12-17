using System.Globalization;
using System.Text;

namespace MbHero.Core.Profiles;

/// <summary>Escribe registros de datos en CSV con rotación diaria o por tamaño.</summary>
public sealed class DataLogWriter : IDisposable
{
    private readonly string _folder;
    private readonly string _prefix;
    private readonly long _maxBytes;
    private StreamWriter? _writer;
    private string? _currentPath;
    private DateTime _currentDay;
    private string[] _columns = Array.Empty<string>();
    private int _part;

    public DataLogWriter(string folder, string prefix, long maxBytes = 50L * 1024 * 1024)
    {
        _folder = folder; _prefix = prefix; _maxBytes = maxBytes;
        Directory.CreateDirectory(folder);
    }

    public string? CurrentPath => _currentPath;
    public long RowsWritten { get; private set; }

    public void Write(DateTime t, IReadOnlyList<(string Column, string Value)> values)
    {
        var cols = values.Select(v => v.Column).ToArray();
        if (_writer == null || t.Date != _currentDay || !cols.SequenceEqual(_columns) || _writer.BaseStream.Length > _maxBytes)
            Open(t, cols);
        var sb = new StringBuilder();
        sb.Append(t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(';').Append(t.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture));
        foreach (var v in values) sb.Append(';').Append(v.Value);
        _writer!.WriteLine(sb.ToString());
        _writer.Flush();
        RowsWritten++;
    }

    private void Open(DateTime t, string[] cols)
    {
        bool sameDay = _writer != null && t.Date == _currentDay;
        _writer?.Dispose();
        _part = sameDay ? _part + 1 : 0;
        _currentDay = t.Date;
        _columns = cols;
        _currentPath = Path.Combine(_folder, $"{_prefix}_{t:yyyyMMdd}{(_part > 0 ? "_" + _part : "")}.csv");
        bool exists = File.Exists(_currentPath);
        _writer = new StreamWriter(_currentPath, append: true, Encoding.UTF8);
        if (!exists || new FileInfo(_currentPath).Length == 0)
            _writer.WriteLine("Fecha;Hora;" + string.Join(';', cols.Select(c => "\"" + c.Replace("\"", "\"\"") + "\"")));
    }

    public void Dispose() { _writer?.Dispose(); _writer = null; }
}
