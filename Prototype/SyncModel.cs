using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace Blink
{
    // Only these contracts cross the device boundary. Paths, draft and window state stay in Notebook.
    [DataContract]
    internal sealed class SyncFile
    {
        [DataMember(Name="id", IsRequired=true)] public string Id { get; set; }
        [DataMember(Name="name", IsRequired=true)] public string Name { get; set; }
        [DataMember(Name="device", IsRequired=true)] public string Device { get; set; }
    }

    [DataContract]
    internal sealed class SyncStep
    {
        [DataMember(Name="text", IsRequired=true)] public string Text { get; set; }
        [DataMember(Name="done", IsRequired=true)] public bool Done { get; set; }
    }

    [DataContract]
    internal sealed class SyncNote
    {
        [DataMember(Name="id", IsRequired=true)] public string Id { get; set; }
        [DataMember(Name="title", IsRequired=true)] public string Title { get; set; } = "";
        [DataMember(Name="body", IsRequired=true)] public string Body { get; set; } = "";
        [DataMember(Name="day")] public string Day { get; set; }
        [DataMember(Name="time")] public string Time { get; set; }
        [DataMember(Name="createdUtc", IsRequired=true)] public string CreatedUtc { get; set; }
        [DataMember(Name="done", IsRequired=true)] public bool Done { get; set; }
        [DataMember(Name="important", IsRequired=true)] public bool Important { get; set; }
        [DataMember(Name="archived", IsRequired=true)] public bool Archived { get; set; }
        [DataMember(Name="deletedUtc")] public string DeletedUtc { get; set; }
        [DataMember(Name="steps", IsRequired=true)] public SyncStep[] Steps { get; set; } = Array.Empty<SyncStep>();
        [DataMember(Name="photos", IsRequired=true)] public string[] Photos { get; set; } = Array.Empty<string>();
        [DataMember(Name="files", IsRequired=true)] public SyncFile[] Files { get; set; } = Array.Empty<SyncFile>();

        // During this merge a local conflict copy may still have local attachment origins.
        internal string SourceId { get; private set; }
        internal SyncNote ConflictCopy(string id)
        {
            var copy = (SyncNote)MemberwiseClone();
            copy.SourceId = Id;
            copy.Id = id;
            copy.Title = Title.Length == 0 ? "冲突副本" : Title + "（冲突副本）";
            return copy;
        }
    }

    internal static class SyncModel
    {
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        static readonly string[] IsoUtc = { "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", "yyyy-MM-dd'T'HH:mm:ss'Z'" };
        static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();

        static string Timestamp(DateTime date) =>
            (date.Kind == DateTimeKind.Local ? date.ToUniversalTime() : DateTime.SpecifyKind(date, DateTimeKind.Utc)).ToString("o", Invariant);

        static DateTime ParseTimestamp(string value)
        {
            if (!DateTime.TryParseExact(value, IsoUtc, Invariant,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date))
                throw new InvalidDataException("同步记录的时间无效。");
            return date;
        }

        static bool IsHash(string value) => value != null && value.Length == 64 &&
            value.All(c => c >= '0' && c <= '9' || c >= 'a' && c <= 'f');

        static string Hash(byte[] bytes)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        static bool ValidName(string name) => !string.IsNullOrWhiteSpace(name) && name != "." && name != ".." &&
            name.IndexOfAny(InvalidNameChars) < 0;

        internal static bool ValidFile(SyncFile file) =>
            file != null && IsHash(file.Id) && ValidName(file.Name) && ValidName(file.Device);

        static SyncFile FileRef(string path, string device)
        {
            if (!ReferenceParser.IsDrivePath(path) || !ValidName(device))
                throw new InvalidDataException("本机文件引用无效。");
            string normalized = path.Replace('/', '\\').TrimEnd('\\');
            return new SyncFile {
                Id = Hash(Encoding.UTF8.GetBytes(device + "\n" + normalized.ToUpperInvariant())),
                Name = normalized.Length == 2 ? normalized[0] + " 盘" : Path.GetFileName(normalized),
                Device = device
            };
        }

        static Dictionary<string, T> Index<T>(IEnumerable<T> items, Func<T, string> key) where T : class
        {
            if (items == null) throw new InvalidDataException("缺少同步列表。");
            var index = new Dictionary<string, T>(StringComparer.Ordinal);
            foreach (var item in items)
            {
                string id = item == null ? null : key(item);
                if (string.IsNullOrWhiteSpace(id) || id.Trim() != id || id.Any(char.IsControl) || index.ContainsKey(id))
                    throw new InvalidDataException("同步记录的编号无效或重复。");
                index.Add(id, item);
            }
            return index;
        }

        static Dictionary<string, SyncNote> Validate(SyncNote[] items)
        {
            var index = Index(items, n => n.Id);
            foreach (var n in items)
            {
                ParseTimestamp(n.CreatedUtc);
                if (n.DeletedUtc != null) ParseTimestamp(n.DeletedUtc);
                if (n.Title == null || n.Body == null ||
                    (n.Day != null && !DateTime.TryParseExact(n.Day, "yyyy-MM-dd", Invariant, DateTimeStyles.None, out _)) ||
                    (n.Time != null && !DateTime.TryParseExact(n.Time, "HH:mm", Invariant, DateTimeStyles.None, out _)) ||
                    n.Steps == null || n.Steps.Any(s => string.IsNullOrWhiteSpace(s?.Text)) ||
                    n.Photos == null || n.Photos.Any(hash => !IsHash(hash)) ||
                    n.Files == null || n.Files.Any(f => !ValidFile(f)) ||
                    n.Files.Select(f => f.Id).Distinct().Count() != n.Files.Length)
                    throw new InvalidDataException("同步记录的内容或附件无效。");
            }
            return index;
        }

        internal static SyncNote[] Encode(IEnumerable<Entry> items, string device, Func<string, string> imageHash)
        {
            if (items == null) throw new InvalidDataException("缺少本机记录。");
            var result = new List<SyncNote>();
            foreach (var e in items)
            {
                if (e == null || e.Photos.Any(p => p == null || !ValidName(p.Name)))
                    throw new InvalidDataException("本机记录或图片引用无效。");
                var files = (e.Files ?? Array.Empty<string>()).Select(path => FileRef(path, device)).ToList();
                // Pasting a previously remote-only file on its original device relinks it.
                var linked = new HashSet<string>(files.Select(f => f.Id));
                files.AddRange((e.RemoteFiles ?? Array.Empty<SyncFile>()).Where(f => !linked.Contains(f?.Id)));
                result.Add(new SyncNote {
                    Id = e.Id, Title = e.Text, Body = e.Body, CreatedUtc = Timestamp(e.CreatedUtc),
                    DeletedUtc = e.DeletedUtc.HasValue ? Timestamp(e.DeletedUtc.Value) : null,
                    Day = e.Day, Time = e.Time, Done = e.Done, Important = e.Important, Archived = e.Archived,
                    Steps = e.Steps?.Select(s => s == null ? null : new SyncStep { Text = s.Text, Done = s.Done }).ToArray()
                        ?? Array.Empty<SyncStep>(),
                    Photos = e.Photos.Select(p => imageHash(p.Name)).ToArray(),
                    // Local and remote files live in separate arrays. Normalize their order on the wire.
                    Files = files.OrderBy(f => f?.Id, StringComparer.Ordinal).ToArray()
                });
            }
            var notes = result.ToArray();
            Validate(notes);
            return notes;
        }

        static PhotoRef[] Photos(SyncNote note, Entry previous, Func<string, string> imageName, Func<string, string> imageHash)
        {
            if (note.Photos.Length == 0) return Array.Empty<PhotoRef>();
            // The same image can be pasted multiple times with distinct local source paths.
            var known = (previous?.Photos ?? Array.Empty<PhotoRef>())
                .GroupBy(photo => imageHash == null ? photo.Name : imageHash(photo.Name))
                .ToDictionary(g => g.Key, g => new Queue<PhotoRef>(g));
            return note.Photos.Select(hash => {
                string key = imageHash == null ? imageName(hash) : hash;
                if (known.TryGetValue(key, out var queue) && queue.Count > 0) return queue.Dequeue();
                string name = imageHash == null ? key : imageName(hash);
                if (!ValidName(name)) throw new InvalidDataException("下载的图片引用无效。");
                return new PhotoRef(name);
            }).ToArray();
        }

        internal static List<Entry> Decode(SyncNote[] items, IEnumerable<Entry> local, string device,
            Func<string, string> imageName, Func<string, string> imageHash = null)
        {
            Validate(items);
            var old = Index(local, e => e.Id);
            var result = new List<Entry>();
            foreach (var n in items)
            {
                if (!old.TryGetValue(n.Id, out var previous) && n.SourceId != null)
                    old.TryGetValue(n.SourceId, out previous);
                var files = n.Files.ToDictionary(f => f.Id);
                var paths = new List<string>();
                foreach (string path in previous?.Files ?? Array.Empty<string>())
                {
                    var match = FileRef(path, device);
                    if (files.TryGetValue(match.Id, out var file) && SameFile(file, match))
                    {
                        paths.Add(path);
                        files.Remove(match.Id);
                    }
                }
                result.Add(new Entry {
                    Id = n.Id, Text = n.Title, Body = n.Body, CreatedUtc = ParseTimestamp(n.CreatedUtc),
                    DeletedUtc = n.DeletedUtc == null ? (DateTime?)null : ParseTimestamp(n.DeletedUtc),
                    Day = n.Day, Time = n.Time, Done = n.Done, Important = n.Important, Archived = n.Archived,
                    Steps = n.Steps.Select(s => new SubTask { Text = s.Text, Done = s.Done }).ToList(),
                    Photos = Photos(n, previous, imageName, imageHash),
                    Files = paths.Count == 0 ? null : paths.ToArray(),
                    RemoteFiles = files.Count == 0 ? null : n.Files.Where(f => files.ContainsKey(f.Id)).ToArray()
                });
            }
            return result;
        }

        static bool SameTime(string a, string b) => a == b || a != null && b != null && ParseTimestamp(a) == ParseTimestamp(b);
        static bool SameFile(SyncFile a, SyncFile b) => a.Id == b.Id && a.Name == b.Name && a.Device == b.Device;
        static bool Same(SyncNote a, SyncNote b) => a == b || a != null && b != null &&
            a.Id == b.Id && a.Title == b.Title && a.Body == b.Body && SameTime(a.CreatedUtc, b.CreatedUtc) &&
            SameTime(a.DeletedUtc, b.DeletedUtc) && a.Day == b.Day && a.Time == b.Time &&
            a.Done == b.Done && a.Important == b.Important && a.Archived == b.Archived &&
            a.Photos.SequenceEqual(b.Photos) &&
            a.Steps.Length == b.Steps.Length && a.Steps.Zip(b.Steps, (x,y) => x.Text == y.Text && x.Done == y.Done).All(v => v) &&
            a.Files.Length == b.Files.Length && a.Files.Zip(b.Files, SameFile).All(v => v);

        internal static bool Equal(SyncNote[] a, SyncNote[] b) => a == b ||
            a != null && b != null && a.Length == b.Length && a.Zip(b, Same).All(v => v);

        // Keep a one-sided drag order. Concurrent reorders follow the server; weave in
        // additions from the other side immediately before their next shared neighbour.
        static IEnumerable<string> Order(SyncNote[] baseline, SyncNote[] local, SyncNote[] remote,
            Dictionary<string, SyncNote> left, Dictionary<string, SyncNote> right)
        {
            var common = new HashSet<string>(baseline.Select(n => n.Id).Where(id => left.ContainsKey(id) && right.ContainsKey(id)));
            IEnumerable<string> Shared(SyncNote[] items) => items.Select(n => n.Id).Where(common.Contains);
            bool localOrder = !Shared(baseline).SequenceEqual(Shared(local)) && Shared(baseline).SequenceEqual(Shared(remote));
            var primary = localOrder ? local : remote;
            var primaryIndex = localOrder ? left : right;
            var before = new Dictionary<string, List<string>>();
            var pending = new List<string>();
            foreach (var n in localOrder ? remote : local)
            {
                if (!primaryIndex.ContainsKey(n.Id)) pending.Add(n.Id);
                else if (pending.Count > 0)
                {
                    before.Add(n.Id, pending);
                    pending = new List<string>();
                }
            }
            foreach (var n in primary)
            {
                if (before.TryGetValue(n.Id, out var group))
                    foreach (var id in group) yield return id;
                yield return n.Id;
            }
            foreach (var id in pending) yield return id;
        }

        static string CopyId(SyncNote note)
        {
            // Stable across retries, even if the server committed but its reply was lost.
            using (var stream = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(SyncNote)).WriteObject(stream, note);
                return Hash(stream.ToArray()).Substring(0, 32);
            }
        }

        internal static SyncNote[] Merge(SyncNote[] baseline, SyncNote[] local, SyncNote[] remote, out int conflicts)
        {
            var original = Validate(baseline);
            var left = Validate(local);
            var right = Validate(remote);
            var result = new List<SyncNote>();
            var retries = new Dictionary<string, SyncNote>();
            conflicts = 0;
            foreach (var id in Order(baseline, local, remote, left, right))
            {
                original.TryGetValue(id, out var b);
                left.TryGetValue(id, out var l);
                right.TryGetValue(id, out var r);
                SyncNote chosen;
                if (Same(l, r) || Same(r, b)) chosen = l;
                else if (Same(l, b)) chosen = r;
                else if (l == null || r == null)
                {
                    chosen = l ?? r;
                    conflicts++;
                }
                else if ((l.DeletedUtc == null) != (r.DeletedUtc == null))
                {
                    chosen = l.DeletedUtc == null ? l : r;
                    conflicts++;
                }
                else
                {
                    result.Add(r);
                    chosen = l.ConflictCopy(CopyId(l));
                    while (right.TryGetValue(chosen.Id, out var existing) || left.TryGetValue(chosen.Id, out existing))
                    {
                        if (Same(chosen, existing))
                        {
                            retries[chosen.Id] = chosen;
                            chosen = null;
                            break;
                        }
                        // A previous copy may already have been edited on another device.
                        chosen.Id = Hash(Encoding.UTF8.GetBytes(chosen.Id)).Substring(0, 32);
                    }
                    if (chosen != null) conflicts++;
                }
                if (chosen != null) result.Add(chosen);
            }
            // Acknowledgement lost: the wire copy lacks SourceId, which restores local attachments.
            if (retries.Count > 0)
                for (int i = 0; i < result.Count; i++)
                    if (retries.TryGetValue(result[i].Id, out var retry) && Same(result[i], retry)) result[i] = retry;
            return result.ToArray();
        }
    }
}
