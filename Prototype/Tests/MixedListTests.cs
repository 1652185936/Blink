using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Blink
{
    internal static partial class PreviewTest
    {
        static void CheckMixedList(string folder)
        {
            var store=new LocalStore(folder);
            var book=store.Load();
            string today=DateTime.Today.ToString("yyyy-MM-dd");
            string yesterday=DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd");
            string picture=store.AddImage(File.ReadAllBytes(Path.Combine(dir,"desktop.png")));
            const string url="https://example.org/exhibition/summer/photos/preview";
            book.Items.AddRange(new[]{
                new Entry { Text="1. 整理新收到的展览介绍，和昨天的版本对照一次",Day=yesterday,Done=true },
                new Entry { Text="2. 调整入口海报的尺寸，重新导出一份适合大屏播放的版本",Day=yesterday },
                new Entry { Text="3. 和小林确认明天的布展时间",Day=yesterday },
                new Entry { Text="把这张清单发给小林，提醒他出发前带上充电器和备用电池。到现场后先看投影效果，再确认展台上的照片顺序。",Day=today,Image=picture },
                new Entry { Text=url,Day=today },
                new Entry { Text="检查相册里的照片 "+url,Day=today }
            });
            store.Save(book);
            p=new Panel(store,true);
            p.Window.Show(); Flush();
            void Settle()
            {
                for(int i=0;i<50 && Match<Image>(Rows()[3],null).Any(x=>x.Source==null);i++) WaitForLayout(30);
                Flush();
            }
            Settle();
            Capture("mixed");
            string[] Labels() => Match<TextBlock>(Get<StackPanel>("Rows"),"DayDivider").Select(t=>t.Text).ToArray();
            TextBlock Caption(int i) => Match<TextBlock>(Rows()[i],"RowText").Single();
            Point Position(FrameworkElement e) => e.TranslatePoint(new Point(),p.Window);
            var order=Displayed();
            Check(Labels().SequenceEqual(new[]{"昨天","今天"}),"adjacent days share one label");
            Check(Match<Image>(Rows()[3],"TodayAcorn").Count()==1 &&
                Match<Image>(Get<StackPanel>("Rows"),"TodayAcorn").Count()==1,"acorn marks today's divider only");
            var thumb=Match<Button>(Rows()[3],"Photo").Single();
            var link=Match<Button>(Rows()[4],"References").Single();
            Check(Position(thumb).Y>=Position(Caption(3)).Y+Caption(3).ActualHeight &&
                Math.Abs(Position(thumb).X-Position(Caption(3)).X)<1 &&
                Math.Abs(Position(link).X-Position(Caption(3)).X)<1 &&
                Math.Abs(Position(Caption(5)).X-Position(Caption(3)).X)<1,
                "mixed caption, thumbnail and link share a left edge");
            Check(Math.Abs(Position(Caption(0)).X-Position(Caption(1)).X)<1 &&
                Math.Abs(Position(Caption(1)).X-Position(Caption(2)).X)<1,"numbered items have aligned hanging indents");
            Check(Caption(3).Text==order[3].Text && Caption(3).TextWrapping==TextWrapping.Wrap,
                "full multiline caption stays visible");
            ToggleFirst();
            Check(Displayed().SequenceEqual(order) && Labels().Length==2,"date labels keep the order on completion");
            ToggleFirst();
            WithDetails(()=>Click(Match<Button>(Rows()[1],"ArrangeDate").Single()),win=>{
                Check(p.DetailSchedulePopup?.IsOpen==true && Detail<TextBox>(win,"DetailTitle").Text==order[1].Text &&
                    Get<TextBox>("Input").Text.Length==0,"date shortcut opens details without changing the draft");
                Click(Match<Button>(p.DetailSchedulePopup.Child,"CancelDetailDate").Single());
                DetailHit(win,"DetailCancel");
            });
            Hit("Find"); Get<TextBox>("Query").Text="相册";Flush();
            Check(Labels().Length==0 && Rows().Length==1,"today-only results need no date heading");
            Hit("CloseSearch");
            p.Reorder(order[4],order[0],true);Flush();
            Check(Labels().SequenceEqual(new[]{"昨天","今天","昨天","今天"}) &&
                Displayed().SequenceEqual(new[]{order[0],order[4],order[1],order[2],order[3],order[5]}),
                "manual order takes priority over date grouping");
            p.Reorder(order[4],order[3],true);Flush();
            p.Book.Theme="Light";p.Book.TextSize=19;p.Book.Width=326;
            store.Save(p.Book);
            p.Window.Close();p.Dispose();
            p=new Panel(new LocalStore(folder),true);
            p.Window.Show();Flush();Settle();
            Check(Caption(3).ActualWidth>210 && Labels().Length==2,"narrow list keeps the full caption column at large type");
            var webLabel=Match<TextBlock>(Rows()[4],"LinkLabel").Single();
            Check(webLabel.Text=="example.org/…/preview" && Displayed()[4].Text==url,
                "narrow link keeps the host and final segment without rewriting the URL");
            Capture("mixed-narrow");
            p.Window.Width=580; Flush();
            Check(webLabel.Text.EndsWith("/photos/preview"),"wider lists restore the longer link label");
            p.Window.Close();p.Dispose();
            foreach(var file in Directory.GetFiles(folder)) File.Delete(file);
            Directory.Delete(folder);
        }
    }
}
