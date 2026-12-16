using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Blink
{
    internal static partial class PreviewTest
    {
        static void CheckPreviewSize()
        {
            void Verify(Rect area, int width, int height, double dpi, string name)
            {
                var picture=BitmapSource.Create(width,height,dpi,dpi,PixelFormats.Gray8,null,
                    new byte[width*height],width);
                var preview=p.CreatePicturePreview(picture,area);
                try
                {
                    var bounds=new Rect(preview.Left,preview.Top,preview.Width,preview.Height);
                    Check(preview.WindowStartupLocation==WindowStartupLocation.Manual && area.Contains(bounds) &&
                        (bounds.Width>=area.Width*.8 || bounds.Height>=area.Height*.8),name+" fills the current monitor safely");
                    var image=Match<Image>((DependencyObject)preview.Content,null).Single(i=>i.Source==picture);
                    Check(image.Stretch==Stretch.Uniform && image.StretchDirection==StretchDirection.Both &&
                        (preview.ResizeMode==ResizeMode.CanResize || preview.ResizeMode==ResizeMode.CanResizeWithGrip),
                        name+" fits the original image at any window size");
                }
                finally { preview.Close(); }
            }

            var primary=new Rect(0,0,1440,900);
            Verify(primary,1920,1080,96,"landscape preview");
            Verify(primary,120,80,240,"small high-DPI preview");
            Verify(new Rect(-800,-120,800,540),540,1200,96,"portrait preview on a secondary monitor");
        }
    }
}
