using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Blink
{
    internal sealed partial class Panel
    {
        const string ListMark="M2,3 H4 M7,3 H14 M2,8 H4 M7,8 H14 M2,13 H4 M7,13 H14";
        const string StarMark="M8,1.1 L10.1,5.6 15,6.2 11.4,9.6 12.4,14.5 8,12.1 3.6,14.5 4.6,9.6 1,6.2 5.9,5.6 Z";
        const string ArchiveMark="M1.5,2.2 H14.5 V5.5 H1.5 Z M2.7,5.5 V13.7 H13.3 V5.5 M6.3,8.4 H9.7";
        const string TrashMark="M1.5,4 H14.5 M5.4,4 V1.8 H10.6 V4 M3.1,4 L4,14 H12 L12.9,4 M6.6,7 V11 M9.4,7 V11";
        const string SettingsMark="M6,2.7 L6.6,1 H9.4 L10,2.7 L11.6,3.6 L13.4,3.3 L14.8,5.8 L13.6,7.2 V8.8 L14.8,10.2 L13.4,12.7 L11.6,12.4 L10,13.3 L9.4,15 H6.6 L6,13.3 L4.4,12.4 L2.6,12.7 L1.2,10.2 L2.4,8.8 V7.2 L1.2,5.8 L2.6,3.3 L4.4,3.6 Z M10.4,8 A2.4,2.4 0 1 1 5.6,8 A2.4,2.4 0 1 1 10.4,8";
        const string ExitMark="M8,1.2 V7 M4.5,3.5 A6,6 0 1 0 11.5,3.5";

        Brush MenuInk => (Brush)root.Resources["Icon"];

        static Path MenuGlyph(string data, Brush color) => new Path {
            Width=16, Height=16, Stroke=color, StrokeThickness=1.35, StrokeLineJoin=PenLineJoin.Round,
            StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round, Data=Geometry.Parse(data)
        };

        ContextMenu NewMenu()
        {
            var menu=new ContextMenu();
            PrepareMenu(menu);
            return menu;
        }

        void PrepareMenu(ContextMenu menu)
        {
            // Draw the entire surface. The Windows template paints an extra gutter behind the items.
            menu.Template=(ControlTemplate)root.Resources["MenuSurface"];
            menu.OverridesDefaultStyle=true;
            menu.HasDropShadow=false;
            menu.FocusVisualStyle=null;
            menu.UseLayoutRounding=true;
            menu.SnapsToDevicePixels=true;
            menu.FontFamily=(FontFamily)root.GetValue(TextBlock.FontFamilyProperty);
            menu.FontSize=13.5;
            menu.MinWidth=166;
            menu.Padding=new Thickness(5);
            menu.Background=lightMode?Brushes.White:Ink("#212328");
            menu.BorderBrush=lightMode?Line:Ink("#3D4047");
            menu.Foreground=Light;
            menu.Resources["Selected"]=lightMode?Surface:Ink("#30333A");
            menu.Resources["MenuQuiet"]=Quiet;
            menu.Resources["Quiet"]=Quiet;
            menu.Resources[typeof(ScrollBar)]=root.Resources[typeof(ScrollBar)];
            bool active=false;
            void hold() { if (!active) { active=true; BeginInteraction(); } }
            if (menu.IsOpen) hold();
            menu.Opened+=(s,e)=>hold();
            menu.Closed+=(s,e)=>{ if (active) { active=false; EndInteraction(); } };
        }

        void StyleChoice(MenuItem item)
        {
            item.FocusVisualStyle=null;
            item.OverridesDefaultStyle=true;
            item.Foreground=Light;
            item.Template=(ControlTemplate)root.Resources["MenuChoice"];
            item.HorizontalAlignment=HorizontalAlignment.Stretch;
        }

        MenuItem AddChoice(ContextMenu menu, string title, Action action)
        {
            var item=new MenuItem {Header=title};
            StyleChoice(item);
            if (action!=null) item.Click+=(s,e)=>action();
            menu.Items.Add(item);
            return item;
        }

        void AddDivider(ContextMenu menu)
        {
            var divider=new Separator();
            StyleDivider(menu,divider);
            menu.Items.Add(divider);
        }

        void StyleDivider(ContextMenu menu, Separator divider)
        {
            divider.Template=(ControlTemplate)root.Resources["MenuDivider"];
            divider.OverridesDefaultStyle=true;
            divider.Margin=new Thickness(9,4,9,4);
            divider.Background=menu.BorderBrush;
            divider.IsHitTestVisible=false;
        }

        void AddSettingsChoice(ContextMenu menu, Action open)
        {
            var choice=AddChoice(menu,"设置",open);
            choice.Icon=MenuGlyph(SettingsMark,MenuInk);
            choice.InputGestureText="Ctrl+,";
        }

        static void OpenMenu(ContextMenu menu, FrameworkElement anchor, bool alignRight=false, bool above=false)
        {
            menu.PlacementTarget=anchor;
            menu.Placement=PlacementMode.Custom;
            menu.CustomPopupPlacementCallback=(popup,target,offset)=>{
                // Six DIPs of the popup are outside the visible panel, reserved for its shadow.
                double left=alignRight?target.Width-popup.Width+6:-6;
                var below=new CustomPopupPlacement(new Point(left,target.Height-2),PopupPrimaryAxis.Horizontal);
                var top=new CustomPopupPlacement(new Point(left,2-popup.Height),PopupPrimaryAxis.Horizontal);
                return above?new[]{top,below}:new[]{below,top};
            };
            menu.IsOpen=true;
        }

        internal ContextMenu TrayMenu()
        {
            var menu=NewMenu();
            var open=AddChoice(menu,"打开 "+Program.DisplayName,Summon);
            open.Icon=new Image {Source=Mascot.Face, Width=16,Height=16};
            open.FontWeight=FontWeights.SemiBold;
            AddSettingsChoice(menu,()=>{Summon();OpenSettings();});
            AddDivider(menu);
            var quit=AddChoice(menu,"退出闪记",()=>{settingsWindow?.Close();Window.Close();});
            quit.Icon=MenuGlyph(ExitMark,MenuInk);
            return menu;
        }

        private ContextMenu trayPopup;
        private void ShowTrayMenu()
        {
            if (trayPopup!=null) trayPopup.IsOpen=false;
            var menu=trayPopup=TrayMenu();
            menu.Placement=PlacementMode.MousePoint;
            menu.Closed+=(s,e)=>{if (trayPopup==menu) trayPopup=null;};
            menu.IsOpen=true;
            // A tray menu has no visible placement target when the window is hidden.
            // Make it the foreground popup so an outside click dismisses it.
            if (PresentationSource.FromVisual(menu) is HwndSource host) SetForegroundWindow(host.Handle);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);
    }
}
