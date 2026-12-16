using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Blink
{
    internal sealed partial class Panel
    {
        // Keep unsaved edits across settings tabs and theme changes, only for this dialog.
        private sealed class AccountInputs
        {
            internal string Id, Server, Address, Email="", Code="", SentTo, Error;
            internal string Nickname, Avatar, SavedNickname, SavedAvatar;
            internal bool ShowServer, ShowDevices;
        }

        private AccountInputs accountInputs;
        private Action refreshAccountPage;
        private bool accountRequestPending;
        private bool AccountWaiting => accountRequestPending || AccountBusy;

        private void UpdateAccountStatus()
        {
            if (settingsWindow==null || settingsPage!=4) return;
            if (accountInputs==null || accountInputs.Id!=AccountProfile?.Id || accountInputs.Server!=AccountServer) RefreshSettings();
            else refreshAccountPage?.Invoke();
        }

        private async Task RunAccountAction(Func<Task> action, string success=null)
        {
            if (AccountWaiting) return;
            var form=accountInputs;
            var window=settingsWindow;
            accountRequestPending=true;
            form.Error=null;
            Status("");
            UpdateAccountStatus();
            try {
                await action();
            }
            catch (Exception ex) {
                success=null;
                if (window==settingsWindow && form==accountInputs && form.Id==AccountProfile?.Id)
                    form.Error=ex.Message;
                else if (window==settingsWindow) Status(ex.Message,true);
            }
            finally {
                accountRequestPending=false;
                UpdateAccountStatus();
                if (success!=null && window==settingsWindow && settingsPage==4) Status(success);
            }
        }

        private ImageSource AccountPicture(string selection)
        {
            if (selection=="acorn") return (ImageSource)root.Resources["Acorn"];
            return selection=="flight" ? Mascot.Flight : Mascot.Face;
        }

        private TextBlock AccountLabel(string text, double size=14)
            => new TextBlock { Text=text, FontSize=size, Foreground=Quiet, TextWrapping=TextWrapping.Wrap,
                VerticalAlignment=VerticalAlignment.Center };

        private TextBox AccountField(StackPanel parent,string tag,string label,string hint,string value,Button action=null)
        {
            var row=new DockPanel();
            KeyboardNavigation.SetTabNavigation(row,KeyboardNavigationMode.Local);
            var frame=new Border { Child=row, Background=Surface, BorderBrush=Line, BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(10), Padding=new Thickness(12,0,10,0), MinHeight=44,
                Margin=new Thickness(0,0,0,10) };
            var name=AccountLabel(label);
            name.Width=56;
            row.Children.Add(name);
            if (action!=null) {
                action.Margin=new Thickness(8,0,0,0);
                action.FontSize=14;
                DockPanel.SetDock(action,Dock.Right);
                row.Children.Add(action);
            }
            var field=new Grid();
            var editor=new TextBox { Tag=tag, Text=value ?? "", TabIndex=0, FontSize=15, VerticalAlignment=VerticalAlignment.Center };
            AutomationProperties.SetName(editor,label);
            BindTextMenu(editor);
            var placeholder=AccountLabel(hint);
            placeholder.TextWrapping=TextWrapping.NoWrap;
            placeholder.TextTrimming=TextTrimming.CharacterEllipsis;
            placeholder.IsHitTestVisible=false;
            void ShowHint() => placeholder.Visibility=editor.Text.Length==0 ? Visibility.Visible : Visibility.Collapsed;
            ShowHint();
            editor.TextChanged+=(s,e)=>ShowHint();
            editor.GotKeyboardFocus+=(s,e)=>frame.BorderBrush=Accent;
            editor.LostKeyboardFocus+=(s,e)=>frame.BorderBrush=Line;
            field.Children.Add(editor);
            field.Children.Add(placeholder);
            row.Children.Add(field);
            frame.MouseLeftButtonDown+=(s,e)=>editor.Focus();
            parent.Children.Add(frame);
            return editor;
        }

        private static void AccountEnter(TextBox field,Button target)
        {
            field.KeyDown+=(s,e)=>{
                if (e.Key!=Key.Enter || Keyboard.Modifiers!=ModifierKeys.None) return;
                e.Handled=true;
                if (!e.IsRepeat && target.IsEnabled) target.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,target));
            };
        }

        private void AccountSettings()
        {
            var profile=AccountProfile;
            if (accountInputs==null || accountInputs.Id!=profile?.Id || accountInputs.Server!=AccountServer) {
                accountInputs=new AccountInputs {
                    Id=profile?.Id, Server=AccountServer, Address=AccountServer, ShowServer=string.IsNullOrEmpty(AccountServer),
                    Email=profile==null && accountInputs?.Id==null ? accountInputs?.Email ?? "" : "",
                    SavedNickname=profile?.Nickname, Nickname=profile?.Nickname,
                    SavedAvatar=profile?.Avatar, Avatar=profile?.Avatar
                };
            }
            var form=accountInputs;
            var hero=new DockPanel { Margin=new Thickness(0,9,0,18) };
            var portrait=new Image { Width=52, Height=52, Source=AccountPicture(form.Avatar ?? "flight"),
                Margin=new Thickness(0,0,14,0) };
            hero.Children.Add(portrait);
            var caption=new StackPanel { VerticalAlignment=VerticalAlignment.Center };
            var title=AccountLabel("账号与同步",18);
            title.Foreground=Light;
            title.FontWeight=FontWeights.SemiBold;
            var status=AccountLabel("");
            status.Tag="AccountStatus";
            status.Margin=new Thickness(0,4,0,0);
            caption.Children.Add(title);
            caption.Children.Add(status);
            hero.Children.Add(caption);
            settingsBody.Children.Add(hero);
            var refresh=profile==null ? LoginFields(form) : ProfileFields(form,hero,portrait);
            refreshAccountPage=()=>{
                string message=AccountStatus;
                if (string.IsNullOrEmpty(message) && profile==null)
                    message=form.Server=="" ? "本地模式 · 无需登录，记录保存在这台电脑。" :
                        "登录后同步至 "+form.Server+"，服务端可读取记录。";
                status.Text=form.Error ?? message;
                status.Foreground=form.Error==null ? Quiet : WarningInk;
                if (form.Error!=null) status.BringIntoView();
                refresh();
            };
            refreshAccountPage();
        }

        private Action LoginFields(AccountInputs form)
        {
            bool configured=!string.IsNullOrEmpty(form.Server);
            var custom=ActionButton("自定义服务",null);
            custom.HorizontalAlignment=HorizontalAlignment.Left;
            var customTitle=new StackPanel { Orientation=Orientation.Horizontal };
            customTitle.Children.Add(AccountLabel("自定义服务",15));
            var chevron=MenuGlyph("M5,2 L11,8 L5,14",MenuInk);
            chevron.Margin=new Thickness(5,0,0,0);
            chevron.RenderTransformOrigin=new Point(.5,.5);
            customTitle.Children.Add(chevron);
            custom.Content=customTitle;
            var choices=new StackPanel();
            var help=AccountLabel("请填写可信的闪记服务地址。服务端可读取同步的记录和图片。");
            help.Margin=new Thickness(0,0,0,10);
            choices.Children.Add(help);
            var save=ActionButton("保存地址",null);
            var address=AccountField(choices,"AccountServer","地址","https://",form.Address,save);
            AccountEnter(address,save);
            var loginForm=new StackPanel();
            var send=ActionButton("发送验证码",null);
            var email=AccountField(loginForm,"AccountEmail","邮箱","输入邮箱地址",form.Email,send);
            var code=AccountField(loginForm,"AccountCode","验证码","输入 6 位验证码",form.Code);
            var login=ActionButton("登录并同步",null);
            login.Background=Highlight;
            login.Foreground=(Brush)root.Resources["OnAccent"];
            login.FontWeight=FontWeights.SemiBold;
            login.Margin=new Thickness(0,4,0,10);
            login.MinHeight=41;
            loginForm.Children.Add(login);
            AccountEnter(email,send);
            AccountEnter(code,login);
            if (configured) settingsBody.Children.Add(loginForm);
            settingsBody.Children.Add(custom);
            settingsBody.Children.Add(choices);
            if (!configured) settingsBody.Children.Add(loginForm);

            void Refresh()
            {
                bool changed=address.Text.Trim()!=(form.Server ?? "");
                bool ready=configured && !changed && !AccountWaiting;
                bool sent=string.Equals(form.SentTo,email.Text.Trim(),StringComparison.OrdinalIgnoreCase);
                chevron.RenderTransform=new RotateTransform(form.ShowServer ? 90 : 0);
                custom.IsEnabled=!accountRequestPending;
                choices.Visibility=form.ShowServer ? Visibility.Visible : Visibility.Collapsed;
                save.IsEnabled=changed && !AccountWaiting;
                address.IsReadOnly=accountRequestPending;
                email.IsReadOnly=code.IsReadOnly=accountRequestPending;
                if (form.Code!=code.Text) code.Text=form.Code;
                send.Content=sent ? "重新发送" : "发送验证码";
                send.IsEnabled=ready && !string.IsNullOrWhiteSpace(form.Email);
                login.IsEnabled=ready && !string.IsNullOrWhiteSpace(form.Email) && form.Code.Trim().Length==6;
            }
            custom.Click+=(s,e)=>{
                form.ShowServer=!form.ShowServer;
                if (!form.ShowServer && configured) address.Text=form.Server;
                Refresh();
                if (form.ShowServer) address.Focus();
            };
            address.TextChanged+=(s,e)=>{ form.Address=address.Text; Refresh(); };
            email.TextChanged+=(s,e)=>{ form.Email=email.Text; Refresh(); };
            code.TextChanged+=(s,e)=>{ form.Code=code.Text; Refresh(); };
            save.Click+=async (s,e)=>await RunAccountAction(()=>{
                SetAccountServer(form.Address.Trim());
                if (form.Server==AccountServer) address.Text=form.Server;
                return Task.CompletedTask;
            },"已保存服务地址");
            send.Click+=async (s,e)=>await RunAccountAction(async ()=>{
                var target=form.Email.Trim();
                await SendCodeAsync(target);
                form.SentTo=target;
                form.Code="";
                if (code.IsLoaded) { code.Clear(); code.Focus(); }
            },"验证码已发送，10 分钟内有效");
            login.Click+=async (s,e)=>await RunAccountAction(()=>LoginAsync(form.Email.Trim(),form.Code.Trim()));
            return Refresh;
        }

        private void AccountIdentity(string name,string value)
        {
            var copy=ActionButton("复制"+(name=="ID" ? " ID" : name),()=>{
                try { Clipboard.SetText(value); Status(name+"已复制"); }
                catch (Exception) { Status("剪贴板正忙，请重试。",true); }
            });
            copy.MinHeight=32;
            copy.Content=MenuGlyph("M5,6 H14 V15 H5 Z M2,10 H1.5 V1.5 H10 V3",MenuInk);
            var row=new DockPanel { Margin=new Thickness(13,0,0,0) };
            var label=AccountLabel(name);
            label.Width=56;
            row.Children.Add(label);
            DockPanel.SetDock(copy,Dock.Right);
            row.Children.Add(copy);
            var text=AccountLabel(value,15);
            text.Foreground=Light;
            row.Children.Add(text);
            settingsBody.Children.Add(row);
        }

        private Action ProfileFields(AccountInputs form,DockPanel hero,Image portrait)
        {
            var sync=ActionButton("立即同步",null);
            sync.Margin=new Thickness(10,0,0,0);
            sync.VerticalAlignment=VerticalAlignment.Center;
            DockPanel.SetDock(sync,Dock.Right);
            hero.Children.Insert(1,sync);
            sync.Click+=async (s,e)=>await RunAccountAction(SyncNowAsync);
            AccountIdentity("邮箱",AccountProfile.Email);
            AccountIdentity("ID",form.Id);
            settingsBody.Children.Add(new Border { Background=Line, Height=1, Margin=new Thickness(0,14,0,16) });

            var nickname=AccountField(settingsBody,"AccountNickname","昵称","输入昵称",form.Nickname);
            var row=new DockPanel { Margin=new Thickness(13,0,0,0) };
            var save=ActionButton("保存资料",null);
            save.VerticalAlignment=VerticalAlignment.Center;
            DockPanel.SetDock(save,Dock.Right);
            row.Children.Add(save);
            var label=AccountLabel("头像");
            label.Width=56;
            row.Children.Add(label);
            var avatars=new StackPanel { Orientation=Orientation.Horizontal };
            row.Children.Add(avatars);
            settingsBody.Children.Add(row);
            foreach (var key in new[]{"face","flight","acorn"}) {
                var choice=ActionButton(key=="face" ? "眨眨" : key=="flight" ? "滑翔" : "橡果",()=>{
                    form.Avatar=key;
                    ShowEdits();
                });
                choice.Tag="Avatar-"+key;
                choice.Content=new Image { Source=AccountPicture(key), Width=30, Height=30 };
                choice.Width=choice.Height=42;
                avatars.Children.Add(new Border { Child=choice, Margin=new Thickness(0,0,7,0),
                    CornerRadius=new CornerRadius(22), BorderThickness=new Thickness(1.5) });
            }
            void ShowEdits()
            {
                portrait.Source=AccountPicture(form.Avatar);
                foreach (Border frame in avatars.Children) {
                    var choice=(Button)frame.Child;
                    bool active=Equals(choice.Tag,"Avatar-"+form.Avatar);
                    frame.BorderBrush=active ? Accent : Brushes.Transparent;
                    frame.Background=active ? Surface : Brushes.Transparent;
                    AutomationProperties.SetItemStatus(choice,active ? "已选中" : "");
                }
                save.IsEnabled=!AccountWaiting && !string.IsNullOrWhiteSpace(nickname.Text)
                    && (nickname.Text.Trim()!=form.SavedNickname || form.Avatar!=form.SavedAvatar);
            }
            nickname.TextChanged+=(s,e)=>{ form.Nickname=nickname.Text; ShowEdits(); };
            AccountEnter(nickname,save);
            save.Click+=async (s,e)=>await RunAccountAction(async ()=>{
                await SaveProfileAsync(form.Nickname.Trim(),form.Avatar);
                form.Nickname=AccountProfile?.Nickname;
                form.Avatar=AccountProfile?.Avatar;
            },"资料已保存");

            var actions=new DockPanel { Margin=new Thickness(0,12,0,0) };
            var logout=ActionButton("退出登录",null);
            logout.Foreground=Quiet;
            DockPanel.SetDock(logout,Dock.Right);
            actions.Children.Add(logout);
            logout.Click+=async (s,e)=>{
                if (MessageBox.Show(settingsWindow,"退出后会切回原来的本地记录。此账号的记录会保留在这台电脑上，重新登录后可查看。",
                    "退出登录",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
                    await RunAccountAction(LogoutAsync);
            };
            var manage=ActionButton("管理设备",null);
            manage.HorizontalAlignment=HorizontalAlignment.Left;
            actions.Children.Add(manage);
            settingsBody.Children.Add(actions);
            var devices=new StackPanel();
            settingsBody.Children.Add(devices);
            manage.Click+=async (s,e)=>{
                if (form.ShowDevices) { form.ShowDevices=false; UpdateAccountStatus(); return; }
                await RunAccountAction(async ()=>{ await LoadDevicesAsync(); form.ShowDevices=true; });
                if (form.ShowDevices && devices.IsLoaded) devices.BringIntoView();
            };

            return ()=>{
                var profile=AccountProfile;
                if (form.Nickname==form.SavedNickname) form.Nickname=profile.Nickname;
                if (form.Avatar==form.SavedAvatar) form.Avatar=profile.Avatar;
                form.SavedNickname=profile.Nickname;
                form.SavedAvatar=profile.Avatar;
                if (nickname.Text!=form.Nickname) nickname.Text=form.Nickname;
                nickname.IsReadOnly=accountRequestPending;
                avatars.IsEnabled=!accountRequestPending;
                sync.IsEnabled=manage.IsEnabled=logout.IsEnabled=!AccountWaiting;
                manage.Content=form.ShowDevices ? "收起设备" : "管理设备";
                ShowEdits();
                devices.IsEnabled=!AccountWaiting;
                devices.Children.Clear();
                if (form.ShowDevices) ShowAccountDevices(devices);
            };
        }

        private void ShowAccountDevices(StackPanel list)
        {
            var devices=AccountDevices;
            if (devices.Length==0) list.Children.Add(AccountLabel("暂无已登录设备"));
            foreach (var device in devices) {
                var row=new DockPanel { Margin=new Thickness(0,10,0,6) };
                if (device.Current || device.Id==CurrentDeviceId) {
                    var current=AccountLabel("当前设备");
                    DockPanel.SetDock(current,Dock.Right);
                    row.Children.Add(current);
                } else {
                    var remove=ActionButton("撤销登录",null);
                    remove.Tag="Revoke-"+device.Id;
                    DockPanel.SetDock(remove,Dock.Right);
                    row.Children.Add(remove);
                    remove.Click+=async (s,e)=>{
                        if (MessageBox.Show(settingsWindow,"撤销「"+device.Name+"」的登录？这台设备需重新验证邮箱才能同步。",
                            "撤销登录",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
                            await RunAccountAction(()=>RemoveDeviceAsync(device.Id),"已撤销登录");
                    };
                }
                var words=new StackPanel { Margin=new Thickness(0,0,14,0) };
                var name=AccountLabel(device.Name,15);
                name.Foreground=Light;
                words.Children.Add(name);
                if (DateTimeOffset.TryParse(device.LastSeen,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out var seen))
                    words.Children.Add(AccountLabel("最近在线  "+seen.ToLocalTime().ToString("yyyy/M/d HH:mm"),13));
                row.Children.Add(words);
                list.Children.Add(new Border { Background=Line, Height=1 });
                list.Children.Add(row);
            }
        }
    }
}
