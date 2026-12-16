using System;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Blink
{
    internal static partial class PreviewTest
    {
        static Panel p;
        static string dir;
        static T Get<T>(string name) where T:FrameworkElement => (T)((Grid)p.Window.Content).FindName(name);
        static void Click(Button button)
        {
            if (!button.IsEnabled) throw new Exception("Disabled: " + button.Name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
            Flush();
        }
        static void Hit(string name) => Click(Get<Button>(name));
        static void Check(bool b, string name)
        {
            if (!b) throw new Exception("Failed: " + name);
            Console.WriteLine("OK " + name);
        }
        static void Flush() {
            p.Window.Dispatcher.Invoke(new Action(() => {}), DispatcherPriority.ApplicationIdle);
            p.Window.UpdateLayout();
        }
        static void WaitForLayout(int ms)
        {
            var frame=new DispatcherFrame();
            var timer=new DispatcherTimer(DispatcherPriority.Background) {Interval=TimeSpan.FromMilliseconds(ms)};
            timer.Tick+=(s,e)=>{ timer.Stop(); frame.Continue=false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
            Flush();
        }
        static void Pointer(Window w, RoutedEvent evt)
        {
            w.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=evt});
        }
        static Window EdgeTab() => Application.Current.Windows.OfType<Window>().Single(w=>w.Title=="闪记贴边");
        static void CheckEdge(string folder)
        {
            Rect area=new Rect(-12500,-12300,1100,900);
            p=new Panel(new LocalStore(folder),true,win=>area);
            p.Window.Show(); Flush();
            var w=p.Window;
            var input=Get<TextBox>("Input");
            Enter("显示后继续输入");
            input.Text="没有发送的草稿";
            w.Left=area.Right-w.Width-2;
            p.FinishMove(true); Flush();
            Check(p.Book.DockEdge=="Right" && Math.Abs(w.Left+w.Width-area.Right-10)<1.5,"right edge snap including shadow");
            Pointer(w,Mouse.MouseLeaveEvent);
            Pointer(w,Mouse.MouseEnterEvent);
            WaitForLayout(210);
            Check(w.IsVisible,"rapid reentry cancels hide");
            if(SystemParameters.ClientAreaAnimation) {
                p.Retract();
                WaitForLayout(27);
                Pointer(w,Mouse.MouseEnterEvent);
                WaitForLayout(155);
                Check(w.IsVisible && ((TranslateTransform)((Grid)w.Content).RenderTransform).X==0,
                    "re-enter mid-slide returns the panel without a stale hide");
            }
            Pointer(w,Mouse.MouseLeaveEvent);
            WaitForLayout(280);
            var tab=EdgeTab();
            Check(!w.IsVisible && tab.IsVisible && tab.Width==4 && Math.Abs(tab.Left+tab.Width-area.Right)<1.5,"leave slides out and leaves a narrow strip");
            var revealTime=System.Diagnostics.Stopwatch.StartNew();
            Pointer(tab,Mouse.MouseEnterEvent);
            revealTime.Stop();
            Check(w.IsVisible && !tab.IsVisible && input.Text=="没有发送的草稿","first hover event immediately reveals with draft");
            Console.WriteLine("show on hover dispatch = "+revealTime.ElapsedMilliseconds+" ms");
            Pointer(w,Mouse.MouseEnterEvent);
            Hit("Calendar");
            w.Left=area.Left+100; w.Top=area.Top;
            p.FinishMove(true); Flush();
            Check(p.Book.DockEdge=="Top" && Math.Abs(w.Top-area.Top+10)<1.5,"top edge snap");
            Hit("Calendar"); Flush();
            Check(Math.Abs(w.Top-area.Top+10)<1.5,"top anchor survives auto height change");
            Hit("Find"); Get<TextBox>("Query").Text="继续";
            p.Retract(); WaitForLayout(300);
            Check(tab.IsVisible && tab.Height==4 && Math.Abs(tab.Top-area.Top)<1.5,"horizontal strip on top");
            Pointer(tab,Mouse.MouseEnterEvent);
            Check(w.IsVisible && Get<TextBox>("Query").Text=="继续","hover preserves search");
            Hit("CloseSearch");
            w.Left=area.Left; w.Top=area.Top+150;
            p.FinishMove(true); Flush();
            p.Retract(); WaitForLayout(300);
            Check(tab.IsVisible && Math.Abs(tab.Left-area.Left)<1.5,"left edge strip");
            p.Summon(); Flush();
            Check(w.IsVisible && !tab.IsVisible && input.Text=="没有发送的草稿","shortcut restores edge window");
            Hit("HideToTray"); WaitForLayout(560);
            Check(!w.IsVisible && !tab.IsVisible,"explicit tray hide leaves no strip");
            p.Summon(); Flush();
            Check(w.IsVisible && !tab.IsVisible && input.Text=="没有发送的草稿" && p.Book.DockEdge=="Left",
                "summon after tray hide restores docked panel and draft");
            p.Retract(); WaitForLayout(300);
            w.Close(); p.Dispose();
            var saved = new LocalStore(folder).Load();
            Check(saved.DockEdge=="Left" && saved.Draft=="没有发送的草稿" && !Application.Current.Windows.Cast<Window>().Contains(tab),"close while docked saves edge and disposes strip");
            p=new Panel(new LocalStore(folder),true,win=>area);
            p.Window.Show(); Flush(); w=p.Window;
            Check(Math.Abs(w.Left-area.Left+10)<1.5,"restart restores edge");
            w.Left=area.Left+130; w.Top=area.Top+130; p.FinishMove(true);
            Pointer(w,Mouse.MouseLeaveEvent); WaitForLayout(700);
            Check(w.IsVisible && p.Book.DockEdge==null,"drag out cancels edge behavior");
            w.Close(); p.Dispose();
            foreach(var file in Directory.GetFiles(folder)) File.Delete(file);
            Directory.Delete(folder);
        }
        static void Capture(string name, Window target=null)
        {
            Flush();
            var view = target ?? p.Window;
            var bmp = new RenderTargetBitmap((int)view.ActualWidth * 2,(int)view.ActualHeight * 2,192,192,PixelFormats.Pbgra32);
            bmp.Render(view);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using (var file = File.Create(Path.Combine(dir,name+".png"))) png.Save(file);
        }
        static void Enter(string text)
        {
            Get<TextBox>("Input").Text = text;
            Press(Key.Enter);
        }
        static void Press(Key key, string target="Input")
        {
            // The window reads live modifiers even when the key event is synthetic.
            for (int i=0; i<100 && Keyboard.Modifiers!=ModifierKeys.None; i++) WaitForLayout(35);
            if (Keyboard.Modifiers!=ModifierKeys.None)
                throw new Exception("Expected an unmodified key: "+key+", held: "+Keyboard.Modifiers);
            Get<TextBox>(target).RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(p.Window),
                Environment.TickCount, key){RoutedEvent=Keyboard.PreviewKeyDownEvent});
            Flush();
        }
        static Button DateButton(DateTime day)
        {
            var view = (MonthView)Get<ContentControl>("Month").Content;
            return ((System.Windows.Controls.Panel)view.Children[2]).Children.OfType<Button>().Single(b=> (DateTime)b.Tag == day);
        }
        static void ToggleFirst()
        {
            var first = (Grid)Get<StackPanel>("Rows").Children[0];
            Click((Button)first.Children[0]);
        }
        static void DragGrip(double x, double y, string name = "Grip")
        {
            var grip=Get<Thumb>(name);
            grip.RaiseEvent(new DragStartedEventArgs(0,0){ RoutedEvent=Thumb.DragStartedEvent });
            grip.RaiseEvent(new DragDeltaEventArgs(x,y){ RoutedEvent=Thumb.DragDeltaEvent });
            grip.RaiseEvent(new DragCompletedEventArgs(x,y,false){ RoutedEvent=Thumb.DragCompletedEvent });
            Flush();
        }
        static void CheckHeight(string folder)
        {
            var area = new Rect(-12600,-12320,1200,880);
            p=new Panel(new LocalStore(folder),true,w=>area);
            p.Window.Show(); Flush();
            DragGrip(12,0);
            Check(!p.Book.ManualHeight.HasValue, "horizontal resize keeps automatic height");
            for (int n=1; n<=10; ++n) Enter("任务 "+n);
            Check(p.Window.Height>522 && Get<ScrollViewer>("Scroll").ScrollableHeight<1.5, "list expands past old ceiling");
            Hit("Calendar");
            Check(p.Window.Height>628 && Get<ScrollViewer>("Scroll").ScrollableHeight<1.5, "month expands past old ceiling");
            Hit("Calendar");
            for(int n=11;n<=22;++n) Enter("任务 "+n);
            Check(Math.Abs(p.Window.Height-area.Height)<1.5 && Math.Abs(p.Window.Top-area.Top)<1.5 &&
                  Get<ScrollViewer>("Scroll").ScrollableHeight>0, "only scroll once work area fills");
            Hit("Find"); Get<TextBox>("Query").Text="任务 22"; Flush();
            Check(p.Window.Height<300,"short results shrink after a tall list");
            DragGrip(0,660-p.Window.Height);
            Check(Math.Abs(p.Window.Height-660)<1.5,"manual vertical resize above old ceiling sticks");
            double bottom = p.Window.Top + p.Window.Height;
            DragGrip(0,-58,"TopGrip");
            Check(Math.Abs(p.Window.Height-718)<1.5 && Math.Abs(bottom-p.Window.Top-p.Window.Height)<1.5,"top resize keeps bottom anchored");
            DragGrip(0,58,"TopGrip");
            Hit("CloseSearch"); Hit("HideToTray");
            p.Summon(); Flush();
            Check(p.Window.IsVisible && Math.Abs(p.Window.Height-660)<1.5,"manual height survives long list and tray restore");
            p.Window.Close(); p.Dispose();
            p=new Panel(new LocalStore(folder),true,w=>area);
            p.Window.Show(); Flush();
            Check(Math.Abs(p.Window.Height-660)<1.5,"manual height survives restart");
            Get<Thumb>("Grip").RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left)
                { RoutedEvent=Control.PreviewMouseDoubleClickEvent });
            Flush();
            Check(!p.Book.ManualHeight.HasValue && Math.Abs(p.Window.Height-area.Height)<1.5,"double click releases manual height");
            p.Window.Close(); p.Dispose();
            foreach (var f in Directory.GetFiles(folder)) File.Delete(f);
            Directory.Delete(folder);
        }
        static Grid[] Rows() => Get<StackPanel>("Rows").Children.Cast<Grid>().ToArray();
        static Entry[] Displayed() => Rows().Select(row => (Entry)row.Tag).ToArray();
        static System.Collections.Generic.IEnumerable<T> Match<T>(DependencyObject node, string tag) where T:FrameworkElement
        {
            if(node is T current && Equals(current.Tag,tag)) yield return current;
            for(int i=0; i<VisualTreeHelper.GetChildrenCount(node); ++i)
                foreach(var child in Match<T>(VisualTreeHelper.GetChild(node,i),tag)) yield return child;
        }
        // Feed the native WPF drop handlers without taking control of the desktop mouse.
        static void DropOn(FrameworkElement target, Entry item, double y)
        {
            var ctor = typeof(DragEventArgs).GetConstructors(
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Single(c=>c.GetParameters().Length==5);
            foreach (var evt in new[]{DragDrop.DragOverEvent,DragDrop.DropEvent}) {
                var args=(DragEventArgs)ctor.Invoke(new object[]{new DataObject(typeof(Entry),item),
                    DragDropKeyStates.None,DragDropEffects.Move,target,new Point(2,y)});
                args.RoutedEvent=evt;
                target.RaiseEvent(args);
                if (!args.Handled || args.Effects!=DragDropEffects.Move) throw new Exception("drop event not accepted");
            }
            Flush();
        }
        static void CheckLibrary(string folder)
        {
            p=new Panel(new LocalStore(folder),true);
            p.Window.Show(); Flush();
            Grid RowFor(Entry item) => Rows().Single(r => r.Tag == item);
            void Choose(Entry item, string label)
            {
                var option=RowFor(item).ContextMenu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,label));
                option.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, option));
                Flush();
            }
            void SearchShelf(Panel.Shelf shelf, Entry expected)
            {
                p.OpenShelf(shelf); Flush();
                Hit("Find"); Get<TextBox>("Query").Text="摄影"; Flush();
                Check(Displayed().SequenceEqual(new[]{expected}),"search stays in "+shelf);
                Get<TextBox>("Query").Text="其他内容"; Flush();
                Check(Rows().Length==0,"search filters unmatched rows in "+shelf);
                Hit("CloseSearch");
            }

            Enter("摄影手册 https://example.org/guide");
            Enter(@"摄影原片 D:\我的 照片");
            Enter("摄影展取票");
            var order=Displayed();
            var a=order[0]; var b=order[1]; var c=order[2];
            Check(Match<Button>(RowFor(a),"References").Single().IsVisible &&
                Match<Button>(RowFor(b),"References").Single().IsVisible &&
                !Match<Button>(RowFor(c),"References").Any(),"only links and paths have an inline action");
            Choose(b,"标为重要");
            Check(b.Important && Displayed().SequenceEqual(order),"marking important preserves order");
            SearchShelf(Panel.Shelf.Starred,b);
            Choose(b,"归档");
            Check(Rows().Length==0,"archive hides an important item from starred");
            p.OpenShelf(Panel.Shelf.Inbox); Flush();
            Choose(c,"移到回收站");
            Check(Displayed().SequenceEqual(new[]{a}),"archive and trash hidden from inbox");
            Hit("BannerAction");
            Check(!c.DeletedUtc.HasValue && Displayed().SequenceEqual(new[]{a,c}),"undo trash restores the right item");
            Choose(c,"移到回收站");
            var saved=new LocalStore(folder).Load().Items;
            Check(saved[1].Important && saved[1].Archived && saved[2].DeletedUtc.HasValue,"library flags persisted");
            Hit("Calendar");
            var today=DateButton(DateTime.Today);
            Check(Displayed().SequenceEqual(new[]{a}) &&
                System.Windows.Automation.AutomationProperties.GetName(today).Contains("共 1 条，1 条未完成"),
                "calendar rows and counts ignore archive and trash");
            Check(((System.Windows.Controls.Panel)today.Parent).Children.OfType<Button>().All(d=>d.ToolTip==null),
                "all calendar dates have no tooltips");
            SearchShelf(Panel.Shelf.Trash,c);
            SearchShelf(Panel.Shelf.Archive,b);
            Choose(b,"移到回收站");
            p.OpenShelf(Panel.Shelf.Trash); Flush();
            Click(Match<Button>(RowFor(b),"Restore").Single());
            Check(!b.DeletedUtc.HasValue && b.Archived && Displayed().SequenceEqual(new[]{c}),"restore archived item to archive only");
            Click(Match<Button>(RowFor(c),"Restore").Single());
            p.OpenShelf(Panel.Shelf.Archive); Flush();
            Click(Match<Button>(RowFor(b),"Restore").Single());
            p.OpenShelf(Panel.Shelf.Inbox); Flush();
            Check(Displayed().SequenceEqual(order) && b.Important,"restores preserve order and importance");
            p.Window.Close(); p.Dispose();
            foreach (var f in Directory.GetFiles(folder)) File.Delete(f);
            Directory.Delete(folder);
        }
        static void CheckFeatures(string folder)
        {
            string fresh=Path.Combine(folder,"fresh");
            p=new Panel(new LocalStore(fresh),true);
            p.Window.Show(); Flush();
            var input=Get<TextBox>("Input");
            double h=p.Window.Height, bottom=p.Window.Top+h;
            Console.WriteLine("empty height "+h);
            Check(h<310,"compact empty window");
            Check(Get<Button>("AssignDay")==null && !Get<TextBlock>("AssignLabel").IsVisible,
                "no duplicate today control");
            input.Text="今天下午三点开会";
            Check(Get<TextBlock>("AssignLabel").Text=="15:00" && Get<Button>("IgnoreDate").IsVisible,
                "show only time for today");
            input.Text="明天开会";
            Check(Get<TextBlock>("AssignLabel").Text=="明天","non-default schedule still visible");
            input.Clear();
            Check(!Get<TextBlock>("AssignLabel").IsVisible && !Get<Button>("IgnoreDate").IsVisible,
                "date hint clears with draft");
            Enter("1. 校对周末摄影展的英文海报");
            Enter("2. 挑选参展照片、确认装裱尺寸，以及联系印刷店");
            double two=p.Window.Height;
            Console.WriteLine("two rows height "+two);
            Check(two>h && two<435 && Math.Abs(bottom-p.Window.Top-two)<3,"small list grows upward");
            Capture("work");
            var a=p.Book.Items[0]; var b=p.Book.Items[1];
            WithDetails(()=>Press(Key.Up),win=>{
                Check(Detail<TextBox>(win,"DetailTitle").Text==b.Text && input.Text=="","up recalls last title in details");
                DetailKey(win,Key.Escape);
            });
            Check(p.Window.IsVisible && input.Text=="","escape cancels detail edit");
            WithDetails(()=>Press(Key.Up),win=>{
                Detail<TextBox>(win,"DetailTitle").Text=b.Text+"。";
                DetailKey(win,Key.Enter);
            });
            Check(p.Book.Items.Count==2 && b.Text.EndsWith("。"),"up edit saves in place");
            input.Text="已有文字"; Press(Key.Up);
            Check(p.Window.OwnedWindows.Count==0 && input.Text=="已有文字","up protects current draft");
            input.Clear();
            p.SplitSteps(b); Flush();
            Check(b.Steps.Count==3 && p.Window.Height>two,"split and expand three steps");
            Click(Match<Button>(Rows()[1],"StepToggle").First());
            Check(b.Steps.Count(x=>x.Done)==1 && !b.Done,"partial progress");
            input.Text="周五下午三点去取样";
            input.CaretIndex=input.Text.Length; Flush();
            Check(Get<TextBlock>("AssignLabel").Text.Contains("15:00") && Get<Button>("IgnoreDate").IsVisible,"live schedule preview");
            Capture("steps");
            Hit("IgnoreDate");
            Check(!Get<Button>("IgnoreDate").IsVisible && input.Text.StartsWith("周五"),"cancel schedule before send");
            input.Text=""; Enter("明天下午三点开会");
            var c=p.Book.Items.Last();
            Check(c.Day==DateTime.Today.AddDays(1).ToString("yyyy-MM-dd") && c.Time=="15:00" && c.Text=="明天下午三点开会","save parsed day and time with original");
            Hit("BannerAction");
            Check(c.Time==null && c.Day==DateTime.Today.ToString("yyyy-MM-dd"),"undo schedule after send");
            Click(Match<Button>(Rows()[1],"ExpandSteps").Single());
            Check(!Match<Button>(Rows()[1],"StepToggle").Any(),"collapse steps");
            Click(Match<Button>(Rows()[1],"ExpandSteps").Single());
            Click(Match<Button>(Rows()[1],"StepToggle").ElementAt(1));
            Click(Match<Button>(Rows()[1],"StepToggle").ElementAt(2));
            Check(b.Done && b.Steps.All(x=>x.Done),"parent completion from all steps");
            Check(Displayed().SequenceEqual(new[]{a,b,c}),"completing last step keeps parent in place");
            var pendingRow=Rows().Last();
            DropOn(pendingRow,b,pendingRow.ActualHeight-1);
            Check(Displayed().SequenceEqual(new[]{a,c,b}),"drag completed task after pending task");
            Click(Match<Button>(Rows().Last(),"StepToggle").ElementAt(2));
            Check(!b.Done && Displayed().SequenceEqual(new[]{a,c,b}),"reopening parent keeps manual order");
            DropOn(Rows().First(),c,1);
            Check(Displayed().SequenceEqual(new[]{c,a,b}),"drop before first");
            var dest=Rows().Last();
            DropOn(dest,a,dest.ActualHeight-1);
            Check(Displayed().SequenceEqual(new[]{c,b,a}),"drop after last");
            Hit("Calendar");
            var month=(MonthView)Get<ContentControl>("Month").Content;
            var day=DateTime.Today.AddDays(1);
            if(day.Month!=DateTime.Today.Month) day=DateTime.Today.AddDays(-1);
            Check(DateButton(day).AllowDrop,"calendar accepts drag");
            DropOn(DateButton(day),b,5);
            Check(b.Day==day.ToString("yyyy-MM-dd") && !Displayed().Contains(b),"drop task on day");
            Click(DateButton(day));
            Check(Displayed().SequenceEqual(new[]{b}),"target day contains moved task");
            p.AddStep(b); Flush();
            var child=Match<TextBox>(Rows().Single(),"StepInput").Single();
            child.Text="测试添加子项";
            Click(Match<Button>(Rows().Single(),"StepSave").Single());
            Check(b.Steps.Count==4 && b.Steps.Last().Text=="测试添加子项","manual subtask");
            Click(Match<Button>(Rows().Single(),"StepDelete").Last());
            Check(b.Steps.Count==3,"remove manual subtask");
            p.Window.Close(); p.Dispose();
            var loaded=new LocalStore(fresh).Load();
            Check(loaded.Items.Select(t=>t.Id).SequenceEqual(new[]{c.Id,b.Id,a.Id}) && loaded.Items[1].Steps.Count==3 &&
                loaded.Items[1].Steps.Count(t=>t.Done)==2,"persistence of manual order and subtask progress");
            foreach(var f in Directory.GetFiles(fresh)) File.Delete(f);
            Directory.Delete(fresh);
        }
        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                dir = args[0];
                DataTest.Main();
                if (ScheduleTests.Main()!=0) return 1;
                BackupTest.Main();
                ReferencesTest.Main();
                var app = new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
                string folder = Path.Combine(Path.GetTempPath(),"blink-check-"+Guid.NewGuid().ToString("N"));
                var store = new LocalStore(folder);
                p = new Panel(store,true);
                p.Window.Show(); Flush();
                Check(p.Window.Title=="闪记 Blink" && Get<TextBlock>("Heading").Text=="闪记","Blink window and list title");
                Check(Get<Button>("Fold")==null && Get<Button>("Bubble")==null,"no floating button controls");
                Check(new[]{"Calendar","Find","Pin","Settings","HideToTray","Submit"}.All(n=>Get<Button>(n).ToolTip==null),
                    "main controls have no tooltips");
                Check(p.Book.Items.Count == 0 && !Get<Button>("Submit").IsEnabled,"clean notebook");
                using (var stream = Mascot.OpenIcon()) {
                    var frames = new IconBitmapDecoder(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames;
                    Check(frames.Select(f=>f.PixelWidth).OrderBy(n=>n).SequenceEqual(new[]{16,20,24,32,40,48,64,96,128,256}),
                        "all Windows mascot sizes are embedded");
                }
                var mascot=Get<Image>("HeaderMascot");
                var glints=Get<System.Windows.Shapes.Path>("CompletionGlints");
                double HeadingX() => Get<TextBlock>("Heading").TranslatePoint(new Point(),p.Window).X;
                double titleStart=HeadingX();
                Check(Get<Image>("Welcome").IsVisible && mascot.Source is DrawingImage &&
                    Mascot.Flight.PixelWidth==128 && Mascot.Face.PixelWidth==96, "mascot greets an empty list beside the acorn title");
                Capture("empty");
                var initialWidth=p.Window.Width;
                p.Window.Width=346; p.Book.CtrlEnter=true; p.OpenShelf(Panel.Shelf.Inbox); Flush();
                var prompt=Get<TextBlock>("Empty");
                Check(prompt.Text.Contains("Ctrl") && prompt.TranslatePoint(new Point(prompt.ActualWidth,0),
                    Get<StackPanel>("ContentStack")).X<=Get<StackPanel>("ContentStack").ActualWidth &&
                    Get<Image>("Welcome").TranslatePoint(new Point(),Get<StackPanel>("ContentStack")).X>=32,
                    "mascot trail and Ctrl+Enter prompt fit the narrowest window");
                p.Window.Width=initialWidth; p.Book.CtrlEnter=false; p.OpenShelf(Panel.Shelf.Inbox); Flush();
                Hit("Find"); Check(!Get<Image>("Welcome").IsVisible && mascot.Source==Mascot.Face,"search keeps the mascot in the header only");
                Hit("CloseSearch"); Check(Get<Image>("Welcome").IsVisible && mascot.Source is DrawingImage,"empty greeting returns after search");
                Enter("   ");
                Check(p.Book.Items.Count == 0,"ignore whitespace");
                Enter("耳机充电");
                Check(!Get<Image>("Welcome").IsVisible && mascot.IsVisible && mascot.Source==Mascot.Face &&
                    glints.Opacity==0 && Math.Abs(titleStart-HeadingX())<1,"first item moves mascot into the same title slot");
                Check(p.Book.Items.Count == 1, "Enter creates one item");
                var singleHeight=p.Window.Height;
                ToggleFirst();
                Check(mascot.Source==Mascot.Flight && glints.Opacity==1 && Get<TextBlock>("Count").Text=="0" &&
                    Math.Abs(singleHeight-p.Window.Height)<1 && Math.Abs(titleStart-HeadingX())<1,
                    "finishing the list shows the flying mascot without shifting the title or panel");
                Capture("finished");
                ToggleFirst();
                Check(mascot.Source==Mascot.Face && glints.Opacity==0,"reopening a task clears the mascot glints");
                Enter("给爸妈打个电话");
                Enter("买牛奶和鸡蛋");
                var original=Displayed();
                ToggleFirst();
                Check(original[0].Done && Displayed().SequenceEqual(original),"complete first of three in place");
                Hit("Find"); Get<TextBox>("Query").Text="耳机"; Flush();
                Check(Rows().Length==1 && mascot.Source==Mascot.Face && glints.Opacity==0,
                    "filtered matches never trigger the finished mascot");
                Hit("CloseSearch");
                ToggleFirst();
                Check(!original[0].Done && Displayed().SequenceEqual(original),"reopen first of three in place");
                ToggleFirst();
                Get<TextBox>("Input").Text = "下班拿快递";
                Hit("Submit");
                Check(p.Book.Items.Count==4 && p.Book.Items[0].Done && Get<TextBox>("Input").Text=="","continuous input, click, completion");
                Check(Displayed().Take(3).SequenceEqual(original) && Displayed().Last().Text=="下班拿快递", "append below all existing rows including completed items");
                Get<TextBox>("Input").Text = "回家路上买束花";
                Get<TextBox>("Input").CaretIndex = Get<TextBox>("Input").Text.Length;
                Capture("desktop");
                Press(Key.Escape);
                Check(p.Window.IsVisible && Get<StackPanel>("Rows").IsVisible && Get<TextBox>("Input").Text=="回家路上买束花",
                    "escape in list leaves panel and draft intact");
                Hit("HideToTray");
                Check(!p.Window.IsVisible,"hide panel to tray");
                p.Summon(); Flush();
                Check(p.Window.IsVisible && Get<TextBox>("Input").Text=="回家路上买束花","tray restore keeps draft");
                Get<TextBox>("Input").Text = "明天记得带伞";
                double bottom = p.Window.Top + p.Window.Height;
                Hit("Calendar");
                Console.WriteLine("anchor before/after {0} {1} (height {2})", bottom, p.Window.Top + p.Window.Height, p.Window.Height);
                Check(Math.Abs(bottom - p.Window.Top - p.Window.Height)<1.5, "calendar grows upward");
                DateTime target = DateTime.Today.AddDays(1);
                Click(DateButton(target));
                Check(Get<StackPanel>("Rows").Children.Count==0,"selected day empty");
                Hit("Submit");
                Check(p.Book.Items.Last().Day == target.ToString("yyyy-MM-dd") && p.Book.Items.Count==5, "date assigned");
                Enter("把照片发给小林");
                Click(DateButton(target.AddDays(1)));
                Enter("看展");
                Click(DateButton(target));
                Check(Get<StackPanel>("Rows").Children.Count==2,"day filter");
                Check(Displayed().Select(x=>x.Text).SequenceEqual(new[]{"明天记得带伞","把照片发给小林"}),"calendar send order");
                var dayRows=Displayed();
                ToggleFirst();
                Check(dayRows[0].Done && Displayed().SequenceEqual(dayRows),"calendar completion keeps order");
                ToggleFirst();
                Capture("calendar");
                Enter("顺路买一袋咖啡豆");
                Get<TextBox>("Input").Text="未发的草稿";
                string draftDay = p.Book.DraftDay;
                WithDetails(()=>ClickTitle(Rows().Last()),win=>{
                    Check(Detail<TextBox>(win,"DetailTitle").Text=="顺路买一袋咖啡豆" &&
                        Get<TextBox>("Input").Text=="未发的草稿","details leave the calendar draft in place");
                    DetailHit(win,"DetailDate");
                    PickDetailDay(target.AddDays(1));
                    DetailHit(win,"DetailSave");
                });
                Check(p.Book.Items.Last().Day==target.AddDays(1).ToString("yyyy-MM-dd") && p.Book.DraftDay==draftDay && Get<TextBox>("Input").Text=="未发的草稿","reschedule without overwriting draft");
                Get<TextBox>("Input").Clear();
                Press(Key.Escape);
                Check(p.Window.IsVisible && Get<TextBlock>("Heading").Text=="闪记" &&
                    Get<StackPanel>("Rows").Children.Count==8 && Get<ScrollViewer>("Scroll").ScrollableHeight<1.5,
                    "escape exits calendar, rows="+Rows().Length+", overflow="+Get<ScrollViewer>("Scroll").ScrollableHeight);
                Hit("Find"); Get<TextBox>("Query").Text = "快递"; Flush();
                Check(Get<StackPanel>("Rows").Children.Count==1, "search");
                ToggleFirst(); ToggleFirst();
                Check(!p.Book.Items[3].Done, "undo completion");
                Press(Key.Escape,"Query");
                Check(p.Window.IsVisible && !Get<TextBox>("Query").IsVisible && Rows().Length==8,"escape exits search");
                p.Window.Width = 346; DragGrip(0,360-p.Window.Height);
                Hit("Calendar"); Flush();
                Check(Get<TextBox>("Input").ActualWidth>170 && Get<ScrollViewer>("Scroll").ScrollableHeight>0, "small window scroll");
                Hit("Calendar");
                Get<TextBox>("Input").Text = "草稿\n第二行";
                var savedOrder=Displayed().Select(x=>x.Id).ToArray();
                p.Window.Close(); p.Dispose();
                var book = new LocalStore(folder).Load();
                Check(book.Draft.Contains("第二行") && book.Items.Count==8 && book.Items.Count(i=>i.Day==target.ToString("yyyy-MM-dd"))==2,"reopen local JSON");
                p = new Panel(new LocalStore(folder), true);
                p.Window.Show(); Flush();
                Check(Displayed().First().Done && Displayed().Select(x=>x.Id).SequenceEqual(savedOrder), "reopen preserves display order and first item completion");
                Enter("1. 第一条测试任务，包含足够长的文字，以便检查自动换行后待办在清单中的位置");
                Get<TextBox>("Input").Text="2. 第二条测试任务";
                Hit("Submit");
                var last = Rows().Last(r => !((Entry)r.Tag).Done);
                var scroller = Get<ScrollViewer>("Scroll");
                double y = last.TranslatePoint(new Point(0,0), scroller).Y;
                Check(scroller.VerticalOffset>0 && y>=-1 && y+last.ActualHeight<=scroller.ViewportHeight+1, "newest pending row visible below older rows in long list");
                Hit("Find"); Get<TextBox>("Query").Text = "测试任务"; Flush();
                Check(Displayed().Select(x=>x.Text.Substring(0,2)).SequenceEqual(new[]{"1.","2."}),"numbered items remain in send order in search");
                p.Window.Close(); p.Dispose();
                CheckFeatures(folder);
                CheckDetails(Path.Combine(folder,"details"));
                CheckSyncModel();
                CheckAccounts(Path.Combine(folder,"accounts"));
                CheckLibrary(Path.Combine(folder,"library"));
                CheckMenus(Path.Combine(folder,"menus"));
                CheckComposerScroll(Path.Combine(folder,"composer-scroll"));
                CheckPicturePaste(Path.Combine(folder,"pictures"));
                CheckMultiplePictures(Path.Combine(folder,"multi-pictures"));
                CheckFilePaste(Path.Combine(folder,"file-paste"));
                CheckMixedList(Path.Combine(folder,"mixed-list"));
                CheckSettings(Path.Combine(folder,"settings"));
                CheckHeight(Path.Combine(folder,"height"));
                CheckEdge(Path.Combine(folder,"edge"));
                foreach (var f in Directory.GetFiles(folder)) File.Delete(f);
                Directory.Delete(folder);
                app.Shutdown(); return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
