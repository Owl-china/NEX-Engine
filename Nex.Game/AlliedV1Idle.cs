#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Rendering;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // Each cell is one complete composite of original SHP layers. Coordinates are 2x pixels.
    private sealed record IdleLayout(int Fw,int Fh,int Columns,int Count,int StepMs,
        int Left,int Top,bool MapOnly);
    private sealed record IdleClip(IdleLayout Data,Texture Atlas);
    private sealed record IdleStart(double At);
    private readonly ConditionalWeakTable<Structure,IdleStart> _v1Starts=new();
    private readonly Dictionary<string,IdleLayout> _v1IdleLayout=ReadV1IdleLayout();
    private readonly Dictionary<(string,string,bool),IdleClip?> _v1Idle=new();

    private static Dictionary<string,IdleLayout> ReadV1IdleLayout()
    {
        var path=Path.Combine(V1Root,"idle.json");
        if (!File.Exists(path)) return new();
        try { return JsonSerializer.Deserialize<Dictionary<string,IdleLayout>>(File.ReadAllBytes(path)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"AlliedV1 idle: {e.Message}");
            return new();
        }
    }

    private IdleClip? V1Clip(string id,string climate,bool red)
    {
        if (!_drawV1) return null;
        var key=(id,climate,red);
        if (_v1Idle.TryGetValue(key,out var v)) return v;
        if (!_v1IdleLayout.TryGetValue(climate+"/"+id,out var m) || m==null ||
            !_v1Layout.TryGetValue(id,out var body) || m.StepMs<1 || m.Count<2 ||
            m.Fw<2*body.W || m.Fh<2*body.H || m.Columns<1 ||
            (long)m.Columns*m.Fw>8192 || ((m.Count-1L)/m.Columns+1)*m.Fh>8192)
            return _v1Idle[key]=null;
        var path=Path.Combine(V1Root,climate,id+".idle.png");
        try
        {
            int rows=(m.Count-1)/m.Columns+1;
            var image=ReadV1Image(path,m.Columns*m.Fw,rows*m.Fh,red);
            if (!m.MapOnly) PickArt(id,climate).Remember(".idle.png",image,2);
            return _v1Idle[key]=new(m,V1Upload(image));
        }
        catch (Exception e) when (V1AssetError(e))
        {
            Console.Error.WriteLine($"AlliedV1 idle: {path}: {e.Message}");
            return _v1Idle[key]=null;
        }
    }

    private static int V1IdleFrame(IdleLayout m,double seconds) =>
        (int)(Math.Max(0,seconds)*1000.0/m.StepMs)%m.Count;

    private void DrawV1Frame(IdleClip clip,double seconds,float x,float y)
    {
        var m=clip.Data;
        int k=V1IdleFrame(m,seconds);
        float scale=Zoom*.5f;
        Renderer.DrawRegion(clip.Atlas,k%m.Columns*m.Fw,k/m.Columns*m.Fh,m.Fw,m.Fh,
            x+m.Left*scale,y+m.Top*scale,m.Fw*scale,m.Fh*scale);
    }

    private bool DrawV1Idle(Structure s,V1Sprite sprite,float x,float y)
    {
        var m=sprite.Layout;
        if (x>Width+12*Zoom || y>Height+12*Zoom || x+(m.W+12)*Zoom<0 || y+(m.H+12)*Zoom<0)
            return true;
        var clip=V1Clip(sprite.Id,V1Climate(s.X,s.Y),s.Owner==EnemyOwner);
        if (clip==null || clip.Data.MapOnly) return false;
        DrawV1Frame(clip,V1IdleSeconds(s),x,y);
        return true;
    }

    private double V1IdleSeconds(Structure s)
    {
        if (!_v1Starts.TryGetValue(s,out var start))
        {
            start=new IdleStart(_world.MatchSeconds);
            _v1Starts.Add(s,start);
        }
        return _world.MatchSeconds-start.At;
    }

    private void ReleaseV1Idle()
    {
        foreach (var clip in _v1Idle.Values) clip?.Atlas.Dispose();
        _v1Idle.Clear();
        _v1Starts.Clear();
    }
}
#endif
