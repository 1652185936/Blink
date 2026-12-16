using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Blink
{
    public sealed class Desktop : IDisposable
    {
        private int hotkeyId = 0x504C;
        private const int WmHotkey = 0x0312;
        private const uint ModNoRepeat = 0x4000;
        private const double Inset = 16;

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hwnd, int id);

        private readonly HwndSource source;
        private readonly Action summon;
        private readonly Forms.NotifyIcon tray;
        private readonly Drawing.Icon icon;
        private readonly System.IO.Stream iconStream;
        private bool disposed;

        public bool HotkeyReady { get; private set; }

        public Desktop(Window owner, Action summon, Action trayMenu, string shortcut)
        {
            this.summon = summon;
            source = HwndSource.FromHwnd(new WindowInteropHelper(owner).Handle);
            if (source == null)
                throw new InvalidOperationException("请在窗口初始化后创建桌面入口。");

            iconStream = Mascot.OpenIcon();
            icon = new Drawing.Icon(iconStream, Forms.SystemInformation.SmallIconSize);
            source.AddHook(OnMessage);
            ChangeHotkey(shortcut);
            tray = new Forms.NotifyIcon
            {
                Icon = icon,
                Text = Program.DisplayName,
                Visible = true
            };
            tray.MouseClick += delegate(object sender, Forms.MouseEventArgs e)
            {
                if (e.Button == Forms.MouseButtons.Left) summon();
            };
            tray.MouseUp += (s,e) => { if (e.Button == Forms.MouseButtons.Right && !disposed) trayMenu(); };
        }

        internal bool ChangeHotkey(string shortcut)
        {
            KeyGesture gesture;
            if (!Preferences.ReadShortcut(shortcut, out gesture)) return false;
            int next = hotkeyId == 0x504C ? 0x504D : 0x504C;
            if (!RegisterHotKey(source.Handle,next,(uint)gesture.Modifiers | ModNoRepeat,
                (uint)KeyInterop.VirtualKeyFromKey(gesture.Key))) return false;
            if (HotkeyReady) UnregisterHotKey(source.Handle,hotkeyId);
            hotkeyId = next;
            HotkeyReady = true;
            return true;
        }

        private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == WmHotkey && wParam == (IntPtr)hotkeyId && HotkeyReady)
            {
                handled = true;
                summon();
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (!source.IsDisposed)
            {
                if (HotkeyReady) UnregisterHotKey(source.Handle, hotkeyId);
                source.RemoveHook(OnMessage);
            }
            HotkeyReady = false;
            tray.Visible = false;
            tray.Dispose();
            icon.Dispose();
            iconStream.Dispose();
        }

        public static void Place(Window w, double left, double top)
        {
            var dpi = VisualTreeHelper.GetDpi(w);
            bool restore = !double.IsNaN(left) && !double.IsNaN(top);
            var screen = restore
                ? Forms.Screen.FromRectangle(new Drawing.Rectangle(
                    (int)Math.Round(left * dpi.DpiScaleX), (int)Math.Round(top * dpi.DpiScaleY),
                    (int)Math.Ceiling(w.Width * dpi.DpiScaleX), (int)Math.Ceiling(w.Height * dpi.DpiScaleY)))
                : Forms.Screen.FromPoint(Forms.Cursor.Position);
            Fit(w, ScreenBounds(screen, dpi), restore ? left : double.NaN, restore ? top : double.NaN);
        }

        private static Rect ScreenBounds(Forms.Screen screen, DpiScale dpi)
        {
            // Screen uses device pixels, while WPF stores window bounds in DIPs.
            var area = screen.WorkingArea;
            return new Rect(area.Left / dpi.DpiScaleX, area.Top / dpi.DpiScaleY,
                area.Width / dpi.DpiScaleX, area.Height / dpi.DpiScaleY);
        }

        public static Rect WorkArea(Window w)
        {
            var screen = Forms.Screen.FromHandle(new WindowInteropHelper(w).Handle);
            return ScreenBounds(screen, VisualTreeHelper.GetDpi(w));
        }

        internal static void CenterDialog(Window dialog, Rect area, double width, double height)
        {
            dialog.WindowStartupLocation = WindowStartupLocation.Manual;
            dialog.Width = Math.Min(area.Width, width);
            dialog.Height = Math.Min(area.Height, height);
            dialog.Left = area.Left + (area.Width - dialog.Width) / 2;
            dialog.Top = area.Top + (area.Height - dialog.Height) / 2;
        }

        public static void Dock(Window w)
        {
            Fit(w, WorkArea(w), double.NaN, double.NaN);
        }

        public static void Constrain(Window w)
        {
            Fit(w, WorkArea(w), w.Left, w.Top);
        }

        public static double SpaceAbove(Window w)
        {
            return Math.Max(0, w.Top - WorkArea(w).Top);
        }

        private static void Fit(Window w, Rect area, double left, double top)
        {
            if (w.Width > area.Width) w.Width = area.Width;
            if (w.Height > area.Height) w.Height = area.Height;
            double maxLeft = area.Right - w.Width;
            double maxTop = area.Bottom - w.Height;
            if (!w.IsLoaded) w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = Math.Max(area.Left, double.IsNaN(left) ? maxLeft - Inset : Math.Min(maxLeft, left));
            w.Top = Math.Max(area.Top, double.IsNaN(top) ? maxTop - Inset : Math.Min(maxTop, top));
        }
    }
}
