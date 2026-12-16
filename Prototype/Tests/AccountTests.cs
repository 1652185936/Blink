using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Blink
{
    internal static partial class PreviewTest
    {
        [DataContract] private sealed class Outbox
        {
            [DataMember(Name="code")] public string Code {get;set;}
        }
        static void CheckAccounts(string folder)
        {
            var previous=SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            string server=Path.GetFullPath(Path.Combine(dir,@"..\..\Server\Tests\test_server.py"));
            using (var fixture=Process.Start(new ProcessStartInfo("python","-B \""+server+"\"") {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true }))
            using (var inbox=new WebClient { Proxy=null }) {
                string url=fixture.StandardOutput.ReadLine();
                if (string.IsNullOrEmpty(url) || !url.StartsWith("http://127.0.0.1:"))
                    throw new Exception("Local test server did not start.");
                try { CheckAccountFlow(folder,url,inbox); }
                finally {
                    SynchronizationContext.SetSynchronizationContext(previous);
                    if (!fixture.HasExited) inbox.UploadData(url+"/_test/stop",new byte[0]);
                    fixture.WaitForExit(5000);
                }
            }
            Directory.Delete(folder,true);
        }
        static void CheckAccountFlow(string folder,string url,WebClient inbox)
        {
            const string email="blink@example.test";
            string first=Path.Combine(folder,"A"),second=Path.Combine(folder,"B");
            void Pump(Func<bool> done) {
                var watch=Stopwatch.StartNew();
                while (!done()) {
                    if (watch.Elapsed.TotalSeconds>15) throw new Exception("Account test timed out");
                    WaitForLayout(15);
                }
                Flush();
            }
            void Await(Task action) { Pump(()=>action.IsCompleted); action.GetAwaiter().GetResult(); }
            string Code(string address) => CloudJson.Read<Outbox>(inbox.DownloadData(url+"/_test/outbox?email="+Uri.EscapeDataString(address))).Code;
            Panel Start(string name) {
                p=new Panel(new LocalStore(name),true);
                p.Window.Show(); Flush();
                return p;
            }
            void SignIn(Panel panel,string address) {
                Await(panel.SendCodeAsync(address));
                Await(panel.LoginAsync(address,Code(address)));
            }
            void Close(Panel panel) { panel.Window.Close(); panel.Dispose(); }
            var store=new LocalStore(first);
            var guest=store.Load();
            byte[] photo;
            using (var stream=typeof(Panel).Assembly.GetManifestResourceStream("Zhazha-face.png"))
            using (var bytes=new MemoryStream()) { stream.CopyTo(bytes); photo=bytes.ToArray(); }
            var entry=new Entry { Text="整理旅行照片", Body="记得留一份原图", Important=true, Day="2026-12-19", Time="13:00",
                Photos=new[]{new PhotoRef(store.AddImage(photo),@"C:\private\camera.png")},
                Files=new[]{@"D:\private\map.pdf"} };
            entry.Steps.Add(new SubTask { Text="选照片",Done=true });
            guest.Items.Add(entry); guest.Draft="仅在本机保留的草稿";
            store.Save(guest);
            var a=Start(first);
            Check(a.AccountProfile==null && a.AccountServer=="" && a.Book.Items.Count==1,"account local by default");
            bool refused=false;
            try { AccountApi.Normalize("http://example.test",false); } catch (InvalidOperationException) { refused=true; }
            Check(refused,"account requires HTTPS outside test fixture");
            var win=a.CreateSettings(new Rect(-12500,-12300,1440,900));
            win.ShowActivated=false; win.Show(); Flush();
            void HitAccount(string tag) { Click(Match<Button>(win,tag).Single()); win.UpdateLayout(); }
            void Type(string tag,string text) { Match<TextBox>(win,tag).Single().Text=text; Flush(); }
            HitAccount("账号");
            Capture("account-local",win);
            Check(!Match<Button>(win,"发送验证码").Single().IsEnabled,"account unconfigured service cannot send mail");
            Type("AccountServer",url); HitAccount("保存地址");
            Type("AccountEmail",email); HitAccount("发送验证码"); Pump(()=>!a.AccountBusy);
            string code=Code(email);
            Check(ServicePointManager.SecurityProtocol==SecurityProtocolType.SystemDefault,"account connections use Windows protocol selection");
            Check(code?.Length==6 && a.AccountProfile==null,"login email challenge and local outbox");
            a.TestImportChoice=()=>MessageBoxResult.Cancel;
            Await(a.LoginAsync(email,code));
            Check(a.AccountProfile==null && a.Book.Items.Count==1,"account cancel keeps guest");
            a.TestImportChoice=()=>MessageBoxResult.Yes;
            Await(a.SendCodeAsync(email)); Type("AccountCode",Code(email));
            HitAccount("登录并同步"); Pump(()=>!a.AccountBusy);
            if (a.AccountProfile==null || !a.AccountStatus.StartsWith("已同步"))
                throw new Exception("Login: "+Match<TextBlock>(win,"AccountStatus").Single().Text);
            Check(a.AccountProfile.Email==email && a.Book.Draft=="" && a.Book.Items.Count==1,"login and consent copy only saved rows");
            Type("AccountNickname","小栗"); HitAccount("Avatar-acorn"); HitAccount("保存资料"); Pump(()=>!a.AccountBusy);
            Check(a.AccountProfile.Nickname=="小栗" && a.AccountProfile.Avatar=="acorn","profile saves nickname and avatar");
            Capture("account",win);
            HitAccount("管理设备"); Pump(()=>!a.AccountBusy);
            Check(a.AccountDevices.Single().Current,"account device management and cancel revoked temporary session");
            win.Close(); Flush();
            var account=new AccountStore(store,true);
            var saved=account.Load();
            string location=account.PathFor(saved);
            Check(!Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(first,"Accounts","login.dat"))).Contains(saved.Token) &&
                !File.ReadAllText(Path.Combine(location,"notebook.json")).Contains(saved.Token),"account session excluded from local notes and protected on disk");
            string id=a.CurrentDeviceId;
            Close(a); a=Start(first);
            Check(a.CurrentDeviceId==id && a.AccountProfile.Nickname=="小栗" && a.Book.Items.Single().Files!=null,"account relaunch with local cache");
            var b=Start(second);
            Enter("另一台设备的本地记录");
            b.SetAccountServer(url);
            b.TestImportChoice=()=>MessageBoxResult.No;
            SignIn(b,email);
            var copy=b.Book.Items.Single();
            var other=new AccountStore(new LocalStore(second),true);
            string bPath=other.PathFor(other.Load());
            Check(copy.Id==entry.Id && copy.Body==entry.Body && copy.Important && copy.Time=="13:00" && copy.Steps.Single().Done &&
                copy.Files==null && copy.RemoteFiles.Single().Name=="map.pdf" && copy.Photos.Single().Origin==null &&
                File.ReadAllBytes(Path.Combine(bPath,copy.Image)).SequenceEqual(photo) && b.AccountProfile.Nickname=="小栗",
                "second device recovers notes photos and profile without local paths or guest records");
            Await(a.SaveProfileAsync("小栗子","face"));
            a.Book.Items[0].Body="电脑的修改";
            copy.Body="另一台设备的修改";
            Await(a.SyncNowAsync()); Await(b.SyncNowAsync()); Await(a.SyncNowAsync());
            Check(a.Book.Items.Count==2 && b.Book.Items.Count==2 && b.AccountProfile.Nickname=="小栗子" &&
                a.Book.Items.Select(x=>x.Body).OrderBy(x=>x).SequenceEqual(new[]{"电脑的修改","另一台设备的修改"}.OrderBy(x=>x)),
                "sync simultaneous edits retain both versions");
            p=b; Enter("同步中继续输入"); var sync=b.SyncNowAsync(); Enter("未发送到服务器的下一条"); Await(sync);
            Await(b.SyncNowAsync()); Await(a.SyncNowAsync());
            Check(a.Book.Items.Count==4 && b.Book.Items.Count==4 && a.Book.Items.Last().Text=="未发送到服务器的下一条",
                "sync does not replace an edit during a request");
            inbox.UploadData(url+"/_test/offline",new byte[0]);
            Enter("离线添加");
            Pump(()=>!b.AccountBusy && b.AccountStatus.Contains("offline"));
            Close(b); b=Start(second);
            Check(b.Book.Items.Last().Text=="离线添加" && b.AccountProfile.Email==email,
                "offline sync failure keeps account notes through restart");
            inbox.UploadData(url+"/_test/online",new byte[0]);
            Enter("恢复联网后添加");
            Pump(()=>!b.AccountBusy && b.AccountStatus.StartsWith("已同步"));
            Await(a.SyncNowAsync());
            Check(a.Book.Items.Count==6 && a.Book.Items[4].Text=="离线添加" && a.Book.Items[5].Text=="恢复联网后添加",
                "automatic sync sends offline and new records in order");
            Await(a.LoadDevicesAsync());
            Check(a.AccountDevices.Length==2 && a.AccountDevices.Any(d=>!d.Current && d.Id==b.CurrentDeviceId),"two devices visible");
            Await(a.RemoveDeviceAsync(b.CurrentDeviceId));
            bool revoked=false;
            try { Await(b.SyncNowAsync()); } catch (AccountError error) { revoked=error.Status==401; }
            Check(revoked && b.AccountProfile==null && b.Book.Items.Single().Text=="另一台设备的本地记录",
                "device revocation restores previous guest notebook");
            b.TestImportChoice=()=>MessageBoxResult.No;
            SignIn(b,"other@example.test");
            Check(b.Book.Items.Count==0 && b.AccountProfile.Id!=a.AccountProfile.Id,"account isolation on same computer");
            Await(b.LogoutAsync()); Close(b);
            p=a;
            Await(a.LogoutAsync());
            Check(a.Book.Items.Single().Body==entry.Body && a.Book.Draft==guest.Draft && account.Load()==null,
                "logout preserves original records and draft");
            SignIn(a,email);
            Check(a.Book.Items.Count==6 && a.Book.Draft=="","account re-login without importing guest twice");
            Close(a);
        }
    }
}
