using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Blink
{
    internal static partial class PreviewTest
    {
        static void CheckSendButton()
        {
            var root=(Grid)p.Window.Content;
            var submit=Get<Button>("Submit");
            var face=(Ellipse)submit.Template.FindName("SendDisc",submit);
            Check(!submit.IsEnabled && face.Fill==root.Resources["Selected"] && submit.ActualWidth==36 &&
                  submit.ActualHeight==36,"idle send button retains the complete hit area");
            // Vary layout DPI as well as render DPI. The old crop appeared after rounding at 150%.
            foreach (double scale in new[]{1,1.25,1.5,1.75,2})
            {
                var stage=new Grid { UseLayoutRounding=true };
                stage.Resources.MergedDictionaries.Add(root.Resources);
                var button=new Button { Style=submit.Style };
                stage.Children.Add(button);
                // SetRootDpi propagates to existing visuals only.
                button.ApplyTemplate();
                VisualTreeHelper.SetRootDpi(stage,new DpiScale(scale,scale));
                stage.Measure(new Size(36,36));
                stage.Arrange(new Rect(0,0,36,36));
                stage.UpdateLayout();
                int size=(int)(36*scale);
                var bitmap=new RenderTargetBitmap(size,size,96*scale,96*scale,PixelFormats.Pbgra32);
                bitmap.Render(stage);
                var pixels=new byte[size*size*4];
                bitmap.CopyPixels(pixels,size*4,0);
                bool Solid(int x,int y) => pixels[(y*size+x)*4+3]>=128;
                int middle=size/2;
                var disc=(Ellipse)button.Template.FindName("SendDisc",button);
                bool round=VisualTreeHelper.GetDpi(disc).DpiScaleX==scale;
                for (int i=0;i<size;i++)
                {
                    double distance=Math.Abs(i+.5-size/2.0);
                    if (Math.Abs(distance-16*scale)<.1) continue; // Half-covered boundary pixel.
                    bool expected=distance<16*scale;
                    round &= Solid(i,middle)==expected && Solid(middle,i)==expected;
                }
                Check(round,"send disc has even margins on four edges at "+scale*100+"%");
                stage.Resources.MergedDictionaries.Clear();
            }
        }

        static void CheckComposerScroll(string folder)
        {
            p=new Panel(new LocalStore(folder),true);
            p.Window.Show(); Flush();
            CheckSendButton();
            var input=Get<TextBox>("Input");
            var host=(ScrollViewer)input.Template.FindName("PART_ContentHost",input);
            var bar=(ScrollBar)host.Template.FindName("PART_VerticalScrollBar",host);
            input.Text="整理相册"; Flush();
            var send=Get<Button>("Submit");
            Check(send.IsEnabled && ((Ellipse)send.Template.FindName("SendDisc",send)).Fill==
                ((Grid)p.Window.Content).Resources["Fill"],"send glider switches to the active theme color");
            Check(Get<Button>("AddImage")==null && Get<Button>("Submit").IsVisible,
                "composer keeps the send button without a separate image button");
            Check(!bar.IsVisible && host.ScrollableHeight==0,"short draft has no scrollbar");

            const string notes="出发前再检查一遍背包\r\n相机和备用电池\r\n存储卡和读卡器\r\n轻便三脚架\r\n镜头清洁布\r\n充电宝和数据线\r\n折叠雨伞\r\n水和小零食";
            input.Text=notes; Flush();
            var track=(Track)bar.Template.FindName("PART_Track",bar);
            var thumb=track.Thumb;
            var ink=(Border)thumb.Template.FindName("ThumbInk",thumb);
            Console.WriteLine("Scroll bar {0} / thumb {1} / ink {2}",bar.ActualWidth,thumb.ActualWidth,ink.ActualWidth);
            Check(bar.IsVisible && bar.ActualWidth<=11 && thumb.ActualWidth>=8 && ink.IsVisible && Math.Abs(ink.ActualWidth-3)<=.5,
                "composer has a slim thumb with a wider drag target");
            host.ScrollToEnd(); Flush();
            Check(host.VerticalOffset>0 && Math.Abs(host.VerticalOffset-host.ScrollableHeight)<1,
                "long draft scrolls to the end");

            Enter("给相机电池充电");
            Enter("准备拍摄装备");
            input.Text=notes; Flush();
            host.ScrollToEnd(); Flush();
            Check(bar.IsVisible && host.VerticalOffset>0,"a fresh multiline title scrolls after sending");
            host.ScrollToTop(); Flush();
            Check(host.VerticalOffset==0,"editor scrolls back to the first line");
            Capture("composer-scroll");
            input.Clear(); Flush();
            Check(!bar.IsVisible,"empty composer hides the scrollbar again");
            p.Window.Close(); p.Dispose();
            foreach(var file in Directory.GetFiles(folder)) File.Delete(file);
            Directory.Delete(folder);
        }
    }
}
