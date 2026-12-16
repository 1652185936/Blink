using System;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Blink
{
    internal static class ClipboardPictures
    {
        // Prefer the original PNG (including alpha) over Windows' synthesized bitmaps.
        static readonly string DibV5 = DataFormats.GetDataFormat(17).Name; // CF_DIBV5
        static readonly string[] Formats = {
            "PNG", "image/png", DataFormats.FileDrop, "JFIF", "image/jpeg", "image/gif", "image/bmp",
            typeof(BitmapSource).FullName, DibV5, DataFormats.Dib, DataFormats.Bitmap, typeof(System.Drawing.Bitmap).FullName
        };

        static string PicturePath(IDataObject data)
        {
            var files = data.GetData(DataFormats.FileDrop, false) as string[];
            if (files == null || files.Length != 1) return null;
            string path = files[0];
            if (string.IsNullOrEmpty(path) || path.Length < 4 || path[1] != ':' ||
                (path[2] != '\\' && path[2] != '/')) return null;
            if (!((path[0] >= 'a' && path[0] <= 'z') || (path[0] >= 'A' && path[0] <= 'Z')) ||
                path.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".png": case ".jpg": case ".jpeg": case ".bmp": case ".gif": case ".tif": case ".tiff":
                    return new DriveInfo(path.Substring(0,3)).DriveType == DriveType.Network ? null : path;
                default: return null;
            }
        }

        internal static bool CanRead(IDataObject data)
        {
            if (data == null) return false;
            foreach (string name in data.GetFormats(false))
                if (Array.IndexOf(Formats, name) >= 0 && (name != DataFormats.FileDrop || PicturePath(data) != null))
                    return true;
            return false;
        }

        internal static BitmapSource Read(IDataObject data)
        {
            if (data == null) return null;
            var available = data.GetFormats(false);
            foreach (string name in Formats)
            {
                if (Array.IndexOf(available, name) < 0) continue;
                try
                {
                    if (name == DataFormats.FileDrop)
                    {
                        string path = PicturePath(data);
                        if (path == null) continue;
                        using (var file = File.OpenRead(path)) return Decode(file);
                    }
                    var value = data.GetData(name, false);
                    if (value is BitmapSource source) return source;
                    if (value is System.Drawing.Bitmap bitmap)
                    {
                        using (var png = new MemoryStream())
                        {
                            bitmap.Save(png, System.Drawing.Imaging.ImageFormat.Png);
                            png.Position = 0;
                            return Decode(png);
                        }
                    }
                    var stream = value is byte[] bytes ? new MemoryStream(bytes, false) : value as Stream;
                    if (stream == null) continue;
                    long start = stream.CanSeek ? stream.Position : 0;
                    try
                    {
                        if (stream.CanSeek) stream.Position = 0;
                        return name == DibV5 || name == DataFormats.Dib ? DecodeDib(stream) : Decode(stream);
                    }
                    finally { if (stream.CanSeek) stream.Position = start; }
                }
                catch (Exception) { /* A producer may advertise a broken format alongside a valid bitmap. */ }
            }
            return null;
        }

        static BitmapSource Decode(Stream stream)
        {
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            frame.Freeze();
            return frame;
        }

        // CF_DIB starts with BITMAPINFOHEADER. WIC expects an additional 14-byte BMP file header.
        static BitmapSource DecodeDib(Stream dib)
        {
            using (var bmp = new MemoryStream())
            using (var writer = new BinaryWriter(bmp))
            {
                bmp.Position = 14;
                dib.CopyTo(bmp);
                if (bmp.Length < 54) throw new InvalidDataException();
                byte[] raw = bmp.GetBuffer();
                int size = BitConverter.ToInt32(raw, 14);
                int bits = BitConverter.ToUInt16(raw, 28);
                int compression = BitConverter.ToInt32(raw, 30);
                int colors = BitConverter.ToInt32(raw, 46);
                if (size < 40 || colors < 0) throw new InvalidDataException();
                if (colors == 0 && bits <= 8) colors = 1 << bits;
                int masks = size == 40 && compression == 3 ? 12 : 0; // BI_BITFIELDS
                int pixels = checked(14 + size + masks + colors * 4);
                if (pixels >= bmp.Length) throw new InvalidDataException();
                bmp.Position = 0;
                writer.Write((ushort)0x4D42);
                writer.Write((int)bmp.Length);
                writer.Write(0);
                writer.Write(pixels);
                bmp.Position = 0;
                return Decode(bmp);
            }
        }
    }
}
