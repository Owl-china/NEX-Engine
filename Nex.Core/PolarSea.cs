#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class WaterDepthMap
{
    public PolarSea? Ice { get; private set; }
    public PolarSea PreviewIce(Func<int,int,bool> snowy, int center) =>
        Ice=new PolarSea(this,_width,_tiles.Length/_width,snowy,center);
}

public sealed class PolarSea
{
    public readonly record struct Piece(float X,float Y,float Radius,int Variant,float Phase,bool Berg,bool Attached=false);
    public const int FloeTypes=64;
    private readonly List<Piece> _pieces=new();
    public IReadOnlyList<Piece> Pieces=>_pieces;
    private readonly bool[] _blocked;
    private readonly int _width;
    private readonly int _height;
    private readonly float[] _freeze;
    private readonly bool[] _snowWater;
    public bool Cold(int x,int y)=>(uint)x<_width && (uint)y<_height && _snowWater[x+y*_width];
    public bool Blocked(int x,int y)=>(uint)x<_width && (uint)y<_height && _blocked[y*_width+x];
    public float Cover(int x,int y)=>(uint)x<=_width && (uint)y<=_height ? _freeze[y*(_width+1)+x]:0;

    internal PolarSea(WaterDepthMap map,int width,int height,Func<int,int,bool> snowy,int center)
    {
        _width=width; _height=height;
        _blocked=new bool[width*height];
        _snowWater=new bool[width*height];
        _freeze=new float[(width+1)*(height+1)];
        var random=new Random(81247);
        float R()=>random.NextSingle();
        bool Water(int x,int y)=>map.KindAt(x,y)!=WaterKind.None && !map[x,y].OnBank && snowy(x,y);
        for(int y=1;y<height;y++)
        for(int x=1;x<width;x++)
        {
            if(!snowy(x,y)||!snowy(x-1,y)||!snowy(x,y-1)||!snowy(x-1,y-1))continue;
            _snowWater[x+y*width]=true;
            float d=Water(x,y)?map[x,y].Top:Water(x-1,y)?map[x-1,y].Right:
                Water(x,y-1)?map[x,y-1].Left:Water(x-1,y-1)?map[x-1,y-1].Bottom:99;
            float edge=1.65f+.84f*MathF.Sin(.28f*x-.21f*y)+.51f*MathF.Cos(.57f*y+.39f*x)+.82f*R();
            _freeze[y*(width+1)+x]=Math.Clamp((edge-d)*1.15f+.55f,0,1);
        }

        bool Add(float u,float v,float size,int variant,bool berg=false)
        {
            float x=center+(v+u)*.5f,y=center+(v-u)*.5f;
            if(!berg && Blocked((int)x,(int)y))return false;
            int r=(int)MathF.Ceiling(size)+1;
            for(int j=(int)y-r;j<=(int)y+r;j++)
            for(int i=(int)x-r;i<=(int)x+r;i++)
            {
                float dx=i+.5f-x,dy=j+.5f-y;
                if(dx*dx+dy*dy>(size+.8f)*(size+.8f))continue;
                if(!Water(i,j)||map[i,j].Depth(.5f,.5f)<(berg?6:1.45f))return false;
            }
            foreach(var other in _pieces)
            {
                float dx=x-other.X,dy=y-other.Y;
                float min=(size+other.Radius)*(other.Berg?1.05f:.86f);
                if(dx*dx+dy*dy<min*min)return false;
            }
            _pieces.Add(new Piece(x,y,size,variant,R()*MathF.Tau,berg));
            if(berg)
            {
                for(int j=(int)y-r;j<=(int)y+r;j++)
                for(int i=(int)x-r;i<=(int)x+r;i++)
                {
                    float dx=(i+.5f-x)/size,dy=(j+.5f-y)/size;
                    float a=(dx-dy)*.7071f,b=(dx+dy)*.7071f;
                    if(a*a+1.6f*b*b<.95f)_blocked[j*width+i]=true;
                }
            }
            return true;
        }
        // 独立样片的观察区位于五境海岸雪地的峡湾口和外海。
        Add(337,-32,4.75f,0,true);
        Add(352,-48,2.35f,1,true);
        Add(309,-64,3.25f,2,true);
        Add(326,-142,3.1f,1,true);
        Add(369,-109,4.1f,2,true);
        Add(343,-122,2.12f,1);
        Add(333,-126,1.72f,4);
        Add(353,-133,1.42f,2);
        void Raft(float u,float v,int amount,float extent,float scale)
        {
            float turn=R()*.99f-.49f,cs=MathF.Cos(turn),sn=MathF.Sin(turn);
            for(int i=0;i<amount;i++)
            {
                float a=2*R()-1,b=(R()-.5f)*.53f+.14f*MathF.Sin(a*6);
                float size=(.17f+1.91f*MathF.Pow(R(),2.66f))*scale;
                Add(u+(cs*a-sn*b)*extent,v+(sn*a+cs*b)*extent,size,random.Next(FloeTypes));
            }
        }
        Raft(326,-37,16,7,.82f);
        Raft(350,-25,17,8,.96f);
        Raft(332,-23,12,6,.54f);
        Raft(317,-15,23,9,.72f);
        Raft(327,-8,20,5,.55f);
        Raft(339,-26,12,5,.49f);
        Raft(310,-18,16,6,.61f);
        Raft(335,-126,70,12,1.87f);
        Raft(351,-119,59,11,1.71f);
        Raft(352,-137,33,11,1.20f);
        for(int i=0;i<12;i++)Raft(302+R()*74,-158+R()*156,16,10,.82f);
        // 冻结线外沿堆积的小冰片沿海岸分布，与浮冰分开，不参与通行判定。
        for(int y=center-241;y<center-90;y++)
        for(int x=center+72;x<center+225;x++)
        {
            float a=Cover(x,y),b=Cover(x+1,y),c=Cover(x,y+1),d=Cover(x+1,y+1);
            float low=MathF.Min(MathF.Min(a,b),MathF.Min(c,d));
            float high=MathF.Max(MathF.Max(a,b),MathF.Max(c,d));
            if(low>.46f || high<.2f || !Cold(x,y) || !Water(x,y) || Blocked(x,y) || map[x,y].Depth(.5f,.5f)<1.0f)continue;
            float activity=.58f+.24f*MathF.Sin(.96f*x+.57f*y)+.22f*MathF.Sin(y*.74f);
            for(int i=0;i<4;i++)
            {
                if(R()>activity)continue;
                float dx=R(),dy=R();
                float r=.13f+(.17f+.55f*activity)*MathF.Pow(R(),1.7f);
                _pieces.Add(new Piece(x+dx,y+dy,r,random.Next(FloeTypes),R()*MathF.Tau,false,true));
            }
        }
        _pieces.Sort((a,b)=>(a.X+a.Y).CompareTo(b.X+b.Y));
    }
}
#endif





