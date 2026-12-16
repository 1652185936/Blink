using System;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Blink
{
    internal sealed partial class Panel
    {
        private Window settingsWindow;
        private StackPanel settingsBody, settingsTabs;
        private TextBlock settingsStatus;
        private int settingsPage;
        private Button recording;

        private void OpenSettings()
        {
            if (detailWindow!=null) { detailWindow.Activate(); return; }
            if (settingsWindow!=null) { settingsWindow.Activate(); return; }
            FinishStep(true);
            var window = CreateSettings();
            window.Owner = Window;
            DuringInteraction(() => window.ShowDialog());
            FocusInput();
        }

        internal Window CreateSettings(Rect? workBounds=null)
        {
            settingsPage = 0;
            var area=workBounds ?? Desktop.WorkArea(Window);
            var shell = new DockPanel { Margin=new Thickness(30,16,30,12) };
            var surface = new Grid();
            surface.Children.Add(shell);
            var frame = new Border {Margin=new Thickness(8),CornerRadius=new CornerRadius(18),BorderThickness=new Thickness(1),Child=surface,
                Effect=new System.Windows.Media.Effects.DropShadowEffect{Opacity=.3,BlurRadius=9,ShadowDepth=2}};
            frame.SetResourceReference(Border.BackgroundProperty,"Page");
            frame.SetResourceReference(Border.BorderBrushProperty,"Line");
            var win = settingsWindow = new Window {
                Title="闪记设置", ResizeMode=ResizeMode.CanResize, ShowInTaskbar=false,
                MinWidth=Math.Min(440,area.Width),MinHeight=Math.Min(340,area.Height),
                WindowStyle=WindowStyle.None, AllowsTransparency=true, Background=Brushes.Transparent,Content=frame,
                FontFamily=root.GetValue(TextBlock.FontFamilyProperty) as FontFamily, FontSize=16, UseLayoutRounding=true
            };
            Desktop.CenterDialog(win,area,640,580);
            win.Resources.MergedDictionaries.Add(root.Resources);
            var grip = new Thumb { Tag="SettingsResize", Width=21, Height=21, Margin=new Thickness(0,0,5,5),
                HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,
                Template=(ControlTemplate)root.Resources["SettingsResize"],Cursor=Cursors.SizeNWSE,Focusable=false };
            AutomationProperties.SetName(grip,"调整设置窗口大小");
            grip.DragDelta+=(s,e)=>{
                win.Width=Math.Max(win.MinWidth,win.Width+e.HorizontalChange);
                win.Height=Math.Max(win.MinHeight,win.Height+e.VerticalChange);
            };
            surface.Children.Add(grip);
            var heading = new DockPanel { Background=Brushes.Transparent, Height=54 };
            heading.MouseLeftButtonDown+=(s,e)=>{ if(e.LeftButton==MouseButtonState.Pressed) win.DragMove(); };
            var close = ActionButton("关闭",()=>win.Close());
            close.Margin=new Thickness(0,0,-8,0);
            close.Content = new Path {Data=Geometry.Parse("M1,1 L13,13 M13,1 L1,13")};
            DockPanel.SetDock(close,Dock.Right); heading.Children.Add(close);
            var title=new TextBlock{Text="设置",FontWeight=FontWeights.SemiBold,FontSize=23,VerticalAlignment=VerticalAlignment.Center};
            title.SetResourceReference(TextBlock.ForegroundProperty,"Text");
            heading.Children.Add(title);
            DockPanel.SetDock(heading,Dock.Top);shell.Children.Add(heading);
            settingsTabs=new StackPanel {Orientation=Orientation.Horizontal, Margin=new Thickness(0,4,0,8)};
            DockPanel.SetDock(settingsTabs,Dock.Top);shell.Children.Add(settingsTabs);
            var footer=new DockPanel{Height=44};
            var version=typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion;
            var about=ActionButton("闪记 Blink   v"+version,null);
            var signature=new StackPanel { Orientation=Orientation.Horizontal };
            signature.Children.Add(new Image { Source=Mascot.Face, Width=21, Height=21, Margin=new Thickness(0,0,7,0) });
            signature.Children.Add(new TextBlock { Text=(string)about.Content, VerticalAlignment=VerticalAlignment.Center });
            about.Content=signature;
            about.Click+=(s,e)=>OpenMenu(VersionMenu(),about,alignRight:true,above:true);
            about.SetResourceReference(Control.ForegroundProperty,"Quiet");
            about.FontSize=13;
            DockPanel.SetDock(about,Dock.Right);footer.Children.Add(about);
            settingsStatus = new TextBlock {FontSize=13,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap,MaxHeight=44};
            footer.Children.Add(settingsStatus);
            DockPanel.SetDock(footer,Dock.Bottom);shell.Children.Add(footer);
            settingsBody = new StackPanel {Margin=new Thickness(0,2,5,0)};
            shell.Children.Add(new ScrollViewer{Tag="SettingsScroll",Content=settingsBody,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false});
            win.PreviewKeyDown += SettingsKey;
            win.Deactivated += (s,e)=>CancelRecording();
            win.Closed += (s,e)=> {
                win.Resources.MergedDictionaries.Clear();
                accountInputs=null; refreshAccountPage=null;
                settingsWindow=null; settingsBody=null; settingsTabs=null;settingsStatus=null;recording=null;
            };
            RefreshSettings();
            return win;
        }

        private void Status(string text, bool error=false)
        {
            if (settingsStatus==null) { if(error) Notice(text); return; }
            settingsStatus.Foreground=error?WarningInk:Quiet;
            settingsStatus.Text=text;
        }

        internal ContextMenu VersionMenu()
        {
            var menu=NewMenu();
            AddChoice(menu,"查看更新",()=>VisitProject("/blob/main/CHANGELOG.md"));
            AddChoice(menu,"反馈问题",()=>VisitProject("/issues/new"));
            return menu;
        }

        private void VisitProject(string path)
        {
            try { Process.Start(new ProcessStartInfo("https://github.com/1652185936/Blink"+path){UseShellExecute=true}); }
            catch (Exception ex) { Status(ex.Message,true); }
        }

        private Button ActionButton(string title,Action action)
        {
            var button = new Button{Content=title,FontSize=15,Foreground=Accent,Tag=title,MinHeight=36};
            AutomationProperties.SetName(button,title);
            if (action!=null) button.Click+=(s,e)=>action();
            return button;
        }

        private void Setting(string name, FrameworkElement control,string hint=null)
        {
            var row=new DockPanel{MinHeight=settingsPage==3?72:hint==null?76:84,LastChildFill=true};
            control.VerticalAlignment=VerticalAlignment.Center;
            control.Margin=new Thickness(10,0,0,0);
            DockPanel.SetDock(control,Dock.Right); row.Children.Add(control);
            var words=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,6,0,6)};
            words.Children.Add(new TextBlock{Text=name,Foreground=Light,FontSize=16,TextWrapping=TextWrapping.Wrap});
            if(hint!=null) words.Children.Add(new TextBlock{Text=hint,Foreground=Quiet,FontSize=14,Margin=new Thickness(0,4,0,0),TextWrapping=TextWrapping.Wrap});
            row.Children.Add(words);
            settingsBody.Children.Add(row);
            settingsBody.Children.Add(new Border {Height=1, Background=Line});
        }

        private void SavePreference(bool repaint=false)
        {
            if(repaint) ApplyAppearance();
            Changed();
            if (!Save()) Status("未能保存设置，请检查数据目录。",true);
            else { RefreshSettings(); Status("已保存"); }
        }

        private void Switch(string title,bool value,Action<bool> change,string hint=null,bool enabled=true)
        {
            var toggle=new ToggleButton{Tag=title,Template=(ControlTemplate)root.Resources["Switch"],IsChecked=value,IsEnabled=enabled,Cursor=Cursors.Hand};
            AutomationProperties.SetName(toggle,title);
            toggle.Click+=(s,e)=>{
                try { change(toggle.IsChecked==true); }
                catch (Exception ex) {toggle.IsChecked=value; Status(ex.Message,true);}
            };
            Setting(title,toggle,hint);
        }

        private FrameworkElement Choices(string[] labels,int active,Action<int> change)
        {
            var strip = new StackPanel{Orientation=Orientation.Horizontal};
            for (int i=0;i<labels.Length;i++) {
                int which=i;
                var b=ActionButton(labels[i],()=>change(which));
                b.Foreground=which==active?Light:Quiet;
                b.MinHeight=34; b.MinWidth=42; b.Padding=new Thickness(12,0,12,0);
                if (which==active) b.FontWeight=FontWeights.SemiBold;
                strip.Children.Add(new Border{Child=b,Background=which==active?SelectedColor:Brushes.Transparent,CornerRadius=new CornerRadius(7)});
            }
            return new Border{Child=strip,Padding=new Thickness(3),Background=Surface,CornerRadius=new CornerRadius(10)};
        }

        private void RefreshSettings()
        {
            recording=null;
            refreshAccountPage=null;
            settingsBody.Children.Clear(); settingsTabs.Children.Clear();
            string[] labels={"通用","外观","交互","数据","账号"};
            for(int i=0;i<labels.Length;i++) {
                int index=i;
                bool active=i==settingsPage;
                var tab=ActionButton(labels[i],()=>{settingsPage=index; RefreshSettings();});
                tab.FontSize=16;tab.Foreground=active?Accent:Quiet;
                tab.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
                settingsTabs.Children.Add(new Border{Child=tab,Margin=new Thickness(0,0,i==labels.Length-1?0:32,0),
                    BorderThickness=new Thickness(0,0,0,2),BorderBrush=active?Accent:Brushes.Transparent});
            }
            Status("");
            if(settingsPage==0) GeneralSettings();
            if(settingsPage==1) AppearanceSettings();
            if(settingsPage==2) InteractionSettings();
            if(settingsPage==3) DataSettings();
            if(settingsPage==4) AccountSettings();
        }

        private void GeneralSettings()
        {
            bool silent=false, startup=false, allowed=true;
            try { startup=Preferences.Startup(out silent); }
            catch (Exception) { allowed=false; Status("无法读取开机启动设置。",true); }
            Action<bool,bool> apply=(launch,quiet)=>{
                if (desktop==null) return;
                Preferences.SetStartup(launch,quiet);
                RefreshSettings(); Status("已保存");
            };
            Switch("开机启动",startup,b=>apply(b,silent),"登录 Windows 时运行闪记",allowed);
            Switch("静默启动",silent,b=>apply(startup,b),"开机时仅显示托盘图标",allowed && startup);
            var keyButton=ActionButton(ShortcutLabel(),null);
            keyButton.Click+=(s,e)=>{
                recording=keyButton; keyButton.Focus(); keyButton.Content="请按组合键";
                Status("按 Esc 取消");
            };
            keyButton.LostKeyboardFocus+=(s,e)=>CancelRecording();
            Setting("全局唤起快捷键",keyButton,desktop!=null && !desktop.HotkeyReady?"快捷键不可用，点击重新设置":"点击右侧录入组合键");
            Setting("点击关闭按钮",Choices(new[]{"隐藏到托盘","退出"},Book.ExitOnClose?1:0,i=>{
                Book.ExitOnClose=i==1;SavePreference();
            }));
        }
        private string ShortcutLabel() => (Book.Shortcut ?? Preferences.DefaultKey).Replace("+"," + ");
        private void CancelRecording()
        {
            if(recording==null) return;
            recording.Content=ShortcutLabel();recording=null;Status("");
        }

        private void SettingsKey(object sender,KeyEventArgs e)
        {
            var k=e.Key==Key.System?e.SystemKey:e.Key;
            if(k==Key.Escape) {
                e.Handled=true;
                if (recording!=null) CancelRecording();
                else settingsWindow.Close();
                return;
            }
            if(recording==null) return;
            e.Handled=true;
            if(e.IsRepeat || k==Key.LeftAlt || k==Key.RightAlt || k==Key.LeftCtrl || k==Key.RightCtrl ||
               k==Key.LeftShift || k==Key.RightShift || k==Key.LWin || k==Key.RWin) return;
            var mods=Keyboard.Modifiers;
            if((mods & (ModifierKeys.Control|ModifierKeys.Alt|ModifierKeys.Windows))==0) {
                Status("请同时按 Ctrl、Alt 或 Win。",true); return;
            }
            try {
                string shortcut=new KeyGestureConverter().ConvertToInvariantString(new KeyGesture(k,mods));
                if (!Preferences.ReadShortcut(shortcut,out _)) throw new ArgumentException();
                if (desktop!=null && (!desktop.HotkeyReady || shortcut!=(Book.Shortcut??Preferences.DefaultKey)) &&
                    !desktop.ChangeHotkey(shortcut)) {
                    Status("组合键已被占用，请换一个。",true); return;
                }
                Book.Shortcut=shortcut; SavePreference();
            }
            catch (Exception) {Status("组合键不可用，请换一个。",true);}
        }

        private void AppearanceSettings()
        {
            Setting("外观模式",Choices(new[]{"深色","浅色","跟随系统"},Book.Theme=="System"?2:Book.Theme=="Light"?1:0,
                i=>{Book.Theme=new[]{"Dark","Light","System"}[i];SavePreference(true);}));
            var samples = new StackPanel{Orientation=Orientation.Horizontal};
            string[] colors={"Amber","Mint","Blue","Lilac"};
            string[] names={"琥珀","薄荷","晴蓝","淡紫"};
            string[] values={"#FFD479","#78E5BA","#8BC3FF","#C3ADFF"};
            for (int i=0;i<4;i++) {
                int which=i;
                var dot=ActionButton(names[i],()=>{ Book.AccentColor=colors[which]; SavePreference(true); });
                var circle=new Grid{Width=28,Height=28};
                dot.MinWidth=40;
                circle.Children.Add(new Ellipse{Fill=Ink(values[i])});
                if ((Book.AccentColor??"Amber")==colors[i]) circle.Children.Add(new Path{Data=Geometry.Parse("M1,6 L5,10 12,2"),
                    Stroke=Ink("#111111"),StrokeThickness=1.8,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center});
                dot.Content=circle;
                samples.Children.Add(dot);
            }
            Setting("主题色",samples);
            Setting("正文字号",Choices(new[]{"小","标准","大","特大"},BodySize<=13?0:BodySize==15?1:BodySize==17?2:3,
                i=>{Book.TextSize=new[]{13,15,17,19}[i];SavePreference(true);}));
            Setting("窗口不透明度",Choices(new[]{"70%","85%","100%"},Window.Opacity<=.7?0:Window.Opacity<1?1:2,
                i=>{Book.Opacity=new[]{.7,.85,1.0}[i];SavePreference(true);}));
        }

        private void InteractionSettings()
        {
            Switch("贴边自动收起",!Book.DisableDock,b=>{
                Book.DisableDock=!b;
                if(!b) {StopEdge();side=DockSide.None;Book.DockEdge=null;}
                else FinishMove(true);
                SavePreference();
            },"拖到屏幕左侧、右侧或顶部后生效");
            Setting("发送方式",Choices(new[]{"Enter","Ctrl + Enter"},Book.CtrlEnter?1:0,i=>{
                Book.CtrlEnter=i==1;RefreshList(false);SavePreference();
            }),Book.CtrlEnter?"Enter 换行":"Shift + Enter 换行");
            Switch("识别日期和时间",!Book.DisableDates,b=>{
                Book.DisableDates=!b; CheckSchedule();SavePreference();
            },"例如“明天下午三点开会”，保留原文");
        }
    }
}
