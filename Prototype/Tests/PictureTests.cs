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
        static void CheckMultiplePictures(string folder)
        {
            var clip=new DataObject();
            void Start()
            {
                p=new Panel(new LocalStore(folder),true,readClipboard:()=>clip);
                p.Window.Show();Flush();
            }
            void Paste(TextBox box)
            {
                if (!ApplicationCommands.Paste.CanExecute(null,box)) throw new Exception("Paste disabled");
                ApplicationCommands.Paste.Execute(null,box); Flush();
            }
            void WaitPhotos(System.Windows.DependencyObject host)
            {
                for (int i=0;i<80 && Match<Image>(host,null).Concat(Match<Image>(host,"Thumbnail")).Any(img=>img.Source==null);i++)
                    WaitForLayout(25);
            }
            Start();
            string a=Path.Combine(folder,"深色布局.png"), b=Path.Combine(folder,"浅色布局.png");
            string docs=Path.Combine(folder,"评审意见.txt");
            File.Copy(Path.Combine(dir,"desktop.png"),a);
            File.Copy(Path.Combine(dir,"light.png"),b);
            File.WriteAllText(docs,"test");
            var input=Get<TextBox>("Input");
            input.Text="确认新版闪记的两套配色";
            clip.SetImage(Mascot.Flight); Paste(input);
            clip=new DataObject(); clip.SetImage(Mascot.Face); Paste(input);
            var pair=p.Book.DraftPhotos;
            Check(pair.Length==2 && pair[0].Name!=pair[1].Name,"sequential screenshots append to one draft");
            clip=new DataObject(DataFormats.FileDrop,new[]{a,docs,b});
            Paste(input);
            var combined=p.Book.DraftPhotos;
            Check(combined.Length==4 && combined.Take(2).SequenceEqual(pair) && combined[2].Origin==a &&
                combined[3].Origin==b && p.Book.DraftFiles.Single()==docs,"one paste mixes ordered photos and file references");
            var tray=Get<WrapPanel>("Attached");
            Click(Match<Button>(tray,"RemoveImage").ElementAt(1));
            var kept=new[]{pair[0],combined[2],combined[3]};
            Check(p.Book.DraftPhotos.SequenceEqual(kept) && Match<Button>(tray,"DraftPhoto").Count()==3 &&
                input.Text=="确认新版闪记的两套配色","remove only a middle draft photo and retain the caption");
            WaitPhotos(tray);
            Capture("multi-draft");
            p.Window.Close();p.Dispose();Start();
            Check(p.Book.DraftPhotos.SequenceEqual(kept) && Match<Button>(Get<WrapPanel>("Attached"),"DraftPhoto").Count()==3,
                "draft photos reopen in order");
            Press(Key.Enter);
            var item=p.Book.Items.Single();
            var links=Match<Button>(Rows()[0],"Photo").ToArray();
            Check(item.Photos.SequenceEqual(kept) && links.Length==3 && item.Files.Single()==docs &&
                !Get<ScrollViewer>("PhotoTray").IsVisible && p.Book.DraftPhotos.Length==0,
                "one send retains all photos and clears the draft tray");
            System.Diagnostics.ProcessStartInfo requested=null;
            p.LaunchReference=command=>requested=command;
            Click(links[2]);
            Check(requested?.Arguments=="/select,\""+b+"\"","each photo remembers its own Explorer source");
            WithDetails(()=>ClickTitle(Rows()[0]),win=>{
                var body=Detail<TextBox>(win,"DetailBody");
                clip=new DataObject(DataFormats.FileDrop,new[]{b,a}); Paste(body);
                clip=new DataObject(); clip.SetImage(Mascot.Face); Paste(body);
                Check(Match<Button>(win,"DetailPhoto").Count()==6 && item.Photos.Length==3,
                    "detail paste appends a selection and screenshot without touching the saved record");
                Click(Match<Button>(win,"DetailRemoveImage").First());
                DetailHit(win,"DetailCancel");
            });
            Check(item.Photos.SequenceEqual(kept) && kept.All(pic=>File.Exists(Path.Combine(folder,pic.Name))),
                "cancelling detail photo changes retains every original");
            WithDetails(()=>ClickTitle(Rows()[0]),win=>{
                var title=Detail<TextBox>(win,"DetailTitle");
                Paste(title);
                Click(Match<Button>(win,"DetailRemoveImage").ElementAt(1));
                WaitPhotos(Detail<StackPanel>(win,"DetailFiles"));
                Capture("multi-details",win);
                DetailHit(win,"DetailSave");
            });
            var saved=new LocalStore(folder).Load().Items.Single();
            Check(saved.Photos.Length==3 && saved.Photos[0].Equals(pair[0]) && saved.Photos[1].Origin==b &&
                saved.Photos[2].Origin==null && saved.Photos[2].Name!=pair[0].Name,
                "detail save persists additions and removals in order");
            WaitPhotos(Rows()[0]); Capture("multi-list");
            p.Window.Close(); p.Dispose();
            foreach (var file in Directory.GetFiles(folder)) File.Delete(file);
            Directory.Delete(folder);
        }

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
            var tray=Get<WrapPanel>("Attached");
            void Remove() => Click(Match<Button>(tray,"RemoveImage").Single());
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
                var image=Match<Image>(tray,"Thumbnail").Single();
                for (int i=0;i<60 && image.Source==null;i++) WaitForLayout(25);
                Check(p.Book.DraftImage!=null && File.Exists(store.ImagePath(p.Book.DraftImage)) &&
                    tray.IsVisible && Get<Button>("Submit").IsEnabled && image.Source!=null &&
                    BitmapFrame.Create(new Uri(store.ImagePath(p.Book.DraftImage)),BitmapCreateOptions.None,
                        BitmapCacheOption.OnLoad).PixelWidth==picture.PixelWidth,name);
            }
            var png=Encode(new PngBitmapEncoder());
            var bmp=Encode(new BmpBitmapEncoder());
            data.SetImage(picture);
            Paste("image-only bitmap enables paste in an empty composer");
            Check(Get<TextBlock>("Hint").Text=="补充说明…","attached picture accepts an optional caption");
            var first=p.Book.DraftImage;
            Press(Key.Enter);
            Check(p.Book.Items.Single().Image==first && p.Book.Items[0].Text=="" &&
                p.Book.DraftImage==null && !tray.IsVisible,"send an image alone");
            input.Text="用这张做头像";
            input.Select(1,2);
            data=new DataObject();
            data.SetData("PNG",new MemoryStream(png));
            data.SetText("web image alt text");
            Paste("PNG stream takes priority over accompanying text");
            Check(input.Text=="用这张做头像","pasting an image preserves draft text");
            input.CaretIndex=input.Text.Length;
            Capture("picture");
            Remove();
            Check(p.Book.DraftImage==null && input.Text=="用这张做头像","remove keeps the caption");
            data=new DataObject("image/png",png);
            Paste("image/png encoded bytes");
            Remove();
            data=new DataObject(DataFormats.Dib,new MemoryStream(bmp.Skip(14).ToArray()));
            Paste("Windows DIB screenshot without a file header");
            Remove();
            data=new DataObject();
            data.SetImage(picture);
            data.SetData("PNG",new MemoryStream(new byte[]{1,2}));
            Paste("damaged PNG falls back to bitmap");
            Remove();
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
