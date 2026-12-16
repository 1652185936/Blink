using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Blink
{
    internal sealed partial class Panel
    {
        // WPF creates a fresh menu after completing IME composition and collecting
        // reconversion and spelling suggestions. Style it in place instead of replacing it.
        private static readonly ConditionalWeakTable<TextBox, Panel> TextMenuOwners =
            new ConditionalWeakTable<TextBox, Panel>();

        static Panel()
        {
            EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent,
                new RoutedEventHandler((sender, args) =>
                {
                    var menu = (ContextMenu)sender;
                    if (menu.PlacementTarget is TextBox editor && editor.ContextMenu == null &&
                        TextMenuOwners.TryGetValue(editor, out var owner))
                        owner.PrepareTextMenu(menu);
                }));
        }

        private void BindTextMenu(TextBox editor) => TextMenuOwners.Add(editor,this);

        private void PrepareTextMenu(ContextMenu menu)
        {
            PrepareMenu(menu);
            foreach (var entry in menu.Items)
            {
                if (entry is Separator divider) StyleDivider(menu,divider);
                if (!(entry is MenuItem item)) continue;
                StyleChoice(item);
                if (item.Command==ApplicationCommands.Cut) { item.Header="剪切"; item.InputGestureText="Ctrl+X"; }
                if (item.Command==ApplicationCommands.Copy) { item.Header="复制"; item.InputGestureText="Ctrl+C"; }
                if (item.Command==ApplicationCommands.Paste) { item.Header="粘贴"; item.InputGestureText="Ctrl+V"; }
            }
            if (menu.PlacementTarget == input)
            {
                AddDivider(menu);
                AddChoice(menu,"从文件选图…",PickImage);
            }
        }
    }
}
