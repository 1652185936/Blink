using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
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
            var file = new OpenFileDialog { Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff", Multiselect=true };
            if (DuringInteraction(() => file.ShowDialog(Window)) == true)
                ImportPictureFiles(file.FileNames,AppendDraftPhotos,AppendDraftFiles,ReportPaste);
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
            BindEditorPaste(input,AppendDraftPhotos,AppendDraftFiles,ReportPaste);
        }

        void AppendDraftFiles(string[] paths) => SetFiles(AppendFiles(attachedFiles,paths));

        void ReportPaste(string message,bool retry)
        {
            if (retry) Notice(message,"从文件选择",PickImage);
            else Notice(message);
        }

        void ImportPictureFiles(string[] paths, Action<PhotoRef[]> addPhotos,
                                Action<string[]> addFiles, Action<string,bool> report)
        {
            if (!paths.All(ReferenceParser.IsDrivePath))
            {
                report("请复制带盘符的本地文件或文件夹。",false);
                return;
            }
            var photos=new List<PhotoRef>();
            var files=new List<string>();
            int failed=0;
            foreach (var path in paths)
            {
                // Handle each file independently so a document or unreadable photo never drops its neighbors.
                try
                {
                    if (FileIcons.IsPicture(Path.GetExtension(path)) &&
                        new DriveInfo(path.Substring(0,3)).DriveType!=DriveType.Network && File.Exists(path))
                    {
                        photos.Add(new PhotoRef(StorePicture(ReadBitmap(path)),path));
                        continue;
                    }
                }
                catch (Exception) { failed++; }
                files.Add(path);
            }
            if (photos.Count!=0) addPhotos(photos.ToArray());
            if (files.Count!=0) addFiles(files.ToArray());
            if (failed!=0) report(failed+" 张图片未能保存副本，已保留文件路径。",false);
        }

        void BindEditorPaste(TextBox editor, Action<PhotoRef[]> addPhotos,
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
                        ImportPictureFiles(paths,addPhotos,addFiles,report);
                        return;
                    }
                    if (!ClipboardPictures.CanRead(data)) return;
                    var pic = ClipboardPictures.Read(data);
                    if (pic == null && (data.GetDataPresent(DataFormats.UnicodeText) ||
                                        data.GetDataPresent(DataFormats.Text))) return;
                    e.Handled = true;
                    if (pic != null) addPhotos(new[]{new PhotoRef(StorePicture(pic))});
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
        void AppendDraftPhotos(PhotoRef[] photos)
        {
            SetDraftPhotos(Book.DraftPhotos.Concat(photos).ToArray());
            Get<ScrollViewer>("PhotoTray").ScrollToBottom();
        }

        void SetDraftPhotos(PhotoRef[] photos)
        {
            Book.DraftPhotos=photos;
            RenderDraftPhotos();
            ComposerChanged(); UpdateDraftDay(); Changed(); FocusInput();
        }

        void RenderDraftPhotos()
        {
            var photos=Book.DraftPhotos;
            var tray=Get<WrapPanel>("Attached");
            tray.Children.Clear();
            Show("PhotoTray",photos.Length!=0);
            for (int i=0;i<photos.Length;i++)
            {
                int index=i;
                var photo=photos[i];
                var tile=new Grid { Margin=new Thickness(0,1,6,3) };
                var image=new Image { Tag="Thumbnail", Height=54, MaxWidth=photos.Length==1?140:68, Stretch=Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
                var preview=new Button { Tag="DraftPhoto", Content=image, Height=54, MinWidth=54,
                    Padding=new Thickness(0), Margin=new Thickness(0,6,6,0), Background=Brushes.Transparent };
                image.SizeChanged+=(s,e)=>image.Clip=new RectangleGeometry(new Rect(e.NewSize),6,6);
                string path=store.ImagePath(photo.Name);
                if (File.Exists(path)) FileIcons.Load(image,path);
                else { preview.Content="图片丢失"; preview.Foreground=WarningInk; preview.FontSize=12; }
                AutomationProperties.SetName(preview,"查看第 "+(i+1)+" 张图片");
                preview.Click+=(s,e)=>Preview(photo.Name);
                tile.Children.Add(preview);
                var remove=new Button { Tag="RemoveImage", Content=StepGlyph("M1,1 L9,9 M9,1 L1,9",Brushes.White),
                    HorizontalAlignment=HorizontalAlignment.Right, VerticalAlignment=VerticalAlignment.Top,
                    Width=20, Height=20, MinWidth=0, MinHeight=0, Padding=new Thickness(0), Background=Ink("#34363B") };
                AutomationProperties.SetName(remove,"移除第 "+(i+1)+" 张图片");
                remove.Click+=(s,e)=>SetDraftPhotos(photos.Where((photoRef,at)=>at!=index).ToArray());
                tile.Children.Add(remove);
                tray.Children.Add(tile);
            }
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
