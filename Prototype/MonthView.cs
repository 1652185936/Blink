using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Blink
{
    internal sealed class MonthView : StackPanel
    {
        private readonly Action<DateTime> select;
        private static readonly Brush Ink = Brushes.White;
        private static readonly Brush Gold = new SolidColorBrush(Color.FromRgb(255, 212, 121));
        private static readonly Brush GoldHover = new SolidColorBrush(Color.FromRgb(255, 224, 157));
        private static readonly Brush GoldTarget = new SolidColorBrush(Color.FromRgb(255, 230, 174));
        private static readonly Brush Surface = Grey(35);
        private static readonly Brush Muted = Grey(151);
        private static readonly Brush Adjacent = Grey(134);
        private static readonly Brush Hover = Grey(48);
        private static readonly Brush Faint = Grey(84);
        private static readonly ControlTemplate HitArea = CreateTemplate();

        internal Action<Entry, DateTime> Dropped { get; set; }
        internal Action<Entry, DateTime> HoverDay { get; set; }

        internal MonthView(Action<DateTime> select)
        {
            this.select = select;
            UseLayoutRounding = true;
        }

        private static Brush Grey(byte value)
        {
            var brush = new SolidColorBrush(Color.FromRgb(value, value, (byte)(value + 3)));
            brush.Freeze();
            return brush;
        }

        private static ControlTemplate CreateTemplate()
        {
            var area = new FrameworkElementFactory(typeof(Border));
            area.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            area.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            return new ControlTemplate(typeof(Button)) { VisualTree = area };
        }

        private static TextBlock Label(string text, double size, Brush color, bool bold = false)
        {
            return new TextBlock
            {
                Style = null, Text = text, FontSize = size, Foreground = color,
                FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static Button ControlFor(FrameworkElement content, string tip, Action click, Action<bool> setHover)
        {
            var button = new Button
            {
                Style = null, Template = HitArea, Content = content,
                MinWidth = 0, MinHeight = 0, Padding = new Thickness(0),
                FocusVisualStyle = null, Cursor = System.Windows.Input.Cursors.Hand
            };
            AutomationProperties.SetName(button, tip);
            Action refresh = () => setHover(button.IsKeyboardFocused || button.IsMouseOver);
            button.MouseEnter += delegate { refresh(); };
            button.MouseLeave += delegate { refresh(); };
            button.GotKeyboardFocus += delegate { refresh(); };
            button.LostKeyboardFocus += delegate { refresh(); };
            button.Click += delegate { click(); };
            return button;
        }

        private static Button HeaderButton(UIElement content, double width, string tip, Action click, Brush background = null)
        {
            var face = new Border
            {
                Width = width, Height = 26, CornerRadius = new CornerRadius(6),
                Background = background, VerticalAlignment = VerticalAlignment.Center, Child = content
            };
            return ControlFor(face, tip, click, over => face.Background = over ? Hover : background);
        }

        private static Path Chevron(bool next)
        {
            return new Path
            {
                Style = null, Stroke = Brushes.Gainsboro, StrokeThickness = 1.5,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, Width = 12, Height = 14,
                Data = Geometry.Parse(next ? "M4,2 L9,7 L4,12" : "M8,2 L3,7 L8,12")
            };
        }

        internal void Render(DateTime selected, Func<DateTime, int> pending, Func<DateTime, int> total)
        {
            Children.Clear();
            selected = selected.Date;
            DateTime first = selected.AddDays(1 - selected.Day);
            DateTime today = DateTime.Today;
            var header = new Grid { Height = 32 };
            var title = Label(selected.Year + " 年 " + selected.Month + " 月", 14, Ink, true);
            title.HorizontalAlignment = HorizontalAlignment.Left;
            header.Children.Add(title);
            var nav = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var home = HeaderButton(Label("今天", 12, Brushes.Gainsboro), 46, "回到今天", () => select(DateTime.Today), Surface);
            home.Margin = new Thickness(0, 0, 6, 0);
            nav.Children.Add(home);
            var prev = HeaderButton(Chevron(false), 31, "上个月", () => select(selected.AddMonths(-1)));
            var next = HeaderButton(Chevron(true), 31, "下个月", () => select(selected.AddMonths(1)));
            if (first == DateTime.MinValue) prev.Visibility = Visibility.Hidden;
            if (first.Year == 9999 && first.Month == 12) next.Visibility = Visibility.Hidden;
            nav.Children.Add(prev);
            nav.Children.Add(next);
            header.Children.Add(nav);
            Children.Add(header);

            var week = new UniformGrid { Columns = 7, Rows = 1, Height = 21 };
            foreach (char day in "一二三四五六日") week.Children.Add(Label(day.ToString(), 11, Muted));
            Children.Add(week);

            int start = ((int)first.DayOfWeek + 6) % 7;
            int weeks = (start + DateTime.DaysInMonth(first.Year, first.Month) + 6) / 7;
            var days = new UniformGrid { Columns = 7, Rows = weeks, Height = 29 * weeks };
            for (int i = 0; i < weeks * 7; ++i)
            {
                long ticks = first.Ticks + (i - start) * TimeSpan.TicksPerDay;
                if (ticks < 0 || ticks > DateTime.MaxValue.Ticks)
                {
                    days.Children.Add(new Grid());
                    continue;
                }
                DateTime date = first.AddDays(i - start);
                days.Children.Add(DayButton(date, selected, today, pending(date), total(date)));
            }
            Children.Add(days);
        }

        private Button DayButton(DateTime date, DateTime selected, DateTime today, int pending, int total)
        {
            bool chosen = date == selected;
            bool current = date == today;
            Brush text = chosen ? Brushes.Black : current ? Gold : date.Month == selected.Month ? Ink : Adjacent;
            // Keep the entire grid cell clickable even between the date number and its dot.
            var cell = new Grid { IsHitTestVisible = false };
            var number = Label(date.Day.ToString(), 13, text, current || chosen);
            var disc = new Border
            {
                Width = 24, Height = 24, Margin = new Thickness(0, 0, 0, 4), CornerRadius = new CornerRadius(12),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Background = chosen ? Gold : Brushes.Transparent,
                Child = number
            };
            cell.Children.Add(disc);
            if (total > 0)
            {
                cell.Children.Add(new Ellipse
                {
                    Style = null, Width = 3, Height = 3, Margin = new Thickness(0, 0, 0, 1),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
                    Fill = pending > 0 ? Gold : Faint
                });
            }
            string tip = date.ToString("yyyy 年 M 月 d 日") + (current ? "（今天）" : "") +
                (total == 0 ? "，没有待办" : "，共 " + total + " 条，" + pending + " 条未完成");
            var normal = disc.Background;
            bool hovering = false;
            bool targeting = false;
            Action paint = () =>
            {
                // A drop destination fills the cell, while selection stays circular.
                disc.Background = targeting ? GoldTarget : hovering ? (chosen ? GoldHover : Hover) : normal;
                disc.Width = targeting ? double.NaN : 24;
                disc.HorizontalAlignment = targeting ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
                disc.Margin = targeting ? new Thickness(2, 0, 2, 4) : new Thickness(0, 0, 0, 4);
                disc.CornerRadius = new CornerRadius(targeting ? 7 : 12);
                number.Foreground = targeting ? Brushes.Black : text;
                number.FontWeight = targeting || current || chosen ? FontWeights.SemiBold : FontWeights.Normal;
            };
            var button = ControlFor(cell, tip, () => select(date), over => { hovering = over; paint(); });
            button.Tag = date.Date;
            button.AllowDrop = true;
            Action<bool> setTarget = active =>
            {
                if (targeting == active) return;
                targeting = active;
                paint();
            };
            DragEventHandler preview = (sender, e) =>
            {
                Entry item = ReadDrag(e);
                bool entered = !targeting && item != null;
                setTarget(item != null);
                if (item == null) return;
                e.Effects = DragDropEffects.Move;
                e.Handled = true;
                if (entered) HoverDay?.Invoke(item, date.Date);
            };
            button.DragEnter += preview;
            button.DragOver += preview;
            button.DragLeave += delegate { setTarget(false); };
            button.Drop += (sender, e) =>
            {
                setTarget(false);
                Entry item = ReadDrag(e);
                if (item == null) return;
                e.Handled = true;
                e.Effects = DragDropEffects.Move;
                Dropped(item, date.Date);
            };
            return button;
        }

        private Entry ReadDrag(DragEventArgs e)
        {
            if (Dropped == null || (e.AllowedEffects & DragDropEffects.Move) == 0 ||
                !e.Data.GetDataPresent(typeof(Entry))) return null;
            return e.Data.GetData(typeof(Entry)) as Entry;
        }
    }
}
