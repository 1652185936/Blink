using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Blink
{
    internal static partial class PreviewTest
    {
        static T Detail<T>(Window win,string name) where T:FrameworkElement =>
            (T)((Border)win.Content).FindName(name);

        static void DetailHit(Window win,string name) => Click(Detail<Button>(win,name));

        static void DetailKey(Window win,Key key)
        {
            Detail<TextBox>(win,"DetailTitle").RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(win),Environment.TickCount,key){ RoutedEvent=Keyboard.PreviewKeyDownEvent });
            Flush();
        }

        static void ClickTitle(Grid row)
        {
            var text=(Border)((DockPanel)row.Children[1]).Children.Cast<UIElement>().Last();
            foreach (var evt in new[]{UIElement.MouseLeftButtonDownEvent,UIElement.MouseLeftButtonUpEvent})
                text.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){ RoutedEvent=evt });
        }

        // Enter the same modal dispatcher loop used by a row click. Keep every fixture off-screen.
        static void WithDetails(Action open, Action<Window> test)
        {
            Exception error=null;
            bool visited=false;
            var callback=p.Window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(()=>{
                var win=p.Window.OwnedWindows.Cast<Window>().SingleOrDefault(w=>w.Title=="记录详情 · 闪记");
                if (win==null) return;
                visited=true;
                try { win.UpdateLayout(); test(win); }
                catch (Exception ex) { error=ex; }
                finally { if (win.IsVisible) DetailHit(win,"DetailCancel"); }
            }));
            try { open(); } finally { callback.Abort(); }
            if (error!=null) throw new Exception("Details check failed",error);
            if (!visited) throw new Exception("The details window did not open");
        }

        static void PickDetailDay(DateTime day)
        {
            var frame=p.DetailSchedulePopup.Child;
            var cal=Match<MonthView>(frame,"DetailMonth").Single();
            var days=(System.Windows.Controls.Panel)cal.Children[2];
            var button=days.Children.OfType<Button>().FirstOrDefault(x=>Equals(x.Tag,day));
            if (button==null)
            {
                var nav=(StackPanel)((Grid)cal.Children[0]).Children[1];
                Click((Button)nav.Children[2]);
                days=(System.Windows.Controls.Panel)cal.Children[2];
                button=days.Children.OfType<Button>().Single(x=>Equals(x.Tag,day));
            }
            Click(button);
            Click(Match<Button>(frame,"ApplyDetailDate").Single());
        }

        static void CheckDetails(string folder)
        {
            var storage=new LocalStore(folder);
            var clip=new DataObject();
            clip.SetImage(Mascot.Flight);
            var workArea=new Rect(-12100,-12100,1707,1010);
            p=new Panel(storage,true,workArea:w=>workArea,readClipboard:()=>clip);
            p.Window.Show(); Flush();
            const string headline="确认周末摄影展的布展安排";
            const string notes="入口的两张海报放在左边，留出通往展厅的过道。\r\n\r\n和小林碰面后，先去前台领取工作证，再一起核对照片的顺序。";
            Enter(headline);
            var item=p.Book.Items.Single();
            item.Steps.Add(new SubTask { Text="把最终版海报发给小林", Done=true });
            item.Steps.Add(new SubTask { Text="带上卷尺和备用电池" });
            p.OpenShelf(Panel.Shelf.Inbox);
            var input=Get<TextBox>("Input");
            input.Text="取快递时顺便买牛奶"; Flush();
            WithDetails(()=>ClickTitle(Rows()[0]),win=>{
                var title=Detail<TextBox>(win,"DetailTitle");
                var body=Detail<TextBox>(win,"DetailBody");
                Check(Math.Abs(win.ActualWidth-990)<1 && Math.Abs(win.ActualHeight-690)<1,
                    "detail default matches the 1461 by 1011 visible frame at 150 percent");
                Check(title.Text==headline && body.Text=="" && input.Text=="取快递时顺便买牛奶",
                    "clicked title becomes the detail heading, with a separate empty body");
                body.Text=notes;
                DetailHit(win,"DetailStar");
                DetailHit(win,"DetailDate");
                var frame=p.DetailSchedulePopup.Child;
                var time=Match<TextBox>(frame,"DetailTime").Single();
                time.Text="25:99";
                Click(Match<Button>(frame,"ApplyDetailDate").Single());
                Check(p.DetailSchedulePopup.IsOpen && item.Time==null,"detail time rejects invalid clock values");
                time.Text="0930";
                Click(Match<Button>(frame,"ApplyDetailDate").Single());
                Check(!item.Important && item.Body=="" && item.Time==null,"detail edits are isolated before save");
                Flush(); Capture("details",win);
                DetailHit(win,"DetailSave");
            });
            Check(item.Body==notes && item.Important && item.Time=="09:30" && item.Text==headline &&
                input.Text==p.Book.Draft && input.Text=="取快递时顺便买牛奶" && p.Book.Items.Count==1 &&
                Match<Button>(Rows()[0],"DetailBodyMark").Count()==1,"detail save retains the title, pending draft and row identity");
            workArea=new Rect(-12100,-12100,792,544);
            WithDetails(()=>Click(Match<Button>(Rows()[0],"DetailBodyMark").Single()),win=>{
                var save=Detail<Button>(win,"DetailSave");
                Check(win.ActualWidth<=workArea.Width+1 && win.ActualHeight<=workArea.Height+1 &&
                    save.TranslatePoint(new Point(save.ActualWidth,save.ActualHeight),win).Y<=win.ActualHeight,
                    "detail default fits smaller work areas with save visible");
                Detail<TextBox>(win,"DetailTitle").Text="没有提交";
                Detail<TextBox>(win,"DetailBody").Clear();
                DetailHit(win,"DetailToggle");
                ApplicationCommands.Paste.Execute(null,Detail<TextBox>(win,"DetailBody")); Flush();
                Check(Match<Button>(win,"DetailPhoto").Count()==1 && item.Image==null && p.Book.DraftImage==null,
                    "pasting an image in details leaves both the record and quick draft alone");
                DetailHit(win,"DetailCancel");
            });
            Check(item.Text==headline && item.Body==notes && !item.Done && item.Steps[0].Done && !item.Steps[1].Done &&
                item.Image==null && !Directory.GetFiles(folder,"*.png").Any(),"cancel restores fields and drops only the new picture");
            Hit("Find"); Get<TextBox>("Query").Text="工作证"; Flush();
            Check(Displayed().Single()==item,"body text matches in search");
            WithDetails(()=>ClickTitle(Rows()[0]),win=>{
                var body=Detail<TextBox>(win,"DetailBody");
                Check(body.Text==notes && Detail<TextBox>(win,"DetailTitle").Text==headline,"details reopen with the original line breaks");
                body.Text="暂时无法写入的内容";
                using (File.Open(Path.Combine(folder,"notebook.json"),FileMode.Open,FileAccess.Read,FileShare.Read))
                    DetailHit(win,"DetailSave");
                Check(win.IsVisible && Detail<TextBlock>(win,"DetailStatus").IsVisible && item.Body==notes &&
                    body.Text=="暂时无法写入的内容","failed detail save preserves the unsaved edit and the last good record");
                body.Text=string.Concat(Enumerable.Repeat(notes+"\r\n",12));
                win.Height=330; win.Width=375; Flush();
                var scroll=Detail<ScrollViewer>(win,"DetailScroll");
                scroll.ScrollToEnd(); Flush();
                Check(scroll.VerticalOffset>0 && Detail<Button>(win,"DetailSave").IsVisible,"long detail scrolls with actions still reachable");
                DetailHit(win,"DetailCancel");
            });
            Check(Get<TextBox>("Query").Text=="工作证","closing details preserves the search");
            Hit("CloseSearch");
            p.Book.Theme="Light"; storage.Save(p.Book);
            p.Window.Close(); p.Dispose();
            p=new Panel(new LocalStore(folder),true,readClipboard:()=>clip);
            p.Window.Show(); Flush();
            item=p.Book.Items.Single();
            Check(item.Body==notes && item.Time=="09:30" && item.Important,"detail body, schedule and star survive reopening the notebook");
            WithDetails(()=>ClickTitle(Rows()[0]),win=>{
                Check(p.Book.Theme=="Light","light detail uses the persisted theme");
                ApplicationCommands.Paste.Execute(null,Detail<TextBox>(win,"DetailTitle"));
                Flush();
                Click(Match<Button>(win,"DetailStep").Last());
                DetailHit(win,"DetailDate");
                var frame=p.DetailSchedulePopup.Child;
                Click(Match<Button>(frame,"ClearDetailTime").Single());
                Click(Match<Button>(frame,"ApplyDetailDate").Single());
                win.Width=427;win.Height=555;Flush();
                Capture("details-light",win);
                DetailHit(win,"DetailSave");
            });
            Check(item.Done && item.Steps.All(step=>step.Done) && item.Time==null && File.Exists(storage.ImagePath(item.Image)),
                "saving details persists a pasted photo, checked steps and a cleared time");
            const string fullTitle="1. 整理照片\r\n确认链接 https://example.org/photos/index";
            Enter(fullTitle);
            WithDetails(()=>ClickTitle(Rows().Last()),win=>{
                Check(Detail<TextBox>(win,"DetailTitle").Text==fullTitle && Detail<TextBox>(win,"DetailBody").Text=="",
                    "multiline input and full URLs stay together in the title");
                DetailHit(win,"DetailCancel");
            });
            item.Archived=true; p.OpenShelf(Panel.Shelf.Archive); Flush();
            WithDetails(()=>((DockPanel)Rows()[0].Children[0]).Children[1].RaiseEvent(new MouseButtonEventArgs(
                Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){ RoutedEvent=UIElement.MouseLeftButtonUpEvent }),win=>{
                Check(Detail<TextBox>(win,"DetailBody").IsReadOnly && !Detail<Button>(win,"DetailSave").IsVisible &&
                    !Match<Button>(win,"DetailRemoveImage").Any(),"archive detail is read-only");
                DetailHit(win,"DetailCancel");
            });
            p.Window.Close(); p.Dispose();
            foreach (var file in Directory.GetFiles(folder)) File.Delete(file);
            Directory.Delete(folder);
        }
    }
}
