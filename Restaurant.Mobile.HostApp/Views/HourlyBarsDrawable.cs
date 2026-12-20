using Restaurant.Mobile.HostApp.Models;

namespace Restaurant.Mobile.HostApp.Views;

public sealed class HourlyBarsDrawable : IDrawable
{
    public IReadOnlyList<HourlyBar> Bars { get; set; } = Array.Empty<HourlyBar>();
    public int MaxCount { get; set; }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        var padLeft = 28f;
        var padBottom = 22f;
        var padTop = 8f;
        var padRight = 8f;
        var plotX = dirtyRect.X + padLeft;
        var plotY = dirtyRect.Y + padTop;
        var plotW = dirtyRect.Width - padLeft - padRight;
        var plotH = dirtyRect.Height - padTop - padBottom;
        if (plotW <= 0 || plotH <= 0) return;

        canvas.StrokeColor = Color.FromArgb("#D1D5DB");
        canvas.StrokeSize = 1;
        canvas.DrawLine(plotX, plotY + plotH, plotX + plotW, plotY + plotH);

        var bars = Bars;
        if (bars.Count == 0 || MaxCount <= 0)
        {
            canvas.FontColor = Color.FromArgb("#9CA3AF");
            canvas.FontSize = 13;
            canvas.Draw("Нет данных за период", plotX, plotY + plotH / 2 - 10, plotW, 20,
                HorizontalAlignment.Center, VerticalAlignment.Center);
            return;
        }

        var slot = plotW / bars.Count;
        var barWidth = Math.Max(6f, slot * 0.6f);
        var baseline = plotY + plotH;
        var maxH = plotH - 4;

        for (var i = 0; i < bars.Count; i++)
        {
            var b = bars[i];
            var h = MaxCount > 0 ? maxH * b.Count / MaxCount : 0;
            if (h < 1 && b.Count > 0) h = 2;
            var x = plotX + i * slot + (slot - barWidth) / 2;
            var y = baseline - h;
            canvas.FillColor = b.Color;
            canvas.FillRoundedRectangle(x, y, barWidth, h, 3);

            if (i % 3 == 0)
            {
                canvas.FontColor = Color.FromArgb("#9CA3AF");
                canvas.FontSize = 9;
                canvas.Draw(b.HourLabel, x + barWidth / 2 - 14, baseline + 4, 28, 14,
                    HorizontalAlignment.Center, VerticalAlignment.Top);
            }
            if (b.Count > 0)
            {
                canvas.FontColor = Color.FromArgb("#374151");
                canvas.FontSize = 9;
                canvas.Draw($"{b.Count}", x + barWidth / 2 - 8, y - 12, 16, 12,
                    HorizontalAlignment.Center, VerticalAlignment.Bottom);
            }
        }

        canvas.FontColor = Color.FromArgb("#9CA3AF");
        canvas.FontSize = 9;
        canvas.Draw($"{MaxCount}", plotX - 24, plotY - 4, 22, 12,
            HorizontalAlignment.Right, VerticalAlignment.Top);
        canvas.Draw("0", plotX - 24, baseline - 10, 22, 12,
            HorizontalAlignment.Right, VerticalAlignment.Top);
    }
}