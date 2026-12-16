using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Blink
{
    internal sealed partial class Panel
    {
        private readonly HashSet<string> expanded = new HashSet<string>();
        private Entry stepOwner;
        private SubTask stepEditing;
        private TextBox stepInput;

        // Consume a URL before scanning for punctuation inside it. Numbered list
        // markers must start at a boundary and cannot consume a decimal point.
        private static readonly Regex StepBreak = new Regex(
            @"(?<url>(?<![a-z0-9+.-])(?:[a-z][a-z0-9+.-]*://|www\.)[^\s，。、；！？]+)" +
            @"|[\r\n、；;①-⑳□☐☑✓✔]+|(?:[，,][ \t]*)?(?:以及|并且|再然后|然后|接着)[ \t]*[，,]?" +
            @"|(?<=[\u4e00-\u9fff])\d{1,3}[)）、]" +
            @"|(?<![^\s：:，,；;])(?:[-*+•·▪]\s+|[a-z][.)）](?=\s)|\[[ xX]?\]" +
            @"|[（(](?:\d{1,3}|[一二三四五六七八九十]+)[）)]" +
            @"|(?:\d{1,3}|[一二三四五六七八九十]+)(?:[)）、]|[.．](?!\d)))",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static string[] SplitSuggestions(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return Array.Empty<string>();
            var parts = new List<string>();
            int start = 0;
            foreach (Match match in StepBreak.Matches(text))
            {
                if (match.Groups["url"].Success) continue;
                var part = text.Substring(start, match.Index - start).Trim();
                if (part.Length > 0) parts.Add(part);
                start = match.Index + match.Length;
            }
            var last = text.Substring(start).Trim();
            if (last.Length > 0) parts.Add(last);
            if (parts.Count > 2 && (parts[0].EndsWith("：") || parts[0].EndsWith(":"))) parts.RemoveAt(0);
            return parts.Count >= 2 ? parts.ToArray() : Array.Empty<string>();
        }

        internal void SplitSteps(Entry item)
        {
            FinishStep(true);
            if (item.Steps.Count > 0)
            {
                expanded.Add(item.Id);
                RefreshList(false, item);
                return;
            }
            var names = SplitSuggestions(item.Text);
            if (names.Length == 0) { AddStep(item); return; }
            bool done = item.Done;
            var generated = names.Select(name => new SubTask { Text = name, Done = done }).ToArray();
            item.Steps.AddRange(generated);
            expanded.Add(item.Id);
            Changed();
            RefreshList(false, item);
            if (Save()) Notice("已拆成 " + names.Length + " 个子任务，原文已保留。", "撤销", () =>
            {
                if (!Book.Items.Contains(item)) return;
                FinishStep(true);
                if (!item.Steps.SequenceEqual(generated) ||
                    generated.Where((step, i) => step.Text != names[i] || step.Done != done).Any())
                {
                    Notice("子任务已有改动，已保留当前内容。");
                    return;
                }
                item.Steps.Clear();
                expanded.Remove(item.Id);
                Changed(); Save(); RefreshList(false, item);
            });
        }

        internal void AddStep(Entry item) { EditStep(item, null); }

        private void EditStep(Entry item, SubTask step)
        {
            FinishStep(true);
            expanded.Add(item.Id);
            stepOwner = item;
            stepEditing = step;
            RefreshList(false, item);
        }

        // Disconnect the old editor before moving focus. A full row refresh can
        // itself raise LostKeyboardFocus, which must never commit the text twice.
        private void FinishStep(bool commit)
        {
            var item = stepOwner;
            var step = stepEditing;
            string value = stepInput?.Text.Trim();
            stepOwner = null;
            stepEditing = null;
            stepInput = null;
            if (item == null) return;
            if (!commit || string.IsNullOrEmpty(value))
            {
                if (item.Steps.Count == 0) expanded.Remove(item.Id);
                return;
            }
            if (step == null)
            {
                item.Steps.Add(new SubTask { Text = value });
                item.Done = false;
            }
            else
            {
                if (step.Text == value) return;
                step.Text = value;
            }
            Changed(); Save();
        }

        private static Button StepAction(string tag, string name, UIElement content, Action action)
        {
            var button = new Button
            {
                Tag = tag, Content = content, MinHeight = 0, MinWidth = 0, Height = 27,
                Padding = new Thickness(6, 0, 6, 0)
            };
            AutomationProperties.SetName(button, name);
            button.Click += (s, e) => { e.Handled = true; action(); };
            return button;
        }

        private static Path StepGlyph(string path, Brush color)
        {
            return new Path
            {
                Data = Geometry.Parse(path), Stroke = color, StrokeThickness = 1.4,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
        }

        private FrameworkElement StepList(Entry item)
        {
            var list = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var step in item.Steps)
                list.Children.Add(item == stepOwner && step == stepEditing ? StepEditor(item, step) : StepLine(item, step));
            if (item == stepOwner && stepEditing == null) list.Children.Add(StepEditor(item, null));
            else
            {
                var add = new StackPanel { Orientation = Orientation.Horizontal };
                add.Children.Add(StepGlyph("M1,6 H11 M6,1 V11", Quiet));
                add.Children.Add(new TextBlock { Text = "添加子任务", FontSize = 12, Foreground = Quiet, Margin = new Thickness(8,0,0,0) });
                var button = StepAction("StepAdd", "添加子任务", add, () => AddStep(item));
                button.HorizontalAlignment = HorizontalAlignment.Left;
                list.Children.Add(button);
            }
            return list;
        }

        private FrameworkElement StepLine(Entry item, SubTask step)
        {
            var line = new DockPanel { Background = Brushes.Transparent, MinHeight = 28 };
            var box = new Border
            {
                Width = 13, Height = 13, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
                BorderBrush = step.Done ? Highlight : Quiet, Background = step.Done ? Highlight : Brushes.Transparent
            };
            if (step.Done)
                box.Child = StepGlyph("M2,5.5 L4.5,8 L9,3", Ink("#18191C"));
            var toggle = StepAction("StepToggle", step.Done ? "恢复子任务" : "完成子任务", box, () =>
            {
                FinishStep(true);
                step.Done = !step.Done;
                item.Done = item.Steps.All(x => x.Done);
                Changed(); Save(); RefreshList(false);
                if (item.Done) CompletionFeedback();
            });
            toggle.VerticalAlignment = VerticalAlignment.Top;
            line.Children.Add(toggle);
            var delete = StepAction("StepDelete", "删除子任务", StepGlyph("M2,2 L10,10 M10,2 L2,10", Quiet),
                () => RemoveStep(item, step));
            delete.Opacity = 0;
            delete.VerticalAlignment = VerticalAlignment.Top;
            line.MouseEnter += (s, e) => delete.Opacity = 1;
            line.MouseLeave += (s, e) => delete.Opacity = delete.IsKeyboardFocused ? 1 : 0;
            delete.GotKeyboardFocus += (s, e) => delete.Opacity = 1;
            delete.LostKeyboardFocus += (s, e) => delete.Opacity = line.IsMouseOver ? 1 : 0;
            DockPanel.SetDock(delete, Dock.Right);
            line.Children.Add(delete);
            var label = new TextBlock
            {
                Tag = "StepEdit", Text = step.Text, FontSize = 13, Foreground = step.Done ? Quiet : Light,
                TextDecorations = step.Done ? TextDecorations.Strikethrough : null,
                TextWrapping = TextWrapping.Wrap, Padding = new Thickness(3, 4, 3, 4), Cursor = Cursors.IBeam,
                Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center
            };
            label.MouseLeftButtonUp += (s, e) => { e.Handled = true; EditStep(item, step); };
            line.Children.Add(label);
            return line;
        }

        private void RemoveStep(Entry item, SubTask step)
        {
            FinishStep(true);
            int index = item.Steps.IndexOf(step);
            if (index < 0) return;
            item.Steps.RemoveAt(index);
            if (item.Steps.Count != 0) item.Done = item.Steps.All(x => x.Done);
            else expanded.Remove(item.Id);
            Changed(); RefreshList(false);
            if (Save()) Notice("已删除子任务", "撤销", () =>
            {
                if (!Book.Items.Contains(item) || item.Steps.Contains(step)) return;
                FinishStep(true);
                item.Steps.Insert(Math.Min(index, item.Steps.Count), step);
                item.Done = item.Steps.All(x => x.Done);
                expanded.Add(item.Id);
                Changed(); Save(); RefreshList(false, item);
            });
        }

        private FrameworkElement StepEditor(Entry item, SubTask step)
        {
            var editor = new TextBox
            {
                Tag = "StepInput", Text = stepInput?.Text ?? step?.Text ?? "", FontSize = 13,
                TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
                CaretBrush = Accent, MaxHeight = 92, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            stepInput = editor;
            BindTextMenu(editor);
            AutomationProperties.SetName(editor, step == null ? "添加子任务" : "修改子任务");
            Action<bool> complete = commit =>
            {
                if (editor != stepInput) return;
                bool again = commit && step == null && !string.IsNullOrWhiteSpace(editor.Text);
                FinishStep(commit);
                if (again) AddStep(item);
                else { RefreshList(false); FocusInput(); }
            };
            bool ime = false;
            TextCompositionManager.AddPreviewTextInputStartHandler(editor, (s, e) => ime = true);
            TextCompositionManager.AddPreviewTextInputHandler(editor, (s, e) => ime = false);
            editor.PreviewKeyDown += (s, e) =>
            {
                if (ime || e.Key == Key.ImeProcessed || (e.Key != Key.Return && e.Key != Key.Escape)) return;
                e.Handled = true;
                if (!e.IsRepeat) complete(e.Key == Key.Return);
            };
            editor.LostKeyboardFocus += (s, e) =>
            {
                if (editor != stepInput) return;
                if (editor.ContextMenu?.IsOpen==true || e.NewFocus is ContextMenu || e.NewFocus is MenuItem) return;
                FinishStep(true);
                // Do not remove a button between its MouseDown and Click events.
                Action redraw = () => editor.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    if (editor.IsLoaded && stepOwner == null) RefreshList(false);
                }));
                if (Mouse.LeftButton == MouseButtonState.Pressed && e.NewFocus is Button target)
                {
                    MouseEventHandler released = null;
                    released = (sender, args) => { target.LostMouseCapture -= released; redraw(); };
                    target.LostMouseCapture += released;
                }
                else redraw();
            };
            editor.Loaded += (s, e) => editor.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (!editor.IsVisible || editor != stepInput) return;
                editor.Focus(); editor.CaretIndex = editor.Text.Length; editor.BringIntoView();
            }));
            var body = new DockPanel();
            var save = StepAction("StepSave", "保存子任务", StepGlyph("M1,6 L5,10 L13,2", Accent), () => complete(true));
            save.Focusable = false;
            DockPanel.SetDock(save, Dock.Right);
            body.Children.Add(save);
            var field = new Grid { Margin = new Thickness(8, 3, 0, 3) };
            var placeholder = new TextBlock
            {
                Text = "输入子任务，回车继续", FontSize = 13, Foreground = Quiet, IsHitTestVisible = false,
                VerticalAlignment = VerticalAlignment.Center, Visibility = editor.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed
            };
            editor.TextChanged += (s, e) => placeholder.Visibility = editor.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            field.Children.Add(placeholder);
            field.Children.Add(editor);
            body.Children.Add(field);
            return new Border
            {
                CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), BorderBrush = FocusLine,
                Background = Surface, Margin = new Thickness(1, 2, 2, 3), Child = body
            };
        }
    }
}
