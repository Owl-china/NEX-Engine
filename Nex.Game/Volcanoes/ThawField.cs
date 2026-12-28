#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Engine;
using static System.MathF;

namespace Nex.App;

// A sparse, mountain-local mask. Only alpha is sampled on this grid. The
// rock grain, silhouette, normals and lighting all come from full-size art.
internal sealed class ThawField
{
    private struct Node { internal float Strength,Until,Amount; }
    private readonly Node[] _nodes;
    private readonly int _nx,_ny,_left,_top,_width,_height;
    private readonly List<int> _active=new(384);
    private float _latest;
    private const int Pitch=11;
    internal int Count=>_active.Count;
    internal float Exposure(int x,int y)
    {
        int i=(int)Round((x-_left)/(float)Pitch),j=(int)Round((y-_top)/(float)Pitch);
        return (uint)i<_nx && (uint)j<_ny?_nodes[i+j*_nx].Amount:0;
    }
    internal ThawField(int left,int top,int width,int height)
    {
        _left=left;_top=top;_width=width;_height=height;
        _nx=width/Pitch+1;_ny=height/Pitch+1;
        _nodes=new Node[_nx*_ny];
    }

    internal void Touch(float x,float y,float rx,float ry,float now,float until)
    {
        if(!(rx>0 && ry>0 && until>now))return;
        int x0=Math.Max(0,(int)Floor((x-rx-_left)/Pitch)),x1=Math.Min(_nx-1,(int)((x+rx-_left)/Pitch));
        int y0=Math.Max(0,(int)Floor((y-ry-_top)/Pitch)),y1=Math.Min(_ny-1,(int)((y+ry-_top)/Pitch));
        _latest=Max(_latest,until);
        for(int j=y0;j<=y1;j++)
        for(int i=x0;i<=x1;i++)
        {
            float u=(i*Pitch+_left-x)/rx,v=(j*Pitch+_top-y)/ry;
            float d=1-u*u-v*v;
            if(d<=0)continue;
            int index=i+j*_nx;
            float grit=((uint)(index*2654435761u)>>24)/255f;
            float strength=Math.Clamp(d*(1.46f+grit*1.14f),0,1);
            ref var node=ref _nodes[index];
            if(node.Strength==0)_active.Add(index);
            node.Strength=node.Until<=now?strength:Max(node.Strength,strength);
            node.Until=Max(node.Until,until);
        }
    }
    internal void Step(float now,float dt,float meltSeconds,float refill)
    {
        if(_latest<=now && refill==0)return;
        for(int k=_active.Count-1;k>=0;k--)
        {
            int id=_active[k];ref var p=ref _nodes[id];
            if(p.Until>now)
            {
                if(p.Amount<p.Strength)p.Amount=Min(p.Strength,p.Amount+dt/meltSeconds);
            }
            else if(refill>0)
            {
                p.Amount=Max(0,p.Amount-refill);
                if(p.Amount>0)continue;
                p=default;
                _active[k]=_active[^1];_active.RemoveAt(_active.Count-1);
            }
        }
    }
    internal void Stop(float until)
    {
        foreach(int id in _active)_nodes[id].Until=Min(_nodes[id].Until,until);
        _latest=Min(_latest,until);
    }

    // One scratch mesh is shared by all sites. The batcher copies the vertices
    // on submission, so no camera or mesh buffers need to survive map changes.
    internal sealed class Batch
    {
        private int[] _visited=[],_packed=[],_keys=[],_tri=[];
        private float[] _screen=[],_uv=[];
        private uint[] _am=[],_pm=[];
        private int _serial,_vertices,_count;
        internal void Draw(ThawField f,SpriteRenderer renderer,Texture[] sides,float left,float top,float zoom,float east,float depth)
        {
            int n=f._nodes.Length;
            if(_packed.Length<n)
            {
                _visited=new int[n];_keys=new int[n];_packed=new int[n];
                _screen=new float[n*2];_uv=new float[n*2];_tri=new int[n*6];
                _am=new uint[n];_pm=new uint[n];
            }
            _vertices=_count=0;
            if(++_serial==0){Array.Clear(_visited);Array.Clear(_keys);_serial=1;}
            int nx=f._nx;
            foreach(int id in f._active)
            {
                if(f._nodes[id].Amount<=0)continue;
                int x=id%nx,y=id/nx;
                if(x>0 && y>0)Quad(id-nx-1);
                if(x<nx-1 && y>0)Quad(id-nx);
                if(x>0 && y<f._ny-1)Quad(id-1);
                if(x<nx-1 && y<f._ny-1)Quad(id);
            }
            if(_count==0)return;
            if(east<1)renderer.DrawColoredMesh(_screen,_am,_tri,_count,sides[0],_uv);
            if(east>0)renderer.DrawColoredMesh(_screen,_pm,_tri,_count,sides[1],_uv);

            void Quad(int index)
            {
                if(_visited[index]==_serial)return;
                _visited[index]=_serial;
                int a=Map(index),b=Map(index+1),c=Map(index+nx+1),d=Map(index+nx);
                _tri[_count++]=a;_tri[_count++]=b;_tri[_count++]=c;
                _tri[_count++]=a;_tri[_count++]=c;_tri[_count++]=d;
            }
            int Map(int i)
            {
                if(_keys[i]==_serial)return _packed[i];
                int k=_vertices++;
                _keys[i]=_serial;_packed[i]=k;
                float x=(i%nx)*Pitch,y=(i/nx)*Pitch;
                _screen[k*2]=left+x*zoom;_screen[k*2+1]=top+y*zoom;
                _uv[k*2]=x/f._width;_uv[k*2+1]=y/f._height;
                float alpha=f._nodes[i].Amount*depth;
                alpha=alpha*alpha*(3-2*alpha);
                float e=alpha*east;
                _am[k]=SpriteRenderer.Tint(1,1,1,e<1?(alpha-e)/(1-e):0);
                _pm[k]=SpriteRenderer.Tint(1,1,1,e);
                return k;
            }
        }
    }
}
#endif
