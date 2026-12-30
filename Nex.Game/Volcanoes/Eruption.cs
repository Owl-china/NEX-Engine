#if NEX_BETA
using System;
using System.IO;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;
using static System.MathF;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private Channel[] _channels=[];

    private readonly List<Unit> _trialUnits=new();
    private int _trialSite=-1,_flowShape=-1;
    private float _nextBurn;
    private int _burns,_hits;
    private float _lavaDamage,_rockDamage;
    private float FlowStart=>_waves.FrontDelay;
    private static float HashE(int k)=>Abs(Sin(k*48.531f+29.25f)*2157.348f%1);
    private static float SquareE(float a)=>a*a;
    private static (float X,float Y) AtFoot(int site,float u,float v)
    {
        var (a,b)=LabRanges.Center(site);
        var point=LocalToTile(new System.Numerics.Vector2(a,b),new(u,v));
        return (point.X,point.Y);
    }
    private static (float U,float V) RelativeTo(int site,Unit unit)
    {
        var (x,y)=LabRanges.Center(site);
        return (30*(unit.X-x-unit.Y+y),30*(unit.X-x+unit.Y-y));
    }
    private void DeployTrial(int site)
    {
        if(site<12 || _eventSite>=0)return;
        _trialUnits.RemoveAll(u=>u.IsDead);
        if(_trialSite==site && _trialUnits.Count!=0)return;
        _trialSite=site;
        _trialUnits.Clear();
        Plan(_world.Volcanoes[site]);
        _wildlife?.TrialHerd(site);
        void Place(float u,float v)
        {
            var (x,y)=AtFoot(site,u,v);
            if(!_world.IsPassable((int)x,(int)y))return;
            var unit=_world.Spawn(ProductCatalog.GrizzlyType,Scenario.PlayerOwner,x,y,4);
            unit.SetBodyAngle(.3f+HashE(unit.Id)*2.6f);
            _trialUnits.Add(unit);
        }
        for(int i=0;i<_goals.Length;i+=2)
        {
            var p=_goals[i]*.93f;
            Place(p.X,p.Y);
        }
        Place(-552,601); Place(87,832); Place(338,785); Place(-715,528);
    }
}
#endif
