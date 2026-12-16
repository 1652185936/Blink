using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Blink
{
    internal sealed partial class Panel
    {
        private ScheduleMatch inferred;
        private bool ignoreSchedule, explicitDate, clearTime;
        private string originalMatch, ignoredSource;
        private readonly DispatcherTimer undoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };

        private void RequestFit()
        {
            if (fitPending || resizing || draggingWindow || !ready) return;
            fitPending = true;
            Window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => {
                fitPending = false;
                if (!Window.IsVisible || resizing || draggingWindow || Window.WindowState != WindowState.Normal) return;
                var scroll = Get<ScrollViewer>("Scroll");
                double outside = Window.ActualHeight - scroll.ActualHeight;
                double needed = Math.Ceiling(outside + Get<StackPanel>("ContentStack").DesiredSize.Height + 1);
                double height = Math.Max(outside + 58, Book.ManualHeight ?? needed);
                double bottom = Window.Top + Window.Height;
                if (workArea != null)
                {
                    var area = workArea(Window);
                    height = Math.Min(height, area.Height);
                    bottom = Math.Min(area.Bottom, Math.Max(area.Top + height, bottom));
                }
                if (side != DockSide.Top && Math.Abs(bottom - height - Window.Top) > 1.1) Window.Top = bottom - height;
                if (Math.Abs(height - Window.Height) > 1.1) Window.Height = height;
                AlignEdge();
            }));
        }

        private DateTime ScheduledDay()
        {
            return inferred != null && inferred.HasDate && !explicitDate ? inferred.Day.Date : selected.Date;
        }

        private void CheckSchedule()
        {
            var hit = Book.DisableDates ? null : ScheduleParser.Parse(input.Text,DateTime.Now);
            if (hit == null || ignoredSource != hit.Source) ignoreSchedule = false;
            if (editing != null && hit?.Source == originalMatch) hit = null;
            inferred = ignoreSchedule ? null : hit;
            if (input.Text.Length == 0) { ignoredSource = null; ignoreSchedule = false; }
            AssignLabel();
        }

        private void WireDateActions()
        {
            Click("IgnoreDate", () => {
                if (inferred != null) {
                    ignoredSource = inferred.Source;
                    ignoreSchedule = true;
                    inferred = null;
                }
                else if (editing != null) clearTime = true;
                AssignLabel(); FocusInput();
            });
            undoTimer.Tick += (s,e) => {
                undoTimer.Stop();
                messageAction = null;
                Show("Banner",false);
            };
        }

        private void OfferDateUndo(Entry item, string previous, string time)
        {
            string date = DateOf(item).ToString("M月d日") + (item.Time == null ? "" : " " + item.Time);
            Notice("已安排到 " + date, "撤销安排", () => {
                item.Day = previous; item.Time = time;
                if (editing==item || (calendarOpen && input.Text.Length == 0 && editing == null)) selected = DateOf(item);
                AssignLabel(); Changed(); Save(); RefreshList(false,item); FocusInput();
            });
        }
    }
}
