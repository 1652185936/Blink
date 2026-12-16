using System;
using System.IO;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Blink
{
    internal static partial class PreviewTest
    {
        static void CheckComposerScroll(string folder)
        {
            p=new Panel(new LocalStore(folder),true);
            p.Window.Show(); Flush();
            var input=Get<TextBox>("Input");
            var host=(ScrollViewer)input.Template.FindName("PART_ContentHost",input);
            var bar=(ScrollBar)host.Template.FindName("PART_VerticalScrollBar",host);
            input.Text="整理相册"; Flush();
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
            Press(Key.Up);
            input.Text=notes; Flush();
            host.ScrollToEnd(); Flush();
            Check(Get<DockPanel>("Editing").IsVisible && bar.IsVisible && host.VerticalOffset>0,
                "long text also scrolls in edit mode");
            host.ScrollToTop(); Flush();
            Check(host.VerticalOffset==0,"editor scrolls back to the first line");
            Capture("composer-scroll");
            Press(Key.Escape);
            Check(!bar.IsVisible,"empty composer hides the scrollbar again");
            p.Window.Close(); p.Dispose();
            foreach(var file in Directory.GetFiles(folder)) File.Delete(file);
            Directory.Delete(folder);
        }
    }
}
