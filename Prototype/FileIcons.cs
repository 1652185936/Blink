using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Blink
{
    internal static class FileIcons
    {
        static readonly ConcurrentDictionary<string, ImageSource> Types =
            new ConcurrentDictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        static readonly ConcurrentDictionary<string, Tuple<DateTime, WeakReference<BitmapImage>>> Thumbnails =
            new ConcurrentDictionary<string, Tuple<DateTime, WeakReference<BitmapImage>>>(StringComparer.OrdinalIgnoreCase);
        // The panel dispatcher owns the waiters. Refreshing a row mid-load shares the same work.
        static readonly Dictionary<string, List<Image>> Pending =
            new Dictionary<string, List<Image>>(StringComparer.OrdinalIgnoreCase);

        internal static void Load(Image target, string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath)) return;
            if (Pending.TryGetValue(fullPath, out var waiting)) { waiting.Add(target); return; }
            Pending.Add(fullPath, new List<Image> { target });
            var dispatcher = target.Dispatcher;
            Task.Run(() => {
                ImageSource result = null;
                try { result = Read(fullPath); }
                catch (Exception) { /* The file name stays usable even if Shell has no icon. */ }
                dispatcher.BeginInvoke(new Action(() => {
                    var images = Pending[fullPath];
                    Pending.Remove(fullPath);
                    foreach (var image in images) image.Source = result;
                }));
            });
        }

        static ImageSource Read(string path)
        {
            string extension = Path.GetExtension(path);
            bool directory = path.EndsWith("\\") || path.EndsWith("/");
            try
            {
                if (LocalAttributes(path, out var attributes))
                {
                    directory = (attributes & FileAttributes.Directory) != 0;
                    if (!directory && IsPicture(extension))
                    {
                        var stamp = File.GetLastWriteTimeUtc(path);
                        if (Thumbnails.TryGetValue(path, out var cached) && cached.Item1 == stamp &&
                            cached.Item2.TryGetTarget(out var existing)) return existing;
                        using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        {
                            var image = new BitmapImage();
                            image.BeginInit();
                            image.StreamSource = file;
                            image.CacheOption = BitmapCacheOption.OnLoad;
                            image.DecodePixelWidth = 288;
                            image.EndInit();
                            image.Freeze();
                            Thumbnails[path] = Tuple.Create(stamp, new WeakReference<BitmapImage>(image));
                            return image;
                        }
                    }
                }
            }
            catch (Exception) { /* Missing, unreadable or invalid image: use its type icon. */ }
            return Types.GetOrAdd(directory ? "\\" : extension, TypeIcon);
        }

        internal static bool IsPicture(string extension)
        {
            switch (extension.ToLowerInvariant())
            {
                case ".png": case ".jpg": case ".jpeg": case ".bmp": case ".gif": case ".tif": case ".tiff":
                    return true;
                default: return false;
            }
        }

        // Never follow a junction or ask a sync provider to download a placeholder for a preview.
        static bool LocalAttributes(string path, out FileAttributes attributes)
        {
            attributes = 0;
            if (path.Length < 3 || path[1] != ':' || (path[2] != '\\' && path[2] != '/')) return false;
            var drive = new DriveInfo(path.Substring(0, 3));
            var kind = drive.DriveType;
            if (kind != DriveType.Fixed && kind != DriveType.Removable) return false;
            path = Path.GetFullPath(path);
            const FileAttributes skip = FileAttributes.Offline | FileAttributes.ReparsePoint |
                (FileAttributes)0x40000 | (FileAttributes)0x400000; // RecallOnOpen, RecallOnDataAccess
            for (int i = 3; i < path.Length; i++)
                if (path[i] == '\\' && (File.GetAttributes(path.Substring(0,i)) & skip) != 0) return false;
            attributes = File.GetAttributes(path);
            return (attributes & skip) == 0;
        }

        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
        struct ShellInfo
        {
            public IntPtr Icon;
            public int Index;
            public uint Attributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=260)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=80)] public string TypeName;
        }

        [DllImport("shell32.dll", CharSet=CharSet.Unicode)]
        static extern IntPtr SHGetFileInfo(string path, FileAttributes attributes, out ShellInfo info, uint size, uint flags);
        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr icon);

        static ImageSource TypeIcon(string extension)
        {
            // SHGFI_USEFILEATTRIBUTES uses the association only. Never pass a real file or shortcut to Shell.
            bool folder = extension == "\\";
            SHGetFileInfo(folder ? "Folder" : "File" + extension, folder ? FileAttributes.Directory : FileAttributes.Normal,
                out var info, (uint)Marshal.SizeOf(typeof(ShellInfo)), 0x100 | 0x10);
            if (info.Icon == IntPtr.Zero) return FileBadge(extension);
            try
            {
                var image = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                image.Freeze();
                return image;
            }
            finally { DestroyIcon(info.Icon); }
        }

        // Some Windows configurations return no icon for an association.
        static ImageSource FileBadge(string extension)
        {
            var drawing = new DrawingGroup();
            using (var dc = drawing.Open())
            {
                if (extension == "\\")
                    dc.DrawGeometry(Brushes.Goldenrod,null,Geometry.Parse("M1,4 H9 L12,7 H25 V22 H1 Z"));
                else
                {
                    string label = extension.TrimStart('.').ToUpperInvariant();
                    if (label.Length > 4) label=label.Substring(0,4);
                    if (label.Length == 0) label="FILE";
                    Brush color;
                    switch (label)
                    {
                        case "DOC": case "DOCX": case "DOCM": label="W"; color=Brushes.RoyalBlue; break;
                        case "XLS": case "XLSX": case "XLSM": label="X"; color=Brushes.SeaGreen; break;
                        case "PPT": case "PPTX": case "PPTM": label="P"; color=Brushes.OrangeRed; break;
                        case "PDF": color=Brushes.Firebrick; break;
                        case "CSV": color=Brushes.Teal; break;
                        case "ZIP": case "7Z": case "RAR": color=Brushes.DarkGoldenrod; break;
                        default: color=Brushes.SlateGray; break;
                    }
                    dc.DrawGeometry(Brushes.WhiteSmoke,null,Geometry.Parse("M3,1 H16 L23,8 V29 H3 Z"));
                    dc.DrawGeometry(Brushes.LightSteelBlue,null,Geometry.Parse("M16,1 L23,8 H16 Z"));
                    var tile = label.Length == 1 ? new Rect(0,8,20,20) : new Rect(0,12,26,13);
                    dc.DrawRoundedRectangle(color,null,tile,2,2);
                    var text = new FormattedText(label,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                        new Typeface("Segoe UI Bold"),10,Brushes.White,1);
                    var glyph = text.BuildGeometry(new Point());
                    var box = glyph.Bounds;
                    if (!box.IsEmpty)
                    {
                        double scale = Math.Min((tile.Width-3)/box.Width,(tile.Height-4)/box.Height);
                        dc.PushTransform(new MatrixTransform(scale,0,0,scale,tile.Width/2-(box.Left+box.Width/2)*scale,
                            tile.Top+tile.Height/2-(box.Top+box.Height/2)*scale));
                        dc.DrawGeometry(Brushes.White,null,glyph);
                        dc.Pop();
                    }
                }
            }
            var image = new DrawingImage(drawing);
            image.Freeze();
            return image;
        }
    }
}
