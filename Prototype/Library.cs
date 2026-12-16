using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Blink
{
    internal sealed partial class Panel
    {
        internal enum Shelf { Inbox, Starred, Archive, Trash }
        private Shelf shelf;
        static bool IsTrashed(Entry item) => item.DeletedUtc.HasValue;
        static string ShelfLabel(Shelf filter) => filter == Shelf.Inbox ? "闪记" :
            filter == Shelf.Starred ? "重要" : filter == Shelf.Archive ? "归档" : "回收站";
        string EmptyShelf()
        {
            if (shelf == Shelf.Archive) return "已归档的记录会保留在这里";
            if (shelf == Shelf.Trash) return "回收站是空的";
            if (shelf == Shelf.Starred) return "右键点击记录，选择“标为重要”";
            return Book.CtrlEnter ? "写下第一件事，按 Ctrl + Enter 发送" : "写下第一件事，按 Enter 发送";
        }

        IEnumerable<Entry> ShelfItems(Shelf filter)
        {
            if (filter == Shelf.Trash) return Book.Items.Where(IsTrashed);
            return Book.Items.Where(item => !IsTrashed(item) &&
                item.Archived == (filter == Shelf.Archive) && (filter != Shelf.Starred || item.Important));
        }

        internal void OpenShelf(Shelf filter)
        {
            if (calendarOpen) CalendarMode(false);
            shelf = filter;
            Search(false);
            RefreshList(true);
            FocusInput();
        }

        ContextMenu NewMenu()
        {
            var menu = new ContextMenu {
                FontFamily = root.GetValue(TextBlock.FontFamilyProperty) as FontFamily, FontSize=13,
                Background=Surface, Foreground=Light, BorderBrush=Line, Padding=new Thickness(4)
            };
            menu.Resources["Selected"] = SelectedColor;
            menu.Opened += (s,e) => BeginInteraction();
            menu.Closed += (s,e) => EndInteraction();
            return menu;
        }

        MenuItem AddChoice(ContextMenu menu, string title, Action action)
        {
            var button = new MenuItem { Header = title, Foreground=Light, Background=Surface,
                Template=(ControlTemplate)root.Resources["MenuChoice"] };
            button.Click += (s,e) => action();
            menu.Items.Add(button);
            return button;
        }

        internal ContextMenu LibraryMenu()
        {
            var menu = NewMenu();
            foreach(Shelf key in Enum.GetValues(typeof(Shelf))) {
                var name = key == Shelf.Inbox ? "全部记录" : ShelfLabel(key);
                var choice = AddChoice(menu,name,()=>OpenShelf(key));
                choice.Tag = key;
                var active = key == shelf && !calendarOpen;
                var color = active ? Accent : Light;
                var line = new DockPanel {Width=128};
                var total = new TextBlock {Text=ShelfItems(key).Count().ToString(), Foreground=active?Accent:Quiet, FontSize=12};
                DockPanel.SetDock(total, Dock.Right); line.Children.Add(total);
                line.Children.Add(new TextBlock {Text=name, Foreground=color});
                choice.Header = line;
                AutomationProperties.SetName(choice, name);
            }
            menu.Items.Add(new Separator {Background=Line,Margin=new Thickness(6,4,6,4)});
            AddChoice(menu,"设置",OpenSettings);
            return menu;
        }

        Path Star()
        {
            var mark = new Path {Data=Geometry.Parse("M7,1 L8.84,4.95 13.2,5.5 10,8.5 10.8,12.8 7,10.65 3.2,12.8 4,8.5 .8,5.5 5.16,4.95 Z"),
                Stroke=Accent,Fill=Accent,StrokeThickness=.7,Margin=new Thickness(0,4,6,0),VerticalAlignment=VerticalAlignment.Top};
            AutomationProperties.SetName(mark,"重要");
            return mark;
        }

        void ToggleImportant(Entry item)
        {
            item.Important = !item.Important;
            Changed(); Save(); RefreshList(false);
        }

        void PutAway(Entry item, bool archived, bool trash)
        {
            if (editing == item) { Notice("请先保存或取消当前修改。"); return; }
            FinishStep(true);
            bool wasArchived = item.Archived;
            DateTime? wasDeleted = item.DeletedUtc;
            item.Archived = archived;
            item.DeletedUtc = trash ? DateTime.UtcNow : (DateTime?)null;
            expanded.Remove(item.Id);
            Changed(); RefreshList(false);
            if (Save()) Notice(trash ? "已移到回收站" : archived ? (wasDeleted.HasValue ? "已恢复到归档" : "已归档") : "已恢复到清单",
                "撤销", () => {
                    if (!Book.Items.Contains(item)) return;
                    item.Archived=wasArchived; item.DeletedUtc=wasDeleted;
                    Changed(); Save(); RefreshList(false,item);
                });
        }

        void Purge(Entry item)
        {
            if (!IsTrashed(item)) return;
            if (DuringInteraction(()=>MessageBox.Show(Window, "将从回收站永久删除这条记录，无法撤销。", "永久删除",
                MessageBoxButton.OKCancel,MessageBoxImage.Warning,MessageBoxResult.Cancel)) != MessageBoxResult.OK) return;
            int at = Book.Items.IndexOf(item);
            if (at < 0) return;
            Book.Items.RemoveAt(at); Changed();
            if (!Save()) { Book.Items.Insert(at,item); return; }
            messageAction=null; undoTimer.Stop(); Show("Banner",false);
            RefreshList(false);
        }

        Grid StoredRow(Entry item)
        {
            var row = new Grid { Tag=item, Margin=new Thickness(15,6,11,8), Background=Brushes.Transparent };
            var line = new DockPanel();
            var menu = NewMenu();
            Action restore = () => PutAway(item,IsTrashed(item) && item.Archived,false);
            var button = new Button {Content="恢复",Tag="Restore",Foreground=Accent,
                FontSize=13,VerticalAlignment=VerticalAlignment.Top,Padding=new Thickness(8,0,0,0)};
            button.Click += (s,e) => restore();
            DockPanel.SetDock(button,Dock.Right); line.Children.Add(button);
            AddChoice(menu,IsTrashed(item) && item.Archived ? "恢复到归档" : "恢复到清单",restore);
            if (!string.IsNullOrEmpty(item.Image)) AddChoice(menu,"查看图片",()=>Preview(item.Image));
            AddChoice(menu,"复制文字",()=> {
                try { Clipboard.SetText(item.Text); } catch (Exception) { Notice("剪贴板正忙，请重试。"); }
            });
            if (IsTrashed(item)) AddChoice(menu,"永久删除",()=>Purge(item)).Foreground=WarningInk;
            else AddChoice(menu,"移到回收站",()=>PutAway(item,true,true));
            var body = new StackPanel {Margin=new Thickness(0,5,6,0)};
            body.Children.Add(new TextBlock {Text=string.IsNullOrWhiteSpace(item.Text)?"图片":item.Text,TextWrapping=TextWrapping.Wrap,
                FontSize=BodySize, Foreground=Light, LineHeight=BodySize+7});
            var date = IsTrashed(item) ? item.DeletedUtc.Value.ToLocalTime().ToString("M月d日") + " 删除" : Label(DateOf(item));
            body.Children.Add(new TextBlock {Text=date+(item.Done?"  ·  已完成":"")+(item.Image!=null?"  ·  附图":""),
                Foreground=Quiet,Margin=new Thickness(0,4,0,0),FontSize=12});
            line.Children.Add(body); row.Children.Add(line);
            row.ContextMenu=menu;
            return row;
        }
    }
}
