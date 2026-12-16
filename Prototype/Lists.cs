using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Documents;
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
        static readonly Brush Accent = Ink("#FFD479"), Quiet = Ink("#999AA3"), Light = Ink("#F2F2F3");
        static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");
        private DateTime selected = DateTime.Today;
        private DateTime lastDay = DateTime.Today;
        private MonthView month;
        private bool calendarOpen;
        private void RefreshToday()
        {
            if (lastDay == DateTime.Today) return;
            lastDay = DateTime.Today;
            if (!calendarOpen && editing == null && Book.DraftDay == null) selected = lastDay;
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
            Get<ContentControl>("Month").Content = month;
            WireDragCalendar();
            Click("Calendar", () => CalendarMode(!calendarOpen));
        }

        void AssignLabel()
        {
            var label = Get<TextBlock>("AssignLabel");
            var day = ScheduledDay();
            string time = inferred?.Time ?? (clearTime ? null : editing?.Time);
            label.Text = day == DateTime.Today ? time ?? "" : Label(day) + (time == null ? "" : "  " + time);
            Show("AssignLabel", label.Text.Length > 0);
            Show("IgnoreDate", label.Text.Length > 0 && (inferred != null || time != null));
            AutomationProperties.SetName(Btn("IgnoreDate"), inferred != null ? "取消这次时间识别" : "移除时间");
        }

        void UpdateDraftDay()
        {
            if (editing != null || changing) return;
            string key = string.IsNullOrWhiteSpace(input.Text) && attachment == null ? null : DayKey(selected);
            if (Book.DraftDay != key) { Book.DraftDay = key; Changed(); }
        }

        void CalendarMode(bool open)
        {
            if (open) Search(false);
            calendarOpen = open;
            if (!open && editing == null && string.IsNullOrWhiteSpace(input.Text) && attachment == null)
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

        private void RefreshList(bool reset, Entry reveal = null)
        {
            var list = Get<StackPanel>("Rows");
            list.Children.Clear();
            var all = Book.Items.AsEnumerable();
            string q = query.Text.Trim();
            if (calendarOpen)
            {
                var groups = Book.Items.ToLookup(DateOf);
                month.Render(selected, d => groups[d].Count(t=>!t.Done), d => groups[d].Count());
                Get<TextBlock>("DayLabel").Text = selected.ToString("M月d日   dddd", Chinese)
                    + (selected == DateTime.Today ? "   ·   今天" : "");
                all = groups[selected];
            }
            else if (q.Length > 0)
                all = all.Where(x => x.Text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    x.Steps.Any(step => step.Text.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0));

            // Keep the saved order in every view, including when completion changes.
            var visible = all.ToList();
            int pending = visible.Count(x => !x.Done);
            Get<TextBlock>("Heading").Text = calendarOpen ? "日历" : "闪记";
            Get<TextBlock>("Count").Text = pending.ToString();
            Grid target = null;
            foreach (var item in visible)
            {
                var row = Row(item);
                list.Children.Add(row);
                if (item == reveal) target = row;
            }

            Show("Empty", visible.Count == 0);
            var empty = Get<TextBlock>("Empty");
            empty.Margin = new Thickness(0,calendarOpen ? 14 : 15,0,15);
            empty.Text = q.Length > 0 ? "没找到相关待办" : calendarOpen ? "这天还没有安排" : "写下第一件事，按 Enter 发送";
            RequestFit();
            if (target != null)
            {
                // Reveal the submitted row after layout.
                target.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
                    new Action(() => { if (target.IsVisible) target.BringIntoView(); }));
            }
            else if (reset) Get<ScrollViewer>("Scroll").ScrollToTop();
        }

        private Grid Row(Entry item)
        {
            var row = new Grid { MinHeight = 42, Margin = new Thickness(3,0,3,0), Background = Brushes.Transparent, Tag = item };
            for (int i=0;i<3;i++) row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            bool opened = expanded.Contains(item.Id);
            int complete = item.Steps.Count(x=>x.Done);
            var circle = new Grid { Width = 19, Height = 19 };
            circle.Children.Add(new Ellipse {
                Stroke = item.Done ? Accent : Quiet, StrokeThickness = 1.4, Width = 17, Height = 17,
                Fill = item.Done ? Accent : Brushes.Transparent
            });
            if (item.Done) circle.Children.Add(new Path {
                Data = Geometry.Parse("M5,9 L8,12 14,6"), Stroke = Ink("#151619"), StrokeThickness = 1.9
            });
            var toggle = new Button { Content = circle, Width = 40, Height = 38,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0,2,0,0) };
            AutomationProperties.SetName(toggle, item.Done ? "恢复待办" : "标为完成");
            toggle.Click += (s,e) => {
                item.Done = !item.Done;
                foreach(var step in item.Steps) step.Done=item.Done;
                Changed(); Save(); RefreshList(false); FocusInput();
            };
            row.Children.Add(toggle);
            string raw = string.IsNullOrWhiteSpace(item.Text) ? "图片" : item.Text;
            var number = Regex.Match(raw, @"^([0-9]{1,4}[.、．)）])\s*(?=[^\d\s])");
            var title = new DockPanel();
            if (number.Success) {
                var index = new TextBlock { Text=number.Groups[1].Value, FontSize=14, LineHeight=22,
                    Margin=new Thickness(0,0,6,0), Foreground=Quiet };
                DockPanel.SetDock(index,Dock.Left); title.Children.Add(index);
                raw=raw.Substring(number.Length);
            }
            bool compact = item.Steps.Count>0 && !opened;
            var text = new TextBlock {
                Text = compact ? raw.Replace("\r","").Replace("\n","  ") : raw,
                FontSize = 15, TextWrapping = compact ? TextWrapping.NoWrap : TextWrapping.Wrap, LineHeight = 22,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = item.Done ? Quiet : Light, Cursor = Cursors.Hand,
                TextDecorations = item.Done ? TextDecorations.Strikethrough : null
            };
            // Let the last few CJK characters share a line with the end of the sentence.
            if (!compact && raw.Length >= 12 && !raw.Contains("\n")) {
                double natural = new FormattedText(raw, Chinese, FlowDirection.LeftToRight,
                    new Typeface(root.GetValue(TextElement.FontFamilyProperty) as FontFamily,
                    FontStyles.Normal,FontWeights.Normal,FontStretches.Normal),text.FontSize,
                    Light,VisualTreeHelper.GetDpi(root).PixelsPerDip).Width;
                text.SizeChanged += (s,e) => {
                    if (!e.WidthChanged) return;
                    double width=e.NewSize.Width;
                    double slack=(natural>width && natural-width<text.FontSize*3.5) ? width*.18 : 0;
                    text.Padding=new Thickness(0,0,slack,0);
                };
            }
            title.Children.Add(text);
            var body = new DockPanel { Margin = new Thickness(41,0,1,0), LastChildFill = true };
            var more = new Button { MinWidth=24,MinHeight=26,Width=25,Height=27,Opacity=0,
                VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(1,7,0,0),
                Content=new Path {Stroke=Quiet,StrokeThickness=2.5,Data=Geometry.Parse("M1,3 h0.1 M6,3 h0.1 M11,3 h0.1")} };
            AutomationProperties.SetName(more, "更多操作");
            more.Click+=(s,e)=>{var menu=Options(item); menu.PlacementTarget=more;
                menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom; menu.IsOpen=true;};
            DockPanel.SetDock(more,Dock.Right); body.Children.Add(more);
            if (!string.IsNullOrEmpty(item.Image))
            {
                var clip = new Button { Content = new Path {
                    Data = Geometry.Parse("M14,10 L8,16 A4.5,4.5 0 0 1 1,10 L9,2 A3.2,3.2 0 0 1 14,7 L7,14 A1.7,1.7 0 0 1 4.5,11.5 L11,5"),
                    Stroke = Quiet, StrokeThickness=1.4
                }};
                AutomationProperties.SetName(clip, "查看图片");
                clip.Click += (s,e) => Preview(item.Image);
                DockPanel.SetDock(clip,Dock.Right); body.Children.Add(clip);
            }
            var edit = new Border { Padding = new Thickness(1,10,0,10), Background = Brushes.Transparent, Child = title };
            body.Children.Add(edit); row.Children.Add(body);
            var meta = new StackPanel { Orientation=Orientation.Horizontal, Margin=new Thickness(40,-4,0,6) };
            if (item.Steps.Count>0)
            {
                var progress = new StackPanel {Orientation=Orientation.Horizontal};
                var bar = new Grid {Width=44,Height=4,Margin=new Thickness(0,0,8,0)};
                bar.Children.Add(new Border{CornerRadius=new CornerRadius(2),Background=Ink("#43454A")});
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
            DateTime day = DateOf(item);
            if ((!calendarOpen && day != DateTime.Today) || !string.IsNullOrEmpty(item.Time)) {
                var color = !item.Done && day<=DateTime.Today ? Accent : Quiet;
                var dayText = calendarOpen ? item.Time : (Label(day)+"   "+item.Time).Trim();
                var stamp = new StackPanel { Orientation=Orientation.Horizontal };
                stamp.Children.Add(new Path{Stroke=color,StrokeThickness=1.2,VerticalAlignment=VerticalAlignment.Center,
                    Data=Geometry.Parse("M12,6.5 A5.5,5.5 0 1 1 1,6.5 A5.5,5.5 0 1 1 12,6.5 M6.5,3.5 V6.5 L8.6,8")});
                stamp.Children.Add(new TextBlock{Text=dayText,Foreground=color,FontSize=12,Margin=new Thickness(5,0,0,0)});
                var date=new Button{Content=stamp,Padding=new Thickness(3,0,5,0),MinHeight=24};
                AutomationProperties.SetName(date, "安排日期");
                date.Click+=(s,e)=>{BeginEdit(item); if(editing==item) CalendarMode(true);};
                meta.Children.Add(date);
            }
            if(meta.Children.Count>0) {Grid.SetRow(meta,1); row.Children.Add(meta);}
            if(opened) {
                var steps=StepList(item);
                steps.Margin=new Thickness(42,0,9,7); Grid.SetRow(steps,2); row.Children.Add(steps);
            }
            row.MouseEnter += (s,e) => more.Opacity=1;
            row.MouseLeave += (s,e) => more.Opacity=0;
            row.ContextMenu = Options(item);
            WireRowDrag(row,edit,item);
            return row;
        }

        void BeginEdit(Entry item)
        {
            if (item == editing) { FocusInput(); return; }
            if (editing != null)
            {
                Notice("正在修改另一条待办。请先保存或取消。"); return;
            }
            SetEditor(item);
        }

        private ContextMenu Options(Entry item)
        {
            var menu = new ContextMenu { FontFamily = root.GetValue(TextElement.FontFamilyProperty) as FontFamily, FontSize=13,
                Background=Ink("#212328"), Foreground=Light, BorderBrush=Ink("#404248"), Padding=new Thickness(4) };
            menu.Opened += (s,e) => BeginInteraction();
            menu.Closed += (s,e) => EndInteraction();
            Action<string,Action> add = (name, action) => {
                var button = new MenuItem { Header = name, Foreground=Light, Background=Ink("#212328") };
                button.Template=(ControlTemplate)root.Resources["MenuChoice"];
                button.Click += (s,e) => action(); menu.Items.Add(button);
            };
            add("修改", () => BeginEdit(item));
            if(item.Steps.Count==0) add("智能拆分为子任务", () => SplitSteps(item));
            add("添加子任务", () => AddStep(item));
            add("安排日期", () => { BeginEdit(item); if (editing == item) CalendarMode(true); });
            add("复制文字", () => {
                try { Clipboard.SetText(item.Text); } catch (Exception) { Notice("剪贴板正忙，请重试。"); }
            });
            add("删除", () => {
                if (editing == item) SetEditor(null);
                int index = Book.Items.IndexOf(item);
                Book.Items.Remove(item);
                Changed(); RefreshList(false);
                if (Save()) Notice("已删除一条待办", "撤销", () => {
                    Book.Items.Insert(Math.Max(0,Math.Min(index,Book.Items.Count)),item);
                    Changed(); Save(); RefreshList(false,item);
                });
            });
            return menu;
        }
    }
}
