using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Blink
{
    internal sealed partial class Panel
    {
        internal Popup DetailSchedulePopup { get; private set; }

        private Action BindDetailSchedule(Window owner, Entry draft, Button date, Action<string> status)
        {
            var caption = new TextBlock { FontSize=13, Foreground=Quiet, Margin=new Thickness(6,0,0,0),
                VerticalAlignment=VerticalAlignment.Center };
            var line = new StackPanel { Orientation=Orientation.Horizontal };
            line.Children.Add(MenuGlyph("M3,3 H13 Q15,3 15,5 V13 Q15,15 13,15 H3 Q1,15 1,13 V5 Q1,3 3,3 Z M5,1 V5 M11,1 V5 M1,7 H15 M5,10.5 H6 M9,10.5 H10",Quiet));
            line.Children.Add(caption);
            date.Content = line;

            void Update()
            {
                var day = DateOf(draft);
                var today = DateTime.Today;
                string prefix = Math.Abs((day-today).Days)<=1 ? Label(day)+" · " : "";
                caption.Text = prefix + day.ToString(day.Year==today.Year ? "M月d日" : "yyyy年M月d日",Chinese)
                    + (string.IsNullOrEmpty(draft.Time) ? "" : "  "+draft.Time);
                AutomationProperties.SetName(date,"安排日期，"+caption.Text);
            }
            void Open()
            {
                if (!date.IsEnabled || DetailSchedulePopup?.IsOpen==true) return;
                date.BringIntoView();
                OpenDetailSchedule(owner,draft,date,Update,status);
            }
            Update();
            date.Click += (s,e) => Open();
            return Open;
        }

        private void OpenDetailSchedule(Window owner, Entry draft, Button date, Action update, Action<string> status)
        {
            var panel = new StackPanel { Width=266 };
            var frame = new Border { Child=panel, Margin=new Thickness(7), Padding=new Thickness(15,11,15,13),
                BorderThickness=new Thickness(1), BorderBrush=Line, Background=lightMode ? Brushes.White : Ink("#212328"),
                CornerRadius=new CornerRadius(14), UseLayoutRounding=true,
                Effect=new DropShadowEffect { BlurRadius=10, ShadowDepth=2, Opacity=.26 } };
            frame.Resources.MergedDictionaries.Add(root.Resources);
            TextElement.SetFontFamily(frame,owner.FontFamily);
            KeyboardNavigation.SetTabNavigation(frame,KeyboardNavigationMode.Cycle);
            var popup = DetailSchedulePopup = new Popup { PlacementTarget=date, Placement=PlacementMode.Bottom,
                AllowsTransparency=true, StaysOpen=desktop==null, HorizontalOffset=-7, VerticalOffset=-5, Child=frame };

            var day = DateOf(draft);
            var groups = ShelfItems(Shelf.Inbox).ToLookup(DateOf);
            var chosen = new TextBlock { FontSize=13, Foreground=Light, VerticalAlignment=VerticalAlignment.Center };
            bool error = false;
            // The visible month can be different from the day awaiting confirmation.
            MonthView calendar = null;
            void Render(DateTime page)
            {
                calendar.Render(page,d=>groups[d].Count(x=>!x.Done),d=>groups[d].Count(),day);
                if (!error) chosen.Text = day.ToString("yyyy年M月d日",Chinese);
            }
            calendar = new MonthView(d=>{ day=d; Render(d); }) { Tag="DetailMonth", Browse=Render };
            calendar.SetPalette(lightMode,Light,Accent,Highlight);
            panel.Children.Add(calendar);
            Render(day);
            panel.Children.Add(new Border { Height=1, Background=Line, Margin=new Thickness(0,5,0,10) });

            var time = new TextBox { Tag="DetailTime", Text=draft.Time ?? "", Width=62, FontSize=13,
                VerticalAlignment=VerticalAlignment.Center, TextAlignment=TextAlignment.Center };
            AutomationProperties.SetName(time,"时间，24 小时制，留空表示全天");
            BindTextMenu(time);
            var hint = new TextBlock { Text="添加时间", FontSize=12, Foreground=Quiet,
                HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center,
                IsHitTestVisible=false };
            var field = new Grid();
            field.Children.Add(time);
            field.Children.Add(hint);
            var clear = new Button { Tag="ClearDetailTime", MinWidth=24, MinHeight=28, Focusable=true,
                Content=MenuGlyph("M4,4 L12,12 M4,12 L12,4",Quiet) };
            AutomationProperties.SetName(clear,"清除时间");
            clear.Click += (s,e) => { time.Clear(); time.Focus(); };
            var controls = new StackPanel { Orientation=Orientation.Horizontal };
            controls.Children.Add(MenuGlyph("M15,8 A7,7 0 1 1 1,8 A7,7 0 1 1 15,8 M8,4 V8 L11,10",Quiet));
            controls.Children.Add(field);
            controls.Children.Add(clear);
            var clock = new Border { Child=controls, Padding=new Thickness(8,0,3,0), Height=33, Background=Surface,
                BorderThickness=new Thickness(1), BorderBrush=Line, CornerRadius=new CornerRadius(8) };
            clock.MouseLeftButtonDown+=(s,e)=>time.Focus();
            var row = new DockPanel();
            DockPanel.SetDock(clock,Dock.Right);
            row.Children.Add(clock);
            row.Children.Add(chosen);
            panel.Children.Add(row);
            void RefreshTime()
            {
                bool blank = string.IsNullOrWhiteSpace(time.Text);
                hint.Visibility = blank && !time.IsKeyboardFocused ? Visibility.Visible : Visibility.Collapsed;
                clear.Visibility = blank ? Visibility.Hidden : Visibility.Visible;
                clock.BorderBrush = error ? WarningInk : time.IsKeyboardFocused ? FocusLine : Line;
            }
            void ClearError()
            {
                if (!error) return;
                error=false;
                chosen.Foreground=Light;
                chosen.Text=day.ToString("yyyy年M月d日",Chinese);
                status("");
            }
            time.TextChanged += (s,e) => { ClearError(); RefreshTime(); };
            time.IsKeyboardFocusWithinChanged += (s,e) => RefreshTime();
            RefreshTime();

            void Close()
            {
                popup.IsOpen = false;
                date.Focus();
            }
            void Apply()
            {
                var value = time.Text.Trim().Replace('：',':');
                if ((value.Length==3 || value.Length==4) && !value.Contains(":"))
                    value=value.Insert(value.Length-2,":");
                string formatted = null;
                if (value.Length>0)
                {
                    if (!DateTime.TryParseExact(value,"H:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var parsed))
                    {
                        time.Focus(); time.SelectAll();
                        clock.BorderBrush=WarningInk;
                        error=true;
                        chosen.Foreground=WarningInk;
                        chosen.Text="时间格式如 09:30";
                        status("请按 09:30 的格式输入时间，或留空。");
                        return;
                    }
                    formatted = parsed.ToString("HH:mm",CultureInfo.InvariantCulture);
                }
                draft.Day=DayKey(day);
                draft.Time=formatted;
                update();
                Close();
            }
            var actions = new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right,
                Margin=new Thickness(0,12,0,0) };
            var cancel = new Button { Tag="CancelDetailDate", Content="取消", FontSize=13, Foreground=Quiet, Width=58 };
            var apply = new Button { Tag="ApplyDetailDate", Content="确定", FontSize=13, FontWeight=FontWeights.SemiBold,
                Foreground=(Brush)root.Resources["OnAccent"], Background=Highlight, Width=68, Margin=new Thickness(6,0,0,0) };
            cancel.Click+=(s,e)=>Close();
            apply.Click+=(s,e)=>Apply();
            actions.Children.Add(cancel);
            actions.Children.Add(apply);
            panel.Children.Add(actions);
            void KeyDown(object sender, KeyEventArgs e)
            {
                if (e.Key==Key.Escape) { e.Handled=true; Close(); }
                else if (e.Key==Key.Enter && time.IsKeyboardFocused) { e.Handled=true; Apply(); }
            }
            void Dismiss(object sender,EventArgs e) => popup.IsOpen=false;
            owner.Closed+=Dismiss;
            owner.PreviewKeyDown+=KeyDown;
            frame.PreviewKeyDown+=KeyDown;
            popup.Closed+=(s,e)=>{
                ClearError();
                owner.Closed-=Dismiss;
                owner.PreviewKeyDown-=KeyDown;
                frame.Resources.MergedDictionaries.Clear();
                if (DetailSchedulePopup==popup) DetailSchedulePopup=null;
            };
            popup.IsOpen=true;
        }
    }
}
