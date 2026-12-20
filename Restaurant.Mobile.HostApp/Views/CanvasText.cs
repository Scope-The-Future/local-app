namespace Restaurant.Mobile.HostApp.Views;

internal static class CanvasText
{
    public static void Draw(this ICanvas canvas, string value,
        float x, float y, float width, float height,
        HorizontalAlignment hAlign = HorizontalAlignment.Center,
        VerticalAlignment vAlign = VerticalAlignment.Center)
        => canvas.Draw(value, x, y, width, height, hAlign, vAlign);
}