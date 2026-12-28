#if NEX_BETA
using System;
using System.Numerics;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class MotionRenderTests
{
    internal static void Run(TestRunner t)
    {
        const float zoom=2, cellPixels=32;
        // Both mounts are elevated, the launcher is offset from its logical center and
        // the target sits on a different terrace. Retain all of those offsets exactly.
        var start=new Vector3(4,7,2);
        var goal=new Vector3(12,3,4);
        var muzzle=new FirePoint(4.25f,7,2*cellPixels+8,-3,4,7);
        var impact=new FirePoint(12,3,4*cellPixels+4);
        Vector2 from=Ra2Game.ProjectWeaponPoint(muzzle,80,115,30,zoom);
        Vector2 to=Ra2Game.ProjectWeaponPoint(impact,440,220,90,zoom);
        t.Equal(from,Ra2Game.ProjectMotion(from,to,start,goal,start,0,zoom,cellPixels,out _),
            "复合弹道离架点保留炮口和地表偏移");
        t.Equal(to,Ra2Game.ProjectMotion(from,to,start,goal,goal,1,zoom,cellPixels,out _),
            "复合弹道落点与空中命中挂点一致");
        var center=Vector3.Lerp(start,goal,.5f);
        var mid=Ra2Game.ProjectMotion(from,to,start,goal,center,.5f,zoom,cellPixels,out float lift);
        t.Equal(Vector2.Lerp(from,to,.5f),mid,"两端高度只计一次");
        t.EqualFloat(0,lift,"直线飞行不额外抬高");
        var arc=center+new Vector3(1,-1,1.5f);
        var head=Ra2Game.ProjectMotion(from,to,start,goal,arc,.5f,zoom,cellPixels,out lift);
        t.Equal(mid+new Vector2(120,-96),head,"侧向偏转与额外弧高按当前缩放投影");
        t.EqualFloat(48,lift,"深度使用未缩放的额外弧高");
        var pan=new Vector2(-300,182);
        t.Equal(head+pan,Ra2Game.ProjectMotion(from+pan,to+pan,start,goal,arc,.5f,zoom,cellPixels,out _),
            "沿用旧采样的目标，平移镜头只平移烟迹");

        var rise=Ra2Game.MotionPose(Vector3.UnitZ,true,true,cellPixels);
        t.EqualFloat(MathF.PI/2,rise.Pitch,"垂直起飞的俯仰角");
        t.Check(rise.Exhaust(0,from,5).Y>from.Y,"垂直上升时喷口在弹体下方");
        var dive=Ra2Game.MotionPose(-Vector3.UnitZ,true,true,cellPixels);
        t.EqualFloat(-MathF.PI/2,dive.Pitch,"垂直俯冲的俯仰角");
        t.Check(dive.Exhaust(1,to,5).Y<to.Y,"俯冲时尾焰指向上方");
        var level=Ra2Game.MotionPose(new(0,1,1),true,false,cellPixels);
        t.EqualFloat(MathF.PI/2,level.Heading,"平面同步按切线偏航");
        t.EqualFloat(0,level.Pitch,"仅平面同步不改变俯仰");
        var locked=Ra2Game.MotionPose(new(0,1,1),false,false,cellPixels);
        t.EqualFloat(0,locked.Heading,"禁用同步后保持模型初始方向");
        var turn=Ra2Game.MotionPose(new(1,2,3),true,true,cellPixels);
        var projected=Vector2.Normalize(new Vector2(-30,45-3*cellPixels));
        t.EqualFloat(1,Vector3.Dot(turn.Axis,Vector3.TransformNormal(Vector3.UnitX,turn.Rotation)),
            "三维模型旋转后机轴仍对齐烟迹使用的同一切线");
        t.EqualFloat(1,Vector2.Dot(projected,Vector2.Normalize(turn.ScreenAxis)),
            "模型机轴和 SHP 朝向与弹道切线的等距投影一致");
        t.EqualFloat(1,Vector2.Dot(-projected,Vector2.Normalize(turn.Exhaust(.5f,head,8)-head)),
            "烟迹从当前切线反向的模型尾部发出");
    }
}
#endif
