using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace Blink
{
    internal sealed partial class Panel : IDisposable
    {
        internal readonly Window Window;
        internal Notebook Book { get; private set; }
        private readonly Grid root;
        private readonly LocalStore store;
        private readonly TextBox input, query;
        private readonly DispatcherTimer draftTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(380) };
        private Desktop desktop;
        private readonly Func<Window,Rect> workArea;
        private Entry editing;
        private string attachment, imageOrigin;
        // Replace the array on each change so cancelling an edit leaves the record intact.
        private string[] attachedFiles;
        private bool HasAttachments => attachment != null || attachedFiles != null;
        private bool EmptyComposer => !HasAttachments && string.IsNullOrWhiteSpace(input.Text);
        private bool changing, composing, dirty, ready;
        private bool resizing, fitPending;
        private Action messageAction;
        private const int Space = 20;
        private T Get<T>(string name) where T:FrameworkElement { return (T)root.FindName(name); }
        private Button Btn(string name) { return Get<Button>(name); }
        private void Show(string name, bool visible) { Get<FrameworkElement>(name).Visibility = visible ? Visibility.Visible : Visibility.Collapsed; }
        private void Click(string name, Action run) { Btn(name).Click += (s,e) => run(); }

        public Panel(LocalStore storage, bool previewTest, Func<Window,Rect> workArea = null,
            Func<IDataObject> readClipboard = null)
        {
            // The hosting Popup reads its animation from the application, outside the menu's resource scope.
            Application.Current.Resources[SystemParameters.MenuPopupAnimationKey] = PopupAnimation.None;
            this.workArea = workArea;
            if (!previewTest) this.workArea = Desktop.WorkArea;
            store = storage;
            Book = store.Load();
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Panel.xaml"))
                root = (Grid)XamlReader.Load(stream);
            Window = new Window {
                Title = Program.DisplayName, WindowStyle = WindowStyle.None, AllowsTransparency = true,
                Background = Brushes.Transparent, Content = root, ShowInTaskbar = !previewTest,
                Width = Math.Max(326, Book.Width) + Space, Height = Book.Height + Space,
                ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.Manual,
                ShowActivated = !previewTest, Topmost = !previewTest && Book.Pinned,
                UseLayoutRounding = true
            };
            input = Get<TextBox>("Input");
            query = Get<TextBox>("Query");
            Get<Image>("Welcome").Source = Mascot.Flight;
            ApplyAppearance();
            BindTextMenu(input);
            BindTextMenu(query);
            InitEdge();
            Window.SourceInitialized += delegate {
                if (previewTest) { Window.Left = -12000; Window.Top = -12000; return; }
                Desktop.Place(Window, Book.Left, Book.Top);
                desktop = new Desktop(Window, Summon, ShowTrayMenu, Book.Shortcut);
                Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplayChange;
                Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnPreferenceChange;
                if (!desktop.HotkeyReady) Notice("快捷键已被占用，可从托盘打开。");
                if (string.IsNullOrEmpty(store.Warning)) DailyBackup();
            };
            Window.Activated += (s,e) => RefreshToday();
            Window.ContentRendered += delegate {
                if (ready) return;
                ready = true;
                AlignEdge();
                RequestFit();
                if (!previewTest) FocusInput();
                if (!string.IsNullOrEmpty(store.Warning)) Notice(store.Warning);
            };
            Window.Closing += (s,e) => {
                leaveDelay.Stop();
                StopSlide();
                FinishStep(true);
                if (editing != null && (input.Text != editing.Text || attachment != editing.Image ||
                    attachedFiles != editing.Files || selected != DateOf(editing) || clearTime))
                {
                    var choice = DuringInteraction(() => MessageBox.Show(Window, "要保存对这条待办的修改吗？", "退出闪记",
                        MessageBoxButton.YesNoCancel, MessageBoxImage.Question));
                    if (choice == MessageBoxResult.Cancel) { e.Cancel = true; Window.Dispatcher.BeginInvoke(new Action(Summon)); return; }
                    if (choice == MessageBoxResult.Yes) { Submit(); if (editing != null) { e.Cancel = true; return; } }
                }
                Remember();
                if (!Save()) { e.Cancel = true; Summon(); }
            };
            Window.PreviewKeyDown += HandleKeys;
            Get<StackPanel>("ContentStack").SizeChanged += (s,e) => RequestFit();
            Get<Border>("Composer").SizeChanged += (s,e) => RequestFit();
            Get<Grid>("Banner").SizeChanged += (s,e) => RequestFit();
            Get<Border>("SearchBar").SizeChanged += (s,e) => RequestFit();
            Click("BannerAction", () => {
                undoTimer.Stop(); Show("Banner", false);
                var run = messageAction; messageAction = null; run?.Invoke();
            });
            InitCalendar();
            WireDateActions();
            Click("Find", () => Search(!query.IsVisible));
            Click("Library", () => OpenMenu(LibraryMenu(),Btn("Library")));
            Get<System.Windows.Shapes.Path>("SettingsGlyph").Data = Geometry.Parse(SettingsMark);
            Click("Settings", OpenSettings);
            Click("CloseSearch", () => Search(false));
            Click("HideToTray", () => {
                if (Book.ExitOnClose) { Window.Close(); return; }
                StopEdge(); Remember(); if (Save()) Window.Hide();
            });
            Click("Pin", () => {
                Window.Topmost = Book.Pinned = !Book.Pinned;
                DrawPin(); Changed(); Save(); FocusInput();
            });
            Click("CancelEdit", () => { SetEditor(null); RefreshList(false); });
            Click("Submit", Submit);
            Click("AddImage", PickImage);
            Click("RemoveImage", () => SetImage(null));
            Get<Image>("Thumbnail").MouseLeftButtonUp += (s,e) => Preview(attachment);
            var bar = Get<Grid>("TitleBar");
            bar.MouseLeftButtonDown += (s,e) => {
                if (e.ChangedButton != MouseButton.Left || e.LeftButton != MouseButtonState.Pressed) return;
                MovePanel(e.ClickCount);
            };
            BindResize(Get<Thumb>("Grip"), false);
            BindResize(Get<Thumb>("TopGrip"), true);
            input.TextChanged += (s,e) => ComposerChanged();
            input.GotKeyboardFocus += (s,e) => Get<Border>("Composer").BorderBrush = FocusLine;
            input.LostKeyboardFocus += (s,e) => { composing = false; Get<Border>("Composer").BorderBrush = Line; };
            TextCompositionManager.AddPreviewTextInputStartHandler(input, (s,e) => composing = true);
            TextCompositionManager.AddPreviewTextInputHandler(input, (s,e) => composing = false);
            BindAttachmentPaste(readClipboard ?? Clipboard.GetDataObject);
            query.TextChanged += (s,e) => {
                Show("SearchHint", query.Text.Length == 0); RefreshList(true);
            };
            draftTimer.Tick += (s,e) => Save();
            SetEditor(null);
            DrawPin();
            RefreshList(true);
        }

        private void BindResize(Thumb grip, bool fromTop)
        {
            AutomationProperties.SetName(grip, "拖动调整尺寸，双击恢复自动高度");
            grip.PreviewMouseDoubleClick += (s,e) => {
                e.Handled = true;
                Book.ManualHeight = null;
                Changed(); RequestFit();
            };
            double before = 0;
            grip.DragStarted += (s,e) => { leaveDelay.Stop(); resizing = true; before = Window.Height; };
            grip.DragDelta += (s,e) => {
                if (fromTop) {
                    double bottom = Window.Top + Window.Height;
                    double top = Math.Min(bottom - 248, Window.Top + e.VerticalChange);
                    if (workArea != null) top = Math.Max(top, workArea(Window).Top);
                    Window.Top = top;
                    Window.Height = bottom - top;
                } else {
                    Window.Width = Math.Max(346, Window.Width + e.HorizontalChange);
                    if (e.VerticalChange != 0) Window.Height = Math.Max(248, Window.Height + e.VerticalChange);
                }
            };
            grip.DragCompleted += (s,e) => {
                resizing = false;
                if (desktop != null) Desktop.Constrain(Window);
                AlignEdge();
                if (!e.Canceled && Math.Abs(Window.Height - before) > 3) {
                    Book.ManualHeight = Window.Height;
                    Changed();
                }
                Remember(); RequestFit();
                if (!Window.IsMouseOver) ScheduleHide();
            };
        }

        private void HandleKeys(object sender, KeyEventArgs e)
        {
            if (e.OriginalSource is TextBox tb && Equals(tb.Tag, "StepInput") && (e.Key == Key.Escape || e.Key == Key.Return)) return;
            // Let the IME finish picking a candidate before interpreting any shortcuts.
            if (e.Key == Key.ImeProcessed || composing) return;
            var mods = Keyboard.Modifiers;
            if (e.Key == Key.Escape) {
                if (query.IsVisible) Search(false);
                else if (editing != null) { SetEditor(null); RefreshList(false); }
                else if (calendarOpen) CalendarMode(false);
                else if (shelf != Shelf.Inbox) OpenShelf(Shelf.Inbox);
                else return;
            }
            else if (e.Key == Key.Up && mods == ModifierKeys.None && editing == null &&
                     (input.IsKeyboardFocusWithin || e.OriginalSource == input) &&
                     input.Text.Length == 0 && !HasAttachments)
            {
                if (!e.IsRepeat)
                {
                    var previous = ShelfItems(shelf).Where(t=>!t.Archived && !IsTrashed(t) && (!calendarOpen || DateOf(t)==selected))
                        .OrderByDescending(t=>t.CreatedUtc).FirstOrDefault();
                    if (previous != null) { Search(false); BeginEdit(previous); RefreshList(false, previous); }
                }
            }
            else if (mods == ModifierKeys.Control && e.Key == Key.F) Search(true);
            else if (mods == ModifierKeys.Control && e.Key == Key.D) CalendarMode(!calendarOpen);
            else if (mods == ModifierKeys.Control && e.Key == Key.N) Summon();
            else if (mods == ModifierKeys.Control && e.Key == Key.OemComma) OpenSettings();
            else if (e.Key == Key.Return && mods == (Book.CtrlEnter ? ModifierKeys.Control : ModifierKeys.None) && (input.IsKeyboardFocusWithin || e.OriginalSource == input))
            {
                if (!e.IsRepeat) Submit();
            }
            else return;
            e.Handled = true;
        }

        private void Search(bool open)
        {
            if (open && calendarOpen) CalendarMode(false);
            Show("SearchBar", open);
            if (open) { query.Focus(); query.SelectAll(); }
            else { query.Clear(); FocusInput(); }
            if (Get<TextBlock>("Empty").Visibility==Visibility.Visible)
                Show("Welcome", !open && shelf==Shelf.Inbox && !calendarOpen);
        }

        private void FocusInput()
        {
            if (!Window.IsVisible) return;
            input.Focus(); Keyboard.Focus(input);
        }

        internal void Summon()
        {
            if (settingsWindow != null) { settingsWindow.Activate(); return; }
            StopEdge();
            RefreshToday();
            if (!Window.IsVisible) Window.Show();
            Window.WindowState = WindowState.Normal;
            AlignEdge();
            Window.Activate();
            if (shelf!=Shelf.Inbox) OpenShelf(Shelf.Inbox);
            else Search(false);
            RequestFit();
            Window.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(FocusInput));
        }

        private void Remember()
        {
            if (!ready || desktop == null || Window.WindowState != WindowState.Normal) return;
            if (Book.Width == Window.Width - Space && Book.Height == Window.Height - Space &&
                Book.Left == Window.Left && Book.Top == Window.Top) return;
            Book.Width = Window.Width - Space; Book.Height = Window.Height - Space;
            Book.Left = Window.Left; Book.Top = Window.Top;
            Changed();
        }

        private void DrawPin()
        {
            AutomationProperties.SetName(Btn("Pin"), Book.Pinned ? "取消置顶" : "置顶");
            var pin = Get<System.Windows.Shapes.Path>("PinShape");
            if (Book.Pinned) pin.Stroke = Accent;
            else pin.ClearValue(System.Windows.Shapes.Shape.StrokeProperty);
            pin.Fill = Book.Pinned ? Accent : Brushes.Transparent;
        }

        private void Notice(string msg, string action = "知道了", Action run = null)
        {
            undoTimer.Stop();
            Get<TextBlock>("Message").Text = msg;
            Btn("BannerAction").Content = action;
            messageAction = run;
            Show("Banner", true);
            if (run != null && !dirty) undoTimer.Start();
        }

        private void Changed() { dirty = true; draftTimer.Stop(); draftTimer.Start(); }
        internal bool Save()
        {
            draftTimer.Stop();
            if (!dirty) return true;
            try { store.Save(Book); dirty = false; DailyBackup(); return true; }
            catch (Exception e)
            {
                Notice("保存失败，内容仍在窗口中。 " + e.Message, "重试", () => Save());
                return false;
            }
        }

        private void SetEditor(Entry item)
        {
            changing = true;
            editing = item;
            inferred = null; ignoreSchedule = false; explicitDate = false;
            originalMatch = item == null ? null : ScheduleParser.Parse(item.Text,DateTime.Now)?.Source;
            clearTime = false;
            AutomationProperties.SetName(Btn("Submit"), item == null ? "发送" : "保存修改");
            Get<System.Windows.Shapes.Path>("Arrow").Data = Geometry.Parse(item == null
                ? "M2,8 L8,2 14,8 M8,2 L8,16" : "M1,8 L6,13 15,3");
            if (item != null) selected = DateOf(item);
            else if (Book.DraftDay != null || !calendarOpen) selected = ParseDay(Book.DraftDay, DateTime.Today);
            AssignLabel();
            Show("Editing", item != null);
            input.Text = item == null ? Book.Draft : item.Text;
            input.CaretIndex = input.Text.Length;
            input.IsUndoEnabled = false; input.IsUndoEnabled = true;
            SetFiles(item == null ? Book.DraftFiles : item.Files);
            SetImage(item == null ? Book.DraftImage : item.Image, item == null ? Book.DraftImageOrigin : item.ImageOrigin);
            changing = false;
            ComposerChanged();
            UpdateDraftDay();
            FocusInput();
        }

        private void ComposerChanged()
        {
            if (!changing) RefreshToday();
            Show("Hint", input.Text.Length == 0);
            Get<TextBlock>("Hint").Text = HasAttachments ? "补充说明…" : "添加待办…";
            bool enabled = !EmptyComposer;
            Btn("Submit").IsEnabled = enabled;
            Get<System.Windows.Shapes.Ellipse>("SendCircle").Fill = enabled ? Highlight : IdleButton;
            if (!changing) CheckSchedule();
            if (!changing && editing == null && (Book.Draft != input.Text || Book.DraftImage != attachment ||
                Book.DraftFiles != attachedFiles))
            {
                Book.Draft = input.Text; Book.DraftImage = attachment; Book.DraftImageOrigin = imageOrigin;
                Book.DraftFiles = attachedFiles; UpdateDraftDay(); Changed();
            }
        }

        private void Submit()
        {
            string text = input.Text.Trim();
            if (EmptyComposer) { FocusInput(); return; }
            var item = editing ?? new Entry();
            var chosen = ScheduledDay();
            string manual = DayKey(selected);
            string oldTime = clearTime ? null : item.Time;
            string recognized = inferred?.Source;
            item.Text = text; item.Image = attachment; item.Day = DayKey(chosen);
            item.Files = attachedFiles; item.ImageOrigin = imageOrigin;
            item.Time = inferred?.Time ?? oldTime;
            if (calendarOpen) selected = chosen;
            if (editing == null)
            {
                shelf = Shelf.Inbox;
                Book.Items.Add(item);
                Book.Draft = ""; Book.DraftImage = null; Book.DraftDay = null;
                Book.DraftFiles = null; Book.DraftImageOrigin = null;
            }
            SetEditor(null); Search(false);
            Changed(); Save(); RefreshList(false, item); FocusInput();
            if (!dirty && recognized != null && (item.Day != manual || item.Time != oldTime))
                OfferDateUndo(item,manual,oldTime);
        }

        public void Dispose()
        {
            if (desktop != null) Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnPreferenceChange;
            DisposeEdge();
            draftTimer.Stop(); undoTimer.Stop(); desktop?.Dispose();
        }
    }
}
