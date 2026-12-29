#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class TemperateView
{
    // 岩岸颜色和热度同属一页。原生投影与镜头无关，开局只生成一次。
    // 细节页沿用 StreamGround 的互斥任务、像素池、优先级和淘汰策略。
    private readonly Dictionary<(int X,int Y),Texture> _bankRoots=new();
    private Dictionary<(int X,int Y),byte[]>? _bankPixels;
    private readonly Dictionary<(int X,int Y),(long Start,Texture? Previous)> _bankFades=new();
    private (int X,int Y) _uploadKey;
    private Texture.GroundUpload? _bankUpload;
    private Texture? _emptyBank;
    private const int BankFadeMs=180;

    private sealed record BankLoad(Dictionary<(int,int),byte[]> Native,Dictionary<(int,int),byte[]> Detail,int Factor);
    private Task<BankLoad>? _bankLoad;
    private bool _bankFailure;

    // 只在进图时等待。首屏沿用实际目标倍率，底层使用完整原生岩岸，包括透明像素和热度层。
    private void PrepareBanks(int x0,int y0,int x1,int y1,int factor)
    {
        if(_bankLoad!=null)return;
        var keys=new List<(int X,int Y)>(_tiles.Keys);
        int roots=keys.Count;
        if(factor>1 && (long)(x1-x0+1)*(y1-y0+1)*W*H*factor*factor*TileBytes<=(long)_quality.CacheMiB*MiB)
        {
            for(int j=y0;j<=y1;j++)
            for(int i=x0;i<=x1;i++)
                if(_tiles.ContainsKey((i,j)))keys.Add((i,j));
        }
        _bankLoad=Task.Run(() =>
        {
            var buffers=new byte[keys.Count][];
            var parallel=new ParallelOptions
            {
                MaxDegreeOfParallelism=GroundBakeWorkers(Environment.ProcessorCount,
                    GC.GetGCMemoryInfo().TotalAvailableMemoryBytes)
            };
            Parallel.For(0,keys.Count,parallel,i=>{
                var (x,y)=keys[i];
                buffers[i]=Bake(x*W,y*H,i<roots?1:factor);
            });
            var pages=new BankLoad(new(roots),new(keys.Count-roots),factor);
            for(int i=0;i<keys.Count;i++)
                (i<roots?pages.Native:pages.Detail).Add(keys[i],buffers[i]);
            return pages;
        });
    }

    private void FinishBanks(int factor)
    {
        var pages=_bankLoad!.Result;
        _bankLoad=null;
        PinBanks(pages.Native);
        if(factor==pages.Factor)
            foreach(var (key,pixels) in pages.Detail)Upload(key,factor,pixels);
    }

    private void RetireBankFades(long now)
    {
        if(_bankFades.Count==0)return;
        _finished.Clear();
        foreach(var (key,entry) in _bankFades)
            if(Stopwatch.GetElapsedTime(entry.Start,now).TotalMilliseconds>=BankFadeMs)_finished.Add(key);
        foreach(var key in _finished)EndBankFade(key);
    }

    internal static bool CanPinBanks(GraphicsQuality quality,int pages,int pixelBytes) =>
        (long)pages*W*H*pixelBytes <= (long)quality.CacheMiB*quality.RootBudgetMultiplier*MiB;

    // 只合并完全相同的透明页。岩簇或热度遮罩的任一分量不同就保留独立纹理。
    internal static bool EmptyBank(ReadOnlySpan<byte> pixels,int colorBytes) =>
        !MemoryMarshal.Cast<byte,uint>(pixels[..colorBytes]).ContainsAnyExcept(VolcanicTerrain.OpenLavaRgba) &&
        !pixels[colorBytes..].ContainsAnyExcept((byte)0);

    private void PinBanks(Dictionary<(int X,int Y),byte[]> pages)
    {
        // 小显存档保留原生像素，显卡只缓存实际访问的区域。
        if(!CanPinBanks(_quality,pages.Count,TileBytes))_bankPixels=new();
        foreach(var (key,pixels) in pages)
        {
            if(EmptyBank(pixels,W*H*4))_bankRoots.Add(key,_emptyBank??=MakeSurface(1,pixels));
            else if(_bankPixels!=null)_bankPixels.Add(key,pixels);
            else _bankRoots.Add(key,MakeSurface(1,pixels));
        }
    }

    private void EndBankFade((int X,int Y) key)
    {
        if(!_bankFades.Remove(key,out var fade) || fade.Previous==null)return;
        bytes-=4L*fade.Previous.Width*fade.Previous.Height;
        fade.Previous.Dispose();
    }

    // 分行上传中的纹理不会交给渲染器。折返或离开视野直接释放半成品。
    private void CancelBankUpload((int X,int Y) key)
    {
        if(_bankUpload==null || _uploadKey!=key)return;
        _bankUpload.Dispose();
        _bankUpload=null;
    }

    private bool AdvanceBank((int X,int Y) key,int factor,byte[] pixels,long now,int limit)
    {
        if(_bankUpload==null)
        {
            _uploadKey=key;
            int side=W*factor;
            _bankUpload=new Texture.GroundUpload(side,side*(TileBytes/4),linear:TileBytes==8);
        }
        var image=_bankUpload.Advance(pixels,limit);
        if(image==null)return false;
        CancelBankUpload(key);
        EndBankFade(key);
        cache.Remove(key,out var old);
        _bankFades[key]=(now,old?.Image);
        cache[key]=new Cached(image,factor,frame);
        bytes+=pixels.Length;
        return true;
    }

    private void PaintBank(SpriteRenderer renderer,(int X,int Y) key,Cached? detail,int factor,
        float x,float y,float size,long now)
    {
        _bankRoots.TryGetValue(key,out var original);
        if(original==null && (detail==null || (factor==1 && detail.Factor!=1)))
        {
            // 内存中已经有最终原生像素，此处不做几何或材质计算。
            Upload(key,1,_bankPixels![key]);
            detail=cache[key];
        }
        Texture? previous=null;
        float blend=1;
        if(_bankFades.TryGetValue(key,out var fade))
        {
            blend=Math.Clamp((float)(Stopwatch.GetElapsedTime(fade.Start,now).TotalMilliseconds/BankFadeMs),0,1);
            if(factor==1)EndBankFade(key);
            else previous=fade.Previous??original;
        }
        var image=factor==1 && original!=null ? original : detail?.Image??original!;
        if(detail!=null && detail.Image==image)detail.Frame=frame;
        PaintSurface(renderer,image,x,y,key.X,key.Y,size,previous,blend);
    }

    private void DisposeBankPages()
    {
        _bankLoad=null;
        _bankUpload?.Dispose();
        _bankUpload=null;
        foreach(var fade in _bankFades.Values)fade.Previous?.Dispose();
        _bankFades.Clear();
        foreach(var image in _bankRoots.Values)if(image!=_emptyBank)image.Dispose();
        _emptyBank?.Dispose();
        _emptyBank=null;
        _bankRoots.Clear();
        _bankPixels=null;
    }
}
#endif
