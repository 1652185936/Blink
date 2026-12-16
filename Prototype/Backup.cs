using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace Blink
{
    public sealed partial class LocalStore
    {
        public string BackupDirectory => Path.Combine(folder, "Backups");
        public string LastRestoreBackupPath { get; private set; }

        // Never truncate a previous export if serialization or an attachment read fails.
        private void WriteFile(string path, Action<Stream> write)
        {
            path = Path.GetFullPath(path);
            if (string.Equals(path, primary, StringComparison.OrdinalIgnoreCase))
                throw new IOException("请选择其他文件，不能覆盖闪记的本地数据。");
            string temp = Path.Combine(Path.GetDirectoryName(path), Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                {
                    write(file);
                    file.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        private static IEnumerable<string> Images(Notebook book)
        {
            return book.Items.SelectMany(i => i.Photos).Concat(book.DraftPhotos)
                .Select(photo => photo.Name).Distinct(StringComparer.OrdinalIgnoreCase);
        }

        // Check each payload independently, including the JSON and images in the recycle bin.
        private static string CopyWithHash(Stream input, Stream output, string name, StringBuilder checks)
        {
            using (var sha = SHA256.Create())
            {
                using (var stream = new CryptoStream(output, sha, CryptoStreamMode.Write, true))
                    input.CopyTo(stream);
                var hash = BitConverter.ToString(sha.Hash).Replace("-", "");
                checks.Append(hash).Append("  ").Append(name).Append('\n');
                return hash;
            }
        }

        public void Backup(Notebook book, string zipPath) => WriteBackup(book, zipPath, null);

        private void WriteBackup(Notebook book, string zipPath, string verifiedStage)
        {
            if (!string.Equals(Path.GetExtension(zipPath), ".zip", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("请将备份保存为 ZIP 文件。");
            Validate(book);
            WriteFile(zipPath, file =>
            {
                using (var zip = new ZipArchive(file, ZipArchiveMode.Create, true))
                {
                    var checks = new StringBuilder();
                    using (var data = new MemoryStream())
                    using (var output = zip.CreateEntry("notebook.json").Open())
                    {
                        json.WriteObject(data, book);
                        data.Position = 0;
                        CopyWithHash(data, output, "notebook.json", checks);
                    }
                    foreach (var name in Images(book))
                    {
                        var source = new FileInfo(ImagePath(name));
                        // Only a pre-restore snapshot may fill a missing attachment from the
                        // validated incoming archive. Existing image data always takes priority.
                        if (verifiedStage != null && (!source.Exists || source.Length == 0))
                            source = new FileInfo(Path.Combine(verifiedStage, name));
                        if (!source.Exists) throw new InvalidDataException("图片缺失，未能完成备份。 " + name);
                        using (var input = source.OpenRead())
                        {
                            if (input.Length == 0) throw new InvalidDataException("图片为空，未能完成备份。 " + name);
                            using (var output = zip.CreateEntry(name, CompressionLevel.NoCompression).Open())
                                CopyWithHash(input, output, name, checks);
                        }
                    }
                    using (var writer = new StreamWriter(zip.CreateEntry("SHA256SUMS").Open(), Encoding.ASCII))
                        writer.Write(checks.ToString());
                }
            });
        }

        private static ZipArchiveEntry Required(ZipArchive zip, string name)
        {
            var entry = zip.GetEntry(name);
            if (entry == null || entry.Length == 0) throw new InvalidDataException("备份缺少文件或文件为空。");
            return entry;
        }

        // Only read known names. Never use an archive-provided path as an output path.
        private Notebook Unpack(string zipPath, string stage, Dictionary<string, string> images)
        {
            using (var file = File.OpenRead(zipPath))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
            {
                var checks = new StringBuilder();
                var notes = Path.Combine(stage, "notebook.json");
                using (var input = Required(zip, "notebook.json").Open())
                using (var output = File.Create(notes))
                    CopyWithHash(input, output, "notebook.json", checks);
                var book = Read(notes); // Validates IDs and the allowed GUID.png attachment format.
                foreach (var name in Images(book))
                {
                    using (var input = Required(zip, name).Open())
                    using (var output = File.Create(Path.Combine(stage, name)))
                        images.Add(name, CopyWithHash(input, output, name, checks));
                }
                var manifest = Required(zip, "SHA256SUMS");
                if (zip.Entries.Count != images.Count + 2 || manifest.Length != checks.Length)
                    throw new InvalidDataException("备份文件列表不匹配。");
                using (var input = manifest.Open())
                {
                    foreach (char c in checks.ToString())
                        if (input.ReadByte() != c) throw new InvalidDataException("备份校验失败，内容可能已损坏。");
                    if (input.ReadByte() != -1) throw new InvalidDataException("备份校验失败。");
                }
                return book;
            }
        }

        public Notebook Restore(Notebook current, string zipPath)
        {
            LastRestoreBackupPath = null;
            string stage = Directory.CreateDirectory(Path.Combine(folder, "restore-" + Guid.NewGuid().ToString("N"))).FullName;
            var added = new List<string>();
            try
            {
                var images = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var incoming = Unpack(zipPath, stage, images);
                var next = current.CopySettings();
                next.Items = incoming.Items;
                next.Draft = incoming.Draft;
                next.DraftDay = incoming.DraftDay;
                next.DraftPhotos = incoming.DraftPhotos;
                next.DraftFiles = incoming.DraftFiles;

                Directory.CreateDirectory(BackupDirectory);
                string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                var snapshot = Path.Combine(BackupDirectory, "BeforeRestore-" + stamp + "-" +
                    Guid.NewGuid().ToString("N").Substring(0, 8) + ".zip");
                WriteBackup(current, snapshot, stage);
                LastRestoreBackupPath = snapshot;

                // Keep old files intact for undo. Reuse identical images, remap collisions.
                var renames = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                foreach (var pair in images)
                {
                    var name = pair.Key;
                    var target = ImagePath(name);
                    if (File.Exists(target))
                    {
                        using (var sha = SHA256.Create())
                        using (var existing = File.OpenRead(target))
                            if (BitConverter.ToString(sha.ComputeHash(existing)).Replace("-", "") == pair.Value) continue;
                        var replacement = Guid.NewGuid().ToString("N") + ".png";
                        target = ImagePath(replacement);
                        renames.Add(name,replacement);
                    }
                    File.Move(Path.Combine(stage, name), target);
                    added.Add(target);
                }
                if (renames.Count > 0)
                {
                    PhotoRef Rename(PhotoRef photo) => renames.TryGetValue(photo.Name,out var name)
                        ? new PhotoRef(name,photo.Origin) : photo;
                    foreach (var item in next.Items) item.Photos = item.Photos.Select(Rename).ToArray();
                    next.DraftPhotos = next.DraftPhotos.Select(Rename).ToArray();
                }
                Save(next);
                return next;
            }
            catch
            {
                foreach (var path in added) File.Delete(path);
                throw;
            }
            finally
            {
                // A cleanup failure must not turn a committed restore into an apparent failure.
                try { Directory.Delete(stage, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        public void Export(Notebook book, string path)
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension != ".md" && extension != ".txt" && extension != ".json")
                throw new ArgumentException("请选择 Markdown、TXT 或 JSON 文件。");
            var entries = book.Items.Where(i => !i.DeletedUtc.HasValue).ToList();
            WriteFile(path, file =>
            {
                if (extension == ".json")
                {
                    var format = new DataContractJsonSerializerSettings {
                        DateTimeFormat = new DateTimeFormat("o", CultureInfo.InvariantCulture)
                    };
                    new DataContractJsonSerializer(typeof(List<Entry>), format).WriteObject(file, entries);
                    return;
                }
                bool md = extension == ".md";
                using (var writer = new StreamWriter(file, new UTF8Encoding(false), 4096, true))
                {
                    writer.WriteLine(md ? "# 闪记 Blink\n" : "闪记 Blink");
                    foreach (var item in entries)
                    {
                        string info = (item.Important ? "★ " : "") + (item.Archived ? "【已归档】" : "") +
                            (string.IsNullOrEmpty(item.Day) ? "" : item.Day + " ") +
                            (string.IsNullOrEmpty(item.Time) ? "" : item.Time + " ");
                        string image = string.Concat(item.Photos.Select(photo => " 【图片 " + photo.Name + "】"));
                        string details = item.Body.Length == 0 ? "" : Environment.NewLine + item.Body;
                        WriteLine(writer, md, "", item.Done, info + item.TextWithPaths + image + details);
                        foreach (var step in item.Steps)
                            WriteLine(writer, md, "  ", step.Done, step.Text);
                    }
                }
            });
        }

        private static void WriteLine(TextWriter writer, bool md, string indent, bool done, string text)
        {
            if (md)
                text = text.Replace("\\", "\\\\").Replace("[", "\\[").Replace("<", "&lt;");
            var prefix = indent + (md ? "- " : "") + (done ? "[x] " : "[ ] ");
            var continuation = Environment.NewLine + indent + (md ? "  " : "    ");
            writer.WriteLine(prefix + text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", continuation));
        }
    }
}
