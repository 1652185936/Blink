using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Blink
{
    internal sealed partial class Panel
    {
        private bool dragCalendar;
        private Border insertion;
        private DateTime lastAutoScroll;
        private Entry AsEntry(DragEventArgs args)
        {
            if (!args.Data.GetDataPresent(typeof(Entry))) return null;
            Entry item = args.Data.GetData(typeof(Entry)) as Entry;
            return item != null && Book.Items.Contains(item) ? item : null;
        }

        void WireDragCalendar()
        {
            var button = Btn("Calendar");
            button.AllowDrop = true;
            button.DragOver += (s,e) => {
                var item = AsEntry(e);
                if (item == null) return;
                e.Effects = DragDropEffects.Move; e.Handled = true;
                if (!calendarOpen && !dragCalendar) {
                    dragCalendar = true;
                    var groups = ShelfItems(Shelf.Inbox).ToLookup(DateOf);
                    month.Render(DateOf(item), d=>groups[d].Count(x=>!x.Done), d=>groups[d].Count());
                    Get<TextBlock>("DayLabel").Text = "拖到日期上安排";
                    Show("Dates", true);
                    RequestFit();
                }
                Get<ScrollViewer>("Scroll").ScrollToTop();
            };
            var scroll = Get<ScrollViewer>("Scroll");
            scroll.AllowDrop = true;
            scroll.PreviewDragOver += (s,e) => {
                if (AsEntry(e)==null || (DateTime.UtcNow-lastAutoScroll).TotalMilliseconds<55) return;
                double y=e.GetPosition(scroll).Y;
                if (y < 19) scroll.ScrollToVerticalOffset(scroll.VerticalOffset-14);
                else if (y > scroll.ActualHeight-19) scroll.ScrollToVerticalOffset(scroll.VerticalOffset+14);
                lastAutoScroll=DateTime.UtcNow;
            };
        }

        void MoveToDay(Entry item, DateTime day)
        {
            if (!Book.Items.Contains(item) || DateOf(item)==day.Date) return;
            string old = item.Day;
            item.Day = DayKey(day);
            if (editing==item) { selected = day; explicitDate = true; AssignLabel(); }
            Changed();
            if (Save()) OfferDateUndo(item,old,item.Time);
            RefreshList(false,item); FocusInput();
        }

        internal void Reorder(Entry item, Entry destination, bool after)
        {
            if (item==null || destination==null || item==destination ||
                !Book.Items.Contains(destination) || !Book.Items.Remove(item)) return;
            int target = Book.Items.IndexOf(destination) + (after ? 1 : 0);
            Book.Items.Insert(target,item);
            Changed(); Save(); RefreshList(false,item); FocusInput();
        }

        void WireRowDrag(Grid row, Border text, Entry item)
        {
            var marker = new Border { Height=2, Background=Accent, CornerRadius=new CornerRadius(1),
                IsHitTestVisible=false, Margin=new Thickness(12,0,6,0), Visibility=Visibility.Collapsed };
            Grid.SetRow(marker,1);
            Grid.SetRowSpan(marker,3);
            bool BelowMiddle(double y) => y >= (row.ActualHeight+row.RowDefinitions[0].ActualHeight)/2;
            row.Children.Add(marker);
            Point? down = null;
            text.MouseLeftButtonDown += (s,e) => {
                down=e.GetPosition(text); text.CaptureMouse(); e.Handled=true;
            };
            text.LostMouseCapture += (s,e) => down=null;
            text.MouseLeftButtonUp += (s,e) => {
                bool click = down.HasValue || e.MouseDevice.LeftButton == MouseButtonState.Released;
                down=null; text.ReleaseMouseCapture();
                if (click) BeginEdit(item);
                e.Handled=true;
            };
            text.MouseMove += (s,e) => {
                if (down == null || e.LeftButton!=MouseButtonState.Pressed) return;
                Vector delta=e.GetPosition(text)-down.Value;
                if (Math.Abs(delta.X)<SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(delta.Y)<SystemParameters.MinimumVerticalDragDistance) return;
                down=null; text.ReleaseMouseCapture();
                text.Opacity=.52;
                DrawCalendarGlyph(true);
                try { DuringInteraction(() => DragDrop.DoDragDrop(text,new DataObject(typeof(Entry),item),DragDropEffects.Move)); }
                finally {
                    text.Opacity=1; DrawCalendarGlyph();
                    if (insertion!=null) insertion.Visibility=Visibility.Collapsed;
                    if (dragCalendar) { dragCalendar=false; Show("Dates",calendarOpen); RequestFit(); }
                }
            };
            row.AllowDrop=true;
            row.DragOver += (s,e) => {
                Entry from=AsEntry(e);
                bool ok=from!=null && from!=item;
                e.Effects=ok ? DragDropEffects.Move : DragDropEffects.None;
                e.Handled=true;
                if (insertion!=null && insertion!=marker) insertion.Visibility=Visibility.Collapsed;
                marker.Visibility=ok ? Visibility.Visible : Visibility.Collapsed;
                marker.VerticalAlignment=BelowMiddle(e.GetPosition(row).Y) ? VerticalAlignment.Bottom : VerticalAlignment.Top;
                insertion=marker;
            };
            row.DragLeave += (s,e) => marker.Visibility=Visibility.Collapsed;
            row.Drop += (s,e) => {
                marker.Visibility=Visibility.Collapsed;
                var from=AsEntry(e);
                if (from==null || from==item) return;
                e.Effects=DragDropEffects.Move; e.Handled=true;
                Reorder(from,item,BelowMiddle(e.GetPosition(row).Y));
            };
        }
    }
}
