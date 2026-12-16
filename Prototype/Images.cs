using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Blink
{
    internal sealed partial class Panel
    {
        void PickImage()
        {
            var file = new OpenFileDialog { Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff" };
            if (DuringInteraction(() => file.ShowDialog(Window)) == true)
            {
                try { Attach(ReadBitmap(file.FileName)); }
                catch (Exception e) { Notice("无法添加图片。 " + e.Message); }
            }
            FocusInput();
        }
        static string[] CopiedPaths(IDataObject data)
        {
            if (data == null) return null;
            if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] paths)
                return paths.Length>0 ? paths : null;
            // Explorer's Copy as path command supplies a quoted path per text line.
            if (!data.GetDataPresent(DataFormats.UnicodeText) ||
                !(data.GetData(DataFormats.UnicodeText) is string text) || !text.StartsWith("\"")) return null;
            var lines=text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
            if (!lines.All(s=>s.Length>=5 && s.StartsWith("\"") && s.EndsWith("\""))) return null;
            var quoted=lines.Select(s=>s.Substring(1,s.Length-2)).ToArray();
            return quoted.All(ReferenceParser.IsDrivePath) ? quoted : null;
        }

        private Func<IDataObject> readAttachmentClipboard;

        static string[] AppendFiles(string[] current, string[] paths) =>
            (current ?? Array.Empty<string>()).Concat(paths).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        void BindAttachmentPaste(Func<IDataObject> readClipboard)
        {
            readAttachmentClipboard = readClipboard;
            BindEditorPaste(input, () => attachment == null, Attach,
                paths => SetFiles(AppendFiles(attachedFiles,paths)),
                (text,retry) => { if (retry) Notice(text,"从文件选择",PickImage); else Notice(text); });
        }

        void BindEditorPaste(TextBox editor, Func<bool> acceptPhotoFile, Action<BitmapSource,string> addPhoto,
                             Action<string[]> addFiles, Action<string,bool> report)
        {
            // TextBox rejects image-only data before it raises DataObject.Pasting.
            // Handle the routed command for both keyboard and context-menu paste.
            CommandManager.AddPreviewCanExecuteHandler(editor, (s,e) => {
                if (e.Command != ApplicationCommands.Paste || editor.IsReadOnly) return;
                try {
                    var data = readAttachmentClipboard();
                    if (data == null || (!data.GetDataPresent(DataFormats.FileDrop) && !ClipboardPictures.CanRead(data))) return;
                    e.CanExecute = true;
                    e.Handled = true;
                }
                catch (System.Runtime.InteropServices.ExternalException) { /* Clipboard temporarily busy. */ }
            });
            CommandManager.AddPreviewExecutedHandler(editor, (s,e) => {
                if (e.Command != ApplicationCommands.Paste || editor.IsReadOnly) return;
                try {
                    var data = readAttachmentClipboard();
                    var paths = CopiedPaths(data);
                    if (paths != null)
                    {
                        e.Handled = true;
                        if (!paths.All(ReferenceParser.IsDrivePath))
                        {
                            report("请复制带盘符的本地文件或文件夹。",false);
                            return;
                        }
                        // A single photo still gets its own saved copy. Other files are references only.
                        string origin = paths[0];
                        if (paths.Length==1 && acceptPhotoFile() && FileIcons.IsPicture(Path.GetExtension(origin)) &&
                            new DriveInfo(origin.Substring(0,3)).DriveType!=DriveType.Network && File.Exists(origin))
                        {
                            BitmapSource photo = null;
                            try { photo=ReadBitmap(origin); }
                            catch (Exception) { /* The path remains usable even if decoding fails. */ }
                            if (photo != null) { addPhoto(photo,origin); return; }
                        }
                        addFiles(paths);
                        return;
                    }
                    if (!ClipboardPictures.CanRead(data)) return;
                    var pic = ClipboardPictures.Read(data);
                    if (pic == null && (data.GetDataPresent(DataFormats.UnicodeText) ||
                                        data.GetDataPresent(DataFormats.Text))) return;
                    e.Handled = true;
                    if (pic != null) addPhoto(pic,null);
                    else report("无法读取剪贴板中的图片。",true);
                }
                catch (Exception) {
                    e.Handled = true;
                    report("粘贴失败，请重新复制后再试。",true);
                }
            });
        }
        static BitmapImage ReadBitmap(string path)
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze(); return bitmap;
        }
        void Attach(BitmapSource pic,string origin=null)
        {
            if (pic == null) { Notice("没有读取到图片。"); return; }
            if (attachment != null && DuringInteraction(() => MessageBox.Show(Window,"替换当前图片？","添加图片",
                MessageBoxButton.YesNo, MessageBoxImage.Question)) != MessageBoxResult.Yes) return;
            SetImage(StorePicture(pic),origin);
        }
        string StorePicture(BitmapSource pic)
        {
            using (var buffer = new MemoryStream())
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(pic));
                encoder.Save(buffer);
                return store.AddImage(buffer.ToArray());
            }
        }
        void SetImage(string name,string origin=null)
        {
            attachment = string.IsNullOrEmpty(name) ? null : name;
            imageOrigin = origin;
            Show("Attached", attachment != null);
            var img = Get<Image>("Thumbnail");
            img.Source = null;
            if (attachment != null)
            {
                try { img.Source = ReadBitmap(store.ImagePath(name)); }
                catch (Exception) { Notice("找不到这张图片，其他内容仍然保留。"); }
            }
            ComposerChanged();
            if (!changing) FocusInput();
        }
        internal Window CreatePicturePreview(BitmapSource picture, Rect area, Window owner = null)
        {
            var frame = SystemParameters.WindowNonClientFrameThickness;
            double border = frame.Left + frame.Right, title = frame.Top + frame.Bottom;
            // Fit the image in the current monitor, including small and high-DPI originals.
            double scale = Math.Min((area.Width * .90 - border) / picture.Width,
                                    (area.Height * .90 - title) / picture.Height);
            var preview = new Window {
                Owner=owner ?? Window, Title="图片预览", Background=Ink("#101113"),
                ResizeMode=ResizeMode.CanResize,
                Content=new Image { Source=picture, Stretch=Stretch.Uniform, StretchDirection=StretchDirection.Both }
            };
            Desktop.CenterDialog(preview,area,Math.Max(420,picture.Width*scale+border),
                Math.Max(300,picture.Height*scale+title));
            preview.PreviewKeyDown += (s,e) => { if(e.Key == Key.Escape) preview.Close(); };
            return preview;
        }

        void Preview(string name, Window owner = null, Action<string> report = null)
        {
            try
            {
                var preview = CreatePicturePreview(ReadBitmap(store.ImagePath(name)),Desktop.WorkArea(owner ?? Window),owner);
                DuringInteraction(() => preview.ShowDialog());
            }
            catch (Exception) {
                const string error = "图片已丢失或无法打开。";
                if (report != null) report(error); else Notice(error);
            }
        }
    }
}
