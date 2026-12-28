using System.Windows;
using System.Windows.Media;

namespace FileHelm
{
    internal static class FileHelmLogo
    {
        // Same drawing for the title bar and the multi-resolution Windows icon.
        internal static DrawingImage Create(Color color, bool small)
        {
            var ink = new SolidColorBrush(color);
            var tile = new SolidColorBrush(Color.FromRgb(26, 54, 65));
            var pen = new Pen(ink, small ? 6 : 4.3)
            {
                LineJoin = PenLineJoin.Round,
                StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round
            };
            var drawing = new DrawingGroup();
            using (var dc = drawing.Open())
            {
                dc.DrawRoundedRectangle(tile, null, new Rect(0, 0, 100, 100), 22, 22);
                dc.DrawGeometry(null, pen, Geometry.Parse(
                    "M11,26 Q11,15 22,15 H39 Q42,15 44,18 L48,22 Q50,24 53,24 H78 " +
                    "Q89,24 89,35 V78 Q89,89 78,89 H22 Q11,89 11,78 Z"));
                var center = new Point(50, 56);
                dc.DrawEllipse(null, pen, center, 18.5, 18.5);
                for (int angle = 0; angle < 360; angle += 60)
                {
                    dc.PushTransform(new RotateTransform(angle, center.X, center.Y));
                    dc.DrawLine(pen, center, new Point(50, 30.5));
                    if (!small) dc.DrawEllipse(ink, null, new Point(50, 30.5), 3.45, 3.8);
                    dc.Pop();
                }
                dc.DrawEllipse(ink, null, center, 6, 6);
                if (!small) dc.DrawEllipse(tile, null, center, 2.45, 2.45);
            }
            var image = new DrawingImage(drawing);
            image.Freeze();
            return image;
        }
    }
}
