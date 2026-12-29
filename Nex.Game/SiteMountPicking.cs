#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // 绘制、选取共用相同的炮座、朝向、地表高度与阵营回退。
    private VoxelUnitArt? SiteMountPose(Structure site, out Matrix4x4 model, out Matrix4x4 projection)
    {
        var layout=ModelLayout.For(site.Type);
        if ((_editableSites.Contains(site.Type)&&layout?.ChangesSiteMount!=true)||
            (!_siteMounts.TryGetValue((site.Type, site.Owner), out var turret) &&
            !_siteMounts.TryGetValue((site.Type, PlayerOwner), out turret)))
        {
            model = projection = default;
            return null;
        }

        var pivot = WeaponScreen(BattleMedia.SitePivot(site));
        float angle = site.LastAim >= 0 ? MathF.Atan2(site.AimY - site.CenterY, site.AimX - site.CenterX) : 0;
        model = GunPose(layout,default,angle)*Matrix4x4.CreateScale(Zoom);
        projection = VoxelSurface.Projection(pivot.X, pivot.Y, pivot.Y - Height * .5f, Height * .5f + 2048f);
        return turret;
    }

    private VoxelUnitArt? SiteTube(Structure site,Matrix4x4 model,ModelLayout? layout,out Matrix4x4 mount)
    {
        mount=model;
        if(!_siteBarrels.TryGetValue((site.Type,site.Owner),out var barrel)&&
            !_siteBarrels.TryGetValue((site.Type,PlayerOwner),out barrel))return null;
        if(layout!=null)mount=ModelLayout.Pixels(layout.BarrelTransform())*model;
        return barrel;
    }

    private bool HitSiteMount(Structure site,float mouseX,float mouseY)
    {
        if(SiteMountPose(site,out var model,out var projection) is not {} turret)return false;
        var layout=ModelLayout.For(site.Type);
        return turret.HitSolid(0,model,projection,mouseX,mouseY,layout)||
            SiteTube(site,model,layout,out var mount) is {} tube&&
            tube.HitSolid(0,mount,projection,mouseX,mouseY,layout,ModelLayout.Tube);
    }
}

public sealed partial class VoxelUnitArt
{
    internal bool HitSolid(int frame, Matrix4x4 model, Matrix4x4 projection, float mouseX, float mouseY,ModelLayout? layout=null,string group=ModelLayout.Tower)
    {
        foreach (var part in SolidParts(frame))
            if (part.Surface.HitPixel(part.Placed(layout,group)*model*projection, mouseX, mouseY))
                return true;
        return false;
    }
}
#endif
