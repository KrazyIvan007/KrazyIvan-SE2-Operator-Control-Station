using System.IO;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ocs.Lcd;

namespace VkbHosasControl;

// Format with the same WPF RTF reader as the notebook. A single page is shared
// among the linked panels with that aspect ratio. Nothing is written to disk.
internal sealed class LinkedNotePages(byte[] body, string plain)
{
    private readonly Dictionary<NoteSize, Sheet> sheets = [];
    private sealed class Sheet
    {
        internal DocumentPaginator? Paginator;
        internal int Index;
        internal long Due;
        internal NotePage? Page;
    }

    internal NoteText Update(NoteSource source,IEnumerable<NoteSize> sizes,long now)
    {
        var active = sizes.Where(s=>s!=default).Distinct().Take(NotePage.MaxSizes).ToArray();
        foreach (var stale in sheets.Keys.Except(active).ToArray()) sheets.Remove(stale);
        var pages = new List<NotePage>();
        // Never show the part of a document excluded by the text feed limit.
        if (plain.Length>0 && !plain.EndsWith("\n… [continued in OCS]",StringComparison.Ordinal))
        foreach (var size in active)
        {
            if (!sheets.TryGetValue(size,out var sheet)) sheets[size] = sheet = new();
            if (now>=sheet.Due)
            {
                try
                {
                    sheet.Paginator ??= Open(size);
                    var page=sheet.Paginator.GetPage(sheet.Index);
                    if (page==DocumentPage.Missing && sheet.Index!=0)
                    {
                        sheet.Index=0;
                        page=sheet.Paginator.GetPage(0);
                    }
                    if (page==DocumentPage.Missing) throw new InvalidDataException("No note page.");
                    sheet.Page=Rasterize(page,size);
                    sheet.Index++;
                    sheet.Due=sheet.Paginator.IsPageCountValid && sheet.Paginator.PageCount==1
                        ? long.MaxValue : now+10000;
                }
                catch (Exception)
                {
                    // The readable native text remains live if formatting is unavailable.
                    sheet.Page=null;
                    sheet.Due=long.MaxValue;
                }
            }
            if (sheet.Page!=null) pages.Add(sheet.Page);
        }
        return new(source,plain,pages.Count==0 ? null : pages.ToArray());
    }

    private DocumentPaginator Open(NoteSize size)
    {
        var doc=new FlowDocument { FontFamily=new FontFamily("Segoe UI"),FontSize=16,
            Foreground=new SolidColorBrush(Color.FromRgb(23,42,64)) };
        using var input=new MemoryStream(body,false);
        PersonalNotes.ReadRtf(doc,input);
        doc.PagePadding=new Thickness(10);
        doc.ColumnWidth=size.Width;
        doc.IsColumnWidthFlexible=false;
        var paginator=((IDocumentPaginatorSource)doc).DocumentPaginator;
        if (paginator is DynamicDocumentPaginator dynamicPages) dynamicPages.IsBackgroundPaginationEnabled=false;
        paginator.PageSize=new Size(size.Width,size.Height);
        return paginator;
    }

    private static NotePage Rasterize(DocumentPage page,NoteSize size)
    {
        // Budget the same way as Topo Radar. Downsample very dense pages rather
        // than dropping the ends of lines or changing the user's point sizes.
        for (int divisor=1;divisor<=4;divisor*=2)
        {
            int w=size.Width/divisor,h=size.Height/divisor;
            var visual=new DrawingVisual();
            var rect=new Rect(0,0,w,h);
            using (var dc=visual.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(250,252,254)),null,rect);
                dc.DrawRectangle(new VisualBrush(page.Visual) { ViewboxUnits=BrushMappingMode.Absolute,
                    Viewbox=new Rect(0,0,size.Width,size.Height),Stretch=Stretch.Fill },null,rect);
            }
            var map=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            map.Render(visual);
            var pixels=new int[w*h];
            map.CopyPixels(pixels,w*4,0);
            if (Encode(pixels,w,h) is { } ink) return new(size,w,h,ink);
        }
        throw new InvalidDataException("LCD page too dense.");
    }

    private static byte[]? Encode(int[] pixels,int w,int h)
    {
        using var data=new MemoryStream();
        using var writer=new BinaryWriter(data);
        var prior=new int[w];
        Array.Fill(prior,-1);
        for (int y=0;y<h;y++)
        for (int x=0;x<w;)
        {
            int start=x, pixel=pixels[y*w+x++];
            while (x<w && pixels[y*w+x]==pixel) x++;
            if ((pixel&0xffffff)==NotePage.Paper) continue;
            int index=prior[start];
            if (index>=0 && y>0 && pixels[(y-1)*w+start]==pixel)
            {
                var b=data.GetBuffer();
                int top=b[index+2]+256*b[index+3], width=b[index+4]+256*b[index+5], height=b[index+6]+256*b[index+7];
                if (top+height==y && width==x-start)
                {
                    b[index+6]=(byte)(height+1);
                    b[index+7]=(byte)((height+1)>>8);
                    continue;
                }
            }
            if (data.Length>=NotePage.MaxRuns*NotePage.Stride) return null;
            prior[start]=(int)data.Length;
            writer.Write((ushort)start);
            writer.Write((ushort)y);
            writer.Write((ushort)(x-start));
            writer.Write((ushort)1);
            writer.Write((byte)(pixel>>16));
            writer.Write((byte)(pixel>>8));
            writer.Write((byte)pixel);
        }
        return data.ToArray();
    }
}
