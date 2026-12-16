using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Blink
{
    internal static partial class PreviewTest
    {
        // Render the popup itself, since a screenshot of the parent HWND omits it.
        // Keep the real desktop's focus and pointer capture completely outside these tests.
        static void CheckMenu(ContextMenu menu,string name,bool overlay=false)
        {
            if (overlay) menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent,menu));
            menu.Measure(new Size(480,700));
            menu.Arrange(new Rect(menu.DesiredSize));
            menu.UpdateLayout();
            Check(menu.Template?.FindName("MenuPanel", menu) is Border surface &&
                surface.Background is SolidColorBrush fill && fill.Color.A==255 && fill.Opacity==1 &&
                menu.Opacity==1 && menu.ActualWidth>100 && menu.ActualHeight>45 &&
                menu.Items.OfType<MenuItem>().All(i=>i.ActualWidth>100 && i.ActualHeight>=32 &&
                    i.FocusVisualStyle==null && i.Template.FindName("Item",i) is Border),
                name+" has a single solid panel and full-width rows");
            int width=(int)Math.Ceiling(menu.ActualWidth*2),height=(int)Math.Ceiling(menu.ActualHeight*2);
            var rendered=new RenderTargetBitmap(width,height,192,192,PixelFormats.Pbgra32);
            rendered.Render(menu);
            var pixels=new byte[width*height*4];
            rendered.CopyPixels(pixels,width*4,0);
            for(int y=36;y<height-36;y++)
                for(int x=18;x<width-18;x++)
                    if(pixels[(width*y+x)*4+3]!=255) throw new Exception(name+" is translucent inside");
            if (overlay) {
                var win=p.Window;
                var button=Get<Button>("Library");
                var position=button.TranslatePoint(new Point(-6,button.ActualHeight-2),win);
                var visual=new DrawingVisual();
                using(var drawing=visual.RenderOpen()) {
                    drawing.DrawRectangle(new VisualBrush(win),null,new Rect(0,0,win.ActualWidth,win.ActualHeight));
                    drawing.DrawImage(rendered,new Rect(position,menu.RenderSize));
                }
                rendered=new RenderTargetBitmap((int)Math.Ceiling(win.ActualWidth*2),
                    (int)Math.Ceiling(win.ActualHeight*2),192,192,PixelFormats.Pbgra32);
                rendered.Render(visual);
            }
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(rendered));
            using(var file=File.Create(Path.Combine(dir,name+".png"))) png.Save(file);
            if (overlay) menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent,menu));
        }

        static void CheckMenus(string folder)
        {
            var storage=new LocalStore(folder);
            p=new Panel(storage,true);
            p.Window.Show();Flush();
            Enter("整理上周拍的照片，挑几张做成明信片");
            Enter("去书店取预订的新书");
            Enter("给阳台上的薄荷浇水");
            Enter("周末带家人去公园野餐");
            Enter("把旅行计划发给朋友");
            ToggleFirst();
            Check(Equals(Application.Current.Resources[SystemParameters.MenuPopupAnimationKey],PopupAnimation.None),
                "no system menu fade in Blink");
            CheckMenu(p.LibraryMenu(),"menu",true);
            CheckMenu(Rows()[0].ContextMenu,"menu-actions");
            CheckMenu(p.TrayMenu(),"menu-tray");
            CheckMenu(p.VersionMenu(),"menu-version");
            var refs=ReferenceParser.Find("https://example.org/a https://example.org/b").ToArray();
            CheckMenu(p.ReferenceMenu(refs,false),"menu-links");
            var textMenu=new ContextMenu{PlacementTarget=Get<TextBox>("Input")};
            foreach(var command in new[]{ApplicationCommands.Cut, ApplicationCommands.Copy, ApplicationCommands.Paste})
                textMenu.Items.Add(new MenuItem{Command=command});
            textMenu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent,textMenu));
            CheckMenu(textMenu,"menu-text");
            Check(((MenuItem)textMenu.Items[2]).Command==ApplicationCommands.Paste,"text commands remain native");
            Check(textMenu.Items.OfType<MenuItem>().Count(i=>Equals(i.Header,"从文件选图…"))==1,
                "composer keeps the image picker in its context menu");
            var item=p.Book.Items[0];
            item.Archived=true;
            p.OpenShelf(Panel.Shelf.Archive);Flush();
            CheckMenu(Rows()[0].ContextMenu,"menu-archive");
            item.DeletedUtc=DateTime.UtcNow;
            p.OpenShelf(Panel.Shelf.Trash);Flush();
            CheckMenu(Rows()[0].ContextMenu,"menu-trash");
            p.Book.Theme="Light";p.Book.Opacity=.7;
            storage.Save(p.Book);
            p.Window.Close();p.Dispose();
            p=new Panel(new LocalStore(folder),true);
            p.Window.Show();Flush();
            Check(p.Window.Opacity==.7, "reduced-opacity window fixture");
            CheckMenu(p.LibraryMenu(),"menu-light",true);
            p.Window.Close();p.Dispose();
            foreach(var file in Directory.GetFiles(folder)) File.Delete(file);
            Directory.Delete(folder);
        }
    }
}
