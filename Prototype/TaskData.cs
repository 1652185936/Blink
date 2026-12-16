using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Xml;

namespace Blink
{
    [DataContract]
    internal sealed class PhotoRef : IEquatable<PhotoRef>
    {
        [DataMember(IsRequired = true)] public string Name { get; private set; }
        [DataMember(EmitDefaultValue = false)] public string Origin { get; private set; }

        public PhotoRef(string name, string origin = null) { Name = name; Origin = origin; }
        public bool Equals(PhotoRef other) => other != null && Name == other.Name && Origin == other.Origin;
        public override bool Equals(object obj) => Equals(obj as PhotoRef);
        public override int GetHashCode() => (Name?.GetHashCode() ?? 0) ^ (Origin?.GetHashCode() ?? 0);
    }

    // One ordered list in memory. The first image retains its old JSON fields so single-image
    // entries, drafts and backup manifests keep their existing format. Replace arrays on edit.
    internal struct PhotoList
    {
        private PhotoRef[] photos;
        internal PhotoRef[] All { get => photos ?? Array.Empty<PhotoRef>(); set => photos = value; }
        private PhotoRef First => All.Length == 0 ? null : photos[0];
        internal string Name { get => First?.Name; set => SetFirst(value, Origin); }
        internal string Origin { get => First?.Origin; set => SetFirst(Name, value); }

        private void SetFirst(string name, string origin)
        {
            if (string.IsNullOrEmpty(name) && origin == null && All.Length <= 1) { photos = null; return; }
            var next = All.Length == 0 ? new PhotoRef[1] : (PhotoRef[])photos.Clone();
            next[0] = new PhotoRef(name, origin);
            photos = next;
        }

        // JSON fields can be read in any order, including the additional images first.
        internal PhotoRef[] Rest
        {
            get
            {
                if (All.Length < 2) return null;
                var rest = new PhotoRef[photos.Length - 1];
                Array.Copy(photos, 1, rest, 0, rest.Length);
                return rest;
            }
            set
            {
                if (value == null || value.Length == 0) return;
                var next = new PhotoRef[value.Length + 1];
                next[0] = First;
                value.CopyTo(next, 1);
                photos = next;
            }
        }
    }

    [DataContract]
    public sealed class SubTask
    {
        [DataMember] public string Text { get; set; }
        [DataMember] public bool Done { get; set; }
    }

    [DataContract]
    public sealed class Entry
    {
        [DataMember(IsRequired = true)] public string Id { get; set; } = Guid.NewGuid().ToString("N");
        [DataMember(IsRequired = true)] public string Text { get; set; } = "";
        // Older notebooks contain only the title. Keep that format for entries without details.
        [DataMember(Name = "Body", EmitDefaultValue = false)] private string body;
        public string Body
        {
            get => body ?? "";
            set => body = string.IsNullOrEmpty(value) ? null : value;
        }
        [DataMember] public bool Done { get; set; }
        [DataMember(IsRequired = true)] public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
        [DataMember(EmitDefaultValue = false)] public bool Important { get; set; }
        [DataMember(EmitDefaultValue = false)] public bool Archived { get; set; }
        [DataMember(EmitDefaultValue = false)] public DateTime? DeletedUtc { get; set; }
        private PhotoList photos;
        internal PhotoRef[] Photos { get => photos.All; set => photos.All = value; }
        [DataMember] public string Image { get => photos.Name; set => photos.Name = value; }
        [DataMember(EmitDefaultValue = false)] public string ImageOrigin { get => photos.Origin; set => photos.Origin = value; }
        [DataMember(EmitDefaultValue = false)] private PhotoRef[] ExtraImages { get => photos.Rest; set => photos.Rest = value; }
        [DataMember(EmitDefaultValue = false)] public string[] Files { get; set; }
        [DataMember(EmitDefaultValue = false)] internal SyncFile[] RemoteFiles { get; set; }
        internal string TextWithPaths
        {
            get
            {
                string result=Text ?? "";
                foreach (var photo in Photos)
                    if (photo.Origin!=null) result+=(result.Length==0 ? "" : Environment.NewLine) + photo.Origin;
                if (Files!=null) result+=(result.Length==0 ? "" : Environment.NewLine) + string.Join(Environment.NewLine,Files);
                if (RemoteFiles!=null)
                    foreach (var file in RemoteFiles) result+=(result.Length==0 ? "" : Environment.NewLine)+file.Name+"（仅原设备可打开）";
                return result;
            }
        }
        [DataMember] public string Day { get; set; }
        [DataMember] public string Time { get; set; }
        [DataMember] public List<SubTask> Steps { get; set; } = new List<SubTask>();

        internal Entry CopyForDetails()
        {
            var copy=(Entry)MemberwiseClone();
            copy.Steps=Steps.ConvertAll(step=>new SubTask { Text=step.Text, Done=step.Done });
            return copy; // Files and Photos are replaced on change, never edited in place.
        }
    }

    [DataContract]
    public sealed class Notebook
    {
        [DataMember(IsRequired = true)] public List<Entry> Items { get; set; } = new List<Entry>();
        [DataMember] public string Draft { get; set; } = "";
        private PhotoList draftPhotos;
        internal PhotoRef[] DraftPhotos { get => draftPhotos.All; set => draftPhotos.All = value; }
        [DataMember] public string DraftImage { get => draftPhotos.Name; set => draftPhotos.Name = value; }
        [DataMember(EmitDefaultValue = false)] public string DraftImageOrigin { get => draftPhotos.Origin; set => draftPhotos.Origin = value; }
        [DataMember(EmitDefaultValue = false)] private PhotoRef[] DraftExtraImages { get => draftPhotos.Rest; set => draftPhotos.Rest = value; }
        [DataMember(EmitDefaultValue = false)] public string[] DraftFiles { get; set; }
        [DataMember] public string DraftDay { get; set; }
        [DataMember] public bool Pinned { get; set; }
        [DataMember(EmitDefaultValue = false)] public string Shortcut { get; set; }
        [DataMember(EmitDefaultValue = false)] public bool DisableDock { get; set; }
        [DataMember(EmitDefaultValue = false)] public bool DisableDates { get; set; }
        [DataMember(EmitDefaultValue = false)] public bool CtrlEnter { get; set; }
        [DataMember(EmitDefaultValue = false)] public bool ExitOnClose { get; set; }
        [DataMember(EmitDefaultValue = false)] public double TextSize { get; set; }
        [DataMember(EmitDefaultValue = false)] public double Opacity { get; set; }
        [DataMember(EmitDefaultValue = false)] public string Theme { get; set; }
        [DataMember(EmitDefaultValue = false)] public string AccentColor { get; set; }
        [DataMember(EmitDefaultValue = false)] public bool AutoBackup { get; set; }
        internal Notebook CopySettings() => (Notebook)MemberwiseClone();
        [DataMember(EmitDefaultValue = false)] public string DockEdge { get; set; }
        [DataMember] public double Width { get; set; } = 402;
        [DataMember] public double Height { get; set; } = 502;
        // Height is the last window geometry. Only an explicit vertical drag sets this preference.
        [DataMember(EmitDefaultValue = false)] public double? ManualHeight { get; set; }

        // DataContractJsonSerializer skips property initializers when loading older files.
        [OnDeserializing]
        private void SetDefaults(StreamingContext context)
        {
            Width = 402;
            Height = 502;
        }

        // JSON has no NaN. Keep the default window location as null on disk.
        [DataMember(Name = "Left")] private double? savedLeft;
        [DataMember(Name = "Top")] private double? savedTop;
        public double Left
        {
            get { return savedLeft ?? double.NaN; }
            set { savedLeft = double.IsNaN(value) ? (double?)null : value; }
        }
        public double Top
        {
            get { return savedTop ?? double.NaN; }
            set { savedTop = double.IsNaN(value) ? (double?)null : value; }
        }
    }

    public sealed partial class LocalStore
    {
        private readonly string folder, primary, backup;
        private bool loaded, preservePrimary;
        private readonly DataContractJsonSerializer json = new DataContractJsonSerializer(
            typeof(Notebook), new DataContractJsonSerializerSettings
            {
                DateTimeFormat = new DateTimeFormat("o", CultureInfo.InvariantCulture)
                {
                    DateTimeStyles = DateTimeStyles.RoundtripKind
                }
            });

        public string Warning { get; private set; } = "";

        public LocalStore(string folder)
        {
            this.folder = Directory.CreateDirectory(folder).FullName;
            primary = Path.Combine(this.folder, "notebook.json");
            backup = Path.Combine(this.folder, "notebook.bak");
        }

        public string ImagePath(string name)
        {
            if (name == null || name.Length != 36 || !name.EndsWith(".png", StringComparison.Ordinal)
                || !Guid.TryParseExact(name.Substring(0, 32), "N", out _))
                throw new ArgumentException("附件名称无效。", nameof(name));
            return Path.Combine(folder, name);
        }

        public string AddImage(byte[] pngBytes)
        {
            if (pngBytes == null || pngBytes.Length == 0)
                throw new ArgumentException("图片内容为空。", nameof(pngBytes));
            string name = Guid.NewGuid().ToString("N") + ".png";
            var path=ImagePath(name);
            var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            try
            {
                using (file)
                {
                    file.Write(pngBytes, 0, pngBytes.Length);
                    file.Flush(true);
                }
            }
            catch
            {
                try { File.Delete(path); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                throw;
            }
            return name;
        }

        private void ValidateAttachments(PhotoRef[] photos, string[] files)
        {
            foreach (var photo in photos)
            {
                if (photo == null || (photo.Origin != null && !ReferenceParser.IsDrivePath(photo.Origin)))
                    throw new InvalidDataException("图片引用无效。");
                ImagePath(photo.Name);
            }
            if (files != null && (files.Length == 0 || Array.Exists(files,p=>!ReferenceParser.IsDrivePath(p))))
                throw new InvalidDataException("文件路径无效。");
        }

        private void Validate(Notebook book)
        {
            if (book == null || book.Items == null || !(book.Width > 0) || !(book.Height > 0)
                || double.IsInfinity(book.Width) || double.IsInfinity(book.Height)
                || (book.ManualHeight.HasValue && (!(book.ManualHeight > 0) || double.IsInfinity(book.ManualHeight.Value)))
                || double.IsInfinity(book.Left) || double.IsInfinity(book.Top))
                throw new InvalidDataException("待办文件结构无效。");
            ValidateAttachments(book.DraftPhotos,book.DraftFiles);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (Entry item in book.Items)
            {
                if (item == null || string.IsNullOrWhiteSpace(item.Id) || !ids.Add(item.Id))
                    throw new InvalidDataException("待办条目无效。");
                ValidateAttachments(item.Photos,item.Files);
                if (item.RemoteFiles!=null && Array.Exists(item.RemoteFiles,f=>!SyncModel.ValidFile(f)))
                    throw new InvalidDataException("其他设备的文件信息无效。");
            }
        }

        private Notebook Read(string path)
        {
            try
            {
                // A daily snapshot may still be reading the previous version during an atomic save.
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                {
                    var book = (Notebook)json.ReadObject(file);
                    Validate(book);
                    book.Draft = book.Draft ?? "";
                    // The array order records the user's drag-and-drop order.
                    foreach (var item in book.Items)
                    {
                        item.Text = item.Text ?? "";
                        if (item.Steps == null) item.Steps = new List<SubTask>();
                        else item.Steps.RemoveAll(step => step == null || string.IsNullOrWhiteSpace(step.Text));
                    }
                    return book;
                }
            }
            catch (FileNotFoundException) { return null; }
            catch (Exception ex) when (ex is SerializationException || ex is XmlException
                || ex is FormatException || ex is ArgumentException || ex is OverflowException)
            {
                throw new InvalidDataException("待办文件无法读取，原文件已保留。", ex);
            }
        }

        public Notebook Load()
        {
            loaded = false;
            preservePrimary = false;
            Warning = "";
            Notebook book;
            try { book = Read(primary); }
            catch (InvalidDataException)
            {
                preservePrimary = true;
                book = null;
            }
            if (book == null)
            {
                book = Read(backup);
                if (book != null)
                    Warning = "已从上一份备份恢复，最近的更改可能丢失。";
                else if (preservePrimary)
                    throw new InvalidDataException("待办文件损坏且没有备份，原文件已保留。");
                else
                    book = new Notebook();
            }
            loaded = true;
            return book;
        }

        public void Save(Notebook book)
        {
            if (!loaded) Load();
            Validate(book);
            string temp = primary + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                {
                    json.WriteObject(file, book);
                    file.Flush(true);
                }
                if (!File.Exists(primary))
                    File.Move(temp, primary);
                else
                {
                    // A recovered notebook must not replace its last good backup with damaged data.
                    string previous = preservePrimary ? primary + "." + Guid.NewGuid().ToString("N") + ".damaged" : backup;
                    File.Replace(temp, primary, previous);
                }
                preservePrimary = false;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
