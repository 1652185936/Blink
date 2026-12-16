using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Blink
{
    internal static partial class PreviewTest
    {
        static void CheckFilePaste(string folder)
        {
            var storage=new LocalStore(folder);
            var photoDir=Directory.CreateDirectory(Path.Combine(folder,"展览素材")).FullName;
            var report=Path.Combine(folder,"摄影展 作品清单.xlsx");
            var brief=Path.Combine(folder,"场地说明.pdf");
            var doc=Path.Combine(folder,"布展方案（修订，第二版）.docx");
            foreach (var file in new[]{report,brief,doc}) File.WriteAllText(file,"test");
            var clip=new DataObject();
            ProcessStartInfo requested=null;
            void Open()
            {
                p=new Panel(storage,true,readClipboard:()=>clip);
                p.LaunchReference=info=>requested=info;
                p.Window.Show();Flush();
            }
            void Paste(params string[] files)
            {
                clip=new DataObject(DataFormats.FileDrop,files);
                var input=Get<TextBox>("Input");
                if(!ApplicationCommands.Paste.CanExecute(null,input)) throw new Exception("File paste disabled");
                ApplicationCommands.Paste.Execute(null,input); Flush();
            }
            Button[] Links(int i) => Match<Button>(Rows()[i],"References").ToArray();
            void WaitIcons()
            {
                for(int i=0;i<60 && Match<Image>(p.Window,null).Any(x=>x.IsVisible && x.Source==null);i++)
                    WaitForLayout(35);
            }
            Open();
            var editor=Get<TextBox>("Input");
            clip.SetImage(Mascot.Flight);
            editor.Text="新头像";
            ApplicationCommands.Paste.Execute(null,editor); Flush(); Press(Key.Enter);
            Check(Match<Button>(Rows()[0],"Photo").Single().IsVisible,"real image thumbnail replaces paperclip");
            Paste(report);
            Check(p.Book.DraftFiles.Single()==report && editor.Text=="" && Get<Button>("Submit").IsEnabled &&
                Get<ScrollViewer>("FileTray").IsVisible,"paste a file into an empty composer");
            Press(Key.Enter);
            Check(p.Book.Items[1].Text=="" && p.Book.Items[1].Files.Single()==report && p.Book.DraftFiles==null,
                "file only submission clears the attachment tray");
            Click(Links(1).Single());
            Check(Path.GetFileName(requested.FileName)=="explorer.exe" && requested.Arguments=="/select,\""+report+"\"",
                "clicking the file selects it in Explorer");
            WithDetails(()=>Press(Key.Up),win=>{
                Click(Match<Button>(win,"DetailRemoveFile").Single());
                DetailHit(win,"DetailSave");
                Check(win.IsVisible && Detail<TextBlock>(win,"DetailStatus").IsVisible,"details prevent emptying a file-only record");
                DetailHit(win,"DetailCancel");
            });
            Check(p.Book.Items[1].Files.Single()==report,"cancel editing restores the original file");
            clip=new DataObject();
            clip.SetText("\""+doc+"\"");
            ApplicationCommands.Paste.Execute(null,editor);Flush();
            Check(p.Book.DraftFiles.Single()==doc,"Explorer copy as path handles punctuation in a quoted file");
            Click(Match<Button>(Get<StackPanel>("FileList"),"RemoveFile").Single());
            Paste(photoDir); Press(Key.Enter);
            Click(Links(2).Single());
            Check(requested.Arguments=="\""+photoDir+"\"","clicking a folder navigates into it");
            const string url="https://example.org/use-case/commandCentre/market/sales?view=week#area";
            Enter(url);
            Enter("看一下销售数据 "+url);
            Click(Links(4).Single());
            Check(requested.FileName==url && p.Book.Items[4].Text.EndsWith(url) &&
                Rows()[3].ActualHeight<50 && Rows()[4].ActualHeight<74,"compact link with full launch target and caption");
            Paste(brief,doc);
            Paste(brief);
            editor.Text="确认场地和时间"; Flush();
            WaitIcons();
            Capture("files");
            Check(p.Book.DraftFiles.SequenceEqual(new[]{brief,doc}) && editor.Text=="确认场地和时间",
                "multi-file paste keeps caption and file order without duplicates");
            p.Window.Close();p.Dispose();
            Open();
            Check(p.Book.DraftFiles.SequenceEqual(new[]{brief,doc}) && p.Book.Items[1].Files.Single()==report &&
                Get<TextBox>("Input").Text=="确认场地和时间","restart restores file draft and old file records");
            Hit("Submit");
            Check(Links(5).Length==2 && p.Book.Items[5].Text=="确认场地和时间","each attached file can be opened independently");
            Hit("Find");Get<TextBox>("Query").Text="作品清单";Flush();
            Check(Rows().Length==1 && Displayed()[0].Files.Single()==report,"filename is searchable");
            Hit("CloseSearch");p.Window.Width=346;Flush();
            WaitIcons(); Capture("files-small");
            Check(Links(3).Single().ActualWidth<260 && Links(1).Single().ActualWidth<260,
                "file and web reference labels fit the narrow window");
            Check(Match<Image>(Rows()[0],null).Single().Source!=null &&
                Match<Image>(Rows()[1],null).Single().Source!=null && Match<Image>(Rows()[2],null).Single().Source!=null,
                "image, file and folder have loaded visuals");
            requested=null; File.Delete(report); Click(Links(1).Single());
            Check(requested==null && Get<TextBlock>("Message").Text.Contains("找不到"),"missing files keep their references");
            p.Window.Close();p.Dispose();
            foreach (var file in Directory.GetFiles(folder)) File.Delete(file);
            Directory.Delete(photoDir); Directory.Delete(folder);
        }
    }
}
