#if NEX_BETA
using System;
using V=System.Numerics.Vector3;

namespace Nex.App;

internal sealed partial class CivicMesh
{
    // Reuse the civic baker and its directional light. The origin sits on the
    // original bridgehead's carriageway, so the steel box girder hangs below it.
    internal static Sprite Deck(UrbanCrossings.Deck section,GraphicsQuality q)
    {
        int n=section.Cells;
        var m=new CivicMesh(new CivicPlan("Deck","Overpass",section.AlongX?n:section.Width,
            section.AlongX?section.Width:n,"Street",1),0);
        if((uint)section.Gap<n)
        {
            if(n==1)return new(0,0,1,1,1,new byte[4],[],0,0);
            if(section.Gap>0)m.Bridgework(section with { Cells=section.Gap,Last=true },q.FieldDetail);
            int start=section.Gap+1;
            if(start<n)m.Bridgework(section with { Cells=n-start,First=true },q.FieldDetail,30*start);
        }
        else m.Bridgework(section,q.FieldDetail);
        // At the near end the approach hides the cut ends of the steelwork.
        // Shear only sub-deck vertices to its projected plane, leaving the rails intact.
        V TrimEnd(V v)
        {
            if(section.AlongX)v.Y*=section.Width/3f;
            else v.X*=section.Width/3f;
            if(v.Z>=0)return v;
            float limit=30*n+.18f+v.Z;
            if(section.AlongX)v.X=Math.Min(v.X,limit);
            else v.Y=Math.Min(v.Y,limit);
            return v;
        }
        for(int i=0;i<m.faces.Count;i++)
        {
            var f=m.faces[i];
            m.faces[i]=f with {A=TrimEnd(f.A),B=TrimEnd(f.B),C=TrimEnd(f.C)};
        }
        return m.Raster(q.TerrainFactor,false,q.FieldDetail);
    }
    internal static V DeckProjection(float drop)=>Screen(Sun(new V(0,0,drop)) with {Z=0});
    void Bridgework(UrbanCrossings.Deck d,bool detail,float offset=0)
    {
        float length=d.Cells*30;
        void Part(float along,float across,float z,float w,float h,float l,int color,byte finish=Metal)
        {
            along+=offset;
            if(d.AlongX)Box(along,across,z,w,h,l,color,finish);
            else Box(across,along,z,h,w,l,color,finish);
        }
        V P(float along,float across,float h)=>d.AlongX?new(along+offset,across,h):new(across,along+offset,h);
        const int band=0x535d5c,edge=0x9e9b90,iron=0x404744;
        Part(-.20f,3.2f,-9.8f,length+.40f,83.6f,7.1f,band);
        Part(-.24f,1,-3.12f,length+.48f,88,2.75f,0x8b8b83,ConcretePanel);
        Part(-.27f,10.6f,-.48f,length+.54f,68.8f,.48f,0x494849,Asphalt);
        for(int side=0;side<2;side++)
        {
            float v=side==0?3.48f:86.52f;
            Part(0,side==0?1:79.4f,-.44f,length,9.6f,1.14f,0xb9b8ae,ConcretePanel);
            Part(0,side==0?2.6f:84.66f,-10.28f,length,2.74f,.86f,0x737976);
            Part(0,v-1.29f,.5f,length,2.58f,1.68f,edge,Stone);
            Part(0,v-.56f,6.83f,length,1.12f,.91f,0x767c77);
            Part(0,v-.26f,4.39f,length,.52f,.44f,iron);
            Part(0,side==0?11.5f:77.8f,.02f,length,.67f,.055f,0xc6bda0);
            Part(0,side==0?43.92f:45.48f,.021f,length,.60f,.06f,0xc99d4f);
            float divider=side==0?27.91f:61.42f;
            for(float u=0;u<length;u+=15)
            {
                Part(u+.48f,divider,.018f,8.91f,.75f,.056f,0xc6c6be);
                Part(u+.28f,v-.59f,2.13f,1.21f,1.18f,5.27f,iron);
                Part(u+.36f,v+(side==0?-.91f:-.24f),-9.64f,1.06f,1.15f,6.58f,0x7d8480);
                if(!detail)continue;
                Part(u+.24f,side==0?1.2f:79.61f,.7f,.32f,9.19f,.035f,0x73726d);
                Part(u+.45f,v+(side==0?-.94f:.69f),-8.46f,.74f,.42f,.68f,0xb9b0a3);
                Part(u+7.36f,v-.23f,2.14f,.51f,.46f,4.79f,iron);
                for(int i=0;i<2;i++)
                {
                    float a=u+2.64f+i*7.5f;
                    Part(a,side==0?12.64f:76.28f,.08f,.84f,.39f,.11f,0xb4a281);
                }
            }
        }
        for(float u=0;u<length;u+=60)Part(u,10.6f,.09f,.43f,68.8f,.073f,0x373735);
        // Closed approaches and the exposed edges of broken spans use barriers.
        void Barrier(float u)
        {
            foreach(float v in new[]{10f,44.3f,78.6f})
            {
                Part(u-1.04f,v-1f,.42f,2.08f,2,7.5f,0x5b6564);
                Part(u-.84f,v-.86f,7.98f,1.68f,1.72f,.88f,0xc78438);
            }
            for(int i=0;i<16;i++)
                Part(u-.46f,10f+i*4.31f,4.2f,.92f,4.32f,1.34f,i%2==0?0xc0b9ac:0x9c4334);
            if(detail)Beam(P(u,10,2.36f),P(u,79,2.36f),.16f,0x76776f);
        }
        if(d.First)Barrier(2.47f);
        if(d.Last)Barrier(length-2.47f);
    }
}
#endif
