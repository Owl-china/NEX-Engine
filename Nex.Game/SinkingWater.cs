#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private sealed partial class SubmarineTrail
    {
        private bool _flooding;
        private float _nextVent, _tailEnd;
        private int _ventStep;
        private readonly record struct Surge(Vector2 Origin,Vector2 Forward,float Born,float Power);
        private Surge _entry, _collapse;

        public bool Finished(float time) => time>=_tailEnd;

        // 波源只在压水和甲板没入的瞬间定位，波峰及已经脱离的气泡不随舰体继续翻滚。
        public void AdvanceFlood(Ra2Game game,Voyage track,FloodCue stage=FloodCue.None)
        {
            float time=game._sea.Time;
            float progress=track.Motion.Flooding;
            var pose=track.Motion.Current;
            var hull=track.Shape;
            Vector2 forward=new(pose.Cos,pose.Sin);
            Vector2 side=new(-forward.Y,forward.X);
            var center=track.Position+new Vector2(.5f)+pose.Surge*forward+pose.Sway*side;
            float scale=Math.Clamp(.46f+.36f*hull.Length+.32f*hull.Beam,.62f,1.62f);
            if(!_flooding)
            {
                _flooding=true;
                _glints.Clear();
                _nextVent=time;
            }
            if((stage&FloodCue.Air)!=0)Play(FloodCue.Air);
            if((stage&FloodCue.Keel)!=0)Play(FloodCue.Keel);
            if(progress<1)
            {
                _tailEnd=time+4.15f;
                if((stage&FloodCue.Strain)!=0)
                {
                    _entry=Pulse(-MathF.Sign(pose.Pitch)*.54f,.81f);
                    Play(FloodCue.Strain);
                }
                if((stage&FloodCue.Flood)!=0)
                {
                    _collapse=Pulse(MathF.Sign(pose.Pitch)*.23f,1.18f);
                    if(_collapse.Forward!=Vector2.Zero)Play(FloodCue.Flood);
                }
                if(_nextVent<time-.12f)_nextVent=time;
                while(_nextVent<=time)
                {
                    VentHull(game,center,hull,pose,progress,scale,_nextVent);
                    _nextVent+=1f/15;
                }
            }
            Spread(_entry);
            Spread(_collapse);

            void Play(FloodCue cue)
            {
                // A dead unit as Source would be muted by UpdateBattleAudio. Anchor at the wreck.
                bool large=track.Motion.SinkDuration>=_navalAudio.LargeSeconds;
                // Keep the choice on the voyage even when culling destroys this trail.
                if(track.SoundVariant==0)
                    track.SoundVariant=_navalAudio.Style==0 ? game._wreckStyles.Take() : 1;
                game.PlayAt(NavalAudio.Name(cue,large),track.Position.X,track.Position.Y,1,
                    variant:track.SoundVariant);
            }

            Surge Pulse(float along,float gain)
            {
                var pos=center+forward*(along*hull.Length);
                if(!game.WaterPoint(pos,out _,out _) || game._waterDepth.Ice?.Blocked((int)pos.X,(int)pos.Y)==true)
                    return default;
                return new(pos,forward,time,gain*scale*_shipSinking.Surge);
            }
            void Spread(Surge pulse)
            {
                float age=time-pulse.Born;
                if(pulse.Power>0 && age>=0 && age<2.35f)
                    game._oceanMesh.RegisterSubmarine(pulse.Origin,pulse.Origin,pulse.Forward,age,pulse.Power);
            }
        }

        private void VentHull(Ra2Game game,Vector2 center,HullProfile hull,ShipMotion pose,
            float progress,float scale,float time)
        {
            if(progress>.91f)return;
            int step=_ventStep++;
            var rotation=pose.Orientation;
            var water=game._sea.Wakes;
            float fill=MathF.Sin(MathF.PI*progress);
            int count=GraphicsQuality.Active.WeatherCount(8);
            // 左右舷各取三个舱段，用和 VXL 一样的姿态测量舷缘与局部浪面的高差。
            for(int k=0;k<6;k++)
            {
                float sign=(k&1)==0 ? 1 : -1;
                float along=(k/2-1)*.68f;
                float beam=sign*hull.Beam*(1-.38f*along*along);
                var vent=Vector3.Transform(new Vector3(along*hull.Length,beam,.13f),rotation);
                var origin=center+new Vector2(vent.X,vent.Y);
                if(!game.WaterPoint(origin,out _,out float wave) ||
                    game._waterDepth.Ice?.Blocked((int)origin.X,(int)origin.Y)==true)continue;
                float z=-pose.Heave-vent.Z*VoxelSurface.Vertical;
                float below=z+wave;
                var normal=Vector2.Normalize(new Vector2(pose.Cos*along*.55f-pose.Sin*sign,
                    pose.Sin*along*.55f+pose.Cos*sign));
                float crest=Math.Clamp(1-MathF.Abs(below-.06f)/.49f,0,1)*fill*scale;
                if(crest>.03f && (step+k)%4==0)
                    water.FloodRipple(origin,normal,.40f+.30f*hull.Length,crest*_shipSinking.Ripples,time);

                float gas=below>.035f ? fill*scale*_shipSinking.Bubbles : 0;
                float wash=crest*_shipSinking.Surge;
                if(gas<=0 && wash<=0)continue;
                for(int j=0;j<count;j++)
                {
                    var p=origin+new Vector2(Signed(),Signed())*(.048f+.1f*hull.Beam);
                    if(gas>0 && U()<.55f*gas && _gas.Count<650)
                    {
                        var drift=normal*(.055f+.16f*U())+new Vector2(Signed(),Signed())*.048f;
                        _gas.Add(new(p,drift,z,.18f+.34f*U(),time,1.02f+.69f*U(),
                            .58f+.38f*U(),6.28f*U()));
                    }
                    if(wash>0 && U()<.71f*wash)
                    {
                        _froth.Add(new(p,normal*(.22f+.56f*U()),.04f+.083f*U(),
                            time,.47f+.62f*U(),.46f+.42f*U()));
                        if(U()<.57f*wash)
                            _drops.Add(new(p,normal*(.34f+.62f*U()),.75f+1.38f*U(),
                                .39f+.42f*U(),time,.55f+.37f*U()));
                    }
                }
            }
        }
    }
}
#endif
