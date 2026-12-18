using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MbHero.App.ViewModels;

namespace MbHero.App.Controls;

/// <summary>
/// Gráfico de líneas liviano para tendencias en tiempo real (sin dependencias externas).
/// Rueda = zoom de tiempo, arrastrar = desplazar (en pausa), doble clic = volver al tiempo real.
/// </summary>
public sealed class TrendChart : FrameworkElement
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source), typeof(TrendViewModel), typeof(TrendChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public TrendViewModel? Source
    {
        get => (TrendViewModel?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    private readonly DispatcherTimer _timer;
    private DateTime? _viewEnd;          // null = tiempo real
    private double _zoomSeconds;        // ventana efectiva tras rueda (0 = usar la del VM)
    private Point? _dragStart;
    private DateTime _dragEnd;
    private Point? _hover;
    private int _lastVersion = -1;
    private static readonly Typeface Font = new("Segoe UI");
    private static readonly Pen GridPen = MakePen("#E6E6E6", 1);
    private static readonly Pen AxisPen = MakePen("#9E9E9E", 1);
    private static readonly Pen CursorPen = MakePen("#616161", 1);

    public TrendChart()
    {
        ClipToBounds = true;
        Focusable = true;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) =>
        {
            var s = Source;
            if (s == null) return;
            if (s.Recording && !s.Paused && _viewEnd == null || s.Version != _lastVersion) InvalidateVisual();
        };
        Loaded += (_, _) => _timer.Start();
        Unloaded += (_, _) => _timer.Stop();
    }

    private static Pen MakePen(string color, double w)
    {
        var p = new Pen((Brush)new BrushConverter().ConvertFromString(color)!, w);
        p.Freeze();
        return p;
    }

    private double WindowSeconds(TrendViewModel s, DateTime start, DateTime end)
    {
        if (_zoomSeconds > 0) return _zoomSeconds;
        if (s.Window.Value > 0) return s.Window.Value;
        return Math.Max(5, (end - start).TotalSeconds);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        var s = Source;
        if (s == null) return;
        var (first, last) = Range(s);
        var current = WindowSeconds(s, first, last);
        _zoomSeconds = Math.Clamp(current * (e.Delta > 0 ? 0.8 : 1.25), 2, 86400);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) { _viewEnd = null; _zoomSeconds = 0; InvalidateVisual(); return; }
        var s = Source;
        if (s == null) return;
        _dragStart = e.GetPosition(this);
        _dragEnd = _viewEnd ?? (s.Paused ? Range(s).Last : DateTime.Now);
        CaptureMouse();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        _dragStart = null;
        ReleaseMouseCapture();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var pos = e.GetPosition(this);
        _hover = pos;
        var s = Source;
        if (_dragStart is Point start && s != null)
        {
            var (first, last) = Range(s);
            double plotW = Math.Max(1, ActualWidth - 70);
            double secPerPx = WindowSeconds(s, first, last) / plotW;
            _viewEnd = _dragEnd.AddSeconds(-(pos.X - start.X) * secPerPx);
        }
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _hover = null;
        InvalidateVisual();
    }

    private static (DateTime First, DateTime Last) Range(TrendViewModel s)
    {
        DateTime first = DateTime.MaxValue, last = DateTime.MinValue;
        foreach (var se in s.Series)
        {
            if (se.Points.Count == 0) continue;
            if (se.Points[0].T < first) first = se.Points[0].T;
            if (se.Points[^1].T > last) last = se.Points[^1].T;
        }
        if (first == DateTime.MaxValue) { first = DateTime.Now.AddMinutes(-1); last = DateTime.Now; }
        return (first, last);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var bg = TryFindResource("ChartBg") as Brush ?? Brushes.White;
        var textBrush = TryFindResource("ChartText") as Brush ?? Brushes.DimGray;
        var gridPen = TryFindResource("ChartGrid") is Brush gb ? new Pen(gb, 1) : GridPen;
        dc.DrawRectangle(bg, null, new Rect(0, 0, ActualWidth, ActualHeight));
        var s = Source;
        if (s == null || ActualWidth < 120 || ActualHeight < 80) return;
        _lastVersion = s.Version;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        const double left = 60, right = 10, top = 10, bottom = 28;
        var plot = new Rect(left, top, ActualWidth - left - right, ActualHeight - top - bottom);

        var (first, last) = Range(s);
        DateTime end = _viewEnd ?? (s.Paused ? last : DateTime.Now);
        double win = WindowSeconds(s, first, end);
        DateTime start = end.AddSeconds(-win);

        // Escala Y
        double ymin = s.YMin, ymax = s.YMax;
        if (s.AutoScaleY)
        {
            ymin = double.MaxValue; ymax = double.MinValue;
            foreach (var se in s.Series)
                foreach (var p in Visible(se.Points, start, end))
                {
                    if (p.V < ymin) ymin = p.V;
                    if (p.V > ymax) ymax = p.V;
                }
            if (ymin == double.MaxValue) { ymin = 0; ymax = 1; }
            if (Math.Abs(ymax - ymin) < 1e-9) { ymin -= 1; ymax += 1; }
            var pad = (ymax - ymin) * 0.08;
            ymin -= pad; ymax += pad;
        }
        if (ymax <= ymin) ymax = ymin + 1;

        double X(DateTime t) => plot.Left + (t - start).TotalSeconds / win * plot.Width;
        double Y(double v) => plot.Bottom - (v - ymin) / (ymax - ymin) * plot.Height;

        // Grilla Y
        double step = NiceStep((ymax - ymin) / 6);
        for (double v = Math.Ceiling(ymin / step) * step; v <= ymax; v += step)
        {
            double y = Y(v);
            dc.DrawLine(gridPen, new Point(plot.Left, y), new Point(plot.Right, y));
            var ft = Text(FormatNum(v), 11, textBrush, dpi);
            dc.DrawText(ft, new Point(plot.Left - ft.Width - 4, y - ft.Height / 2));
        }
        // Grilla X
        double xstep = NiceTimeStep(win / 6);
        var t0 = new DateTime((long)(Math.Ceiling(start.Ticks / (xstep * TimeSpan.TicksPerSecond)) * xstep * TimeSpan.TicksPerSecond));
        for (var t = t0; t <= end; t = t.AddSeconds(xstep))
        {
            double x = X(t);
            dc.DrawLine(gridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
            var ft = Text(t.ToString(xstep < 1 ? "HH:mm:ss.f" : "HH:mm:ss"), 11, textBrush, dpi);
            dc.DrawText(ft, new Point(x - ft.Width / 2, plot.Bottom + 4));
        }
        dc.DrawRectangle(null, AxisPen, plot);

        // Series
        dc.PushClip(new RectangleGeometry(plot));
        foreach (var se in s.Series)
        {
            var pen = new Pen(se.Color, 1.6);
            pen.Freeze();
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                bool started = false;
                foreach (var p in Visible(se.Points, start.AddSeconds(-win * 0.02), end))
                {
                    var pt = new Point(X(p.T), Y(p.V));
                    if (!started) { g.BeginFigure(pt, false, false); started = true; }
                    else g.LineTo(pt, true, false);
                }
            }
            geo.Freeze();
            dc.DrawGeometry(null, pen, geo);
        }
        dc.Pop();

        // Cursor con valores
        if (_hover is Point h && plot.Contains(h))
        {
            dc.DrawLine(CursorPen, new Point(h.X, plot.Top), new Point(h.X, plot.Bottom));
            var t = start.AddSeconds((h.X - plot.Left) / plot.Width * win);
            var lines = new List<(string, Brush)> { (t.ToString("HH:mm:ss.fff"), textBrush) };
            foreach (var se in s.Series)
            {
                var near = Nearest(se.Points, t);
                if (near is TrendPoint np) lines.Add(($"{se.Name}: {FormatNum(np.V)}", se.Color));
            }
            double bx = h.X + 10, by = plot.Top + 6;
            var texts = lines.Select(l => Text(l.Item1, 12, l.Item2, dpi)).ToList();
            double bw = texts.Max(x => x.Width) + 12, bh = texts.Sum(x => x.Height) + 8;
            if (bx + bw > plot.Right) bx = h.X - bw - 10;
            dc.DrawRoundedRectangle(bg, AxisPen, new Rect(bx, by, bw, bh), 3, 3);
            double yy = by + 4;
            foreach (var ft in texts) { dc.DrawText(ft, new Point(bx + 6, yy)); yy += ft.Height; }
        }

        if (s.Series.Count == 0)
        {
            var ft = Text(Localization.Loc.T("Marque la casilla \"Tendencia\" en las filas de una lectura (pestaña Maestro) y active el sondeo."), 13, Brushes.Gray, dpi);
            dc.DrawText(ft, new Point(plot.Left + (plot.Width - ft.Width) / 2, plot.Top + plot.Height / 2 - 10));
        }
        if (_viewEnd != null || s.Paused)
        {
            var ft = Text(Localization.Loc.T(s.Paused ? "EN PAUSA (doble clic: tiempo real)" : "Vista desplazada (doble clic: tiempo real)"), 11, Brushes.DarkOrange, dpi);
            dc.DrawText(ft, new Point(plot.Right - ft.Width - 6, plot.Top + 4));
        }
    }

    private static IEnumerable<TrendPoint> Visible(List<TrendPoint> pts, DateTime from, DateTime to)
    {
        if (pts.Count == 0) yield break;
        int lo = 0, hi = pts.Count - 1;
        while (lo < hi) { int mid = (lo + hi) / 2; if (pts[mid].T < from) lo = mid + 1; else hi = mid; }
        if (lo > 0) lo--;
        for (int i = lo; i < pts.Count; i++)
        {
            yield return pts[i];
            if (pts[i].T > to) yield break;
        }
    }

    private static TrendPoint? Nearest(List<TrendPoint> pts, DateTime t)
    {
        if (pts.Count == 0) return null;
        int lo = 0, hi = pts.Count - 1;
        while (lo < hi) { int mid = (lo + hi) / 2; if (pts[mid].T < t) lo = mid + 1; else hi = mid; }
        if (lo > 0 && (t - pts[lo - 1].T).Duration() < (pts[lo].T - t).Duration()) lo--;
        return pts[lo];
    }

    private FormattedText Text(string s, double size, Brush brush, double dpi) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Font, size, brush, dpi);

    private static string FormatNum(double v) => Math.Abs(v) >= 100000 || (Math.Abs(v) < 0.01 && v != 0) ? v.ToString("G4", CultureInfo.InvariantCulture) : v.ToString("0.###", CultureInfo.InvariantCulture);

    private static double NiceStep(double raw)
    {
        if (raw <= 0) return 1;
        double mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double n = raw / mag;
        return (n < 1.5 ? 1 : n < 3 ? 2 : n < 7 ? 5 : 10) * mag;
    }

    private static double NiceTimeStep(double raw)
    {
        double[] steps = { 0.1, 0.2, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200 };
        return steps.FirstOrDefault(x => x >= raw, 7200);
    }
}
