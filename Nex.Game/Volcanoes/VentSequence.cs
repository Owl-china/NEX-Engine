#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using static System.MathF;
namespace Nex.App;

public sealed partial class Ra2Game
{
    private VentSequence _sequence=null!; // Live only while _active is set.
    internal enum VentMode { Together, Alternate, Relay }

    // Settings are read with the pulse table, before the simulation starts. A
    // missing shape section keeps the old all-mouth behavior for local INIs.
    internal sealed class VentProfile
    {
        internal VentMode Mode;
        internal int[] Order=[];
        internal bool RotateStart,FinalTogether,ShareFeed;
        internal float Lead,Delay,Sector,Lift;
        internal float RelayWindow=.87f,MinJet=.42f,RiseMargin=.08f;
        internal float Angle=.48f,Arc=2.24f,Nearest=794,Farthest=987;
        internal float Flight=1,Jitter=1,Jet=1,First=.08f,Last=.77f;
        internal float Runout=1,Width=1,Fan=.89f;
        internal float SmokeSpread,SmokeSize=1,SmokeOpacity=1;
        internal VentProfile Scaled(float flight,float jet,float lift,float runout,float width,float fan)
        {
            // Order is read-only after parsing. Preserve the unscaled shape for
            // idle art and apply the preset once, never once per eruption.
            var view=(VentProfile)MemberwiseClone();
            view.Flight*=flight;view.Jet*=jet;view.Lift*=lift;
            view.Runout*=runout;view.Width*=width;view.Fan*=fan;
            return view;
        }
        internal void Read(string name,string[] values,Func<int,float,float,float> at,Func<int,int,int,int> whole)
        {
            int arity=name switch{"Landing"=>4,"LaunchWindow"=>2,"Order"=>values.Length,_=>1};
            if(values.Length!=arity)throw new InvalidDataException($"Wrong number of values for {name}");
            switch(name){
                case "Mode":
                    Mode=values[0] switch{
                        "Together"=>VentMode.Together,"Alternate"=>VentMode.Alternate,"Relay"=>VentMode.Relay,
                        _=>throw new InvalidDataException("Unknown volcanic Mode "+values[0])};
                    break;
                case "Order":
                    Order=new int[values.Length];
                    var seen=new bool[Order.Length];
                    for(int i=0;i<Order.Length;i++){
                        int n=whole(i,0,Order.Length-1);
                        if(seen[n])throw new InvalidDataException("Duplicate volcanic outlet");
                        seen[n]=true;Order[i]=n;
                    }
                    break;
                case "RotateStart":RotateStart=whole(0,0,1)==1;break;
                case "FinalTogether":FinalTogether=whole(0,0,1)==1;break;
                case "ShareFeed":ShareFeed=whole(0,0,1)==1;break;
                case "Lead":Lead=at(0,0,5);break;
                case "Delay":Delay=at(0,0,1.5f);break;
                case "Sector":Sector=at(0,0,1);break;
                case "RelayWindow":RelayWindow=at(0,.5f,1);break;
                case "MinJet":MinJet=at(0,.25f,1);break;
                case "RiseMargin":RiseMargin=at(0,0,.5f);break;
                case "Landing":
                    Angle=at(0,0,PI);Arc=at(1,0,PI-Angle);
                    Nearest=at(2,500,1100);Farthest=at(3,Nearest,1100);break;
                case "Flight":Flight=at(0,.6f,1.25f);break;
                case "Jitter":Jitter=at(0,0,1);break;
                case "LaunchWindow":First=at(0,0,1);Last=at(1,First,1);break;
                case "Jet":Jet=at(0,.25f,1.5f);break;
                case "Lift":Lift=at(0,0,18);break;
                case "Runout":Runout=at(0,.4f,1.4f);break;
                case "Width":Width=at(0,.75f,2.3f);break;
                case "Fan":Fan=at(0,0,1.5f);break;
                case "SmokeSpread":SmokeSpread=at(0,0,1);break;
                case "SmokeSize":SmokeSize=at(0,.5f,2.5f);break;
                case "SmokeOpacity":SmokeOpacity=at(0,0,2);break;
                default:throw new InvalidDataException("Unknown volcano shape key "+name);
            }
        }
    }

    // Compile once for one eruption. A slot is a pressure window at a real
    // mouth, not a second simulated emitter. All consumers use simulation age.
    internal sealed class VentSequence
    {
        internal readonly record struct Slot(int Mouth,int Rank,float At,float Span,float Power,float Lead);
        internal readonly VentProfile Profile;
        internal readonly Slot[][] Beats;
        internal readonly int[] Fronts;
        private readonly Slot[][] _byMouth;
        private readonly WaveTrain _train;
        internal VentSequence(WaveTrain train,Nex.Core.Volcano v)
            :this(train,v.Id,v.Vents,v.Cycles,v.FrontCount) { }
        internal VentSequence(WaveTrain train,int site,IReadOnlyList<(int X,int Y,int H,int R)> vents,int cycle,int fronts)
        {
            if(!train.Supports(site))throw new InvalidDataException($"Preset {train.Preset} cannot run on site {site}");
            _train=train;
            int mouths=vents.Count;
            Profile=train.ProfileFor(site);
            var style=Profile;
            if(mouths<1 || (style.Order.Length>0 && style.Order.Length!=mouths))
                throw new InvalidDataException($"Shape {site%4+1} has {mouths} mouths, check Order");
            int count=train.Beats.Count;
            Beats=new Slot[count][];
            Fronts=new int[count];
            var byMouth=new List<Slot>[mouths];
            var spatialRank=new int[mouths];
            for(int m=0;m<mouths;m++){
                byMouth[m]=new(count);
                for(int n=0;n<mouths;n++)
                    if(vents[n].X<vents[m].X || vents[n].X==vents[m].X && n<m)spatialRank[m]++;
            }
            int lastFeed=0;
            for(int i=0;i<count;i++){
                var wave=train.Beats[i];
                bool single=style.Mode==VentMode.Alternate && !(i==count-1 && style.FinalTogether);
                int size=single?1:mouths;
                var slots=Beats[i]=new Slot[size];
                float step=0,duration=wave.Span;
                if(style.Mode==VentMode.Relay && size>1){
                    // Use the quiet part of this beat, then compress fast relays.
                    // End before the next beat or the start of cooling.
                    float gap=i==count-1?wave.Span+train.CoolingDelay:train.Gap(i);
                    float limit=Max(wave.Span,gap*style.RelayWindow);
                    step=Min(style.Delay,(limit-wave.Span*style.MinJet)/(size-1));
                    duration=Min(wave.Span,limit-step*(size-1));
                }
                for(int j=0;j<size;j++){
                    int rank=single?(i+(style.RotateStart?cycle:0))%mouths:j;
                    int m=style.Order.Length>0?style.Order[rank]:rank;
                    float at=wave.Time+step*j;
                    float lead=train.LeadTime(i);
                    if(style.Lead>0){
                        lead=i==0?Min(style.Lead,train.Warning):Min(lead,style.Lead);
                        if(step>0 && j>0)lead=Min(lead,step);
                    }
                    var slot=new Slot(m,spatialRank[m],at,duration,wave.Intensity,lead);
                    slots[j]=slot;byMouth[m].Add(slot);
                }
                if(wave.Feed)lastFeed=i;
                if(!style.ShareFeed){Fronts[i]=wave.Feed?fronts:0;continue;}
                // E.g. a four-front feed spanning two alternating jets is 2+2,
                // even when only the left mouth coincides with each feed flag.
                int next=i+1;
                while(next<count && !train.Beats[next].Feed)next++;
                int span=next-lastFeed;
                Fronts[i]=fronts/span+(i-lastFeed<fronts%span?1:0);
            }
            _byMouth=Array.ConvertAll(byMouth,m=>m.ToArray());
        }
        internal float Power(int mouth,float age)
        {
            float best=_train.Minimum(age);
            foreach(var s in _byMouth[mouth]){
                if(s.At>age)break;
                if(age<=s.At+1.06f*s.Span)
                    best=Max(best,WaveTrain.PressureAt(age-s.At,s.Span,s.Power));
            }
            return best;
        }
        internal float Buildup(int mouth,float age)
        {
            float best=0;
            foreach(var s in _byMouth[mouth]){
                if(age<s.At-s.Lead)continue;
                if(age<=s.At+.12f)
                    best=Max(best,WaveTrain.RiseAt(age,s.At,s.Lead,s.Power));
            }
            return best;
        }
        internal float Bearing(Slot slot,float pick)
        {
            // X increases to the right. Positive local Y faces the viewer.
            float sector=(_byMouth.Length-1-slot.Rank+pick)/_byMouth.Length;
            return Profile.Angle+Profile.Arc*float.Lerp(pick,sector,Profile.Sector);
        }
        internal float AshDuration(int beat,float ordinary)
        {
            var jets=Beats[beat];
            float delay=jets[^1].At-jets[0].At;
            // Ensure even a very slow relay can release from the last lip.
            return delay>0?delay+Max(jets[^1].Span,delay/(AshCloud.Bands-2)):ordinary;
        }
        internal int AshOutlet(int beat,int band,float release)
        {
            var jets=Beats[beat];
            if(jets.Length==1)return jets[0].Mouth;
            if(jets[^1].At>jets[0].At){
                float time=jets[0].At+release;
                for(int i=1;i<jets.Length;i++)if(jets[i].At>time)return jets[i-1].Mouth;
                // After the final vent opens there is no new feed from the
                // first mouth. Earlier ash keeps drifting in its original band.
                return jets[^1].Mouth;
            }
            return jets[band%jets.Length].Mouth;
        }
        internal static int ClosestMouth(IReadOnlyList<(int X,int Y,int H,int R)> vents,float x,float y)
        {
            int nearest=0;float best=float.MaxValue;
            for(int i=0;i<vents.Count;i++){
                float d=SquareE(vents[i].X-x)+SquareE(vents[i].Y-y);
                if(d<best){best=d;nearest=i;}
            }
            return nearest;
        }
    }
}
#endif
