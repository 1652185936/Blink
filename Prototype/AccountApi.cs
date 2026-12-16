using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace Blink
{
    [DataContract]
    internal sealed class UserProfile
    {
        [DataMember(Name="id",IsRequired=true)] public string Id {get; set;}
        [DataMember(Name="email",IsRequired=true)] public string Email {get; set;}
        [DataMember(Name="nickname",IsRequired=true)] public string Nickname {get; set;}
        [DataMember(Name="avatar",IsRequired=true)] public string Avatar {get; set;}
    }

    [DataContract]
    internal sealed class UserDevice
    {
        [DataMember(Name="id")] public string Id {get; set;}
        [DataMember(Name="name")] public string Name {get; set;}
        [DataMember(Name="current")] public bool Current {get; set;}
        [DataMember(Name="lastSeen")] public string LastSeen {get; set;}
    }

    [DataContract]
    internal sealed class AccountSession
    {
        [DataMember(Name="token",IsRequired=true)] public string Token {get; set;}
        [DataMember(Name="deviceId",IsRequired=true)] public string DeviceId {get; set;}
        [DataMember(Name="account",IsRequired=true)] public UserProfile Account;
        [DataMember(Name="server",EmitDefaultValue=false)] public string Server;
    }

    [DataContract]
    internal sealed class CloudSnapshot
    {
        [DataMember(Name="revision",IsRequired=true)] public long Revision;
        [DataMember(Name="items",EmitDefaultValue=false)] public SyncNote[] Items;
        [DataMember(Name="account",EmitDefaultValue=false)] public UserProfile Account {get; set;}
    }

    internal static class CloudJson
    {
        private static DataContractJsonSerializer Serializer<T>() =>
            new DataContractJsonSerializer(typeof(T), new DataContractJsonSerializerSettings { MaxItemsInObjectGraph=int.MaxValue });
        internal static byte[] Bytes<T>(T data)
        {
            using (var stream=new MemoryStream()) {
                Serializer<T>().WriteObject(stream,data);
                return stream.ToArray();
            }
        }
        internal static T Read<T>(byte[] data)
        {
            using (var stream=new MemoryStream(data)) return (T)Serializer<T>().ReadObject(stream);
        }
        internal static string Hash(byte[] data)
        {
            using (var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(data)).Replace("-","").ToLowerInvariant();
        }
        internal static void Save(string path, byte[] bytes)
        {
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                using (var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write)) {
                    f.Write(bytes,0,bytes.Length);
                    f.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp,path,null);
                else File.Move(temp,path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    internal sealed class AccountError : Exception
    {
        internal readonly int Status;
        internal AccountError(int status,string message) : base(message) { Status=status; }
    }

    internal sealed class AccountApi : IDisposable
    {
        [DataContract] private sealed class Login
        {
            [DataMember(Name="email")] public string Email;
            [DataMember(Name="code",EmitDefaultValue=false)] public string Code;
            [DataMember(Name="device",EmitDefaultValue=false)] public string Device;
        }
        [DataContract] private sealed class ProfileChange
        {
            [DataMember(Name="nickname")] public string Nickname;
            [DataMember(Name="avatar")] public string Avatar;
        }
        [DataContract] private sealed class Reply
        {
            [DataMember(Name="error")] public string Error {get; set;}
            [DataMember(Name="ok")] public bool Ok {get; set;}
            [DataMember(Name="devices")] public UserDevice[] Devices {get; set;}
        }

        private readonly HttpClient client;
        internal static string Normalize(string address,bool test)
        {
            if (string.IsNullOrWhiteSpace(address)) return "";
            if (!Uri.TryCreate(address.Trim(),UriKind.Absolute,out var uri) ||
                (uri.Scheme!=Uri.UriSchemeHttps && !(test && uri.Scheme=="http" && uri.Host=="127.0.0.1")) ||
                uri.UserInfo!="" || uri.Query!="" || uri.Fragment!="" || uri.Host=="")
                throw new InvalidOperationException("请填写 HTTPS 服务地址，不含账号、密码或查询参数。");
            return uri.AbsoluteUri.TrimEnd('/');
        }
        internal AccountApi(string endpoint,bool test)
        {
            string url=Normalize(endpoint,test);
            if (url=="") throw new InvalidOperationException("请先配置同步服务地址。");
            var uri=new Uri(url+"/v1/");
            // Roslyn's standalone .NET Framework executable otherwise inherits legacy TLS defaults.
            System.Net.ServicePointManager.SecurityProtocol=System.Net.SecurityProtocolType.SystemDefault;
            client=new HttpClient(new HttpClientHandler { AllowAutoRedirect=false, UseCookies=false, UseProxy=!uri.IsLoopback })
                { BaseAddress=uri, Timeout=TimeSpan.FromSeconds(45) };
        }
        public void Dispose() => client.Dispose();

        private async Task<byte[]> Call(string method,string path,string token=null,byte[] data=null,bool image=false)
        {
            using (var request=new HttpRequestMessage(new HttpMethod(method),path)) {
                if (token!=null) request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
                if (data!=null) {
                    request.Content=new ByteArrayContent(data);
                    request.Content.Headers.ContentType=new MediaTypeHeaderValue(image?"image/png":"application/json");
                }
                try {
                    using (var response=await client.SendAsync(request).ConfigureAwait(false)) {
                        byte[] bytes=await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                        if (response.IsSuccessStatusCode) return bytes;
                        string error=null;
                        try { error=CloudJson.Read<Reply>(bytes)?.Error; } catch (SerializationException) {}
                        throw new AccountError((int)response.StatusCode,string.IsNullOrWhiteSpace(error)
                            ? "同步服务返回错误（"+(int)response.StatusCode+"）。" : error);
                    }
                }
                catch (TaskCanceledException) { throw new AccountError(0,"连接超时，请稍后重试。"); }
                catch (HttpRequestException) { throw new AccountError(0,"无法连接同步服务，请检查网络和服务地址。"); }
            }
        }
        private async Task<T> Json<T>(string method,string path,string token=null,byte[] body=null) where T:class
        {
            var reply=await Call(method,path,token,body).ConfigureAwait(false);
            try { return CloudJson.Read<T>(reply) ?? throw new SerializationException(); }
            catch (SerializationException) { throw new AccountError(-1,"服务响应格式不正确，请检查服务地址与版本。"); }
        }
        private async Task Confirm(string method,string path,string token=null,byte[] body=null)
        {
            if (!(await Json<Reply>(method,path,token,body).ConfigureAwait(false)).Ok)
                throw new AccountError(-1,"服务没有确认操作，请稍后重试。");
        }
        internal Task SendCode(string email) => Confirm("POST","auth/code",null,CloudJson.Bytes(new Login { Email=email }));
        internal Task<AccountSession> Verify(string email,string code,string device) =>
            Json<AccountSession>("POST","auth/verify",null,CloudJson.Bytes(new Login { Email=email,Code=code,Device=device }));
        internal Task<UserProfile> Profile(string token,string nickname,string avatar) =>
            Json<UserProfile>("PATCH","me",token,CloudJson.Bytes(new ProfileChange { Nickname=nickname,Avatar=avatar }));
        internal async Task<UserDevice[]> Devices(string token) =>
            (await Json<Reply>("GET","devices",token).ConfigureAwait(false)).Devices ?? Array.Empty<UserDevice>();
        internal Task Revoke(string token,string id)
        {
            if (!Guid.TryParseExact(id,"N",out _)) throw new InvalidDataException("设备编号无效。");
            return Confirm("DELETE","devices/"+id,token);
        }
        internal Task<CloudSnapshot> Read(string token,long since) =>
            Json<CloudSnapshot>("GET","sync?since="+since.ToString(System.Globalization.CultureInfo.InvariantCulture),token);
        internal Task<CloudSnapshot> Write(string token,CloudSnapshot snapshot) =>
            Json<CloudSnapshot>("PUT","sync",token,CloudJson.Bytes(snapshot));
        internal Task<byte[]> Download(string token,string hash) => Call("GET","images/"+hash,token);
        internal Task Upload(string token,string hash,byte[] bytes) => Call("PUT","images/"+hash,token,bytes,true);
    }
}
