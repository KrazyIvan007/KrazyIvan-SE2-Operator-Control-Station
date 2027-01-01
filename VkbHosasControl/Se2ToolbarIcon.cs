using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VkbHosasControl;

internal static class Se2ToolbarIcon
{
    // Keen cooks many PNG-named files to DDS DX10 RGBA8 sRGB. The first
    // mip is the native artwork. Leave the rest of the chain on disk.
    internal static BitmapSource? Read(string path,int size)
    {
        if (string.IsNullOrEmpty(path) || path.Length>1024 || !Path.IsPathFullyQualified(path) ||
            path[1]!=':' || Path.GetExtension(path).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg" or ".bmp" or ".dds")) return null;
        using var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length is <4 or >16777216) return null;
        using var reader=new BinaryReader(stream);
        if (reader.ReadUInt32()==0x20534444)
        {
            if (stream.Length<148 || reader.ReadUInt32()!=124) return null;
            var flags=reader.ReadInt32();
            int h=reader.ReadInt32(), w=reader.ReadInt32(), pitch=reader.ReadInt32();
            if (w is <1 or >2048 || h is <1 or >2048) return null;
            stream.Position=84;
            if (reader.ReadUInt32()!=0x30315844) return null;
            stream.Position=128;
            int format=reader.ReadInt32();
            if (format is not (28 or 29 or 87 or 91)) return null;
            if ((flags&8)==0) pitch=w*4;
            if (pitch<w*4 || pitch>16384 || stream.Length-148<(long)pitch*h) return null;
            stream.Position=148;
            var pixels=reader.ReadBytes(h*pitch);
            if (pixels.Length!=h*pitch) return null;
            if (format is 28 or 29)
                for (int y=0;y<h;y++)
                    for (int i=y*pitch;i<y*pitch+w*4;i+=4)
                        (pixels[i],pixels[i+2])=(pixels[i+2],pixels[i]);
            BitmapSource image=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,pitch);
            if (w>size) image=new TransformedBitmap(image,new ScaleTransform((double)size/w,(double)size/w));
            image.Freeze();
            return image;
        }
        stream.Position=0;
        var standard=new BitmapImage();
        standard.BeginInit();
        standard.CacheOption=BitmapCacheOption.OnLoad;
        standard.DecodePixelWidth=size;
        standard.StreamSource=stream;
        standard.EndInit();
        standard.Freeze();
        return standard;
    }
}
