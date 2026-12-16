using System;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace Blink
{
    internal static class BackupTest
    {
        private static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception(name);
            Console.WriteLine("PASS " + name);
        }

        private static bool Fails(Action action)
        {
            try { action(); return false; }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is ArgumentException)
            { return true; }
        }

        internal static void Main()
        {
            string root = Path.Combine(Path.GetTempPath(), "blink-backup-" + Guid.NewGuid().ToString("N"));
            try
            {
                var source = new LocalStore(Path.Combine(root, "from"));
                var book = source.Load();
                var pixels = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/w8AAwMCAO+aAiAAAAAASUVORK5CYII=");
                var photo = source.AddImage(pixels);
                var draft = source.AddImage(pixels);
                var extra = new PhotoRef(source.AddImage(pixels), @"C:\Photos\second.jpg");
                var draftOnly = source.AddImage(pixels);
                var deletedOnly = source.AddImage(pixels);
                source.AddImage(pixels); // Orphan files must not leak into a backup.
                var first = new Entry { Text = "去图书馆 📚\r\n借书", Day = "2026-12-17", Time = "09:20", Image = photo, Important = true };
                first.Body = "二楼靠窗\r\n[清单] <借阅>\n先还再借";
                first.Photos = new[] { new PhotoRef(photo), extra };
                first.Steps.Add(new SubTask { Text = "带借书卡", Done = true });
                first.Files=new[]{@"D:\摄影\展览时间.pdf"};
                var archived = new Entry { Text = "看展", Archived = true, Done = true };
                var removed = new Entry { Text = "仅回收站", Body = "回收站详情", Image = photo, DeletedUtc = DateTime.UtcNow };
                removed.Photos = new[] { new PhotoRef(photo), extra, new PhotoRef(deletedOnly) };
                book.Items.AddRange(new[] { archived, first, removed });
                book.Draft = "私人草稿";
                book.DraftDay = "2026-12-20";
                book.DraftPhotos = new[] { new PhotoRef(draft), extra, new PhotoRef(draftOnly) };
                book.DraftFiles = new[]{@"C:\My Files\读书计划.docx"};
                source.Save(book);
                string zip = Path.Combine(root, "full.zip");
                source.Backup(book, zip);
                using (var file = File.OpenRead(zip))
                using (var archive = new ZipArchive(file, ZipArchiveMode.Read))
                    Check(archive.Entries.Count == 7 && new[] { photo, draft, extra.Name, draftOnly, deletedOnly }
                        .All(name => archive.GetEntry(name) != null),
                        "archive includes all referenced photos from records, drafts and trash once each");

                foreach (var ext in new[] { "md", "txt", "json" })
                {
                    string export = Path.Combine(root, "notes." + ext);
                    File.WriteAllText(export, "old export");
                    source.Export(book, export);
                    string text = File.ReadAllText(export);
                    Check(!text.Contains(removed.Text) && !text.Contains(book.Draft) && text.Contains(first.Steps[0].Text)
                          && text.Contains(first.Time) && text.IndexOf(archived.Text) < text.IndexOf("借书")
                          && text.Contains(archived.Text) && text.Contains("去图书馆") && text.Contains("展览时间.pdf")
                          && !text.Contains("读书计划.docx"), "safe ordered export " + ext);
                    var detail = ext == "json" ? "\"Body\":\"二楼靠窗" :
                        ext == "md" ? "二楼靠窗" + Environment.NewLine + @"  \[清单] &lt;借阅>" :
                        "二楼靠窗" + Environment.NewLine + "    [清单] <借阅>";
                    Check(text.Contains(detail) && text.Contains("先还再借") && !text.Contains(removed.Body),
                        "multiline details exported without trash " + ext);
                    Check(text.Contains(photo) && text.Contains(extra.Name) && text.Contains("second.jpg") &&
                        !text.Contains(draftOnly) && !text.Contains(deletedOnly),
                        "export all active photos and origins without private attachments " + ext);
                }
                Check(Fails(() => source.Export(book, Path.Combine(root, "from", "notebook.json"))) &&
                    Fails(() => source.Export(book, zip)) && source.Load().Items.Count == 3, "protect active notebook and file types");

                var folder = Path.Combine(root, "to");
                var target = new LocalStore(folder);
                var current = target.Load();
                current.Pinned = true;
                current.Width = 525;
                current.Shortcut = "Ctrl+Alt+B";
                current.Draft = "原草稿";
                current.Items.Add(new Entry { Text = "原内容", Photos = new[] { new PhotoRef(photo), extra } });
                File.WriteAllText(target.ImagePath(photo), "local image");
                File.WriteAllText(target.ImagePath(extra.Name), "local second");
                target.Save(current);
                string before = File.ReadAllText(Path.Combine(folder, "notebook.json"));
                string bad = Path.Combine(root, "bad.zip");
                foreach (string test in new[] { "path", "missing", "tampered", "duplicate" })
                {
                    File.Copy(zip, bad, true);
                    using (var file = File.Open(bad, FileMode.Open, FileAccess.ReadWrite))
                    using (var archive = new ZipArchive(file, ZipArchiveMode.Update))
                    {
                        if (test == "path") archive.CreateEntry("../../escape.txt");
                        else if (test == "duplicate") archive.CreateEntry("notebook.json");
                        else if (test == "missing") archive.GetEntry(extra.Name).Delete();
                        else using (var stream = archive.GetEntry(photo).Open()) stream.WriteByte(0);
                    }
                    Check(Fails(() => target.Restore(current, bad)) && !File.Exists(Path.Combine(root,"escape.txt")) &&
                        File.ReadAllText(Path.Combine(folder,"notebook.json")) == before && !File.Exists(target.ImagePath(draft))
                        && Directory.GetDirectories(folder).Length == 0, "reject " + test + " with no data changes");
                }
                var active = Path.Combine(folder, "notebook.json");
                using (var held = File.OpenRead(active))
                    Check(Fails(() => target.Restore(current, zip)) && File.ReadAllText(active) == before &&
                          Directory.GetFiles(folder, "*.png").Length == 2, "rollback if notebook replacement fails");
                var restored = target.Restore(current, zip);
                var loaded = target.Load();
                var item = loaded.Items[1];
                Check(item.Body == first.Body && loaded.Items[2].Body == removed.Body,
                    "backup preserves details in active and deleted records");
                Check(item.Files.SequenceEqual(first.Files) && loaded.DraftFiles.SequenceEqual(book.DraftFiles),
                    "backup restores file references and draft paths without copying their contents");
                Check(current.Draft == "原草稿" && restored.Draft == book.Draft && loaded.DraftDay == book.DraftDay
                      && loaded.Pinned && loaded.Width == 525 && loaded.Shortcut == current.Shortcut &&
                      File.ReadAllBytes(target.ImagePath(loaded.DraftImage)).SequenceEqual(pixels), "restore draft and preserve local preferences");
                Check(book.Items.Select(x => x.Id).SequenceEqual(loaded.Items.Select(x => x.Id)) && item.Important
                      && item.Steps.Single().Done && item.Text == first.Text && loaded.Items[0].Archived
                      && loaded.Items[2].DeletedUtc == removed.DeletedUtc, "restore item IDs, order, steps, flags and trash");
                Check(item.Image != photo && loaded.Items[2].Image == item.Image &&
                      File.ReadAllText(target.ImagePath(photo)) == "local image" &&
                      File.ReadAllBytes(target.ImagePath(item.Image)).SequenceEqual(pixels), "remap image collision");
                var renamed = item.Photos[1];
                Check(renamed.Name != extra.Name && renamed.Origin == extra.Origin &&
                      loaded.Items[2].Photos[1].Equals(renamed) && loaded.DraftPhotos[1].Equals(renamed) &&
                      loaded.DraftPhotos[2].Name == draftOnly && loaded.Items[2].Photos[2].Name == deletedOnly &&
                      File.ReadAllText(target.ImagePath(extra.Name)) == "local second" &&
                      File.ReadAllBytes(target.ImagePath(renamed.Name)).SequenceEqual(pixels),
                      "remap every shared secondary photo without changing order or origin");
                var snapshot = target.LastRestoreBackupPath;
                var rolled = target.Restore(restored, snapshot);
                Check(rolled.Items.Single().Text == "原内容" && rolled.Draft == "原草稿" &&
                      rolled.Items[0].Image == photo && rolled.Items[0].Photos[1].Equals(extra) &&
                      File.Exists(snapshot) && snapshot != target.LastRestoreBackupPath,
                      "rollback snapshot and identical image reuse");

                byte[] saved = File.ReadAllBytes(zip);
                File.WriteAllBytes(source.ImagePath(draft), new byte[0]);
                Check(Fails(() => source.Backup(book, zip)) && File.ReadAllBytes(zip).SequenceEqual(saved),
                    "empty draft image cannot overwrite a good backup");
                File.WriteAllBytes(source.ImagePath(draft), pixels);
                File.Delete(source.ImagePath(photo));
                Check(Fails(() => source.Backup(book, zip)) && File.ReadAllBytes(zip).SequenceEqual(saved),
                    "previous backup survives an unreadable attachment");

                // The live notebook has changed since this archive, and two images need repair.
                book.Draft = "保留这次编辑";
                first.Text = "恢复前的文字";
                first.Body = "恢复前的详情";
                File.WriteAllBytes(source.ImagePath(draft), new byte[0]);
                source.Save(book);
                var repaired = source.Restore(book, zip);
                Check(repaired.Draft == "私人草稿" && File.ReadAllBytes(source.ImagePath(repaired.DraftImage)).SequenceEqual(pixels)
                      && File.ReadAllBytes(source.ImagePath(repaired.Items[1].Image)).SequenceEqual(pixels),
                      "recover missing image and empty draft image from the verified archive");
                var recovered = source.Restore(repaired, source.LastRestoreBackupPath);
                Check(recovered.Draft == book.Draft && recovered.Items[1].Text == first.Text && recovered.Items[1].Body == first.Body &&
                      File.ReadAllBytes(source.ImagePath(recovered.DraftImage)).SequenceEqual(pixels)
                      && File.ReadAllBytes(source.ImagePath(recovered.Items[1].Image)).SequenceEqual(pixels),
                      "pre-restore snapshot includes local edits and repaired images");
                recovered.Items[0].Image = Guid.NewGuid().ToString("N") + ".png";
                source.Save(recovered);
                Check(Fails(() => source.Restore(recovered, zip)) && source.LastRestoreBackupPath == null &&
                      source.Load().Items[0].Image == recovered.Items[0].Image && source.Load().Draft == book.Draft,
                      "do not replace current notes if neither source has a required image");
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }
    }
}
