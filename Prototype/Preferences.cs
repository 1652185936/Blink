using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Blink
{
    internal static class Preferences
    {
        internal const string DefaultKey = "Ctrl+Alt+Space";
        private const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunName = "1652185936.Blink";
        private static string Command => "\"" + System.Windows.Forms.Application.ExecutablePath + "\"";

        internal static bool ReadShortcut(string value, out KeyGesture gesture)
        {
            gesture = null;
            try {
                var key = new KeyGestureConverter().ConvertFromInvariantString(value ?? DefaultKey) as KeyGesture;
                if (key == null || key.Key == Key.None || KeyInterop.VirtualKeyFromKey(key.Key)==0 ||
                    (key.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0) return false;
                gesture=key;
                return true;
            }
            catch (Exception) { return false; }
        }

        internal static bool IsLight(string mode)
        {
            if (mode != "System") return mode == "Light";
            try {
                return Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme", 1), 1);
            }
            catch (Exception) { return false; }
        }

        internal static bool Startup(out bool silent)
        {
            var value = Registry.GetValue(@"HKEY_CURRENT_USER\" + RunPath, RunName, null) as string;
            silent = string.Equals(value,Command+" --silent",StringComparison.OrdinalIgnoreCase);
            return silent || string.Equals(value,Command,StringComparison.OrdinalIgnoreCase);
        }

        internal static void SetStartup(bool enabled, bool silent)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunPath))
            {
                if (enabled) key.SetValue(RunName, Command+(silent?" --silent":""), RegistryValueKind.String);
                else if (Startup(out _)) key.DeleteValue(RunName,false);
            }
        }
    }

    internal sealed partial class Panel
    {
        private Brush Light, Quiet, Accent, Highlight, Line, FocusLine, Surface, SelectedColor, WarningInk, IdleButton;
        private bool lightMode;
        private double BodySize => Book.TextSize >= 12 && Book.TextSize <= 22 ? Book.TextSize : 15;

        private void ApplyAppearance()
        {
            lightMode = Preferences.IsLight(Book.Theme);
            var palette = root.Resources;
            Brush tone(string night,string day) => Ink(lightMode ? day : night);
            Light = tone("#F2F2F3","#1E2024");
            Quiet = tone("#A1A3AC","#666970");
            Line = tone("#383A40","#DDDFE3");
            FocusLine = tone("#57595E","#BFC2CA");
            SelectedColor = tone("#393C43","#E5E6EA");
            Surface = tone("#1E2024","#F0F1F4");
            WarningInk = tone("#FF9694","#B31B22");
            IdleButton = tone("#FFFFFF","#8B8F97");
            switch (Book.AccentColor) {
                case "Mint": Highlight=Ink("#78E5BA"); Accent=lightMode?Ink("#00674E"):Highlight; break;
                case "Blue": Highlight=Ink("#8BC3FF"); Accent=lightMode?Ink("#165FAD"):Highlight; break;
                case "Lilac": Highlight=Ink("#C3ADFF"); Accent=lightMode?Ink("#7245AF"):Highlight; break;
                default: Highlight=Ink("#FFD479"); Accent=lightMode?Ink("#885000"):Highlight; break;
            }
            palette["Page"]=tone("#121315","#FCFCFD");
            palette["Icon"]=tone("#C1C3C8","#545960");
            palette["HoverInk"]=lightMode ? Brushes.Black : Brushes.White;
            palette["OnAccent"]=Ink("#131416");
            palette["Accent"]=Accent; palette["Text"]=Light; palette["Quiet"]=Quiet;
            palette["Line"]=Line; palette["Selected"]=SelectedColor; palette["Surface"]=Surface;
            palette["Fill"]=Highlight;
            Window.Opacity=Book.Opacity>=.5 && Book.Opacity<=1 ? Book.Opacity : 1;
            input.FontSize=Get<System.Windows.Controls.TextBlock>("Hint").FontSize=BodySize;
            // Round the original text viewport up to a whole line at the current type size.
            input.MaxLines=(int)Math.Ceiling(112 / (input.FontFamily.LineSpacing * input.FontSize));
            Get<System.Windows.Controls.Border>("Composer").BorderBrush=input.IsKeyboardFocused ? FocusLine : Line;
            if (month==null) return;
            month.SetPalette(lightMode, Light, Accent, Highlight);
            DrawPin(); DrawCalendarGlyph();
            Get<System.Windows.Shapes.Ellipse>("SendCircle").Fill = Btn("Submit").IsEnabled ? Highlight : IdleButton;
            RefreshList(false);
            RequestFit();
        }
        private void OnPreferenceChange(object sender, UserPreferenceChangedEventArgs e)
        {
            if (Book.Theme!="System") return;
            Window.Dispatcher.BeginInvoke(new Action(()=>{
                if (edgeDisposed || Preferences.IsLight(Book.Theme)==lightMode) return;
                FinishStep(true);
                ApplyAppearance();
                if (settingsWindow!=null) RefreshSettings();
            }));
        }
    }
}
