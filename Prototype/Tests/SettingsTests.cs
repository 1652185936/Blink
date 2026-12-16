using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Blink
{
    internal static partial class PreviewTest
    {
        static void CheckSettings(string folder)
        {
            var storage=new LocalStore(folder);
            p=new Panel(storage,true);
            p.Window.Show();Flush();
            CheckPreviewSize();
            Check(Preferences.ReadShortcut(null,out var d) && d.Key==Key.Space &&
                d.Modifiers==(ModifierKeys.Control|ModifierKeys.Alt) &&
                Preferences.ReadShortcut("Ctrl+Shift+K",out _) && !Preferences.ReadShortcut("K",out _), "custom shortcut validation");
            Enter("整理周末出行清单");
            Enter("相册 https://example.org/photos");
            var star=Rows()[0].ContextMenu.Items.OfType<MenuItem>().Single(i=>Equals(i.Header,"标为重要"));
            star.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,star));Flush();
            Get<TextBox>("Input").Text="明天下午三点去取样";
            var saved=Path.Combine(folder,"check.zip");
            storage.Backup(p.Book,saved);
            var smallArea=new Rect(-520,-120,520,420);
            var small=p.CreateSettings(smallArea);
            Check(smallArea.Contains(new Rect(small.Left,small.Top,small.Width,small.Height)),
                "settings stays inside a small secondary display");
            small.Close();
            var win=p.CreateSettings(new Rect(0,0,1440,900));
            Check(win.Width==640 && win.Height==580 && win.Left==400 && win.Top==160,
                "settings is enlarged and centered on its monitor");
            win.ShowActivated=false;win.ShowInTaskbar=false;win.Left=-12000;win.Top=-12250;
            win.Show();Flush();
            var scroll=Match<ScrollViewer>(win,"SettingsScroll").Single();
            var grip=Match<Thumb>(win,"SettingsResize").Single();
            void resize(double dx,double dy) {
                grip.RaiseEvent(new DragDeltaEventArgs(dx,dy){RoutedEvent=Thumb.DragDeltaEvent});
                Flush();win.UpdateLayout();
            }
            resize(90,40);
            Check(win.Width==730 && win.Height==620,"settings corner resizes in both directions");
            resize(-90,-40);
            void select(string name) {Click(Match<Button>(win,name).Single());win.UpdateLayout();}
            void toggle(string name) {
                var b=Match<ToggleButton>(win,name).Single();
                b.IsChecked=b.IsChecked!=true;
                b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,b));Flush();win.UpdateLayout();
            }
            Capture("settings",win);
            select("交互");toggle("识别日期和时间");toggle("贴边自动收起");
            Check(p.Book.DisableDock && p.Book.DisableDates && !Get<TextBlock>("AssignLabel").IsVisible, "dock and date preferences");
            select("Ctrl + Enter");
            Check(p.Book.CtrlEnter,"alternate send key");
            select("Enter");
            select("外观");select("浅色");select("晴蓝");select("大");
            Check(p.Book.Theme=="Light" && p.Book.TextSize==17 && Get<TextBox>("Input").FontSize==17 &&
                p.Book.AccentColor=="Blue","font, accent and theme apply without relaunch");
            Capture("appearance",win);
            Capture("light");
            Hit("Calendar");Capture("light-calendar");Hit("Calendar");
            select("数据");Capture("data",win);
            Check(scroll.ScrollableHeight<1.5,"all five data settings fit at the new default size");
            resize(-160,-180);
            Check(scroll.ScrollableHeight>0,"short settings window keeps all controls reachable");
            resize(160,180);
            Check(Match<Button>(win,"保存 ZIP").Any() && Match<Button>(win,"导出").Any(),"backup and export entries");
            toggle("每日自动备份");
            bool written=System.Threading.SpinWait.SpinUntil(()=> Directory.Exists(storage.BackupDirectory) &&
                Directory.GetFiles(storage.BackupDirectory,"Blink-*.zip").Length==1,5000);
            Check(written, "daily snapshot is created in the isolated store");
            toggle("每日自动备份");
            win.Close();Flush();
            Enter("新记录");
            p.RestoreData(saved); Flush();
            Check(p.Book.Items.Count==2 && p.Book.Items.First().Important && p.Book.Theme=="Light" &&
                Get<TextBox>("Input").Text=="明天下午三点去取样" && File.Exists(storage.LastRestoreBackupPath),
                "restore refreshes UI and retains local settings");
            p.Window.Close();p.Dispose();
            var loaded=new LocalStore(folder).Load();
            Check(loaded.DisableDates && loaded.DisableDock && loaded.TextSize==17 && loaded.AccentColor=="Blue","preferences persist");
            foreach(var f in Directory.GetFiles(storage.BackupDirectory)) File.Delete(f);
            Directory.Delete(storage.BackupDirectory);
            foreach(var f in Directory.GetFiles(folder)) File.Delete(f);
            Directory.Delete(folder);
        }
    }
}
