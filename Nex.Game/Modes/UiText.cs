using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
#if NEX_BETA
using System.Threading.Tasks;
#endif
using Nex.Engine;

namespace Nex.App;

/// <summary>
/// 运行时文字渲染：用 GDI 把字符串画进 32 位 DIB，再转成纹理缓存起来。
/// 引擎本身没有字体系统，主菜单与征服模式的界面文字靠这里生成，
/// 这样不必为每个汉字手绘 16×16 点阵，也能显示任意中文。
/// </summary>
internal static class UiText
{
    private readonly record struct TextKey(string Text, int PixelHeight, int Color, bool Fine);

    private static readonly Dictionary<TextKey, Texture> Cache = new();
    private static Texture? _fallback;
#if NEX_BETA
    // Menu labels use one coverage mask for measuring and for all highlight colors.
    // Like the sprite batch, this cache is confined to the render thread.
    private static readonly Queue<TextKey> order=new();
    private static readonly Dictionary<(int Height,bool Fine),Face> fonts=new();
    private static readonly float[] labelXY=new float[8],labelUv=[0,0,1,0,1,1,0,1];
    private static readonly int[] labelTriangles=[0,1,2,0,2,3];
    private static readonly uint[] labelColors=new uint[4];
    internal static void DrawMenu(SpriteRenderer renderer,string text,float x,float y,float height,
        (byte R,byte G,byte B) color,float alpha,bool fine)
    {
        if(alpha<=0||string.IsNullOrEmpty(text))return;
        var mask=Get(text,height,(255,255,255),fine);
        x=MathF.Round(x);y=MathF.Round(y);
        labelXY[0]=labelXY[6]=x;labelXY[1]=labelXY[3]=y;
        labelXY[2]=labelXY[4]=x+mask.Width;labelXY[5]=labelXY[7]=y+mask.Height;
        uint rgba=(uint)(color.R|color.G<<8|color.B<<16)|((uint)Math.Clamp(alpha*255+.5f,0,255)<<24);
        Array.Fill(labelColors,rgba);
        renderer.DrawColoredMesh(labelXY,labelColors,labelTriangles,6,mask,labelUv);
    }
    private static Face GetFace(int pixelHeight,bool fine)
    {
        if(fonts.TryGetValue((pixelHeight,fine),out var face))return face;
        if(fonts.Count>=48)
        {
            using var it=fonts.GetEnumerator();
            if(it.MoveNext()){it.Current.Value.Dispose();fonts.Remove(it.Current.Key);}
        }
        fonts.Add((pixelHeight,fine),face=new Face(pixelHeight,fine));
        return face;
    }
    // Snapshot only the missing keys on the render thread. A worker owns its font,
    // device context and DIB from creation through disposal. Its only output is RGBA.
    internal static Task<Action>? PrepareMasks(IEnumerable<(string Text,float Size,bool Fine)> labels)
    {
        var missing=new HashSet<TextKey>();
        foreach(var (text,size,fine) in labels)
        {
            var key=new TextKey(text,Height(size),0xffffff,fine);
            if(text.Length!=0 && !Cache.ContainsKey(key))missing.Add(key);
        }
        if(missing.Count==0)return null;
        return Task.Run<Action>(()=>
        {
            var pixels=new List<(TextKey Key,DecodedImage Image)>(missing.Count);
            var faces=new Dictionary<(int,bool),Face>();
            try
            {
                foreach(var key in missing)
                {
                    int px=key.Fine?key.PixelHeight*2:key.PixelHeight;
                    var id=(px,key.Fine);
                    if(!faces.TryGetValue(id,out var face))faces[id]=face=new Face(px,key.Fine);
                    if(face.Rasterize(key.Text,px,key.Fine,(255,255,255)) is {} image)
                        pixels.Add((key,image));
                }
            }
            finally {foreach(var face in faces.Values)face.Dispose();}
            // The foreground may have rendered one of these labels in the meantime.
            return ()=>
            {
                foreach(var (key,img) in pixels)
                    if(!Cache.ContainsKey(key))Store(key,Texture.FromPixels(img.Width,img.Height,img.Rgba));
            };
        });
    }
    internal static void ReleaseFonts()
    {
        foreach(var font in fonts.Values)font.Dispose();
        fonts.Clear();
    }

    // Keep the font selected between calls. Re-selecting a CJK font into a fresh DC for
    // every label repeatedly resolves the same physical font and character repertoire.
    private sealed class Face : IDisposable
    {
        private readonly IntPtr dc,font,oldFont;
        private IntPtr bitmap,original,bits;
        private int stride,lines;
        private byte[] clear=[],scratch=[];
        internal Face(int px,bool fine)
        {
            dc=Gdi.CreateCompatibleDC(IntPtr.Zero);
            if(dc==IntPtr.Zero)return;
            font=Gdi.CreateFontW(-px,0,0,0,fine?500:600,0,0,0,1,0,0,4,0,"Microsoft YaHei");
            if(font==IntPtr.Zero)return;
            oldFont=Gdi.SelectObject(dc,font);
            Gdi.SetBkMode(dc,1);
            Gdi.SetTextColor(dc,0x00ffffff);
        }
        private bool EnsureSize(int w,int h)
        {
            if(stride>=w*4&&lines>=h&&bitmap!=IntPtr.Zero)return true;
            int width=Math.Max(stride/4,Math.Max(512,(w+255)&~255));
            int height=Math.Max(lines,(h+15)&~15);
            var info=new Gdi.BitmapInfo
            {
                Header=new Gdi.BitmapInfoHeader
                {
                    Size=(uint)Marshal.SizeOf<Gdi.BitmapInfoHeader>(),Width=width,Height=-height,
                    Planes=1,BitCount=32
                }
            };
            var next=Gdi.CreateDIBSection(dc,ref info,0,out var ptr,IntPtr.Zero,0);
            if(next==IntPtr.Zero)return false;
            var prior=Gdi.SelectObject(dc,next);
            if(prior==IntPtr.Zero){Gdi.DeleteObject(next);return false;}
            if(bitmap==IntPtr.Zero)original=prior;
            else Gdi.DeleteObject(bitmap);
            bitmap=next;bits=ptr;stride=width*4;lines=height;
            clear=new byte[checked(stride*height)];scratch=new byte[clear.Length];
            return true;
        }
        internal DecodedImage? Rasterize(string text,int px,bool fine,(byte R,byte G,byte B) color)
        {
            if(oldFont==IntPtr.Zero||!Gdi.GetTextExtentPoint32W(dc,text,text.Length,out var size))return null;
            int padding=Math.Max(fine?4:2,px/10);
            int w=Math.Max(1,size.Width+padding*2),h=Math.Max(1,size.Height+padding);
            if(!EnsureSize(w,h))return null;
            int bytes=checked(stride*h);
            Marshal.Copy(clear,0,bits,bytes);
            if(!Gdi.TextOutW(dc,padding,fine?2:1,text,text.Length)||!Gdi.GdiFlush())return null;
            Marshal.Copy(bits,scratch,0,bytes);
            int width=fine?(w+1)/2:w,height=fine?(h+1)/2:h;
            byte[] rgba=new byte[checked(width*height*4)];
            int Coverage(int p)=>Math.Max(scratch[p+2],Math.Max(scratch[p+1],scratch[p]));
            int scale=fine?2:1;
            for(int y=0,k=0;y<height;y++)
            for(int x=0;x<width;x++,k+=4)
            {
                int p=(y*stride+x*4)*scale;
                int a=Coverage(p);
                if(fine)
                {
                    if(x*2+1<w)a+=Coverage(p+4);
                    if(y*2+1<h)
                    {
                        a+=Coverage(p+stride);
                        if(x*2+1<w)a+=Coverage(p+stride+4);
                    }
                    a=(a+2)>>2;
                }
                rgba[k]=color.R;rgba[k+1]=color.G;rgba[k+2]=color.B;rgba[k+3]=(byte)a;
            }
            return new DecodedImage(width,height,rgba);
        }
        public void Dispose()
        {
            if(dc==IntPtr.Zero)return;
            if(original!=IntPtr.Zero)Gdi.SelectObject(dc,original);
            if(oldFont!=IntPtr.Zero)Gdi.SelectObject(dc,oldFont);
            if(bitmap!=IntPtr.Zero)Gdi.DeleteObject(bitmap);
            if(font!=IntPtr.Zero)Gdi.DeleteObject(font);
            Gdi.DeleteDC(dc);
        }
    }
#endif

    /// <summary>在指定位置画一行文字，左上角对齐；pixelHeight 是字符高度（像素）。</summary>
    public static void Draw(SpriteRenderer renderer, string text, float left, float top,
        float pixelHeight, (byte R, byte G, byte B) color, float alpha = 1f, bool fine = false)
    {
        if (string.IsNullOrEmpty(text))
            return;

        var texture = Get(text, pixelHeight, color, fine);
        renderer.Draw(texture, MathF.Round(left), MathF.Round(top), texture.Width, texture.Height, alpha);
    }

    /// <summary>测量一行文字绘制后的像素尺寸，供面板排版使用。</summary>
    public static (float Width, float Height) Measure(string text, float pixelHeight, bool fine = false)
    {
        if (string.IsNullOrEmpty(text))
            return (0f, pixelHeight);

        var texture = Get(text, pixelHeight, (255, 255, 255), fine);
        return (texture.Width, texture.Height);
    }

    private static int Height(float px)=>Math.Clamp((int)MathF.Round(px),8,160);
    private static Texture Get(string text, float pixelHeight, (byte R, byte G, byte B) color, bool fine)
    {
        var height = Height(pixelHeight);
        var key = new TextKey(text, height, color.R << 16 | color.G << 8 | color.B, fine);

        if (Cache.TryGetValue(key, out var cached))
            return cached;

        return Store(key,Render(text, fine ? 2*height : height, color, fine));
    }

    private static Texture Store(TextKey key,Texture texture)
    {
#if NEX_BETA
        // 滚动浏览上万条素材时限制 GDI 字符串纹理占用。
        if(Cache.Count>=1024&&Cache.Remove(order.Dequeue(),out var old)&&!ReferenceEquals(old,_fallback))
            old.Dispose();
        order.Enqueue(key);
#endif
        Cache[key] = texture;
        return texture;
    }

    /// <summary>
    /// 两遍绘制：先用内存 DC 与目标字体测出文字宽度，再建同尺寸的顶向下 DIB，
    /// 用透明背景把文字画上去。像素的亮度就是抗锯齿覆盖率，直接当透明度用。
    /// </summary>
    private static Texture Render(string text, int pixelHeight, (byte R, byte G, byte B) color, bool fine)
    {
#if NEX_BETA
        return GetFace(pixelHeight,fine).Rasterize(text,pixelHeight,fine,color) is {} img
            ? Texture.FromPixels(img.Width,img.Height,img.Rgba) : Fallback;
#else
        var hdc = IntPtr.Zero;
        var font = IntPtr.Zero;
        var bitmap = IntPtr.Zero;
        var previousFont = IntPtr.Zero;
        var previousBitmap = IntPtr.Zero;

        try
        {
            hdc = Gdi.CreateCompatibleDC(IntPtr.Zero);
            if (hdc == IntPtr.Zero)
                return Fallback;

            font = Gdi.CreateFontW(-pixelHeight, 0, 0, 0, fine ? 500 : 600, 0, 0, 0,
                1, 0, 0, 4, 0, "Microsoft YaHei");
            if (font == IntPtr.Zero)
                return Fallback;

            previousFont = Gdi.SelectObject(hdc, font);
            Gdi.GetTextExtentPoint32W(hdc, text, text.Length, out var size);

            var padding = Math.Max(fine ? 4 : 2, pixelHeight / 10);
            var width = Math.Max(1, size.Width + padding * 2);
            var height = Math.Max(1, size.Height + padding);

            var info = new Gdi.BitmapInfo
            {
                Header = new Gdi.BitmapInfoHeader
                {
                    Size = (uint)Marshal.SizeOf<Gdi.BitmapInfoHeader>(),
                    Width = width,
                    Height = -height, // 负高度表示顶向下，内存首行就是画面顶行
                    Planes = 1,
                    BitCount = 32,
                    Compression = 0,
                },
            };

            bitmap = Gdi.CreateDIBSection(hdc, ref info, 0, out var bits, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero || bits == IntPtr.Zero)
                return Fallback;

            previousBitmap = Gdi.SelectObject(hdc, bitmap);

            Gdi.SetBkMode(hdc, 1); // TRANSPARENT
            Gdi.SetTextColor(hdc, (uint)(color.R | color.G << 8 | color.B << 16));
            Gdi.TextOutW(hdc, padding, fine ? 2 : 1, text, text.Length);

            var raw = new byte[width * height * 4];
            Marshal.Copy(bits, raw, 0, raw.Length);

            // DIB 是 BGRA；把文字颜色归一化后作为 RGB，亮度折算成 alpha
            var maxColor = Math.Max(color.R, Math.Max(color.G, color.B));
            var rgba = new byte[width * height * 4];
            for (var i = 0; i < width * height; i++)
            {
                var b = raw[i * 4];
                var g = raw[i * 4 + 1];
                var r = raw[i * 4 + 2];
                var coverage = Math.Max(r, Math.Max(g, b));
                var alpha = maxColor == 0 ? 0 : Math.Clamp(coverage * 255 / maxColor, 0, 255);

                rgba[i * 4] = color.R;
                rgba[i * 4 + 1] = color.G;
                rgba[i * 4 + 2] = color.B;
                rgba[i * 4 + 3] = (byte)alpha;
            }

            // 小字号按两倍高度排字，只在建缓存时合并覆盖率。最终的字距和着色均使用原生像素。
            if (fine)
            {
                int w=(width+1)/2, h=(height+1)/2;
                var compact=new byte[w*h*4];
                for (int y=0; y<h; y++)
                for (int x=0; x<w; x++)
                {
                    int p=(y*w+x)*4, a=0;
                    for (int j=2*y; j<Math.Min(height,2*y+2); j++)
                    for (int i=2*x; i<Math.Min(width,2*x+2); i++)
                        a+=rgba[(j*width+i)*4+3];
                    (compact[p],compact[p+1],compact[p+2],compact[p+3])=(color.R,color.G,color.B,(byte)((a+2)/4));
                }
                return Texture.FromPixels(w,h,compact);
            }
            return Texture.FromPixels(width, height, rgba);
        }
        catch
        {
            return Fallback;
        }
        finally
        {
            if (hdc != IntPtr.Zero)
            {
                if (previousBitmap != IntPtr.Zero)
                    Gdi.SelectObject(hdc, previousBitmap);
                if (previousFont != IntPtr.Zero)
                    Gdi.SelectObject(hdc, previousFont);

                Gdi.DeleteObject(bitmap);
                Gdi.DeleteObject(font);
                Gdi.DeleteDC(hdc);
            }
        }
#endif
    }

    private static Texture Fallback
    {
        get
        {
            _fallback ??= Texture.FromPixels(1, 1, new byte[] { 255, 255, 255, 0 });
            return _fallback;
        }
    }

    /// <summary>只在这里用到的最小 GDI 绑定，不引用 System.Drawing。</summary>
    private static class Gdi
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct Size
        {
            public int Width;
            public int Height;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BitmapInfoHeader
        {
            public uint Size;
            public int Width;
            public int Height;
            public ushort Planes;
            public ushort BitCount;
            public uint Compression;
            public uint SizeImage;
            public int XPelsPerMeter;
            public int YPelsPerMeter;
            public uint ClrUsed;
            public uint ClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BitmapInfo
        {
            public BitmapInfoHeader Header;
            public uint Colors;
        }

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteDC(IntPtr hdc);
#if NEX_BETA
        [DllImport("gdi32.dll")]
        public static extern bool GdiFlush();
#endif

        [DllImport("gdi32.dll")]
        public static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteObject(IntPtr obj);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr CreateFontW(int height, int width, int escapement, int orientation,
            int weight, uint italic, uint underline, uint strikeOut, uint charSet, uint outPrecision,
            uint clipPrecision, uint quality, uint pitchAndFamily, string faceName);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        public static extern bool GetTextExtentPoint32W(IntPtr hdc, string text, int length, out Size size);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        public static extern bool TextOutW(IntPtr hdc, int x, int y, string text, int length);

        [DllImport("gdi32.dll")]
        public static extern int SetBkMode(IntPtr hdc, int mode);

        [DllImport("gdi32.dll")]
        public static extern uint SetTextColor(IntPtr hdc, uint color);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateDIBSection(IntPtr hdc, ref BitmapInfo info, uint usage,
            out IntPtr bits, IntPtr section, uint offset);
    }
}
