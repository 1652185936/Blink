using System;
using System.Windows;

namespace Blink
{
    internal enum DockSide { None, Left, Right, Top }

    internal static class EdgeLayout
    {
        // All rectangles are in screen DIPs. The shadow belongs to the window,
        // but only the inset frame should trigger docking or leave a hover strip.
        private const double Shadow = 10;
        private const double Reach = 14;
        private const double StripSize = 4;

        internal static DockSide Detect(Rect bounds, Rect area)
        {
            if (bounds.IsEmpty || area.IsEmpty) return DockSide.None;
            Rect frame = Rect.Inflate(bounds, -Shadow, -Shadow);
            if (frame.IsEmpty || !frame.IntersectsWith(area)) return DockSide.None;

            DockSide side = DockSide.None;
            double nearest = double.PositiveInfinity;
            void Consider(DockSide candidate, double gap)
            {
                // A negative gap is an overshoot. At corners, compare actual
                // distances to the edges and keep the first side on a tie.
                if (gap > Reach || Math.Abs(gap) >= nearest) return;
                nearest = Math.Abs(gap);
                side = candidate;
            }
            Consider(DockSide.Left, frame.Left - area.Left);
            Consider(DockSide.Right, area.Right - frame.Right);
            Consider(DockSide.Top, frame.Top - area.Top);
            return side;
        }

        internal static Rect Snap(Rect bounds, Rect area, DockSide side)
        {
            if (side == DockSide.None || bounds.IsEmpty || area.IsEmpty) return bounds;

            // On the docked axis both shadows can extend off screen. Keep the
            // full window, including its shadow, inside the other axis.
            if (side == DockSide.Top)
            {
                double width = Math.Min(bounds.Width, area.Width);
                double left = Math.Max(area.Left, Math.Min(bounds.Left, area.Right - width));
                return new Rect(left, area.Top - Shadow, width, Math.Min(bounds.Height, area.Height + 2 * Shadow));
            }
            double w = Math.Min(bounds.Width, area.Width + 2 * Shadow);
            double h = Math.Min(bounds.Height, area.Height);
            double x = side == DockSide.Left ? area.Left - Shadow : area.Right + Shadow - w;
            double y = Math.Max(area.Top, Math.Min(bounds.Top, area.Bottom - h));
            return new Rect(x, y, w, h);
        }

        internal static Rect Strip(Rect snapped, Rect area, DockSide side)
        {
            if (side == DockSide.None || snapped.IsEmpty || area.IsEmpty) return Rect.Empty;
            Rect visible = Rect.Intersect(Rect.Inflate(snapped, -Shadow, -Shadow), area);
            if (visible.IsEmpty || visible.Width <= 0 || visible.Height <= 0) return Rect.Empty;
            if (side == DockSide.Top)
                return new Rect(visible.Left, area.Top, visible.Width, Math.Min(StripSize, area.Height));

            double width = Math.Min(StripSize, area.Width);
            double x = side == DockSide.Left ? area.Left : area.Right - width;
            return new Rect(x, visible.Top, width, visible.Height);
        }
    }
}
