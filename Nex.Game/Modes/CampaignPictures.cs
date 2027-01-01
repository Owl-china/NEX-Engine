#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Nex.Engine;
using static Nex.App.OpsCanvas;
using Cell=Nex.App.OrbitalConsole.Cell;
using Ink=(byte R,byte G,byte B);

namespace Nex.App;

internal static class CampaignPictures
{
    // Decode once off the UI thread. Only the rendering thread creates the GPU texture.
    private static readonly string directory=Path.Combine(AppContext.BaseDirectory,"Assets","Interface","Orbit");
    private sealed class Sheet(string name,int width,int height)
    {
        private Task<DecodedImage?>? pending;
        internal Texture? Texture {get;private set;}
        private bool uploaded;
        internal void Warm(){if(!uploaded)pending??=Task.Run(Decode);}
        private DecodedImage? Decode()
        {
            try
            {
                var data=PngDecoder.Decode(Path.Combine(directory,name));
                return data.Width==width&&data.Height==height?data:null;
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
            {return null;}
        }
        internal void Upload()
        {
            if(uploaded||pending is not {IsCompleted:true} task)return;
            uploaded=true;
            pending=null;
            if(task.IsCompletedSuccessfully&&task.Result is {} image)
                Texture=Nex.Engine.Texture.FromLinearPixels(image.Width,image.Height,image.Rgba);
        }
    }
    private static readonly Sheet primary=new("missions.png",3840,1728);
    private static readonly Sheet photos=new("missions-gallery.png",3200,2880);
    private static readonly int[] counts=ReadCounts();
    private static int[] ReadCounts()
    {
        var result=new int[29];
        try
        {
            var lines=File.ReadAllLines(Path.Combine(directory,"missions-gallery.txt"));
            for(int i=0;i<Math.Min(lines.Length,result.Length);i++)
                if(int.TryParse(lines[i],out int n))result[i]=Math.Clamp(n,0,4);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
        return result;
    }
    internal static void Warm(){primary.Warm();photos.Warm();}
    internal static int Count(int tile)=>tile<0||tile>=counts.Length?0:1+(photos.Texture==null?0:counts[tile]);
    internal static void UploadReady(){primary.Upload();photos.Upload();}
    internal static int Tile(ConsoleProfile config,string code)=>
        int.TryParse(config.CampaignPhotos?.ReadString(code),out int n)&&n is >=1 and <=29?n-1:-1;

    internal static bool Draw(OpsCanvas g,int tile,Cell box,bool satellite=false,float alpha=1,float fullHeight=0,int page=0,
        float magnification=1,float shiftX=0,float shiftY=0)
    {
        if(g.Labels!=null||tile<0||box.H<1||box.W<1)return false;
        UploadReady();
        bool extra=!satellite&&page>0&&page<Count(tile);
        var texture=extra?photos.Texture:primary.Texture;
        if(texture==null)return false;
        int col=extra?(tile*4+page-1)%10:tile%5*2+(satellite?1:0);
        int row=extra?(tile*4+page-1)/10:tile/5;
        float tw=extra?320:384,th=tw*.75f;
        float h=Math.Max(box.H,fullHeight),k=Math.Min((tw-2)/box.W,(th-2)/h);
        k/=Math.Max(1,magnification);
        float w=box.W*k;
        float u=Math.Clamp((tw-w)/2+shiftX*k,1,Math.Max(1,tw-w-1));
        float v=Math.Clamp((th-h*k)/2+shiftY*k,1,Math.Max(1,th-h*k-1));
        g.R.DrawRegion(texture,col*tw+u,row*th+v,
            w,box.H*k,box.X*g.S,box.Y*g.S,box.W*g.S,box.H*g.S,g.Opacity*alpha);
        return true;
    }

    internal static void Diamond(OpsCanvas g,float x,float y,float r,Ink color,float alpha,bool filled)
    {
        if(g.Labels!=null)return;
        for(int i=-1;i<=1;i+=2)
        {
            if(filled)OrbitalArt.Tri(g,x-r,y,x,y+i*r,x+r,y,color,alpha);
            else
            {
                g.Line(x-r,y,x,y+i*r,color,alpha,1.25f);
                g.Line(x+r,y,x,y+i*r,color,alpha,1.25f);
            }
        }
    }
}

internal sealed class CampaignStars
{
    private readonly HashSet<string> entries=new(StringComparer.OrdinalIgnoreCase);
    private readonly string path;
    internal CampaignStars(string? file=null)
    {
        path=file??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NexEngine","Beta","mission-stars.txt");
        try {if(File.Exists(path))entries.UnionWith(File.ReadLines(path));}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
    }
    internal bool Has(string code)=>entries.Contains(code);
    internal void Toggle(string code)
    {
        if(!entries.Add(code))entries.Remove(code);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllLines(path+".tmp",entries);
            File.Move(path+".tmp",path,true);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){} // Retain session stars.
    }
}
#endif
