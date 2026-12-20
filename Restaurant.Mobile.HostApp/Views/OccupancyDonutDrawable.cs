using Restaurant.Mobile.HostApp.Models;
using System;
using System.Collections.Generic;
using System.Text;

namespace Restaurant.Mobile.HostApp.Views;

public sealed class OccupancyDonutDrawable : IDrawable
{
    public IReadOnlyList<OccupancySegment> Segments { get; set; } = Array.Empty<OccupancySegment>();
    public int Total { get; set; }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        var cx = dirtyRect.Center.X;
        var cy = dirtyRect.Center.Y;
        var diameter = Math.Min(dirtyRect.Width, dirtyRect.Height) - 20;
        var radius = diameter / 2;
        if (radius <= 0 || Total <= 0)
        {
            DrawEmpty(canvas, cx, cy, radius > 0 ? radius : 60);
            return;
        }

        // Donut: рисуем кольцом (внешний радиус = radius, внутренний = radius*0.62).
        var inner = radius * 0.62f;
        var startAngle = -90f; // сверху
        // Bounding box круга радиуса radius с центром (cx, cy) — FillArc работает с прямоугольником.
        var boxX = cx - radius;
        var boxY = cy - radius;
        var boxSize = radius * 2;
        foreach (var seg in Segments)
        {
            if (seg.Count <= 0) continue;
            var sweep = 360f * seg.Count / Total;
            // ICanvas.FillArc(x, y, width, height, startAngle, endAngle, clockwise) — bounding box эллипса.
            canvas.FillColor = seg.Color;
            canvas.FillArc(boxX, boxY, boxSize, boxSize, startAngle, startAngle + sweep, true);
            startAngle += sweep;
        }
        // Дырка donut — белым кругом поверх.
        canvas.FillColor = Colors.White;
        canvas.FillCircle(cx, cy, inner);

        // Центр: всего столов.
        canvas.FontColor = Color.FromArgb("#111827");
        canvas.FontSize = 22;
        canvas.Font = Microsoft.Maui.Graphics.Font.DefaultBold;
        canvas.Draw($"{Total}", cx, cy - 8, 80, 24, HorizontalAlignment.Center, VerticalAlignment.Center);
        canvas.FontSize = 11;
        canvas.FontColor = Color.FromArgb("#6B7280");
        canvas.Font = Microsoft.Maui.Graphics.Font.Default;
        canvas.Draw("столов", cx, cy + 12, 80, 18, HorizontalAlignment.Center, VerticalAlignment.Center);
    }

    private static void DrawEmpty(ICanvas canvas, float cx, float cy, float radius)
    {
        canvas.StrokeColor = Color.FromArgb("#E5E7EB");
        canvas.StrokeSize = 2;
        canvas.DrawCircle(cx, cy, radius);
        canvas.FontColor = Color.FromArgb("#9CA3AF");
        canvas.FontSize = 13;
        canvas.Draw("Нет данных", cx - 60, cy - 10, 120, 20,
            HorizontalAlignment.Center, VerticalAlignment.Center);
    }
}
