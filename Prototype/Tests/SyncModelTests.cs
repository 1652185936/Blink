using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;

namespace Blink
{
    internal static partial class PreviewTest
    {
        static void CheckSyncModel()
        {
            var first = new PhotoRef(Guid.NewGuid().ToString("N") + ".png", @"C:\private\one.png");
            var second = new PhotoRef(Guid.NewGuid().ToString("N") + ".png", @"C:\private\two.png");
            var third = new PhotoRef(Guid.NewGuid().ToString("N") + ".png");
            string a = new string('a', 64), b = new string('b', 64);
            string Digest(string name) => name == third.Name ? b : a;
            string LocalName(string hash) => hash == b ? third.Name : first.Name;
            var instant = new DateTime(2026, 12, 16, 15, 42, 15, DateTimeKind.Utc).AddTicks(3421);
            var record = new Entry {
                Text = "明日计划", Body = "第一项\r\n第二项 ✨", Day = "2026-12-17", Time = "09:05",
                CreatedUtc = instant, Done = true, Important = true, Archived = true, DeletedUtc = instant.AddDays(2),
                Photos = new[] { first, third, second }
            };
            record.Steps.Add(new SubTask { Text = "第一步", Done = true });
            var file = new Entry { Files = new[] { @"D:\private\目录\", @"D:\private\文档.docx" } };
            var items = new[] { record, file };
            var wire = SyncModel.Encode(items, "office", Digest);
            var serializer = new DataContractJsonSerializer(typeof(SyncNote[]));
            SyncNote[] read;
            using (var stream = new MemoryStream())
            {
                serializer.WriteObject(stream, wire);
                string json = Encoding.UTF8.GetString(stream.ToArray());
                Check(!json.Contains("private") && !json.Contains(first.Name) && !json.Contains("Origin") &&
                    json.Contains("\"done\":false") && json.Contains("\"photos\":[]") &&
                    json.Contains("\"steps\":[]") && json.Contains("\"files\":[]"),
                    "Sync wire snapshot omits local paths and writes false and empty fields");
                stream.Position = 0;
                read = (SyncNote[])serializer.ReadObject(stream);
            }
            var home = SyncModel.Decode(read, Array.Empty<Entry>(), "home", LocalName);
            Check(home[0].CreatedUtc == instant && home[0].CreatedUtc.Kind == DateTimeKind.Utc &&
                home[0].DeletedUtc == record.DeletedUtc && home[0].Steps.Single().Done &&
                home[0].Photos.Length == 3 && home[0].Photos.All(p => p.Origin == null) &&
                home[1].Files == null && home[1].RemoteFiles.Length == 2 &&
                home[1].RemoteFiles.Any(f => f.Name == "目录" && f.Device == "office") &&
                SyncModel.Equal(wire, SyncModel.Encode(home, "home", Digest)),
                "Sync restores the full entry on another machine including file-only records");
            var restored = SyncModel.Decode(read, items, "office", LocalName, Digest);
            Check(restored[0].Photos.SequenceEqual(record.Photos) && restored[1].Files.SequenceEqual(file.Files) &&
                restored[1].RemoteFiles == null, "Sync retains same-device paths and origins for repeated image hashes");
            home[1].Files = new[] { @"C:\private\文档.docx" };
            var mixed = SyncModel.Encode(home, "home", Digest);
            restored = SyncModel.Decode(mixed, items, "office", LocalName, Digest);
            Check(restored[1].Files.SequenceEqual(file.Files) && restored[1].RemoteFiles.Single().Device == "home" &&
                SyncModel.Equal(mixed, SyncModel.Encode(restored, "office", Digest)),
                "Sync matches file references by device and identity, never by file name");
            var offline = SyncModel.Encode(items, "office", Digest);
            offline[1].Title = "本机文件";
            read[1].Title = "另一台设备";
            var committed = SyncModel.Merge(wire, offline, read, out _);
            using (var stream = new MemoryStream())
            {
                serializer.WriteObject(stream, committed);
                stream.Position = 0;
                var server = (SyncNote[])serializer.ReadObject(stream);
                var retried = SyncModel.Merge(wire, offline, server, out int extra);
                var copy = SyncModel.Decode(retried, items, "office", LocalName, Digest).Last();
                Check(extra == 0 && copy.Text == "本机文件（冲突副本）" && copy.Files.SequenceEqual(file.Files),
                    "Sync reconnects local files on a conflict copy after a lost server response");
            }

            SyncNote Note(string id, string title = null) => new SyncNote {
                Id = id, Title = title ?? id, CreatedUtc = wire[0].CreatedUtc
            };
            var one = Note("1");
            var two = Note("2");
            var basis = new[] { one, two };
            var mobile = Note("1");
            mobile.CreatedUtc = "2026-12-16T15:42:15Z";
            var desktop = Note("1");
            desktop.CreatedUtc = "2026-12-16T15:42:15.0000000Z";
            Check(SyncModel.Equal(new[] { mobile }, new[] { desktop }), "Sync compares timestamps independently of fractional precision");
            var local = new[] { two, one, Note("3") };
            var remote = new[] { Note("1", "云端"), two, Note("4") };
            var merged = SyncModel.Merge(basis, local, remote, out int count);
            Check(count == 0 && merged.Select(n => n.Id).SequenceEqual(new[] { "2", "1", "3", "4" }) &&
                merged[1].Title == "云端" && !SyncModel.Equal(basis, new[] { two, one }),
                "Sync preserves drag order, independent edits and both additions");
            var onlyTwo = new[] { two };
            Check(SyncModel.Equal(onlyTwo, SyncModel.Merge(basis, basis, onlyTwo, out count)) &&
                SyncModel.Equal(onlyTwo, SyncModel.Merge(basis, onlyTwo, basis, out count)) &&
                SyncModel.Equal(onlyTwo, SyncModel.Merge(basis, onlyTwo, onlyTwo, out count)) &&
                count == 0, "Sync respects explicit deletion on either device");
            var edit = new[] { Note("1", "本机"), two };
            var removed = Note("1");
            removed.DeletedUtc = wire[0].DeletedUtc;
            Check(SyncModel.Equal(edit, SyncModel.Merge(basis, onlyTwo, edit, out count)) && count == 1 &&
                SyncModel.Equal(edit, SyncModel.Merge(basis, edit, new[] { removed, two }, out count)) && count == 1,
                "Sync keeps an edit when the other device deletes or trashes its entry");
            var other = new[] { Note("1", "云端"), two };
            merged = SyncModel.Merge(basis, edit, other, out count);
            Check(count == 1 && merged.Length == 3 && merged[0].Title == "云端" &&
                merged[1].Title == "本机（冲突副本）" && edit[0].Title == "本机" && basis[0].Title == "1" &&
                SyncModel.Equal(merged, SyncModel.Merge(basis, edit, other, out _)) &&
                SyncModel.Equal(merged, SyncModel.Merge(basis, edit, merged, out count)) && count == 0 &&
                SyncModel.Equal(edit, SyncModel.Merge(basis, edit, edit, out count)) && count == 0,
                "Sync makes a deterministic conflict copy without modifying inputs or duplicating on retry");

            bool Rejected(SyncNote[] notes)
            {
                try { SyncModel.Decode(notes, items, "office", LocalName); }
                catch (InvalidDataException) { return true; }
                return false;
            }
            var bad = Note("bad");
            bad.Photos = new[] { "../photo" };
            var invalid = Note("invalid");
            invalid.Day = "2026-02-30";
            Check(Rejected(new[] { one, one }) && Rejected(new[] { bad }) && Rejected(new[] { invalid }) &&
                Rejected(new SyncNote[] { null }) &&
                !SyncModel.ValidFile(new SyncFile { Id = a, Name = @"..\report", Device = "other" }),
                "Sync rejects duplicate IDs, invalid hashes, malformed entries, dates and file paths");
        }
    }
}
