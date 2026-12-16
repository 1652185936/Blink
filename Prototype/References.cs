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

        internal string Label
        {
            get
            {
                if (Web == null)
                {
                    string name = Path.GetFileName(Text.TrimEnd('\\','/'));
                    return string.IsNullOrEmpty(name) || name.EndsWith(":") ? Text : name;
                }
                var parts = Web.GetComponents(UriComponents.Path,UriFormat.SafeUnescaped)
                    .Split(new[]{'/'},StringSplitOptions.RemoveEmptyEntries);
                string host = Web.Authority;
                if (parts.Length == 0) return host;
                string path = string.Join("/",parts);
                if (host.Length + path.Length > 32 && parts.Length > 2)
                    path = "…/" + string.Join("/",parts.Skip(parts.Length-2));
                return host + "/" + path;
            }
        }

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

        internal static bool IsDrivePath(string path) =>
            !string.IsNullOrEmpty(path) && Regex.IsMatch(path,"^"+Drive,RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            && path.IndexOfAny(InvalidLocal,2)<0;

        internal static NoteReference[] Find(string text) => Split(text,out _);

        // Only the display caption is shortened. Keep the entire original text for editing and copying.
        internal static NoteReference[] Split(string text, out string caption)
        {
            caption = text ?? "";
            if (caption.IndexOf(':') < 0) return Array.Empty<NoteReference>();
            var targets = new List<NoteReference>();
            var rest = new System.Text.StringBuilder();
            int start = 0;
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

                rest.Append(text,start,match.Index-start);
                start = match.Index + (quoted.Success ? match.Length : value.Length);
                if (seen.Add(value)) targets.Add(new NoteReference(value, web));
            }
            if (targets.Count == 0) return Array.Empty<NoteReference>();
            caption = rest.Append(text,start,text.Length-start).ToString().Trim();
            if (caption.Trim(' ','\t','\n','\r',',','，','。','、',';','；','.',':','：','(',')','（','）','"','“','”').Length==0)
                caption="";
            return targets.ToArray();
        }
    }

    internal sealed partial class Panel
    {
        void SetFiles(string[] paths)
        {
            attachedFiles = paths != null && paths.Length > 0 ? paths : null;
            var tray = Get<StackPanel>("FileList");
            tray.Children.Clear();
            Show("FileTray",attachedFiles != null);
            foreach (var path in attachedFiles ?? Array.Empty<string>())
            {
                var line = new DockPanel();
                var remove = new Button { Tag="RemoveFile", Width=30, Height=32, Content=MenuGlyph("M3,3 L13,13 M3,13 L13,3",MenuInk) };
                AutomationProperties.SetName(remove,"移除 " + Path.GetFileName(path));
                remove.Click += (s,e) => SetFiles(attachedFiles.Where(f=>f!=path).ToArray());
                DockPanel.SetDock(remove,Dock.Right);
                line.Children.Add(remove);
                line.Children.Add(ReferenceButton(new NoteReference(path,null),false,false));
                tray.Children.Add(line);
            }
            if (!changing) { ComposerChanged(); FocusInput(); }
        }

        Button ReferenceButton(NoteReference target,bool secondary,bool done,FrameworkElement column=null,Action<string> report=null)
        {
            bool web = target.Web != null;
            var line = new DockPanel();
            var color = done || secondary ? Quiet : Light;
            if (web)
            {
                var link = MenuGlyph("M2,11 L11,2 M3,2 H11 V10",Quiet);
                link.Width=13; link.Height=13;
                link.Margin=new Thickness(6,0,0,0);
                DockPanel.SetDock(link,Dock.Right);
                line.Children.Add(link);
            }
            else
            {
                var icon = new Image { Width=24, Height=24, Margin=new Thickness(0,0,7,0), Opacity=done ? .6 : 1 };
                RenderOptions.SetBitmapScalingMode(icon,BitmapScalingMode.HighQuality);
                FileIcons.Load(icon,target.Text);
                line.Children.Add(icon);
            }
            var label = new TextBlock {
                Text=target.Label, Foreground=color, FontSize=secondary ? Math.Max(12,BodySize-2) : BodySize,
                VerticalAlignment=VerticalAlignment.Center, TextTrimming=TextTrimming.CharacterEllipsis,
                TextDecorations=done ? TextDecorations.Strikethrough : null
            };
            if (web && column!=null)
            {
                label.Tag="LinkLabel";
                string full=label.Text, host=target.Web.Authority;
                string shortPath=host+"/…/"+full.Substring(full.LastIndexOf('/')+1);
                // Measure the column, not the label: shortening the label must not shrink its own budget.
                column.SizeChanged+=(s,e)=>{
                    if (!e.WidthChanged) return;
                    double available=e.NewSize.Width-20;
                    bool Fits(string value) => new FormattedText(value,Chinese,FlowDirection.LeftToRight,
                        new Typeface(label.FontFamily,label.FontStyle,label.FontWeight,label.FontStretch),
                        label.FontSize,color,VisualTreeHelper.GetDpi(label).PixelsPerDip).Width<=available;
                    label.Text=Fits(full) ? full : shortPath.Length<full.Length && Fits(shortPath) ? shortPath : host;
                };
            }
            line.Children.Add(label);
            var button = new Button {
                Content=line, Tag="References", HorizontalAlignment=HorizontalAlignment.Left,
                MinHeight=web ? 24 : 28, MinWidth=0, Padding=new Thickness(0)
            };
            AutomationProperties.SetName(button,(web ? "打开网页 " : "在文件资源管理器中查看 ")+target.Text);
            button.MouseEnter += (s,e) => label.Foreground = Accent;
            button.MouseLeave += (s,e) => label.Foreground = color;
            button.Click += (s,e) => OpenReference(target,report);
            button.ContextMenu = ReferenceMenu(new[]{target},true,report);
            return button;
        }

        void AddDetailsChoice(ContextMenu menu,Entry item)
        {
            var photos=item.Photos;
            var details=AddChoice(menu,item.Archived || IsTrashed(item) ? "查看详情" : "打开详情",()=>OpenDetails(item));
            if (photos.Length==1) AddChoice(menu,"查看图片",()=>Preview(photos[0].Name));
            else if (photos.Length>1) details.InputGestureText=photos.Length+" 张图片";
        }

        Button PhotoButton(PhotoRef photo,int number=0)
        {
            var image = new Image { MaxWidth=144, Height=54, Stretch=Stretch.Uniform };
            image.SizeChanged+=(s,e)=>image.Clip=new RectangleGeometry(new Rect(e.NewSize),5,5);
            RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
            FileIcons.Load(image,store.ImagePath(photo.Name));
            var button = new Button { Tag="Photo",
                VerticalAlignment=VerticalAlignment.Top, HorizontalAlignment=HorizontalAlignment.Left };
            if (number>0)
            {
                // Reserve each slot before the asynchronous thumbnail arrives so rows don't jump.
                button.Content=new Border { Width=62, Height=54, Background=Surface,
                    CornerRadius=new CornerRadius(5), Child=image };
                button.Padding=new Thickness(0);
                button.Margin=new Thickness(0,0,6,6);
            }
            else button.Content=image;
            void View() => Preview(photo.Name);
            if (photo.Origin == null)
            {
                AutomationProperties.SetName(button,number>0 ? "查看第 "+number+" 张图片" : "查看图片");
                button.Click += (s,e) => View();
                if (number>0)
                {
                    button.ContextMenu=NewMenu();
                    AddChoice(button.ContextMenu,"查看图片",View);
                }
            }
            else
            {
                var origin = new NoteReference(photo.Origin,null);
                AutomationProperties.SetName(button,"在文件资源管理器中查看 "+origin.Label);
                button.Click += (s,e) => OpenReference(origin);
                var menu=ReferenceMenu(new[]{origin},true);
                AddChoice(menu,"查看图片",View);
                button.ContextMenu=menu;
            }
            return button;
        }

        private TextBlock RemoteFileLabel(SyncFile file) => new TextBlock {
            Text=file.Name+"  ·  仅原设备可打开", Foreground=Quiet, FontSize=13,
            TextTrimming=TextTrimming.CharacterEllipsis, VerticalAlignment=VerticalAlignment.Center,
            Margin=new Thickness(0,3,0,3)
        };

        FrameworkElement RecordContent(Entry item,FrameworkElement caption,NoteReference[] links,PhotoRef[] photos)
        {
            if (photos.Length==0 && caption!=null && links.Length==0 && item.Files==null && item.RemoteFiles==null) return caption;
            var details = new StackPanel();
            if (caption!=null) details.Children.Add(caption);
            if (photos.Length==1)
            {
                var preview=PhotoButton(photos[0]);
                if (caption!=null) preview.Margin=new Thickness(0,6,0,2);
                details.Children.Add(preview);
            }
            else if (photos.Length>1)
            {
                var strip=new WrapPanel { Tag="Photos", Margin=new Thickness(0,caption==null ? 0 : 6,0,0) };
                for (int i=0;i<photos.Length;i++) strip.Children.Add(PhotoButton(photos[i],i+1));
                details.Children.Add(strip);
            }
            if (!IsTrashed(item))
                foreach(var target in links)
                    details.Children.Add(ReferenceButton(target,caption!=null,item.Done,details));
            if (item.Files!=null)
                foreach(var path in item.Files)
                    details.Children.Add(ReferenceButton(new NoteReference(path,null),caption!=null,item.Done));
            if (item.RemoteFiles!=null)
                foreach (var file in item.RemoteFiles) details.Children.Add(RemoteFileLabel(file));
            return details;
        }

        internal ContextMenu ReferenceMenu(NoteReference[] targets, bool copy, Action<string> report=null)
        {
            var menu = NewMenu();
            foreach (var target in targets)
            {
                string verb = copy ? "复制" : target.Web != null ? "打开" : "查看";
                var option = AddChoice(menu, verb + "  " + target.Text, () => {
                    if (!copy) { OpenReference(target,report); return; }
                    try { Clipboard.SetText(target.Text); }
                    catch (System.Runtime.InteropServices.ExternalException) {
                        const string message="剪贴板正忙，请重试。";
                        if (report!=null) report(message); else Notice(message);
                    }
                });
                option.Header = new TextBlock { Text = verb + "  " + target.Text, MaxWidth = 300,
                    TextTrimming = TextTrimming.CharacterEllipsis };
            }
            return menu;
        }

        internal Action<ProcessStartInfo> LaunchReference = info=>Process.Start(info)?.Dispose();

        void OpenReference(NoteReference target, Action<string> report=null)
        {
            if (report==null) report=message=>Notice(message);
            try
            {
                bool folder = false;
                if (target.Web == null)
                {
                    if (new DriveInfo(target.Text.Substring(0, 1)).DriveType == DriveType.Network)
                    {
                        report("仅支持本机路径。");
                        return;
                    }
                    folder = Directory.Exists(target.Text);
                    if (!folder && !File.Exists(target.Text)) { report("找不到这个文件或文件夹。"); return; }
                }
                LaunchReference(target.StartInfo(folder));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                ex is ArgumentException || ex is InvalidOperationException || ex is NotSupportedException ||
                ex is System.ComponentModel.Win32Exception)
            {
                report(target.Web != null ? "无法打开网页，请检查默认浏览器。" : "无法打开该路径，请检查文件位置。");
            }
        }
    }
}
