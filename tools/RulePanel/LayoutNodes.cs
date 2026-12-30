using System.Numerics;
using Nex.Core;

namespace Nex.Tools;

sealed partial class StudioAssets
{
    internal sealed partial class Plan : IModelPartSource
    {
        public string Format=>"VXL";
        public IReadOnlyList<ModelPartNode> Nodes=>nodes;
        readonly List<ModelPartNode> nodes=[];
        readonly Dictionary<string,int> byKey=new(StringComparer.Ordinal);
        readonly List<(int Piece,int Begin,int End)> spans=[];
        internal readonly List<string> Labels=[];
        internal readonly List<Matrix4x4> World=[],ParentSpace=[];
        readonly List<Matrix4x4> draw=[],local=[];
        internal int NodeIndex(string key)=>byKey.GetValueOrDefault(key,-1);
        internal Matrix4x4 WorldOf(string key)=>byKey.TryGetValue(key,out int i)?World[i]:Matrix4x4.Identity;
        internal int Register(string key,string parent,string name,string label,int piece,Vector3 origin,Vector3 mount=default)
        {
            int i=nodes.Count;
            byKey.Add(key,i);
            nodes.Add(new(key,parent,name,origin,default,Matrix4x4.CreateTranslation(mount),0));
            Labels.Add(label);
            spans.Add((piece,Samples.Count,Samples.Count));
            World.Add(Matrix4x4.Identity);ParentSpace.Add(Matrix4x4.Identity);
            draw.Add(Matrix4x4.Identity);local.Add(Matrix4x4.Identity);
            return i;
        }
        internal void SealNode(int i,Vector3 baseline)
        {
            var (piece,begin,_)=spans[i];
            int count=Samples.Count-begin;
            if(count==0)return;
            var sum=Vector3.Zero;
            for(int j=begin;j<Samples.Count;j++)sum+=Samples[j].Position;
            spans[i]=(piece,begin,Samples.Count);
            nodes[i]=nodes[i] with {GeometricCenter=sum/count-baseline,SampleCount=count};
            if(Labels[i].Contains("旋翼")&&Math.Abs(nodes[i].GeometricCenter.X)>.05f)
                Labels[i]=Labels[i].Replace("旋翼",nodes[i].GeometricCenter.X>0?"前旋翼":"后旋翼");
        }
        int fragmentStart=-1;
        internal void RegisterFragments(string[] names)
        {
            fragmentStart=nodes.Count;
            for(int i=0;i<names.Length;i++)
                Register(ModelLayout.DebrisKey(i),ModelLayout.Body,names[i],"分件   /   "+names[i],0,default);
        }
        internal bool Fragment(int i)=>fragmentStart>=0&&i>=fragmentStart;
        internal int[] Indices=[];
        int selection=-1;
        bool solo,sections,raw;
        readonly List<(int Node,int Section,Vector3 Sum,int Count)> partitionGroups=[];
        readonly Vector3[] massCenters=new Vector3[5];
        internal Vector3 MassCenter(int index)=>Fragment(index)?massCenters[index-fragmentStart]:nodes[index].GeometricCenter;
        internal void GroupSamples()
        {
            if(fragmentStart<0)return;
            partitionGroups.Clear();
            var groups=new Dictionary<(int Node,int Section),(Vector3 Sum,int Count)>();
            for(int j=0;j<Samples.Count;j++)
            {
                var s=Samples[j];
                var key=(s.Node,Indices[j]);
                var a=groups.GetValueOrDefault(key);
                groups[key]=(a.Sum+s.Position,a.Count+1);
            }
            foreach(var (key,a) in groups)partitionGroups.Add((key.Node,key.Section,a.Sum,a.Count));
        }
        void UpdateFragments(ModelLayout model)
        {
            Span<Vector3> sums=stackalloc Vector3[5];
            Span<Vector3> mass=stackalloc Vector3[5];
            Span<int> counts=stackalloc int[5];
            sums.Clear();mass.Clear();counts.Clear();
            foreach(var (index,n,sum,count) in partitionGroups)
            {
                var node=nodes[index];
                var m=node.Key==ModelLayout.Body?Matrix4x4.Identity:local[index];
                var delta=node.Key!=ModelLayout.Body&&model.Pose(node.Key).Mass is {} at?at-node.GeometricCenter:default;
                var center=sum/count;
                sums[n]+=Vector3.Transform(center,m)*count;
                mass[n]+=Vector3.Transform(center+delta,m)*count;
                counts[n]+=count;
            }
            for(int i=0;i<5;i++)
            {
                int id=fragmentStart+i;
                var center=sums[i]/Math.Max(1,counts[i]);
                massCenters[i]=mass[i]/Math.Max(1,counts[i]);
                nodes[id]=nodes[id] with {GeometricCenter=center,Origin=center,SampleCount=counts[i]};
            }
        }
        // File-level placements and raw HVA limbs share one chain. A fragment
        // preview inserts its local pose between each posed limb and the body.
        internal bool Sync(ModelLayout model,bool cutting,int selected,bool isolate)
        {
            bool fragments=Fragment(selected);
            bool changed=selection!=selected||solo!=isolate||sections!=fragments||raw!=cutting;
            selection=selected;solo=isolate;sections=fragments;raw=cutting;
            var body=model.BodyTransform();
            var turret=model.TurretTransform(DefaultPivot)*body;
            for(int i=0;i<nodes.Count;i++)
            {
                if(i==fragmentStart)UpdateFragments(model);
                var node=nodes[i];
                var parent=node.Parent==""?Matrix4x4.Identity:node.Parent==ModelLayout.Tower?turret:WorldOf(node.Parent);
                var pose=model.Pose(node.Key);
                local[i]=pose.Local(node.Origin);
                ParentSpace[i]=model.ParentSpace(node,parent);
                var matrix=local[i]*ParentSpace[i];
                if(World[i]!=matrix)changed=true;
                World[i]=matrix;
                draw[i]=spans[i].Piece==0?matrix:Matrix4x4.CreateTranslation(-DefaultPivot)*matrix;
            }
            if(fragments)
            {
                for(int i=0;i<fragmentStart;i++)
                    draw[i]=nodes[i].Key==ModelLayout.Body?Matrix4x4.Identity:local[i];
            }
            return changed;
        }
        internal Matrix4x4 SeatOrientation
        {
            get {var m=WorldOf(ModelLayout.Body);m.Translation=default;return m;}
        }
        internal (Vector3 Low,Vector3 High) VisibleBounds(bool hullOnly=false)
        {
            Vector3 low=new(float.PositiveInfinity),high=new(float.NegativeInfinity);
            var deckRotation=SeatOrientation;
            void Collect(Plan plan,Vector3 translation)
            {
                foreach(var face in plan.Faces)
                {
                    if(hullOnly&&face.Piece!=0)continue;
                    if(!plan.FacePose(face,out var m,out _))continue;
                    if(plan!=this)m*=deckRotation;
                    var c=Vector3.Transform(face.Center,m)+translation;
                    var extent=Vector3.Abs(Vector3.TransformNormal(face.U,m))+Vector3.Abs(Vector3.TransformNormal(face.V,m));
                    low=Vector3.Min(low,c-extent);high=Vector3.Max(high,c+extent);
                }
            }
            Collect(this,default);
            if(!hullOnly&&Aircraft!=null)
                foreach(var p in Seats)Collect(Aircraft,p);
            return float.IsFinite(low.X)?(low,high):(Low,High);
        }
        internal bool FacePose(Face f,out Matrix4x4 matrix,out bool accent)
        {
            return ResolvePose(Samples[f.Index].Node,sections?Indices[f.Index]:0,out matrix,out accent);
        }
        bool ResolvePose(int i,int section,out Matrix4x4 matrix,out bool accent)
        {
            accent=false;
            if(raw){matrix=Matrix4x4.Identity;return true;}
            matrix=draw[i];
            if(sections)
            {
                int fragment=fragmentStart+section;
                matrix*=World[fragment];
                accent=fragment==selection;
            }
            else if(selection>=0)
                accent=i==selection||nodes[i].Parent==nodes[selection].Key&&nodes[i].Key.Length>1;
            return !solo||accent;
        }

        // Only the completed mesh and immutable per-cut arrays can be shared with a
        // render worker. Resolve the mutable pose, selection and deck rotation on
        // the dispatcher once per node, instead of once per face per camera.
        internal readonly struct FaceState(Matrix4x4 pose,int id,bool visible,bool accent)
        {
            internal readonly Matrix4x4 Pose=pose;
            internal readonly int Id=id;
            internal readonly bool Visible=visible,Accent=accent;
        }
        internal sealed class Surface
        {
            internal readonly List<Face> Faces;
            internal readonly List<Face>? Caps;
            internal readonly List<Sample> Samples;
            internal readonly int[]? Colors;
            readonly int[]? indices;
            readonly FaceState[] states;
            readonly int stride;
            internal Surface(Plan p,bool cuts,Matrix4x4? deck=null)
            {
                Faces=p.Faces;Samples=p.Samples;
                Caps=p.ShowCaps?p.Caps:null;
                Colors=cuts||p.sections?p.partColors:null;
                indices=p.sections?p.Indices:null;
                stride=p.sections?p.nodes.Count-p.fragmentStart:1;
                states=new FaceState[p.nodes.Count*stride];
                for(int i=0;i<p.nodes.Count;i++)
                for(int j=0;j<stride;j++)
                {
                    bool visible=p.ResolvePose(i,j,out var pose,out bool accent);
                    if(deck.HasValue)pose*=deck.Value;
                    int id=deck.HasValue?-1:p.sections?p.fragmentStart+j:i;
                    states[i*stride+j]=new(pose,id,visible,accent);
                }
            }
            internal ref readonly FaceState State(int node,int sample)=>
                ref states[node*stride+(indices==null?0:indices[sample])];
        }
        internal sealed class Scene(Plan plan,bool cuts)
        {
            internal readonly Surface Hull=new(plan,cuts);
            internal readonly Surface? Aircraft=plan.Aircraft==null?null:new(plan.Aircraft,cuts,plan.SeatOrientation);
            internal readonly Vector3[] Seats=plan.Seats;
            internal readonly bool Cuts=cuts;
        }
    }
}
