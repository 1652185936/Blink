using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Blink
{
    internal sealed partial class Panel
    {
        private Window detailWindow;

        private void OpenDetails(Entry item, bool focusTitle = false, bool schedule = false)
        {
            if (detailWindow != null) { detailWindow.Activate(); return; }
            FinishStep(true);
            if (!Book.Items.Contains(item)) return;
            var previous = Keyboard.FocusedElement as FrameworkElement;
            var bounds = workArea?.Invoke(Window) ?? Desktop.WorkArea(Window);
            var win = CreateDetails(item,bounds,focusTitle,schedule);
            win.Owner = Window;
            if (desktop==null)
            {
                win.ShowActivated=false;
                win.SourceInitialized+=(s,e)=>{ win.Left=Window.Left; win.Top=Window.Top; };
            }
            detailWindow = win;
            try { DuringInteraction(()=>win.ShowDialog()); }
            finally
            {
                detailWindow=null;
                win.Resources.MergedDictionaries.Clear();
                if (previous!=null && previous.IsVisible && previous.Focusable) previous.Focus();
                else if (query.IsVisible) query.Focus();
                else FocusInput();
            }
        }

        // Save a candidate notebook first. On failure no edit can leak into a later draft save.
        private void SaveDetails(Entry item, Entry draft)
        {
            int index=Book.Items.IndexOf(item);
            if (index<0 || item.Archived || IsTrashed(item))
                throw new InvalidOperationException("原记录已变更，请重新打开。");
            var snapshot=Book.CopySettings();
            snapshot.Items=new List<Entry>(Book.Items) { [index]=draft };
            store.Save(snapshot);
            bool completed=!item.Done && draft.Done;
            // Keep object identity for existing row, drag and subtask undo handlers.
            item.Text=draft.Text; item.Body=draft.Body;
            item.Day=draft.Day; item.Time=draft.Time;
            item.Photos=draft.Photos; item.Files=draft.Files; item.RemoteFiles=draft.RemoteFiles;
            item.Important=draft.Important; item.Done=draft.Done;
            for (int i=0; i<item.Steps.Count; i++) item.Steps[i].Done=draft.Steps[i].Done;
            dirty=false; draftTimer.Stop(); DailyBackup(); QueueSync();
            RefreshList(false);
            if (completed) CompletionFeedback();
        }

        private Window CreateDetails(Entry item, Rect bounds, bool focusTitle, bool schedule)
        {
            var draft=item.CopyForDetails();
            bool readOnly=item.Archived || IsTrashed(item);
            Border frame;
            using (var data=typeof(Panel).Assembly.GetManifestResourceStream("Details.xaml"))
                frame=(Border)XamlReader.Load(data);
            T Part<T>(string id) where T:FrameworkElement => (T)frame.FindName(id);
            Button ButtonFor(string id) => Part<Button>(id);
            var win=new Window {
                Title="记录详情 · 闪记", ShowInTaskbar=false, ResizeMode=ResizeMode.CanResize,
                WindowStyle=WindowStyle.None, AllowsTransparency=true, Background=Brushes.Transparent,
                Content=frame, UseLayoutRounding=true, FontSize=BodySize,
                MinWidth=Math.Min(bounds.Width,360), MinHeight=Math.Min(bounds.Height,310),
                FontFamily=(FontFamily)root.GetValue(TextElement.FontFamilyProperty)
            };
            win.Resources.MergedDictionaries.Add(root.Resources);
            // At 150% the visible area is 1461 × 1011 px, excluding the shadow margin.
            Desktop.CenterDialog(win,bounds,990,690);
            Part<DockPanel>("DetailBar").MouseLeftButtonDown+=(s,e)=>{
                if (e.LeftButton==MouseButtonState.Pressed) win.DragMove();
            };
            Part<Thumb>("DetailResize").DragDelta+=(s,e)=>{
                win.Width=Math.Max(win.MinWidth,win.Width+e.HorizontalChange);
                win.Height=Math.Max(win.MinHeight,win.Height+e.VerticalChange);
            };
            Part<Image>("DetailFace").Source=Mascot.Face;
            var status=Part<TextBlock>("DetailStatus");
            void Status(string text)
            {
                status.Foreground=WarningInk;
                status.Text=text;
                status.Visibility=string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
            }

            TextBox Editor(string name, string value, double size)
            {
                var editor=Part<TextBox>(name);
                var hint=Part<TextBlock>(name+"Hint");
                editor.FontSize=hint.FontSize=size;
                TextBlock.SetLineHeight(editor,size+9);
                hint.LineHeight=size+9;
                editor.IsReadOnly=readOnly;
                editor.Text=value;
                BindTextMenu(editor);
                void UpdateHint() => hint.Visibility=editor.Text.Length==0 && !readOnly ? Visibility.Visible : Visibility.Collapsed;
                UpdateHint();
                editor.TextChanged+=(s,e)=>{ UpdateHint(); Status(null); };
                return editor;
            }
            var title=Editor("DetailTitle",draft.Text,BodySize+6);
            var body=Editor("DetailBody",draft.Body,BodySize);
            var date=ButtonFor("DetailDate");
            var star=ButtonFor("DetailStar");
            var toggle=ButtonFor("DetailToggle");
            var save=ButtonFor("DetailSave");
            var cancel=ButtonFor("DetailCancel");
            var files=Part<StackPanel>("DetailFiles");
            var steps=Part<StackPanel>("DetailSteps");
            var openCalendar=BindDetailSchedule(win,draft,date,Status);
            BindDetailAttachments(win,draft,files,title,body,ButtonFor("DetailAttach"),Status);

            void MarkImportant()
            {
                var icon=Part<Path>("DetailStarIcon");
                icon.Fill=draft.Important ? Accent : Brushes.Transparent;
                icon.Stroke=draft.Important ? Accent : (Brush)root.Resources["Icon"];
                AutomationProperties.SetName(star,draft.Important ? "取消重要" : "标为重要");
            }
            star.Click+=(s,e)=>{ draft.Important=!draft.Important; MarkImportant(); };
            MarkImportant();

            var updateSteps=new List<Action>();
            void DrawCompletion()
            {
                var circle=Part<Ellipse>("DetailCircle");
                circle.Stroke=draft.Done ? Highlight : Quiet;
                circle.Fill=draft.Done ? Highlight : Brushes.Transparent;
                Part<Path>("DetailCheck").Visibility=draft.Done ? Visibility.Visible : Visibility.Collapsed;
                AutomationProperties.SetName(toggle,draft.Done ? "恢复待办" : "标为完成");
                foreach (var update in updateSteps) update();
            }
            foreach (var step in draft.Steps)
            {
                var line=new DockPanel { Margin=new Thickness(-5,4,0,0) };
                var stepButton=StepAction("DetailStep","子任务",null,()=>{
                    step.Done=!step.Done;
                    draft.Done=draft.Steps.All(st=>st.Done);
                    DrawCompletion();
                });
                stepButton.IsEnabled=!readOnly;
                stepButton.VerticalAlignment=VerticalAlignment.Top;
                line.Children.Add(stepButton);
                var caption=new TextBlock { Text=step.Text, FontSize=BodySize-1, TextWrapping=TextWrapping.Wrap,
                    Margin=new Thickness(6,3,0,1) };
                line.Children.Add(caption);
                steps.Children.Add(line);
                updateSteps.Add(()=>{
                    stepButton.Content=StepGlyph(step.Done ? "M1,7 L5,11 13,2" : "M7,1 A6,6 0 1 1 6.99,1",step.Done ? Accent : Quiet);
                    AutomationProperties.SetName(stepButton,(step.Done?"恢复":"完成")+step.Text);
                    caption.Foreground=step.Done ? Quiet : Light;
                    caption.TextDecorations=step.Done ? TextDecorations.Strikethrough : null;
                });
            }
            toggle.Click+=(s,e)=>{
                draft.Done=!draft.Done;
                foreach (var step in draft.Steps) step.Done=draft.Done;
                DrawCompletion();
            };
            DrawCompletion();
            if (readOnly)
            {
                Part<TextBlock>("DetailHeading").Text=IsTrashed(item) ? "回收站 · 只读" : "归档 · 只读";
                date.IsEnabled=star.IsEnabled=toggle.IsEnabled=false;
                if (string.IsNullOrEmpty(title.Text))
                {
                    var hint=Part<TextBlock>("DetailTitleHint");
                    hint.Text="附件"; hint.Visibility=Visibility.Visible;
                }
                cancel.Content="关闭";
                save.Visibility=Visibility.Collapsed;
            }

            bool Modified() => item.Text!=title.Text || item.Body!=body.Text ||
                item.Important!=draft.Important || item.Done!=draft.Done || item.Day!=draft.Day || item.Time!=draft.Time ||
                !(item.Files ?? Array.Empty<string>()).SequenceEqual(draft.Files ?? Array.Empty<string>()) ||
                item.RemoteFiles!=draft.RemoteFiles ||
                !item.Photos.SequenceEqual(draft.Photos) ||
                draft.Steps.Where((step,i)=>step.Done!=item.Steps[i].Done).Any();

            bool Commit()
            {
                if (readOnly || !Modified()) return true;
                if (string.IsNullOrWhiteSpace(title.Text) && draft.Photos.Length==0 && draft.Files==null && draft.RemoteFiles==null)
                {
                    Status("请填写标题，或保留一个附件。");
                    title.Focus();
                    return false;
                }
                draft.Text=title.Text;
                draft.Body=body.Text;
                try { SaveDetails(item,draft); return true; }
                catch (Exception error) { Status("未能保存。"+error.GetBaseException().Message); return false; }
            }

            bool discard=false;
            void Cancel() { discard=true; win.Close(); }
            void SubmitDetails() { if (Commit()) win.Close(); }
            cancel.Click+=(s,e)=>Cancel();
            save.Click+=(s,e)=>SubmitDetails();
            ButtonFor("DetailClose").Click+=(s,e)=>win.Close();
            win.Closing+=(s,e)=>{
                if (readOnly || discard || !Modified()) return;
                var choice=MessageBox.Show(win,"要保存这次修改吗？","关闭详情",MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Question,MessageBoxResult.Yes);
                e.Cancel=choice==MessageBoxResult.Cancel || (choice==MessageBoxResult.Yes && !Commit());
            };
            win.PreviewKeyDown+=(s,e)=>{
                if (DetailSchedulePopup?.IsOpen==true || e.Key==Key.ImeProcessed) return;
                var mods=Keyboard.Modifiers;
                if (e.Key==Key.Escape) Cancel();
                else if (mods==ModifierKeys.Control && (e.Key==Key.S || e.Key==Key.Enter)) SubmitDetails();
                else if (!readOnly && mods==ModifierKeys.Control && e.Key==Key.D) openCalendar();
                else if (!readOnly && e.Key==Key.Enter && mods==ModifierKeys.None && e.OriginalSource==title)
                {
                    if (focusTitle) SubmitDetails();
                    else body.Focus();
                }
                else return;
                e.Handled=true;
            };
            win.Loaded+=(s,e)=>{
                if (schedule && !readOnly) openCalendar();
                else if (focusTitle) { title.Focus(); title.CaretIndex=title.Text.Length; }
                else win.Focus();
            };
            return win;
        }
    }
}
