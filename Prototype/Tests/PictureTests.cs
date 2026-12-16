using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Blink
{
    internal static partial class PreviewTest
    {
        static void CheckPicturePaste(string folder)
        {
            var store=new LocalStore(folder);
            // Exercise the actual routed paste command without replacing the user's clipboard.
            var data=new DataObject();
            p=new Panel(store,true,readClipboard:()=>data);
            p.Window.Show(); Flush();
            var input=Get<TextBox>("Input");
            var paste=ApplicationCommands.Paste;
            var picture=Mascot.Flight;
            byte[] Encode(BitmapEncoder encoder)
            {
                encoder.Frames.Add(BitmapFrame.Create(picture));
                using (var buffer=new MemoryStream()) {
                    encoder.Save(buffer);
                    return buffer.ToArray();
                }
            }
            void Paste(string name)
            {
                if (!paste.CanExecute(null,input)) throw new Exception("Disabled paste: "+name);
                paste.Execute(null,input); Flush();
                Check(p.Book.DraftImage!=null && File.Exists(store.ImagePath(p.Book.DraftImage)) &&
                    Get<StackPanel>("Attached").IsVisible && Get<Button>("Submit").IsEnabled &&
                    Get<Image>("Thumbnail").Source is BitmapSource preview && preview.PixelWidth==picture.PixelWidth,name);
            }
            var png=Encode(new PngBitmapEncoder());
            var bmp=Encode(new BmpBitmapEncoder());
            data.SetImage(picture);
            Paste("image-only bitmap enables paste in an empty composer");
            Check(Get<TextBlock>("Hint").Text=="补充说明…","attached picture accepts an optional caption");
            var first=p.Book.DraftImage;
            Press(Key.Enter);
            Check(p.Book.Items.Single().Image==first && p.Book.Items[0].Text=="" &&
                p.Book.DraftImage==null && !Get<StackPanel>("Attached").IsVisible,"send an image alone");
            input.Text="用这张做头像";
            input.Select(1,2);
            data=new DataObject();
            data.SetData("PNG",new MemoryStream(png));
            data.SetText("web image alt text");
            Paste("PNG stream takes priority over accompanying text");
            Check(input.Text=="用这张做头像","pasting an image preserves draft text");
            input.CaretIndex=input.Text.Length;
            Capture("picture");
            Hit("RemoveImage");
            Check(p.Book.DraftImage==null && input.Text=="用这张做头像","remove keeps the caption");
            data=new DataObject("image/png",png);
            Paste("image/png encoded bytes");
            Hit("RemoveImage");
            data=new DataObject(DataFormats.Dib,new MemoryStream(bmp.Skip(14).ToArray()));
            Paste("Windows DIB screenshot without a file header");
            Hit("RemoveImage");
            data=new DataObject();
            data.SetImage(picture);
            data.SetData("PNG",new MemoryStream(new byte[]{1,2}));
            Paste("damaged PNG falls back to bitmap");
            Hit("RemoveImage");
            data=new DataObject(DataFormats.FileDrop,new[]{store.ImagePath(first)});
            Paste("copied image file from Explorer");
            var last=p.Book.DraftImage;
            Press(Key.Enter);
            Check(p.Book.Items.Last().Image==last && p.Book.Items.Last().Text=="用这张做头像","send a caption with its picture");
            System.Diagnostics.ProcessStartInfo launch=null;
            p.LaunchReference=info=>launch=info;
            Click(Match<Button>(Rows()[1],"Photo").Single());
            Check(launch!=null && launch.Arguments=="/select,\""+store.ImagePath(first)+"\"" &&
                p.Book.Items[1].ImageOrigin==store.ImagePath(first),"photograph file locates the original and keeps the saved copy");
            data=new DataObject(DataFormats.FileDrop,new[]{Path.Combine(folder,"notebook.json")});
            Check(!ClipboardPictures.CanRead(data),"non-image files are not treated as pictures");
            data=new DataObject();
            data.SetText("普通文字");
            bool passed=false;
            CommandManager.AddPreviewExecutedHandler(input,(s,e)=>{
                if (e.Command==paste) { passed=true; e.Handled=true; }
            });
            paste.Execute(null,input);
            Check(passed && p.Book.DraftImage==null,"plain text falls through to normal paste");
            p.Window.Width=346;
            p.OpenShelf(Panel.Shelf.Trash); Flush();
            var settings=Get<Button>("Settings");
            var library=Get<Button>("Library");
            Get<TextBlock>("Count").Text="1286"; Flush();
            var arrow=Get<System.Windows.Shapes.Path>("LibraryArrow");
            Check(arrow.IsVisible && arrow.ActualWidth>0 && Get<Image>("HeaderMascot").IsVisible &&
                arrow.TranslatePoint(new Point(arrow.ActualWidth,0),library).X<=library.ActualWidth,
                "mascot and arrow fit beside a long shelf name and count in a narrow title");
            Check(settings.IsVisible && settings.ActualWidth>=32 &&
                library.TranslatePoint(new Point(library.ActualWidth,0),Get<Button>("Calendar")).X<=0 &&
                settings.TranslatePoint(new Point(settings.ActualWidth,0),Get<Button>("HideToTray")).X<=0,
                "settings visible in the narrowest title bar");
            Check(Get<Border>("Composer").ActualHeight<60 && input.ActualWidth>170,
                "compact composer leaves room to type");
            p.Window.Close();p.Dispose();
            Check(store.Load().Items.Select(x=>x.Image).SequenceEqual(new[]{first,last}),"image records survive reload");
            foreach (var file in Directory.GetFiles(folder)) File.Delete(file);
            Directory.Delete(folder);
        }
    }
}
