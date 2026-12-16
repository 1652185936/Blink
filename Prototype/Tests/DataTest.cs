using System;
using System.IO;
using System.Linq;

namespace Blink
{
    internal static class DataTest
    {
        private static void Check(bool valid, string name)
        {
            if (!valid) throw new Exception(name);
            Console.WriteLine("PASS " + name);
        }

        private static bool Throws<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T) { return true; }
            return false;
        }

        internal static void Main()
        {
            string folder = Path.Combine(Path.GetTempPath(), "blink-data-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(folder, "notebook.json");
            try
            {
                var store = new LocalStore(folder);
                var book = store.Load();
                Check(book.Items.Count == 0 && book.Width == 402 && book.Height == 502
                    && double.IsNaN(book.Left) && double.IsNaN(book.Top), "defaults");
                File.WriteAllText(path, @"{""Items"":[
                    {""Id"":""first"",""Text"":""旧记录"",""CreatedUtc"":""2026-12-12T08:00:00.0000000Z""},
                    {""Id"":""second"",""Text"":""另一项"",""CreatedUtc"":""2026-12-13T08:00:00.0000000Z"",""Steps"":null}
                ]}");
                var legacy = store.Load();
                Check(legacy.Items.Count == 2 && legacy.Items[0].Text == "旧记录" && legacy.Items[1].Id == "second"
                    && legacy.Items.All(item => item.Steps.Count == 0 && item.Time == null)
                    && legacy.Width == 402 && legacy.Height == 502, "legacy defaults and original order");
                Check(legacy.Items.All(item => item.Body == ""), "legacy titles have an empty detail body");
                Check(legacy.Items.All(item => item.Photos.Length == 0) && legacy.DraftPhotos.Length == 0,
                    "legacy entries and drafts without images use empty lists");
                byte[] bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/w8AAwMCAO+aAiAAAAAASUVORK5CYII=");
                string image = store.AddImage(bytes);
                Check(File.ReadAllBytes(store.ImagePath(image)).SequenceEqual(bytes)
                    && store.AddImage(bytes) != image, "independent attachments");
                Check(Throws<ArgumentException>(() => store.ImagePath("../bad.png"))
                    && Throws<ArgumentException>(() => store.ImagePath(Path.Combine(folder, image))),
                    "image path confinement");
                var first = new Entry { Text = "一行\r\n第二行 📌", Image = image, Done = true, Day = "2026-12-15", Time = "09:05" };
                first.Body = "  详情第一段\r\n\r\n第二段 📝\n末行 ";
                first.Steps.Add(new SubTask { Text = "整理附件", Done = true });
                first.Steps.Add(null);
                first.Steps.Add(new SubTask { Text = " " });
                first.Steps.Add(new SubTask { Text = "发出邀请" });
                book.Items.Add(first);
                book.Items.Add(new Entry { Text = "下一项", CreatedUtc = first.CreatedUtc.AddSeconds(1) });
                book.Pinned = true;
                book.Draft = "草稿";
                book.DraftImage = image;
                book.DraftDay = "2026-12-16";
                store.Save(book);
                var copy = new LocalStore(folder).Load();
                Check(copy.Items[0].Photos.Single().Name == image && copy.DraftPhotos.Single().Name == image &&
                    !File.ReadAllText(path).Contains("ExtraImages"), "legacy first image fields round trip without extra arrays");
                Check(copy.Items[0].Body == first.Body && copy.Items[0].TextWithPaths == first.Text &&
                    copy.Items[1].Body == "", "multiline details stay separate from the complete title");
                Check(copy.Items[0].Day == first.Day && copy.Items[1].Day == null && copy.DraftDay == book.DraftDay,
                    "calendar day and draft day");
                var steps = copy.Items[0].Steps;
                Check(copy.Items[0].Time == "09:05" && copy.Items[1].Time == null && steps.Count == 2
                    && steps[0].Text == "整理附件" && steps[0].Done && steps[1].Text == "发出邀请" && !steps[1].Done,
                    "time, subtask order, completion and empty entry cleanup");
                Check(copy.Items.Count == 2 && copy.Items[0].Text == first.Text && copy.Items[0].Done
                    && copy.Items[0].Image == image && copy.Items[0].Id == first.Id
                    && copy.Items[0].CreatedUtc == first.CreatedUtc && copy.Items[0].CreatedUtc.Kind == DateTimeKind.Utc
                    && copy.Pinned && copy.Draft == book.Draft && copy.DraftImage == image && double.IsNaN(copy.Left)
                    && !File.ReadAllText(path).Contains("NaN"), "Unicode, UTC, order, draft and placement");
                book.Left = -42.25;
                book.Top = 0;
                book.Width = 520;
                book.Height = 680;
                book.Items.Reverse();
                book.Draft = "更新";
                store.Save(book);
                copy = store.Load();
                Check(copy.Left == -42.25 && copy.Top == 0 && copy.Width == 520 && copy.Height == 680,
                    "window position and maximum height");
                Check(copy.Items[0].Id == book.Items[0].Id && copy.Items[1].Id == first.Id
                    && copy.Items[0].CreatedUtc > copy.Items[1].CreatedUtc, "manual order overrides creation time");
                book.Draft = "最新";
                store.Save(book);
                File.WriteAllText(path, "{bad");
                copy = store.Load();
                Check(copy.Draft == "更新" && store.Warning.Length > 0 && File.ReadAllText(path) == "{bad",
                    "last good backup and warning");
                Check(copy.Items[1].Body == first.Body, "fallback backup preserves details");
                store.Save(copy);
                Check(File.ReadAllText(Directory.GetFiles(folder, "*.damaged").Single()) == "{bad"
                    && store.Load().Draft == "更新", "preserve damaged original");
                copy.Items[1].Body = "";
                store.Save(copy);
                Check(!File.ReadAllText(path).Contains("\"Body\"") && store.Load().Items[1].Body == "",
                    "cleared details stay empty and use the legacy entry format");
                copy.Items[0].Text = copy.Items[1].Text = "";
                copy.Items[0].Files = new[] { @"D:\文档\报价单.pdf" };
                copy.Items[0].Body = "文件说明";
                copy.Items[1].Body = "图片说明";
                store.Save(copy);
                var attachments = store.Load().Items;
                Check(attachments.All(item => item.Text == "") && attachments[0].Files.Single() == copy.Items[0].Files[0]
                    && attachments[0].Body == "文件说明" && attachments[1].Image == image && attachments[1].Body == "图片说明",
                    "files and images accept details without a title");
                var second = new PhotoRef(store.AddImage(bytes), @"D:\展览\作品 二.png");
                var third = new PhotoRef(store.AddImage(bytes), @"D:\展览\作品三.jpg");
                copy.Items[1].Photos = new[] { new PhotoRef(image), second, third };
                copy.DraftPhotos = new[] { third, new PhotoRef(image), second };
                store.Save(copy);
                var multi = new LocalStore(folder).Load();
                var gallery = multi.Items[1];
                Check(gallery.Photos.SequenceEqual(copy.Items[1].Photos) && gallery.Image == image &&
                    multi.DraftPhotos.SequenceEqual(copy.DraftPhotos) && multi.DraftImageOrigin == third.Origin &&
                    multi.Items[0].Files.Single() == copy.Items[0].Files.Single(),
                    "ordered photos and origins in entries and drafts survive reload alongside files");
                Check(gallery.TextWithPaths == second.Origin + Environment.NewLine + third.Origin,
                    "all photo origins are searchable and copied in order");
                var edit = gallery.CopyForDetails();
                edit.Photos = edit.Photos.Skip(1).ToArray();
                Check(edit.Image == second.Name && edit.ImageOrigin == second.Origin && gallery.Image == image &&
                    gallery.Photos.Length == 3, "removing the first photo in an edit leaves the saved list intact");
                multi.Items[1] = edit;
                edit.Photos = new[] { second, new PhotoRef("../bad.png") };
                Check(Throws<ArgumentException>(() => store.Save(multi)), "validate names after the first photo");
                edit.Photos = new[] { second };
                multi.DraftPhotos = new[] { third, new PhotoRef(image, "../bad.png") };
                Check(Throws<InvalidDataException>(() => store.Save(multi)), "validate every draft photo origin");
                multi.DraftPhotos = Array.Empty<PhotoRef>();
                store.Save(multi);
                var trimmed = store.Load();
                Check(trimmed.DraftImage == null && trimmed.DraftImageOrigin == null && trimmed.DraftPhotos.Length == 0 &&
                    trimmed.Items[1].Photos.Single().Equals(second) && !File.ReadAllText(path).Contains("ExtraImages"),
                    "clearing draft photos and removing extras restores the single photo format");
                File.WriteAllText(path, "{}");
                File.WriteAllText(Path.Combine(folder, "notebook.bak"), "null");
                Check(Throws<InvalidDataException>(() => store.Load())
                    && Throws<InvalidDataException>(() => store.Save(book))
                    && File.ReadAllText(path) == "{}", "protect unreadable files");
            }
            finally
            {
                if (Directory.Exists(folder))
                {
                    foreach (var file in Directory.GetFiles(folder)) File.Delete(file);
                    Directory.Delete(folder);
                }
            }
        }
    }
}
