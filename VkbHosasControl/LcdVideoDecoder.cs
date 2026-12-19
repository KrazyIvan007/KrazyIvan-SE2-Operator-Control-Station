using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VkbHosasControl;

// Use the Windows Media Foundation source reader on a worker. Seeking a MediaPlayer
// for every frame repeats keyframes and doesn't guarantee that a seek has completed.
internal static class LcdVideoDecoder
{
    private const int Video = -4, All = -2;
    private static readonly Guid Processing = new("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");
    private static readonly Guid Major = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid Subtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid VideoTrack = new("73646976-0000-0010-8000-00aa00389b71");
    private static readonly Guid Rgb32 = new("00000016-0000-0010-8000-00aa00389b71");
    private static readonly Guid FrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d");
    private static readonly Guid Stride = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");

    internal static string[] Decode(string path, double start, int rate, int count,
        int width, int height, bool crop, Func<BitmapSource,string> store,
        CancellationToken cancel, IProgress<int>? progress = null)
    {
        if (!File.Exists(path) || count is < 2 or > 96 || rate is < 1 or > 24 ||
            width is < 1 or > 512 || height is < 1 or > 512 || !double.IsFinite(start) || start < 0)
            throw new InvalidDataException("Check the video file, start position and LCD size.");
        MFStartup(0x20070, 0);
        Attributes? options = null;
        MediaType? requested = null, actual = null;
        Reader? reader = null;
        try
        {
            MFCreateAttributes(out options, 1);
            options.SetUInt32(Processing, 1);
            MFCreateSourceReaderFromURL(path, options, out reader);
            reader.Select(All, false);
            reader.Select(Video, true);
            MFCreateMediaType(out requested);
            ((Attributes)requested).SetGuid(Major, VideoTrack);
            ((Attributes)requested).SetGuid(Subtype, Rgb32);
            reader.SetType(Video, 0, requested);
            reader.GetTypeForStream(Video, out actual);
            var format = (Attributes)actual;
            format.GetUInt64(FrameSize, out ulong size);
            int w = (int)(size >> 32), h = (int)(uint)size;
            if (w is < 1 or > 8192 || h is < 1 or > 8192 || w * h > 33554432)
                throw new InvalidDataException("Video dimensions exceed the LCD decoder limit.");
            if (format.GetUInt32(Stride, out int stride) < 0) stride = -4 * w;
            long origin = TimeSpan.FromSeconds(start).Ticks;
            bool first = true;
            byte[] pixels = new byte[4 * w * h];
            var frames = new string[count];
            int n = 0;
            long Due() => origin + (long)n * TimeSpan.TicksPerSecond / rate;
            // A single seek can land on a preceding keyframe. Select samples by
            // timestamp, so native 24 fps clips keep every frame in order.
            for (int reads = 0; n < count && reads < 30000; reads++)
            {
                cancel.ThrowIfCancellationRequested();
                reader.Read(Video, 0, out _, out int flags, out long time, out var sample);
                try
                {
                    if ((flags & (1 | 16 | 32)) != 0)
                        throw new InvalidDataException("The video track changed format during capture.");
                    if (sample != null)
                    {
                        // An MP4 may start with a decode offset (two frames in
                        // Orbital Survey). The UI playhead starts at frame one.
                        if (first)
                        {
                            first = false;
                            origin += time;
                            if (start > 0)
                            {
                                reader.Seek(Guid.Empty, new Position { Type = 20, Value = Math.Max(0,origin) });
                                continue;
                            }
                        }
                        if (sample.GetDuration(out long duration) < 0 || duration <= 0) duration = 1;
                        long end = time + duration;
                        if (Due() < end - 1000 || Due() <= time + 1000)
                        {
                            sample.GetBuffer(out var buffer);
                            try { Copy(buffer, pixels, w, h, stride); }
                            finally { Release(buffer); }
                            string id = store(Scale(pixels, w, h, width, height, crop));
                            do { frames[n++] = id; } while (n < count && Due() < end - 1000);
                            progress?.Report(n);
                        }
                    }
                    if ((flags & 2) != 0) break;
                }
                finally { Release(sample); }
            }
            if (n != count) throw new InvalidDataException($"Decoded {n} of {count} frames. Move the playhead earlier or shorten the loop.");
            return frames;
        }
        finally
        {
            Release(actual);
            Release(requested);
            Release(reader);
            Release(options);
            MFShutdown();
        }
    }

    private static void Copy(Buffer buffer, byte[] pixels, int w, int h, int stride)
    {
        int line = 4 * w;
        var plane = buffer as Plane;
        nint top;
        if (plane != null) plane.Lock2D(out top, out stride);
        else
        {
            buffer.Lock(out top, out _, out int length);
            if ((h - 1L) * Math.Abs((long)stride) + line > length)
            {
                buffer.Unlock();
                throw new InvalidDataException("Incomplete video sample.");
            }
            if (stride < 0) top -= (h - 1) * stride;
        }
        try
        {
            if (Math.Abs((long)stride) < line || Math.Abs((long)stride) * h > int.MaxValue)
                throw new InvalidDataException("Invalid video row size.");
            if (line == stride) Marshal.Copy(top, pixels, 0, pixels.Length);
            else for (int y = 0; y < h; y++) Marshal.Copy(top + y * stride, pixels, y * line, line);
        }
        finally { if (plane != null) plane.Unlock2D(); else buffer.Unlock(); }
    }

    private static BitmapSource Scale(byte[] pixels, int w, int h, int width, int height, bool crop)
    {
        var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, pixels, 4 * w);
        double x = (double)width / w, y = (double)height / h;
        double factor = crop ? Math.Max(x,y) : Math.Min(x,y);
        int sw = Math.Max(1,(int)Math.Round(w * factor)), sh = Math.Max(1,(int)Math.Round(h * factor));
        var scaled = new TransformedBitmap(bitmap, new ScaleTransform((double)sw / w, (double)sh / h));
        int cw = Math.Min(scaled.PixelWidth, width), ch = Math.Min(scaled.PixelHeight, height);
        var result = new byte[4 * width * height];
        scaled.CopyPixels(new Int32Rect((scaled.PixelWidth - cw) / 2, (scaled.PixelHeight - ch) / 2, cw, ch),
            result, width * 4, 4 * ((height - ch) / 2 * width + (width - cw) / 2));
        for (int i = 3; i < result.Length; i += 4) result[i] = 255;
        return BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, result, width * 4);
    }

    private static void Release(object? value)
    {
        if (value != null) Marshal.ReleaseComObject(value);
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct Position
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public long Value;
    }

    [DllImport("mfplat.dll", PreserveSig = false)] private static extern void MFStartup(int version, int flags);
    [DllImport("mfplat.dll", PreserveSig = false)] private static extern void MFShutdown();
    [DllImport("mfplat.dll", PreserveSig = false)] private static extern void MFCreateMediaType(out MediaType mediaType);
    [DllImport("mfplat.dll", PreserveSig = false)] private static extern void MFCreateAttributes(out Attributes attrs, int capacity);
    [DllImport("mfreadwrite.dll", PreserveSig = false, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern void MFCreateSourceReaderFromURL(string path, Attributes attrs, out Reader sourceReader);

    // Reserved methods preserve the SDK interface slots. Only called methods
    // are exposed with typed arguments. All other HRESULTs become exceptions.
    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface MediaType { }

    [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Attributes
    {
        void GetItem(); void GetItemType(); void CompareItem(); void Compare();
        [PreserveSig] int GetUInt32(in Guid key, out int value);
        void GetUInt64(in Guid key, out ulong value);
        void GetDouble(); void GetGuid(); void GetStringLength(); void GetString(); void GetAllocatedString();
        void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown();
        void SetItem(); void DeleteItem(); void DeleteAllItems();
        void SetUInt32(in Guid key, int value);
        void SetUInt64(); void SetDouble();
        void SetGuid(in Guid key, in Guid value);
    }

    [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Reader
    {
        void GetSelection();
        void Select(int stream, [MarshalAs(UnmanagedType.Bool)] bool selected);
        void GetNativeType();
        void GetTypeForStream(int stream, out MediaType mediaType);
        void SetType(int stream, nint reserved, MediaType mediaType);
        void Seek(in Guid unit, in Position time);
        void Read(int stream, int controls, out int index, out int flags, out long timestamp, out Sample? sample);
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Sample
    {
        // IMFSample starts with the 30 IMFAttributes methods.
        void GetItem(); void GetItemType(); void CompareItem(); void Compare(); void GetUInt32(); void GetUInt64();
        void GetDouble(); void GetGuid(); void GetStringLength(); void GetString(); void GetAllocatedString();
        void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown();
        void SetItem(); void DeleteItem(); void DeleteAllItems(); void SetUInt32(); void SetUInt64(); void SetDouble();
        void SetGuid(); void SetString(); void SetBlob(); void SetUnknown(); void LockStore(); void UnlockStore();
        void GetCount(); void GetItemByIndex(); void CopyAllItems();
        void GetFlags(); void SetFlags(); void GetTime(); void SetTime();
        [PreserveSig] int GetDuration(out long duration);
        void SetDuration(); void GetBufferCount(); void GetBufferByIndex();
        void GetBuffer(out Buffer buffer);
    }

    [ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Buffer { void Lock(out nint data, out int capacity, out int length); void Unlock(); }

    [ComImport, Guid("7dc9d5f9-9ed9-44ec-9bbf-0600bb589fbb"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Plane { void Lock2D(out nint data, out int pitch); void Unlock2D(); }
}
