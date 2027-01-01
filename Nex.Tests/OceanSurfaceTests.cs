#if NEX_BETA
using System;
using System.Numerics;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class OceanSurfaceTests
{
    internal static void Run(TestRunner t)
    {
        var rules=OceanOptics.Default;
        var own=rules.Read(UnitRules.ParseSections("[OceanOptics]\nMarineTint=0.25\nCushionSpray=-1\nCushionFroth=2\nHullContact=2"));
        var next=own.Read(UnitRules.ParseSections("[oceanoptics]\nMarineTint=NaN\nCushionSpray=.375\nCushionFroth=0\nHullContact=NaN"));
        t.Check(own.MarineTint==.25f && own.CushionSpray==0 && own.CushionFroth==1.5f &&
            next.MarineTint==.25f && next.CushionSpray==.375f && next.CushionFroth==0,
            "水色与气垫飞沫、浮沫分别限幅，非法值保留前一层");
        var contact=MarineShadow.OnShelf(1,1);
        var shadow=MarineShadow.OnShelf(1,1,rules.HullContact);
        t.Check(own.HullContact==1.5f && next.HullContact==1.5f && shadow.Opacity>contact.Opacity &&
            shadow.Opacity<=1 && shadow.Scale==contact.Scale && shadow.Offset==contact.Offset &&
            MarineShadow.OnShelf(1,1,0).Opacity==0 && MarineShadow.OnShelf(20,1,rules.HullContact).Opacity==0 &&
            MarineShadow.OnShelf(0,1,rules.HullContact)==MarineShadow.Contact &&
            MarineShadow.OnShelf(1,0,rules.HullContact)==MarineShadow.Contact,
            "船影增益只影响浅海投影浓度，深海消隐、冰面和上岸保留原路径");

        var sea=new SeaWaves();
        sea.Update(.05f,WeatherType.Clear,0);
        var level=sea.HeightAt(-1,4);
        for(int i=1;i<=5;i++)
        {
            var quality=GraphicsQuality.Resolve((QualityLevel)i,0,1920,1080);
            OceanMesh.SeaFinish Surface(OceanOptics o,float sun=1,float zoom=1.6f) =>
                OceanMesh.SeaFinish.Capture(sea,o,quality,sun,zoom,1);
            var state=Surface(rules);
            var dark=Surface(rules,0);
            var first=Surface(rules with {Stage=1});
            var off=Surface(rules with {MarineTint=0,Reflection=0,Refraction=0,Caustics=0,Swell=0});
            t.Check(state.Tint>0 && state.Relief>0 && (state.Glint>0)==(i>=2) &&
                (state.Focus>0)==(i>=3) && (state.Bend>0)==(i>=3) && (state.Detail==1)==(i>=4) &&
                dark.Focus==0 && dark.Glint==0 && first.Focus==0 && first.Bend==0 &&
                off.Tint+off.Relief+off.Glint+off.Focus+off.Bend==0 && Surface(rules,1,.54f).Detail==0,
                "海面五档，夜间无日光闪点，远景与关闭项回退 "+i);
            var wave=new SeaWaves.Wave(.08f,1.1f,.06f);
            var facet=state.At(-16,31,wave,.07f);
            var before=OceanMesh.SandRay(null,-16,31,facet,state.Bend);
            _=Surface(rules,1,.8f).At(1900,-2200,wave,.08f);
            var back=Surface(rules).At(-16,31,wave,.07f);
            t.Check(facet==back && before==OceanMesh.SandRay(null,-16,31,back,state.Bend) &&
                float.IsFinite(before) && state.At(240,31,wave,.07f)!=back,
                "缺少沙纹增强图时仍可取样，平移缩放折返相同，16 格不重复 "+i);
        }
        t.EqualFloat(level,sea.HeightAt(-1,4),"光学采样不改变支撑船体的高度");

        float[] print=new float[256*256];
        for(int k=0;k<print.Length;k++)print[k]=(k&255)*.1f+(k>>8);
        var slope=new OceanMesh.Facet(.12f,.75f,-.2f,.5f);
        float fixedBed=OceanMesh.SandRay(print,-1,0,slope,0);
        float bent=OceanMesh.SandRay(print,-1,0,slope,1);
        t.Check(fixedBed==print[SeaWaves.Index(-1,-2)] && fixedBed!=bent &&
            bent==OceanMesh.SandRay(print,255,0,slope,1) &&
            fixedBed==OceanMesh.SandRay(print,-1,0,default,0),
            "水下纹理跨负坐标接缝连续，折射归零回到原沙床");
        var foam=OceanMesh.PackFilm(1,1.5f,107);
        var flow=OceanMesh.PackCurrent(new Vector4(0,-1,0,0),107);
        t.Check((foam>>24)==107 && ((foam>>16)&255)==255 && ((foam>>8)&255)==63 &&
            (foam&255)==255 && ((flow>>8)&255)>63 && (OceanMesh.PackFilm(0,0,0)&65535)==0,
            "光纹编码不覆盖流向、水域占比或泡沫透明度");
        const uint sand=0x89adc3;
        var crest=OceanMesh.RefractWash(sand,.18f,1);
        var trough=OceanMesh.RefractWash(sand,-.18f,1);
        t.Check(OceanMesh.RefractWash(sand,.2f,0)==sand && OceanMesh.RefractWash(sand,0,1)==sand &&
            (crest>>16)>(trough>>16) && (trough&255)<(sand&255),
            "短波仅影响受压的透沙区域，前缘透亮、后缘收暗");
        CheckCushion(t);
    }

    private static void CheckCushion(TestRunner t)
    {
        var world=new GameWorld(24,24);
        world.FillTerrain(0,0,24,24,TerrainType.Water);
        var depth=new WaterDepthMap(world);
        (WakeField.Water Ring,WakeField.Water Arc) Sample(float amount)
        {
            var water=new WakeField();
            water.Begin(0,depth);
            water.Cushion(new(10,10),1,1,0,amount);
            var ring=water.At(11,10);
            water.ReleaseCushion(new(11,10),Vector2.UnitX,1,1,0,amount);
            water.Begin(.5f,depth);
            return (ring,water.At(11.3f,10));
        }
        var bare=Sample(0);
        var bright=Sample(1);
        t.Check(bare.Ring.Ripple==bright.Ring.Ripple && bare.Ring.Ripple!=0 &&
            bare.Arc.Ripple==bright.Arc.Ripple && bare.Arc.Ripple>0 &&
            bare.Ring.Foam+bare.Arc.Foam+bare.Arc.Bubbles+bare.Ring.Bubbles==0 &&
            bright.Ring.Foam>0 && bright.Arc.Foam>0 && bare.Arc.Height==0,
            "关浮沫保留气垫压水和已经脱离船身的外扩波，不反馈浮力");
    }
}
#endif
