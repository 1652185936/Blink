using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Automation;
using System.Text.RegularExpressions;

namespace Blink
{
    internal sealed partial class Panel
    {
        static SolidColorBrush Ink(string color)
        {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(color);
            brush.Freeze(); return brush;
        }
        static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");
        private DateTime selected = DateTime.Today;
        private DateTime lastDay = DateTime.Today;
        private MonthView month;
        private bool calendarOpen;
        private void RefreshToday()
        {
            if (lastDay == DateTime.Today) return;
            lastDay = DateTime.Today;
            if (!calendarOpen && Book.DraftDay == null) selected = lastDay;
            AssignLabel();
            RefreshList(false);
        }

        static string DayKey(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        static DateTime ParseDay(string key, DateTime fallback)
        {
            DateTime result;
            return DateTime.TryParseExact(key,"yyyy-MM-dd",CultureInfo.InvariantCulture,
                DateTimeStyles.None,out result) ? result.Date : fallback.Date;
        }
        static DateTime DateOf(Entry item) => ParseDay(item.Day, item.CreatedUtc.ToLocalTime());
        static string Label(DateTime day)
        {
            int days = (day - DateTime.Today).Days;
            if (days == 0) return "今天";
            if (days == 1) return "明天";
            if (days == -1) return "昨天";
            return day.ToString(day.Year == DateTime.Today.Year ? "M月d日" : "yyyy/M/d", Chinese);
        }

        void InitCalendar()
        {
            month = new MonthView(day => {
                selected = day.Date; explicitDate = true; AssignLabel(); UpdateDraftDay();
                RefreshList(true); FocusInput();
            });
            month.Dropped = MoveToDay;
            month.SetPalette(lightMode, Light, Accent, Highlight);
            Get<ContentControl>("Month").Content = month;
            WireDragCalendar();
            Click("Calendar", () => CalendarMode(!calendarOpen));
        }

        void AssignLabel()
        {
            var label = Get<TextBlock>("AssignLabel");
            var day = ScheduledDay();
            string time = inferred?.Time;
            label.Text = day == DateTime.Today ? time ?? "" : Label(day) + (time == null ? "" : "  " + time);
            Show("AssignLabel", label.Text.Length > 0);
            Show("IgnoreDate", label.Text.Length > 0 && (inferred != null || time != null));
            AutomationProperties.SetName(Btn("IgnoreDate"), inferred != null ? "取消这次时间识别" : "移除时间");
        }

        void UpdateDraftDay()
        {
            if (changing) return;
            string key = EmptyComposer ? null : DayKey(selected);
            if (Book.DraftDay != key) { Book.DraftDay = key; Changed(); }
        }

        void CalendarMode(bool open)
        {
            if (open) { shelf = Shelf.Inbox; Search(false); }
            calendarOpen = open;
            if (!open && EmptyComposer)
                { selected = DateTime.Today; explicitDate = false; }
            AutomationProperties.SetName(Btn("Calendar"), open ? "返回全部待办" : "查看日历");
            DrawCalendarGlyph();
            Show("Dates",open);
            AssignLabel(); RefreshList(true); RequestFit(); FocusInput();
        }

        private void DrawCalendarGlyph(bool dragging = false)
        {
            var glyph = Get<Path>("CalendarGlyph");
            if (calendarOpen || dragging) glyph.Stroke = Accent;
            else glyph.ClearValue(Shape.StrokeProperty);
        }

        private void SetMascot(bool greeting, bool finished = false)
        {
            Show("Welcome", greeting);
            var image = Get<Image>("HeaderMascot");
            image.Source = greeting ? (ImageSource)root.FindResource("Acorn") : finished ? Mascot.Flight : Mascot.Face;
            image.Width = image.Height = greeting ? 22 : finished ? 31 : 27;
            Show("EarMarks", !greeting);
            var glints = Get<Path>("CompletionGlints");
            glints.BeginAnimation(UIElement.OpacityProperty, null);
            glints.Opacity = finished ? 1 : 0;
        }

        // Only a deliberate check-off should play the glint, never a search or a refresh.
        private void CompletionFeedback()
        {
            var glints = Get<Path>("CompletionGlints");
            if (!SystemParameters.ClientAreaAnimation || glints.Opacity == 1) return;
            glints.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(560)) { FillBehavior = FillBehavior.Stop });
        }

        private void RefreshList(bool reset, Entry reveal = null)
        {
            var list = Get<StackPanel>("Rows");
            list.Children.Clear();
            var all = ShelfItems(shelf);
            string q = query.Text.Trim();
            if (calendarOpen)
            {
                var groups = all.ToLookup(DateOf);
                month.Render(selected, d => groups[d].Count(t=>!t.Done), d => groups[d].Count());
                Get<TextBlock>("DayLabel").Text = selected.ToString("M月d日   dddd", Chinese)
                    + (selected == DateTime.Today ? "   ·   今天" : "");
                all = groups[selected];
            }
            else if (q.Length > 0)
                all = all.Where(x => x.TextWithPaths.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    x.Body.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    x.Steps.Any(step => step.Text.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0));

            // Keep the saved order in every view, including when completion changes.
            var visible = all.ToList();
            int pending = visible.Count(x => !x.Done);
            Get<TextBlock>("Heading").Text = calendarOpen ? "日历" : ShelfLabel(shelf);
            Get<TextBlock>("Count").Text = (shelf == Shelf.Inbox ? pending : visible.Count).ToString();
            Get<TextBlock>("SearchHint").Text = shelf == Shelf.Inbox ? "搜索全部待办" : "搜索" + ShelfLabel(shelf);
            // Mark date changes in the visible sequence without moving any records.
            bool showDays = !calendarOpen && (shelf==Shelf.Inbox || shelf==Shelf.Starred) &&
                visible.Any(item=>DateOf(item)!=DateTime.Today);
            DateTime? previous = null;
            Grid target = null;
            foreach (var item in visible)
            {
                var day=DateOf(item);
                var row = IsTrashed(item) || item.Archived ? StoredRow(item) :
                    Row(item,day,showDays && day!=previous,previous==null);
                previous=day;
                list.Children.Add(row);
                if (item == reveal) target = row;
            }

            Show("Empty", visible.Count == 0);
            SetMascot(visible.Count == 0 && shelf == Shelf.Inbox && !calendarOpen && !query.IsVisible,
                shelf == Shelf.Inbox && q.Length == 0 && visible.Count > 0 && pending == 0);
            var empty = Get<TextBlock>("Empty");
            empty.Margin = new Thickness(0,calendarOpen ? 14 : 15,0,15);
            empty.Text = q.Length > 0 ? "没找到相关待办" : calendarOpen ? "这天还没有安排" : EmptyShelf();
            RequestFit();
            if (target != null)
            {
                // Reveal the submitted row after layout.
                target.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
                    new Action(() => { if (target.IsVisible) target.BringIntoView(); }));
            }
            else if (reset) Get<ScrollViewer>("Scroll").ScrollToTop();
        }

        FrameworkElement DayDivider(DateTime day,bool first)
        {
            var divider = new DockPanel { Margin=new Thickness(12,first?0:10,12,2), Height=24,
                IsHitTestVisible=false };
            var label = new TextBlock { Tag="DayDivider", Text=Label(day), FontSize=12.5,
                FontWeight=FontWeights.SemiBold, Foreground=day==DateTime.Today ? Accent : Quiet,
                VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0) };
            AutomationProperties.SetName(label,label.Text);
            divider.Children.Add(label);
            if (day == DateTime.Today)
            {
                var acorn = new Image { Source=(ImageSource)root.FindResource("Acorn"), Tag="TodayAcorn",
                    Width=15, Height=15, Margin=new Thickness(8,0,0,0) };
                DockPanel.SetDock(acorn,Dock.Right);
                divider.Children.Add(acorn);
            }
            divider.Children.Add(new Border { Height=1,Background=Line,Opacity=.72,VerticalAlignment=VerticalAlignment.Center });
            return divider;
        }

        Button ScheduleButton(Entry item, bool showTime)
        {
            var color = showTime && !item.Done && DateOf(item)<=DateTime.Today ? Accent : Quiet;
            var stamp = new StackPanel { Orientation=Orientation.Horizontal };
            stamp.Children.Add(new Path{Stroke=color,StrokeThickness=1.2,VerticalAlignment=VerticalAlignment.Center,
                Data=Geometry.Parse("M12,6.5 A5.5,5.5 0 1 1 1,6.5 A5.5,5.5 0 1 1 12,6.5 M6.5,3.5 V6.5 L8.6,8")});
            if (showTime)
                stamp.Children.Add(new TextBlock{Text=item.Time,Foreground=color,FontSize=12,Margin=new Thickness(5,0,0,0)});
            var date=new Button{Content=stamp,Tag="ArrangeDate",MinHeight=24,MinWidth=24,
                Padding=showTime ? new Thickness(2,0,5,0) : new Thickness(0)};
            AutomationProperties.SetName(date, "安排日期，"+Label(DateOf(item))+" "+item.Time);
            date.Click+=(s,e)=>OpenDetails(item, schedule:true);
            return date;
        }

        private Grid Row(Entry item, DateTime day, bool showDay, bool first)
        {
            var row = new Grid { Margin = new Thickness(3,0,3,0), Background = Brushes.Transparent, Tag = item };
            for (int i=0;i<4;i++) row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.RowDefinitions[1].MinHeight=42;
            bool opened = expanded.Contains(item.Id);
            int complete = item.Steps.Count(x=>x.Done);
            var circle = new Grid { Width = 19, Height = 19 };
            circle.Children.Add(new Ellipse {
                Stroke = item.Done ? Highlight : Quiet, StrokeThickness = 1.4, Width = 17, Height = 17,
                Fill = item.Done ? Highlight : Brushes.Transparent
            });
            if (item.Done) circle.Children.Add(new Path {
                Data = Geometry.Parse("M5,9 L8,12 14,6"), Stroke = Ink("#151619"), StrokeThickness = 1.9
            });
            var links = ReferenceParser.Split(item.Text,out var raw);
            if (raw.Length==0 && item.ImageOrigin!=null) raw=System.IO.Path.GetFileName(item.ImageOrigin);
            bool photoOnly=raw.Length==0 && !string.IsNullOrEmpty(item.Image);
            bool primaryReference=raw.Length==0 && !photoOnly && (links.Length>0 || item.Files!=null);
            double offset=photoOnly ? 12 : primaryReference ? 0 : (BodySize-15)/2;
            var toggle = new Button { Content = circle, Width = 40, Height = 38,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0,2+offset,0,0) };
            AutomationProperties.SetName(toggle, item.Done ? "恢复待办" : "标为完成");
            toggle.Click += (s,e) => {
                item.Done = !item.Done;
                foreach(var step in item.Steps) step.Done=item.Done;
                Changed(); Save(); RefreshList(false);
                if (item.Done) CompletionFeedback();
                FocusInput();
            };
            Grid.SetRow(toggle,1); row.Children.Add(toggle);
            var number = Regex.Match(raw, @"^([0-9]{1,4}[.、．)）])\s*(?=[^\d\s])");
            var title = new DockPanel();
            if (item.Important) {
                var star = Star();
                DockPanel.SetDock(star,Dock.Left); title.Children.Add(star);
            }
            if (number.Success) {
                var index = new TextBlock { Text=number.Groups[1].Value, FontSize=BodySize-1, LineHeight=BodySize+7,
                    MinWidth=BodySize*.75, Margin=new Thickness(0,0,5,0), Foreground=Quiet };
                DockPanel.SetDock(index,Dock.Left); title.Children.Add(index);
                raw=raw.Substring(number.Length);
            }
            bool compact = item.Steps.Count>0 && !opened;
            var text = new TextBlock {
                Text = compact ? raw.Replace("\r","").Replace("\n","  ") : raw,
                Tag="RowText", FontSize = BodySize, TextWrapping = compact ? TextWrapping.NoWrap : TextWrapping.Wrap, LineHeight = BodySize + 7,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = item.Done ? Quiet : Light, Cursor = Cursors.Hand,
                TextDecorations = item.Done ? TextDecorations.Strikethrough : null
            };
            if (raw.Length!=0) title.Children.Add(text);
            var content = RecordContent(item,title.Children.Count>0 ? title : null,links);
            var body = new DockPanel { Margin = new Thickness(41,0,1,0), LastChildFill = true };
            var actions=new StackPanel {Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Top,
                Opacity=0, Margin=new Thickness(1,7+offset,0,0)};
            bool timed=!string.IsNullOrEmpty(item.Time);
            if (!calendarOpen && day!=DateTime.Today && !timed) actions.Children.Add(ScheduleButton(item,false));
            var more = new Button { MinWidth=24,MinHeight=26,Width=25,Height=27,
                Content=new Path {Stroke=Quiet,StrokeThickness=2.5,Data=Geometry.Parse("M1,3 h0.1 M6,3 h0.1 M11,3 h0.1")} };
            AutomationProperties.SetName(more, "更多操作");
            more.Click+=(s,e)=>OpenMenu(Options(item),more,alignRight:true);
            actions.Children.Add(more);
            DockPanel.SetDock(actions,Dock.Right); body.Children.Add(actions);
            if (!string.IsNullOrWhiteSpace(item.Body))
            {
                var note=StepAction("DetailBodyMark","查看正文",
                    StepGlyph("M3,1 H13 Q15,1 15,3 V10 L10,15 H3 Q1,15 1,13 V3 Q1,1 3,1 Z M5,5 H11 M5,9 H8 M10,15 V10 H15",Quiet),
                    ()=>OpenDetails(item));
                note.VerticalAlignment=VerticalAlignment.Top;
                note.Margin=new Thickness(0,7+offset,0,0);
                DockPanel.SetDock(note,Dock.Right);
                body.Children.Add(note);
            }
            double inset=primaryReference ? 7 : photoOnly ? 6 : 10;
            var edit = new Border { Padding = new Thickness(1,inset,0,timed || item.Steps.Count>0 ? 3 : inset),
                Background = Brushes.Transparent, Child = content };
            body.Children.Add(edit); Grid.SetRow(body,1);row.Children.Add(body);
            if(showDay) row.Children.Add(DayDivider(day,first));
            var meta = new StackPanel { Orientation=Orientation.Horizontal, Margin=new Thickness(40,0,0,6) };
            if (item.Steps.Count>0)
            {
                var progress = new StackPanel {Orientation=Orientation.Horizontal};
                var bar = new Grid {Width=44,Height=4,Margin=new Thickness(0,0,8,0)};
                bar.Children.Add(new Border{CornerRadius=new CornerRadius(2),Background=Line});
                bar.Children.Add(new Border{CornerRadius=new CornerRadius(2),HorizontalAlignment=HorizontalAlignment.Left,
                    Width=44.0*complete/item.Steps.Count,Background=Accent});
                progress.Children.Add(bar);
                progress.Children.Add(new TextBlock {Text=complete+" / "+item.Steps.Count,FontSize=12,Foreground=complete>0 ? Accent:Quiet});
                progress.Children.Add(new Path{Data=Geometry.Parse(opened?"M1,6 L5,2 9,6":"M1,2 L5,6 9,2"),
                    VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6,0,0,0),Stroke=Quiet});
                var expand = new Button{Content=progress, Tag="ExpandSteps", Padding=new Thickness(3,0,6,0),MinHeight=24};
                AutomationProperties.SetName(expand, opened ? "收起子任务" : "查看子任务");
                expand.Click+=(s,e)=>{ if (!expanded.Add(item.Id)) expanded.Remove(item.Id); RefreshList(false,item); };
                meta.Children.Add(expand);
            }
            if(timed) meta.Children.Add(ScheduleButton(item,true));
            if(meta.Children.Count>0) {Grid.SetRow(meta,2); row.Children.Add(meta);}
            if(opened) {
                var steps=StepList(item);
                steps.Margin=new Thickness(42,0,9,7); Grid.SetRow(steps,3); row.Children.Add(steps);
            }
            void ShowActions() => actions.Opacity=row.IsMouseOver || actions.IsKeyboardFocusWithin ? 1 : 0;
            row.MouseEnter += (s,e) => ShowActions();
            row.MouseLeave += (s,e) => ShowActions();
            actions.IsKeyboardFocusWithinChanged += (s,e) => ShowActions();
            row.ContextMenu = Options(item);
            WireRowDrag(row,edit,item);
            return row;
        }

        static string CopyText(Entry item) => string.Join(Environment.NewLine,
            new[]{item.TextWithPaths,item.Body}.Where(part=>part.Length>0));

        private ContextMenu Options(Entry item)
        {
            var menu = NewMenu();
            Action<string,Action> add = (name, action) => AddChoice(menu,name,action);
            add(item.Important ? "取消重要" : "标为重要", () => ToggleImportant(item));
            add("打开详情", () => OpenDetails(item));
            if(item.Steps.Count==0) add("智能拆分为子任务", () => SplitSteps(item));
            add("添加子任务", () => AddStep(item));
            add("安排日期", () => OpenDetails(item, schedule:true));
            if (item.Image!=null) add("查看图片",()=>Preview(item.Image));
            add("复制文字", () => {
                try { Clipboard.SetText(CopyText(item)); } catch (Exception) { Notice("剪贴板正忙，请重试。"); }
            });
            AddDivider(menu);
            add("归档", () => PutAway(item, true, false));
            AddChoice(menu,"移到回收站", () => PutAway(item, false, true)).Foreground=WarningInk;
            return menu;
        }
    }
}
