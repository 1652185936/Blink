using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Blink
{
    // All network requests and photo hashing run outside the WPF thread, on immutable row copies.
    internal sealed class AccountSync
    {
        private readonly LocalStore storage;
        private readonly string statePath,device;
        private CloudSnapshot baseline;
        internal bool HasSnapshot => File.Exists(statePath);
        private readonly Dictionary<string,string> byHash=new Dictionary<string,string>();
        private readonly Dictionary<string,Tuple<long,long,string>> byName=new Dictionary<string,Tuple<long,long,string>>();
        internal sealed class Result
        {
            internal SyncNote[] Sent;
            internal CloudSnapshot Next;
            internal List<Entry> Replacements;
            internal int Conflicts;
        }
        internal AccountSync(LocalStore store,bool reset)
        {
            storage=store;
            var directory=Path.GetDirectoryName(store.BackupDirectory);
            statePath=Path.Combine(directory,"sync-state.json");
            device=AccountStore.LocalDevice(directory);
            if (reset && File.Exists(statePath)) File.Delete(statePath);
        }
        private CloudSnapshot Load()
        {
            if (!File.Exists(statePath)) return new CloudSnapshot { Revision=-1, Items=Array.Empty<SyncNote>() };
            var state=CloudJson.Read<CloudSnapshot>(File.ReadAllBytes(statePath));
            if (state?.Items==null) throw new InvalidDataException("同步记录损坏，请保留本机数据。");
            return state;
        }
        private string ImageHash(string name)
        {
            var info=new FileInfo(storage.ImagePath(name));
            if (!info.Exists) throw new IOException("本机图片缺失，请从备份恢复后再同步。");
            if (!byName.TryGetValue(name,out var data) || info.Length!=data.Item1 || info.LastWriteTimeUtc.Ticks!=data.Item2)
                byName[name]=data=Tuple.Create(info.Length,info.LastWriteTimeUtc.Ticks,CloudJson.Hash(File.ReadAllBytes(info.FullName)));
            byHash[data.Item3]=name;
            return data.Item3;
        }
        private static void CheckOwner(CloudSnapshot snapshot,AccountSession user)
        {
            if (snapshot?.Account?.Id!=user.Account.Id || snapshot.Revision<0)
                throw new InvalidDataException("同步服务返回的账号或版本不一致，已保留本机记录。");
        }
        internal async Task<Result> Run(AccountApi api,AccountSession user,Entry[] copy)
        {
            var original=baseline ?? (baseline=Load());
            var local=SyncModel.Encode(copy,device,ImageHash);
            for (int attempt=0;;attempt++) {
                var cloud=await api.Read(user.Token,original.Revision).ConfigureAwait(false);
                CheckOwner(cloud,user);
                if (cloud.Items==null && cloud.Revision!=original.Revision)
                    throw new InvalidDataException("服务未返回记录，请稍后重试。");
                var remote=cloud.Items ?? original.Items;
                // A restored server with an older revision cannot be trusted as a deletion delta.
                var ancestor=cloud.Revision<original.Revision ? Array.Empty<SyncNote>() : original.Items;
                var merged=SyncModel.Merge(ancestor,local,remote,out int conflicts);
                var remotePhotos=new HashSet<string>(remote.SelectMany(n=>n.Photos));
                try {
                    foreach (string hash in merged.SelectMany(n=>n.Photos).Distinct()) {
                        if (!byHash.TryGetValue(hash,out string name) || !File.Exists(storage.ImagePath(name)) ||
                            ImageHash(name)!=hash) {
                            var photo=await api.Download(user.Token,hash).ConfigureAwait(false);
                            if (CloudJson.Hash(photo)!=hash || photo.Length<8 || photo[0]!=137 || photo[1]!=80 || photo[2]!=78 || photo[3]!=71)
                                throw new InvalidDataException("图片校验失败，已保留本机记录。");
                            byHash[hash]=name=storage.AddImage(photo);
                        }
                        if (!remotePhotos.Contains(hash))
                            await api.Upload(user.Token,hash,File.ReadAllBytes(storage.ImagePath(name))).ConfigureAwait(false);
                    }
                    var entries=SyncModel.Equal(merged,local) ? null :
                        SyncModel.Decode(merged,copy,device,h=>byHash[h],ImageHash);
                    if (!SyncModel.Equal(merged,remote)) {
                        cloud=await api.Write(user.Token,new CloudSnapshot { Revision=cloud.Revision, Items=merged }).ConfigureAwait(false);
                        CheckOwner(cloud,user);
                    }
                    cloud.Items=merged;
                    return new Result { Next=cloud, Sent=local, Replacements=entries, Conflicts=conflicts };
                }
                catch (AccountError error) when (error.Status==409 && attempt<2) {
                    // Someone else published first. Read that head, then merge again.
                }
            }
        }

        // Commit after the notebook is durable. An in-flight edit must never be replaced with
        // the old UI snapshot. Reconcile the new local edits against the sent rows on the next pass.
        internal void Commit(Result result,bool deferred)
        {
            // Replay a conflicted publication from the previous ancestor: the deterministic
            // copy ID allows Merge to reattach this machine's original file paths on retry.
            if (deferred && result.Conflicts!=0) return;
            var next=deferred && result.Replacements!=null
                ? new CloudSnapshot { Revision=-1,Items=result.Sent } : result.Next;
            if (next.Revision>=0 && next.Revision==baseline.Revision && SyncModel.Equal(next.Items,baseline.Items)) return;
            CloudJson.Save(statePath,CloudJson.Bytes(new CloudSnapshot { Revision=next.Revision,Items=next.Items }));
            baseline=next;
        }
    }
}
