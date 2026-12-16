using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Blink
{
    internal sealed partial class Panel
    {
        private LocalStore guestStore;
        private AccountStore accounts;
        private AccountSession session;
        private AccountApi service;
        private AccountSync synchronizer;
        private bool testMode, accountClosed, revoked;
        private readonly DispatcherTimer cloudTimer=new DispatcherTimer();
        private long saveVersion;
        internal string AccountServer { get; private set; }="";
        internal UserProfile AccountProfile => session?.Account;
        internal string CurrentDeviceId => session?.DeviceId;
        internal string AccountStatus { get; private set; }="";
        internal bool AccountBusy { get; private set; }
        internal UserDevice[] AccountDevices { get; private set; }=Array.Empty<UserDevice>();
        internal Func<MessageBoxResult> TestImportChoice {get; set;}

        private void InitAccount(LocalStore guest,bool test)
        {
            testMode=test;
            guestStore=guest;
            accounts=new AccountStore(guest,test);
            cloudTimer.Tick+=async (sender,e)=>{
                cloudTimer.Stop();
                if (AccountBusy || EditingRecord) { ScheduleSync(2); return; }
                try { await SyncNowAsync(); }
                catch (Exception) { /* The status is already visible in Settings. Retry on the next tick. */ }
            };
            try {
                var saved=accounts.Load();
                AccountServer=saved?.Server ?? accounts.Server;
                if (saved!=null) {
                    var storage=new LocalStore(accounts.PathFor(saved));
                    bool reset=accounts.IsNew(saved);
                    var book=storage.Load();
                    var sync=new AccountSync(storage,reset || storage.Warning!="");
                    session=saved; store=storage; Book=book; synchronizer=sync;
                    AccountStatus="本机数据已载入，等待同步";
                    return;
                }
            }
            catch (Exception) { AccountStatus="登录信息或账号数据无法读取，已打开本地记录。请重新登录。"; }
            store=guest; Book=store.Load();
        }
        private void StopAccount()
        {
            accountClosed=true;
            cloudTimer.Stop();
            service?.Dispose();
        }
        private AccountApi Service => service ?? (service=new AccountApi(AccountServer,testMode));
        internal void SetAccountServer(string url)
        {
            if (session!=null || AccountBusy) throw new InvalidOperationException("请先退出当前账号。");
            string endpoint=AccountApi.Normalize(url,testMode);
            accounts.Server=endpoint;
            service?.Dispose(); service=null;
            AccountServer=endpoint;
            AccountStatus="";
        }

        private bool EditingRecord => detailWindow!=null || stepOwner!=null || (busy!=0 && settingsWindow==null);
        private void CanSwitch()
        {
            if (accountClosed || EditingRecord) throw new InvalidOperationException("请先结束当前编辑，再切换账号。");
            if (!Save()) throw new IOException("保存失败，未切换账号。");
        }
        private void SwitchNotebook(LocalStore next,Notebook contents,AccountSession login,AccountSync sync)
        {
            cloudTimer.Stop();
            store=next; Book=contents; session=login; synchronizer=sync;
            AccountDevices=Array.Empty<UserDevice>();
            revoked=false; dirty=false; dailyDate=default(DateTime);
            draftTimer.Stop(); undoTimer.Stop(); messageAction=null; Show("Banner",false);
            expanded.Clear();
            query.Clear(); query.IsUndoEnabled=false; query.IsUndoEnabled=true;
            if (calendarOpen) CalendarMode(false);
            LoadDraft();
            OpenShelf(Shelf.Inbox);
            if (!testMode && store.Warning=="") DailyBackup();
        }
        private MessageBoxResult ConfirmImport(UserProfile profile)
        {
            if (testMode) return TestImportChoice?.Invoke() ?? MessageBoxResult.No;
            string text="要把本机的 "+Book.Items.Count+" 条记录复制到 "+profile.Email+" 吗？\n\n"+
                "选择“是”会同步正文、子任务、图片、归档、回收站和文件名。正文中的链接和路径也会同步。原文件、草稿和本机设置不会上传。\n\n"+
                "选择“否”只打开账号里的记录。本地原件都会保留，退出账号即可查看。";
            return MessageBox.Show(settingsWindow ?? Window,text,"首次登录 · "+AccountServer,
                MessageBoxButton.YesNoCancel,MessageBoxImage.Question,MessageBoxResult.No);
        }
        private void ScheduleSync(int seconds)
        {
            if (session==null || accountClosed) return;
            cloudTimer.Stop();
            cloudTimer.Interval=TimeSpan.FromSeconds(seconds);
            cloudTimer.Start();
        }
        private void QueueSync()
        {
            saveVersion++;
            if (!cloudTimer.IsEnabled || cloudTimer.Interval.TotalSeconds>2) ScheduleSync(2);
        }
        private async Task AccountAction(Func<Task> work,bool signedIn=true)
        {
            if (accountClosed || AccountBusy) throw new InvalidOperationException("请等待当前操作完成。");
            if (signedIn!=(session!=null)) throw new InvalidOperationException(signedIn?"请先登录。":"请先退出当前账号。");
            AccountBusy=true;
            UpdateAccountStatus();
            try {
                if (revoked) { BackToLocal("登录已失效，请重新登录。"); return; }
                await work();
            }
            catch (AccountError e) when (e.Status==401 && session!=null) {
                revoked=true;
                AccountStatus="登录已失效，当前更改只保存在本机。";
                if (!EditingRecord && !accountClosed) BackToLocal("登录已失效，已切换到本地记录。");
                throw;
            }
            finally {
                AccountBusy=false;
                if (!accountClosed) UpdateAccountStatus();
            }
        }
        internal Task SendCodeAsync(string email) => AccountAction(()=>Service.SendCode(email.Trim()),false);

        internal Task LoginAsync(string email,string code) => AccountAction(async ()=>{
            CanSwitch();
            var login=await Service.Verify(email.Trim(),code.Trim(),Environment.MachineName);
            login.Server=AccountServer;
            accounts.Validate(login);
            try {
                CanSwitch();
                bool first=accounts.IsNew(login);
                var choice=first && Book.Items.Count!=0 ? ConfirmImport(login.Account) : MessageBoxResult.No;
                if (choice==MessageBoxResult.Cancel) return;
                var target=new LocalStore(accounts.PathFor(login));
                var previous=target.Load();
                var book=choice==MessageBoxResult.Yes ? AccountStore.Import(Book,guestStore,target) :
                    AccountStore.WithContent(Book,previous);
                var sync=new AccountSync(target,first || target.Warning!="");
                target.Save(book);
                accounts.Save(login);
                SwitchNotebook(target,book,login,sync);
            }
            finally {
                if (session!=login) {
                    try { await Service.Revoke(login.Token,login.DeviceId); }
                    catch (Exception) { /* No local session was installed. */ }
                }
            }
            await SyncCore();
        },false);

        private void ApplyProfile(UserProfile profile)
        {
            if (profile?.Id!=session.Account.Id) throw new InvalidDataException("账号信息不一致。");
            var old=session.Account;
            if (old.Email==profile.Email && old.Nickname==profile.Nickname && old.Avatar==profile.Avatar) return;
            session.Account=profile;
            accounts.Save(session);
        }
        internal Task SaveProfileAsync(string nickname,string avatar) => AccountAction(async ()=>{
            ApplyProfile(await Service.Profile(session.Token,nickname.Trim(),avatar));
        });
        internal Task LoadDevicesAsync() => AccountAction(async ()=>{
            AccountDevices=await Service.Devices(session.Token);
        });
        internal Task RemoveDeviceAsync(string id) => AccountAction(async ()=>{
            if (id==session.DeviceId) throw new InvalidOperationException("请使用退出登录。");
            await Service.Revoke(session.Token,id);
            AccountDevices=AccountDevices.Where(d=>d.Id!=id).ToArray();
        });
        private void BackToLocal(string status)
        {
            CanSwitch();
            var book=AccountStore.WithContent(Book,guestStore.Load());
            guestStore.Save(book);
            accounts.Clear();
            SwitchNotebook(guestStore,book,null,null);
            AccountStatus=status;
            if (!testMode && settingsWindow==null) Notice(status);
        }
        internal Task LogoutAsync() => AccountAction(async ()=>{
            CanSwitch();
            string status="已退出，当前显示本地记录。";
            try { await Service.Revoke(session.Token,session.DeviceId); }
            catch (AccountError e) {
                if (e.Status!=401) status="已在本机退出。未能注销远端会话，可从其他设备移除。";
            }
            BackToLocal(status);
        });

        internal Task SyncNowAsync() => AccountAction(SyncCore);
        private async Task SyncCore()
        {
            cloudTimer.Stop();
            bool retry=false;
            try {
                if (EditingRecord || !Save()) { retry=true; AccountStatus="正在编辑，稍后同步"; return; }
                AccountStatus="正在同步…"; UpdateAccountStatus();
                long version=saveVersion;
                var copy=Book.Items.Select(item=>item.CopyForDetails()).ToArray();
                var api=Service;
                var result=await Task.Run(()=>synchronizer.Run(api,session,copy));
                if (accountClosed) return;
                ApplyProfile(result.Next.Account);
                retry=version!=saveVersion || dirty || EditingRecord;
                if (!retry && result.Replacements!=null) {
                    var snapshot=Book.CopySettings();
                    snapshot.Items=result.Replacements;
                    store.Save(snapshot);
                    Book.Items=result.Replacements;
                    undoTimer.Stop(); messageAction=null; Show("Banner",false);
                    RefreshList(false);
                }
                synchronizer.Commit(result,retry);
                if (!retry) DailyBackup();
                AccountStatus=retry ? "本机有新更改，稍后同步" : "已同步  "+DateTime.Now.ToString("HH:mm");
                if (result.Conflicts>0) {
                    AccountStatus+="  ·  检测到并发修改，已保留冲突内容";
                    if (settingsWindow==null && !retry) Notice(AccountStatus);
                }
            }
            catch (Exception e) {
                AccountStatus="本机记录已保留 · "+e.Message;
                throw;
            }
            finally { ScheduleSync(retry ? 2 : 30); }
        }
    }
}
