using System.Drawing.Drawing2D;
using VozBridge.App;

namespace VozBridge.Ui;

/// <summary>Ícone 16×16 desenhado em runtime conforme o estado do ditado.</summary>
public static class StatusIconFactory
{
    private static readonly Dictionary<Color, Icon> Cache = new();

    public static Color ColorFor(DictationState state) => state switch
    {
        DictationState.Active => ColorTranslator.FromHtml("#2ECC71"),
        DictationState.Connecting => ColorTranslator.FromHtml("#F1C40F"),
        DictationState.AwaitingInsertion => ColorTranslator.FromHtml("#F1C40F"),
        DictationState.ConnectionError => ColorTranslator.FromHtml("#E74C3C"),
        _ => ColorTranslator.FromHtml("#808080"),
    };

    public static Icon For(DictationState state) => FromColor(ColorFor(state));

    public static Icon FromColor(Color color)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(color, out var cached))
            {
                return cached;
            }

            using var bitmap = new Bitmap(16, 16);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using var brush = new SolidBrush(color);
                g.FillEllipse(brush, 1, 1, 14, 14);
                using var pen = new Pen(Color.FromArgb(60, 0, 0, 0), 1);
                g.DrawEllipse(pen, 1, 1, 14, 14);
            }

            var handle = bitmap.GetHicon();
            var icon = Icon.FromHandle(handle);
            Cache[color] = icon;
            return icon;
        }
    }
}
