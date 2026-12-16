using System;
using System.IO;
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
            var file = new OpenFileDialog { Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif" };
            if (DuringInteraction(() => file.ShowDialog(Window)) == true)
            {
                try { Attach(ReadBitmap(file.FileName)); }
                catch (Exception e) { Notice("无法添加图片。 " + e.Message); }
            }
            FocusInput();
        }
        void PasteImage(object sender, DataObjectPastingEventArgs e)
        {
            if (!e.SourceDataObject.GetDataPresent(DataFormats.Bitmap)) return;
            e.CancelCommand();
            try
            {
                var data = e.SourceDataObject.GetData(DataFormats.Bitmap) as BitmapSource;
                Attach(data ?? Clipboard.GetImage());
            }
            catch (Exception) { Notice("图片粘贴失败，请用加号选择图片。"); }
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
        void Attach(BitmapSource pic)
        {
            if (pic == null) { Notice("没有读取到图片。"); return; }
            if (attachment != null && DuringInteraction(() => MessageBox.Show(Window,"替换当前图片？","添加图片",
                MessageBoxButton.YesNo, MessageBoxImage.Question)) != MessageBoxResult.Yes) return;
            using (var buffer = new MemoryStream())
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(pic));
                encoder.Save(buffer);
                SetImage(store.AddImage(buffer.ToArray()));
            }
        }
        void SetImage(string name)
        {
            attachment = string.IsNullOrEmpty(name) ? null : name;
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
        void Preview(string name)
        {
            try
            {
                var pic = ReadBitmap(store.ImagePath(name));
                var preview = new Window {
                    Owner=Window, Title="图片预览", Background=Ink("#101113"),
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Width=Math.Min(SystemParameters.WorkArea.Width*0.82, Math.Max(340,pic.Width+20)),
                    Height=Math.Min(SystemParameters.WorkArea.Height*0.82,Math.Max(220,pic.Height+50)),
                    Content=new Image { Source=pic, Stretch=Stretch.Uniform }
                };
                preview.PreviewKeyDown += (s,e) => { if(e.Key == Key.Escape) preview.Close(); };
                DuringInteraction(() => preview.ShowDialog());
            }
            catch (Exception) { Notice("图片已丢失或无法打开。"); }
        }
    }
}
