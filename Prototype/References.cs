using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Blink
{
    internal sealed class NoteReference
    {
        internal readonly string Text;
        internal readonly Uri Web;

        internal NoteReference(string text, Uri web) { Text = text; Web = web; }

        // Only Explorer receives local paths. Never launch a file through its association.
        internal ProcessStartInfo StartInfo(bool directory)
        {
            if (Web != null)
                return new ProcessStartInfo(Web.AbsoluteUri) { UseShellExecute = true };

            string path = Path.GetFullPath(Text);
            if (path.EndsWith("\\")) path += ".";
            string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            return new ProcessStartInfo(explorer, (directory ? "" : "/select,") + "\"" + path + "\"")
                { UseShellExecute = false };
        }
    }

    internal static class ReferenceParser
    {
        // A space can belong to a path. Split it only before the next address.
        const string Drive = @"[a-z]:[\\/](?![\\/])";
        const string Prefix = @"https?://|" + Drive;
        static readonly Regex Token = new Regex(
            @"(?<![a-z0-9_:/\\])(?:(?<web>https?://[^\s<>""“”‘’《》【】（），。！？；、：]+)"
            + @"|[""“‘](?<quoted>" + Drive + @"[^""”’\r\n]*)[""”’]"
            + @"|(?<path>" + Drive + @"(?:(?! (?:" + Prefix + @"))[^\t\r\n<>""“”‘’《》【】，。！？；、：,;])*))",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly char[] InvalidLocal = Path.GetInvalidFileNameChars().Where(c => c != '/' && c != '\\').ToArray();

        static string TrimEnd(string value)
        {
            value = value.TrimEnd().TrimEnd('.', ',', ';', '!', '?', '\'', (char)96);
            foreach (string pair in new[] { "()", "[]", "{}", "（）" })
                if (value.EndsWith(pair[1].ToString()) && value.Count(c => c == pair[1]) > value.Count(c => c == pair[0]))
                    value = value.Substring(0, value.Length - 1);
            return value;
        }

        // No disk access or network requests when painting a row.
        internal static IEnumerable<NoteReference> Find(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf(':') < 0) yield break;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match match in Token.Matches(text))
            {
                var quoted = match.Groups["quoted"];
                string value = quoted.Success ? quoted.Value : TrimEnd(match.Value);
                Uri web = null;
                if (match.Groups["web"].Success)
                {
                    if (value.Contains("\\") || !Uri.TryCreate(value, UriKind.Absolute, out web)
                        || (web.Scheme != Uri.UriSchemeHttp && web.Scheme != Uri.UriSchemeHttps)
                        || web.Host.Length == 0 || web.UserInfo.Length != 0) continue;
                }
                else if (value.IndexOfAny(InvalidLocal, 2) >= 0) continue;

                if (seen.Add(value)) yield return new NoteReference(value, web);
            }
        }
    }

    internal sealed partial class Panel
    {
        void AddReferences(StackPanel meta, Entry item)
        {
            if (IsTrashed(item)) return;
            var targets = ReferenceParser.Find(item.Text).ToArray();
            if (targets.Length == 0) return;
            bool web = targets.Any(t => t.Web != null);
            var icon = new System.Windows.Shapes.Path {
                Stroke = Quiet, StrokeThickness = 1.3,
                Data = Geometry.Parse(web
                    ? "M6,4 L8,2 A3,3 0 0 1 12,6 L10,8 M4,6 L2,8 A3,3 0 0 0 6,12 L8,10 M5,9 L9,5"
                    : "M1,3 L5,3 7,5 14,5 14,13 1,13 Z")
            };
            var button = new Button { Content = icon, Tag = "References", MinWidth = 24, MinHeight = 24 };
            AutomationProperties.SetName(button, targets.Length > 1 ? "选择链接或路径" : web ? "打开网页" : "在文件资源管理器中查看");
            button.MouseEnter += (s,e) => icon.Stroke = Accent;
            button.MouseLeave += (s,e) => icon.Stroke = Quiet;
            button.Click += (s,e) => {
                if (targets.Length == 1) OpenReference(targets[0]);
                else ShowReferences(button, targets, false);
            };
            button.ContextMenuOpening += (s,e) => {
                e.Handled = true;
                ShowReferences(button, targets, true);
            };
            meta.Children.Add(button);
        }

        void ShowReferences(Button button, NoteReference[] targets, bool copy)
        {
            OpenMenu(ReferenceMenu(targets,copy),button);
        }

        internal ContextMenu ReferenceMenu(NoteReference[] targets, bool copy)
        {
            var menu = NewMenu();
            foreach (var target in targets)
            {
                string verb = copy ? "复制" : target.Web != null ? "打开" : "查看";
                var option = AddChoice(menu, verb + "  " + target.Text, () => {
                    if (!copy) { OpenReference(target); return; }
                    try { Clipboard.SetText(target.Text); }
                    catch (System.Runtime.InteropServices.ExternalException) { Notice("剪贴板正忙，请重试。"); }
                });
                option.Header = new TextBlock { Text = verb + "  " + target.Text, MaxWidth = 300,
                    TextTrimming = TextTrimming.CharacterEllipsis };
            }
            return menu;
        }

        void OpenReference(NoteReference target)
        {
            try
            {
                bool folder = false;
                if (target.Web == null)
                {
                    if (new DriveInfo(target.Text.Substring(0, 1)).DriveType == DriveType.Network)
                    {
                        Notice("仅支持本机路径。");
                        return;
                    }
                    folder = Directory.Exists(target.Text);
                    if (!folder && !File.Exists(target.Text)) { Notice("找不到这个文件或文件夹。"); return; }
                }
                Process.Start(target.StartInfo(folder))?.Dispose();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                ex is ArgumentException || ex is InvalidOperationException || ex is NotSupportedException ||
                ex is System.ComponentModel.Win32Exception)
            {
                Notice(target.Web != null ? "无法打开网页，请检查默认浏览器。" : "无法打开该路径，请检查文件位置。");
            }
        }
    }
}
