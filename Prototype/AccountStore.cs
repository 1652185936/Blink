using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Blink
{
    // The original notebook stays independent. Exports and backups never include credentials.
    internal sealed class AccountStore
    {
        private readonly string folder;
        private readonly bool testing;
        private string LoginFile => Path.Combine(folder,"login.dat");
        private string ServerFile => Path.Combine(folder,"server.txt");
        private static readonly byte[] Purpose=Encoding.UTF8.GetBytes("Blink.desktop.session.v1");
        internal AccountStore(LocalStore guest,bool test)
        {
            folder=Path.Combine(Path.GetDirectoryName(guest.BackupDirectory),"Accounts");
            testing=test;
        }
        internal string Server
        {
            get {
                string url=File.Exists(ServerFile) ? File.ReadAllText(ServerFile) :
                    (testing ? null : Environment.GetEnvironmentVariable("BLINK_API_URL"));
                return AccountApi.Normalize(url,testing);
            }
            set {
                Directory.CreateDirectory(folder);
                CloudJson.Save(ServerFile,Encoding.UTF8.GetBytes(AccountApi.Normalize(value,testing)));
            }
        }
        internal AccountSession Load()
        {
            if (!File.Exists(LoginFile)) return null;
            var bytes=ProtectedData.Unprotect(File.ReadAllBytes(LoginFile),Purpose,DataProtectionScope.CurrentUser);
            var session=CloudJson.Read<AccountSession>(bytes);
            Validate(session);
            return session;
        }
        internal void Validate(AccountSession session)
        {
            if (!Guid.TryParseExact(session?.Account?.Id,"N",out _) || !Guid.TryParseExact(session?.DeviceId,"N",out _) ||
                string.IsNullOrWhiteSpace(session.Token) || string.IsNullOrWhiteSpace(session.Account.Email) ||
                string.IsNullOrEmpty(session.Server) || session.Server!=AccountApi.Normalize(session.Server,testing))
                throw new InvalidDataException("账号信息异常，请重新登录。");
        }
        internal void Save(AccountSession session)
        {
            Validate(session);
            Directory.CreateDirectory(folder);
            CloudJson.Save(LoginFile,ProtectedData.Protect(CloudJson.Bytes(session),Purpose,DataProtectionScope.CurrentUser));
        }
        internal void Clear() { if (File.Exists(LoginFile)) File.Delete(LoginFile); }
        internal string PathFor(AccountSession session) => Path.Combine(folder,
            CloudJson.Hash(Encoding.UTF8.GetBytes(session.Server+"\n"+session.Account.Id)));
        internal static string LocalDevice(string directory)
        {
            string path=Path.Combine(directory,"device.txt");
            string key=File.Exists(path) ? File.ReadAllText(path) : null;
            if (Guid.TryParseExact(key,"N",out _)) return key;
            key=Guid.NewGuid().ToString("N");
            CloudJson.Save(path,Encoding.UTF8.GetBytes(key));
            return key;
        }
        internal bool IsNew(AccountSession session)
        {
            string directory=PathFor(session);
            return !File.Exists(Path.Combine(directory,"notebook.json")) &&
                   !File.Exists(Path.Combine(directory,"notebook.bak"));
        }
        internal static Notebook WithContent(Notebook settings, Notebook content)
        {
            var result=settings.CopySettings();
            result.Items=content.Items;
            result.Draft=content.Draft;
            result.DraftDay=content.DraftDay;
            result.DraftFiles=content.DraftFiles;
            result.DraftPhotos=content.DraftPhotos;
            return result;
        }
        internal static Notebook Import(Notebook current,LocalStore source,LocalStore target)
        {
            var result=WithContent(current,new Notebook());
            result.Items=current.Items.Select(e=>e.CopyForDetails()).ToList();
            foreach (string name in result.Items.SelectMany(e=>e.Photos).Select(p=>p.Name).Distinct()) {
                string from=source.ImagePath(name), to=target.ImagePath(name);
                if (File.Exists(to) && CloudJson.Hash(File.ReadAllBytes(to))==CloudJson.Hash(File.ReadAllBytes(from))) continue;
                // A failed import may have left a partial file. Only replace it in a new, unsaved account.
                CloudJson.Save(to,File.ReadAllBytes(from));
            }
            return result;
        }
    }
}
