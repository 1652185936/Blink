using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Blink
{
    internal sealed partial class Panel
    {
        private readonly DispatcherTimer leaveDelay = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(55) };
        private int motionId;
        private readonly TranslateTransform slide = new TranslateTransform();
        private DockSide side;
        private Window strip;
        private bool draggingWindow, slidingOut, onEdge, edgeDisposed;
        private int busy;
        private Rect Bounds => new Rect(Window.Left, Window.Top, Window.Width, Window.Height);

        private void InitEdge()
        {
            if (Book.DisableDock || !Enum.TryParse(Book.DockEdge, out side) || !Enum.IsDefined(typeof(DockSide), side)) side = DockSide.None;
            root.RenderTransform = slide;
            Window.MouseEnter += (s,e) => {
                leaveDelay.Stop();
                if (slidingOut) AnimateEdge(false, () => { });
            };
            Window.MouseLeave += (s,e) => ScheduleHide();
            Window.Deactivated += (s,e) => ScheduleHide();
            Window.PreviewKeyDown += (s,e) => {
                leaveDelay.Stop();
                if (slidingOut) StopSlide();
            };
            Window.Activated += (s,e) => {
                if (side != DockSide.None && desktop != null) Window.Topmost = Book.Pinned;
            };
            Window.StateChanged += (s,e) => {
                if (Window.WindowState == WindowState.Normal) AlignEdge();
            };
            leaveDelay.Tick += (s,e) => {
                leaveDelay.Stop();
                if (Window.IsMouseOver || Mouse.Captured != null || Mouse.LeftButton == MouseButtonState.Pressed ||
                    Mouse.RightButton == MouseButtonState.Pressed) return;
                Retract();
            };
            Window.Closed += (s,e) => DisposeEdge();
        }

        private void ScheduleHide()
        {
            if (side == DockSide.None || draggingWindow || resizing || busy != 0 ||
                onEdge || slidingOut || !Window.IsVisible || edgeDisposed) return;
            if (!leaveDelay.IsEnabled) leaveDelay.Start();
        }

        private void StopSlide()
        {
            ++motionId;
            slidingOut = false;
            slide.BeginAnimation(TranslateTransform.XProperty,null);
            slide.BeginAnimation(TranslateTransform.YProperty,null);
            slide.X = slide.Y = 0;
        }

        private void AnimateEdge(bool hide, Action complete)
        {
            bool top = side == DockSide.Top;
            double distance = top ? -Window.Height : side == DockSide.Left ? -Window.Width : Window.Width;
            // A pointer reversal continues from the current visual position.
            double from = hide || slidingOut ? (top ? slide.Y : slide.X) : distance;
            double to = hide ? distance : 0;
            double ms = (hide ? 70 : 85) * Math.Abs((to - from) / distance);
            StopSlide();
            if (!SystemParameters.ClientAreaAnimation || ms < 1) {
                complete();
                return;
            }
            int thisMotion = motionId;
            slidingOut = hide;
            var animation = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms)) {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            animation.Completed += (s,e) => {
                if (thisMotion != motionId) return;
                StopSlide(); complete();
            };
            slide.BeginAnimation(top ? TranslateTransform.YProperty : TranslateTransform.XProperty,animation);
        }

        private void MovePanel(int clicks)
        {
            var before = Bounds;
            leaveDelay.Stop();
            StopSlide();
            draggingWindow = true;
            try {
                if (clicks == 2) Desktop.Dock(Window);
                else Window.DragMove();
            }
            finally { draggingWindow = false; }
            if (clicks == 2 || (Bounds.TopLeft - before.TopLeft).Length > 2)
                FinishMove(clicks != 2);
            else if (!Window.IsMouseOver) ScheduleHide();
        }

        internal void FinishMove(bool detect)
        {
            if (workArea == null) return;
            side = detect && !Book.DisableDock ? EdgeLayout.Detect(Bounds, workArea(Window)) : DockSide.None;
            Book.DockEdge = side == DockSide.None ? null : side.ToString();
            if (side == DockSide.None) {
                if (desktop != null) Desktop.Constrain(Window);
                if (desktop != null) Window.Topmost = Book.Pinned;
            } else {
                AlignEdge();
                if (!Window.IsMouseOver) ScheduleHide();
            }
            Changed(); Remember(); RequestFit();
        }

        private void AlignEdge()
        {
            if (side == DockSide.None || workArea == null || resizing || draggingWindow ||
                Window.WindowState != WindowState.Normal || !Window.IsLoaded) return;
            var area = workArea(Window);
            var snapped = EdgeLayout.Snap(Bounds,area,side);
            Position(Window,snapped);
            if (onEdge && strip != null) LayoutStrip(snapped,area);
        }

        private static void Position(Window w,Rect rect)
        {
            if (Math.Abs(w.Width-rect.Width) > .5) w.Width = rect.Width;
            if (Math.Abs(w.Height-rect.Height) > .5) w.Height = rect.Height;
            if (double.IsNaN(w.Left) || Math.Abs(w.Left-rect.Left) > .5) w.Left = rect.Left;
            if (double.IsNaN(w.Top) || Math.Abs(w.Top-rect.Top) > .5) w.Top = rect.Top;
        }

        private void LayoutStrip(Rect snapped, Rect area)
        {
            var rect = EdgeLayout.Strip(snapped,area,side);
            if (strip == null) {
                strip = new Window {
                    Title="闪记贴边", WindowStyle=WindowStyle.None, AllowsTransparency=true,
                    ShowActivated=false, ShowInTaskbar=false, Topmost=desktop!=null, Focusable=false,
                    ResizeMode=ResizeMode.NoResize, WindowStartupLocation=WindowStartupLocation.Manual,
                    Width=4, Height=4, Background=Ink("#02121315"), Cursor=Cursors.Hand
                };
                strip.MouseEnter += (s,e) => Reveal();
                strip.MouseLeftButtonDown += (s,e) => { e.Handled=true; Summon(); };
            }
            Position(strip,rect);
            bool top = side == DockSide.Top;
            strip.Content = new Border {
                Width = top ? Math.Min(60,rect.Width) : rect.Width,
                Height = top ? rect.Height : Math.Min(60,rect.Height),
                HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center,
                CornerRadius=new CornerRadius(2), Background=Accent, BorderBrush=Ink("#A0393020"),
                BorderThickness=new Thickness(.65), IsHitTestVisible=false
            };
        }

        internal void Retract()
        {
            leaveDelay.Stop();
            if (side == DockSide.None || slidingOut || onEdge || busy!=0 || composing ||
                draggingWindow || resizing || !Window.IsEnabled || !Window.IsVisible ||
                Window.WindowState!=WindowState.Normal || workArea==null) return;
            AlignEdge();
            Remember();
            if (!Save()) return;
            AnimateEdge(true, () => {
                onEdge=true;
                LayoutStrip(Bounds,workArea(Window));
                strip.Show();
                Window.Hide();
                if (desktop!=null) Window.Topmost=Book.Pinned;
            });
        }

        private void StopEdge()
        {
            leaveDelay.Stop(); StopSlide();
            onEdge=false;
            if (strip!=null && strip.IsVisible) strip.Hide();
        }

        // Hover is a preview: do not activate, clear search or replace the current editor.
        internal void Reveal()
        {
            if (!onEdge) return;
            StopEdge();
            Window.ShowActivated=false;
            if (desktop!=null) Window.Topmost=true;
            Window.Show();
            if (desktop!=null) Window.ShowActivated=true;
            AlignEdge(); RequestFit();
            AnimateEdge(false, () => { if (!Window.IsMouseOver) ScheduleHide(); });
        }

        private void BeginInteraction()
        {
            busy++;
            leaveDelay.Stop();
            if (slidingOut) StopSlide();
        }

        private void EndInteraction()
        {
            busy = Math.Max(0,busy-1);
            if (busy == 0 && !Window.IsMouseOver) ScheduleHide();
        }

        private T DuringInteraction<T>(Func<T> action)
        {
            BeginInteraction();
            try { return action(); }
            finally { EndInteraction(); }
        }

        private void DisposeEdge()
        {
            if (edgeDisposed) return;
            edgeDisposed=true;
            StopEdge();
            if (strip!=null) { strip.Close(); strip=null; }
            if (desktop!=null) Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChange;
        }

        private void OnDisplayChange(object sender, EventArgs e)
        {
            Window.Dispatcher.BeginInvoke(new Action(() => {
                if (edgeDisposed || side==DockSide.None) return;
                AlignEdge(); RequestFit();
            }));
        }
    }
}
