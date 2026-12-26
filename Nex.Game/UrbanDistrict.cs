#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Engine.Formats;

namespace Nex.App;

// The inspection map is separate from the battle simulation. A pitch contains a
// street and two plots. A rear service strip admits the six-cell museum frontage.
internal static class UrbanDistrict
{
    internal const int Size=96,First=61,PitchX=14,PitchY=13;
    internal readonly record struct Plot(int Col,int Row,int Left,int Top,int X,int Y,CivicPlan Building)
    {
        internal bool Inside(int x,int y)=>x>=X && y>=Y && x<X+Building.W && y<Y+Building.H;
        internal bool Home=>Row is 0 or 9;
        internal bool Yard=>Row is 5 or 8;
    }
    static readonly string[] Surroundings=[
        "CALOND02","CACHIG01","CAPARS04","CALOND03","CAHSE04","CAPARS05","CAPARS06","CAHSE01",
        "CACITY03","CACHIG02","CALOND01","CASANF02","CITY02","CAHSE02","CITY03","CITY01"];
    static readonly Plot[,] plots=Sites();
    static int Mod(int a,int b)=>((a%b)+b)%b;
    static int District(int x,int pitch)=>(x-First-Mod(x-First,pitch))/pitch;
    static int Width(int avenue)=>(avenue&1)==0?3:2;
    static int Hash(int x,int y)
    {
        uint r=unchecked((uint)x*0x6131a641+(uint)y*0xbc2d5197);
        r=(r^(r>>15))*0x3c79ac49;
        return (int)((r^(r>>16))&0x7fffffff);
    }
    static Plot[,] Sites()
    {
        var s=new Plot[14,14];
        for(int i=-2;i<12;i++)for(int j=-2;j<12;j++)
        {
            bool outside=(uint)i>=10 || (uint)j>=10;
            int bx=First+(i>>1)*PitchX,by=First+(j>>1)*PitchY;
            int x=bx+3+(i&1)*6,y=by+3+(j&1)*5;
            var p=CivicPlan.All[outside?Surroundings[Hash(i,j)%Surroundings.Length]:$"NXCV{j*10+i+1:000}"];
            int ax=x+((i&1)==0?Math.Min(1,Math.Max(0,5-p.W)):Math.Max(0,4-p.W));
            int ay=y+((j&1)==0?Math.Min(1,5-p.H):Math.Max(0,4-p.H));
            s[i+2,j+2]=new Plot(i,j,x,y,ax,ay,p);
        }
        return s;
    }
    internal static IEnumerable<Plot> All
    {
        get{foreach(var plot in plots)yield return plot;}
    }
    internal static Plot Selected(int id)
    {
        int i=id is >=1 and <=100?id-1:44;
        return plots[2+i%10,2+i/10];
    }

    internal static MapFile Create(TileSetCatalog catalog)
    {
        int FirstIndex(string family)
        {
            int start=0;
            foreach(var set in catalog.Sets)
            {
                if(set.FileName.Equals(family,StringComparison.OrdinalIgnoreCase))return start;
                start+=set.TilesInSet;
            }
            throw new InvalidOperationException(family);
        }
        int road=FirstIndex("Proad"),local=FirstIndex("Droads"),cross=FirstIndex("Droadj"),
            verge=FirstIndex("Proadc"),grass=FirstIndex("Green"),brick=FirstIndex("Pvclr"),stone=FirstIndex("Clear");
        (int Tile,int Sub) Surface(int x,int y)
        {
            int i=District(x,PitchX),j=District(y,PitchY);
            int u=x-First-i*PitchX,v=y-First-j*PitchY;
            int vx=Width(i),vy=Width(j+1);
            bool horizontal=v<vy,vertical=u<vx;
            if(horizontal && vertical)
            {
                if(vy==3 && vx==3)return (road+2,u+3*v);
                if(vy==2 && vx==2)return (cross+4,u+2*v);
                if(vy==3)return (road+17,u+1+4*(v+1));
                return (road+20,u+1+5*(v+1));
            }
            if(horizontal)
            {
                if(vy==2)return (local+22,v);
                if(u==vx || u==PitchX-1)return (verge+12,v);
                if(v==1 && u>=4 && u<=PitchX-3 && j!=1)
                    return (verge+(u==4?0:u==PitchX-3?2:1),0);
                return (road,v);
            }
            if(vertical)
            {
                if(vx==2)return (local+55,u);
                if(v==vy || v==PitchY-1)return (verge+13,u);
                return (road+1,u);
            }
            if(u<3 || v<3)return (stone,0);
            int a=i*2+(u>=9?1:0),b=j*2+(v>=8?1:0);
            if(a is <-2 or >=12 || b is <-2 or >=12)return (grass,0);
            var lot=plots[a+2,b+2];
            bool inside=lot.Inside(x,y);
            if(u==8 && !inside)return (lot.Home?grass:stone,0);
            if(!inside)
            {
                if(lot.Home && (x!=lot.X+lot.Building.W/2 || y<=lot.Y))return (grass,0);
                if(lot.Row is 4 or 6 or 7 && (v==7 || v==8 || u is 3 or 13))return (grass,0);
                if(!lot.Yard && u is 3 or 13 && v is 3 or 12)return (grass,0);
            }
            if(lot.Home)return (grass,0);
            return (lot.Yard || lot.Row==6 || (i+3*j)%5==2?stone:brick,0);
        }
        var cells=new List<MapTileEntry>(Size*(2*Size-1));
        for(int j=0;j<Size;j++)for(int i=0;i<2*Size-1;i++)
        {
            int x=j+(i+1)/2,y=j+Size-1-i/2;
            var (id,sub)=Surface(x,y);
            cells.Add(new MapTileEntry{X=(short)x,Y=(short)y,TileIndex=id,SubTileIndex=(byte)sub});
        }
        return MapFile.CreateTerrain("老港街区 · 城市建筑展区","URBAN",Size,Size,cells);
    }

    internal static void Place(List<(int X,int Y,int Depth,string Type,bool Building)> items,bool fine)
    {
        var taken=new HashSet<(int,int)>();
        void Item(int x,int y,string type,bool body=true)=>items.Add((x,y,x+y,type,body));
        foreach(var p in All)
        {
            Item(p.X,p.Y,p.Building.Id);
            for(int i=0;i<p.Building.W;i++)for(int j=0;j<p.Building.H;j++)taken.Add((p.X+i,p.Y+j));
        }
        void Put(int x,int y,string id)
        {
            if(taken.Add((x,y)))Item(x,y,id);
        }
        void Tree(int x,int y,bool avenue)
        {
            if(!taken.Add((x,y)))return;
            int species=avenue?9:(Hash(x,y)%7) switch{0=>14,1=>17,2=>11,3=>12,4=>7,5=>15,_=>13};
            if(fine && !avenue)Item(x,y,"CIVIPIT");
            Item(x,y,$"TREE{species:00}",false);
        }
        foreach(var lot in All)
        {
            int i=lot.Col,j=lot.Row,x=lot.Left,y=lot.Top;
            int sx=x+(i&1)*4,sy=y+(j&1)*4,tx=x+4-(i&1)*4,ty=y+4-(j&1)*4;
            if(lot.Yard)
            {
                Put(tx,ty,"CAMISC03");
                Put(sx,sy,j==5?"CAMISC01":"CIVILAMP");
                if(fine)Put(tx,sy,"CAMISC05");
            }
            else
            {
                Tree(sx,sy,false);
                if((i+j)%3!=0 || lot.Home)Tree(tx,ty,false);
                if(lot.Home)Tree(sx,ty,false);
                if(lot.Home || j==4 || j==7)Put(tx,sy,"CAPARK01");
                if((i+j)%2==0)Put(sx,sy+(j%2==0?1:-1),"CIVILAMP");
                else Put(tx,sy,(i+j)%3==0?"CAPARS07":"CIVILAMP");
                if(fine)
                {
                    Put(sx,ty,(i+j)%3==0?"CAPARK05":"CIVIBED");
                    Put(x+2,sy,i%3==0?"CAURB02":"CIVIPOST");
                    if(lot.Home)Put(x+1,sy,"CAMISC04");
                    else Put(tx,y+2,j==3?"CASTRT05":"CIVIBED");
                }
            }
        }
        for(int i=-1;i<=5;i++)for(int j=-1;j<=5;j++)
        {
            int x=First+i*PitchX,y=First+j*PitchY;
            if(Width(j+1)==3 && j!=1)
            {
                for(int a=5;a<=11;a+=3)Tree(x+a,y+1,true);
            }
            if(Width(i)==2)
            {
                for(int b=4;b<=11;b+=3)Tree(x+2,y+b,false);
                Put(x+2,y+6,"CIVILAMP");
                if(fine)Put(x+2,y+9,"CAPARK06");
            }
            if(Width(j+1)==2)
            {
                Put(x+5,y+2,"CIVILAMP");Put(x+10,y+2,"CIVILAMP");
                if(j%3==0)Put(x+7,y+2,"CASTRT05");
                Tree(x+6,y+2,false);Tree(x+11,y+2,false);
            }
            if(!fine)continue;
            for(int k=0;k<3;k++)
            {
                int key=Hash(i*7+k,j);
                if(Width(i)==3 && key%5!=0)Put(x+(key%2)*2,y+5+k*2,"CIVICAR"+(4+key%4));
                if(Width(j+1)==3 && key%4!=0)Put(x+5+k*3,y+((key>>1)%2)*2,"CIVICAR"+((key>>2)%4));
            }
        }
    }
}
#endif
