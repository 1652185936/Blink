using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;

namespace Blink
{
    internal static class Mascot
    {
        internal static Stream OpenIcon() => typeof(Mascot).Assembly.GetManifestResourceStream("Blink.ico");

        // The icon switches to the full body above 32 px. Keep a crisp portrait for scaled displays.
        internal static readonly BitmapSource Flight = ReadFrame("Blink.ico",128);
        internal static readonly BitmapSource Face = ReadFrame("Zhazha-face.png",96);

        private static BitmapSource ReadFrame(string resource, int size)
        {
            using (var data = typeof(Mascot).Assembly.GetManifestResourceStream(resource))
            {
                var icon = BitmapDecoder.Create(data, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                var frame = icon.Frames.First(f => f.PixelWidth == size);
                frame.Freeze();
                return frame;
            }
        }
    }
}
