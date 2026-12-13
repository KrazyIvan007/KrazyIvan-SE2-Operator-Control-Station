using System.Windows.Media.Imaging;

namespace VkbHosasControl;

internal static class HardwarePhoto
{
    internal static BitmapImage Load(string name)
    {
        string assembly = typeof(HardwarePhoto).Assembly.GetName().Name!;
        var location = new Uri($"pack://application:,,,/{assembly};component/Assets/{Uri.EscapeDataString(name)}.jpg");
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = location;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
