using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;

namespace Blink
{
    internal static class Mascot
    {
        internal static Stream OpenIcon() => typeof(Mascot).Assembly.GetManifestResourceStream("Blink.ico");

        // Use the same artwork for the in-app illustrations without shipping separate PNG files.
        internal static readonly BitmapSource Flight = ReadFrame(128);
        internal static readonly BitmapSource Face = ReadFrame(32);

        private static BitmapSource ReadFrame(int size)
        {
            using (var data = OpenIcon())
            {
                var icon = new IconBitmapDecoder(data, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                var frame = icon.Frames.First(f => f.PixelWidth == size);
                frame.Freeze();
                return frame;
            }
        }
    }
}
