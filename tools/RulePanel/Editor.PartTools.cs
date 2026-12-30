using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Nex.Core;

namespace Nex.Tools;

internal partial class Editor
{
    // Coordinates refer to the rest-space node, never to a camera. Picking,
    // typing and the three orthographic drag planes all use this same model.
    sealed class PartTools(StudioAssets.Plan plan)
    {
        internal const int Move=0,Rotate=1,Grip=2,Axis=3,Mount=4,Mass=5;
        internal static readonly string[] Titles=["移动","旋转","参考中心","旋转轴心","装配挂点","物理质心"];
        internal readonly StackPanel Panel=new();
        internal readonly UniformGrid Actions=new(){Columns=2,Margin=new Thickness(0,5,0,0)};
        internal readonly ComboBox Menu=new(){MinHeight=34,Margin=new Thickness(0,6,0,5)};
        readonly Button[] modes=new Button[6];
        readonly Button solo=Tool("单独显示"),focus=Tool("定位部件");
        internal readonly Button Align=Tool("使用几何中心"),Reset=Tool("重置本项");
        internal readonly TextBlock Details=Note("",Blue,13);
        internal int Index,Property;
        internal bool Isolated,Ready;
        internal bool Angle=>Property==Rotate;
        internal ModelPartNode Node=>plan.Nodes[Index];
        internal string Key=>Node.Key;
        internal bool Empty=>Node.SampleCount==0;
        internal string Title=>Titles[Property];
        int Channel=>Key switch {ModelLayout.Tower=>ModelLayout.Turret,ModelLayout.Tube=>ModelLayout.Barrel,_=>-1};
        internal Vector3 Value(ModelLayout layout)
        {
            var p=layout.Pose(Key);
            return Property switch {
                Rotate=>p.Degrees,
                Grip=>p.Reference??Node.GeometricCenter,
                Axis=>p.Pivot??Node.Origin,
                Mount=>p.Attachment??Node.Origin,
                Mass=>p.Mass??plan.MassCenter(Index),
                _=>Channel>=0?layout.Mount(Channel,Node.BindToParent.Translation):p.Offset
            };
        }
        internal bool Modified(ModelLayout layout)
        {
            var p=layout.Pose(Key);
            return Property switch {
                Rotate=>p.Degrees!=default,Grip=>p.Reference!=null,Axis=>p.Pivot!=null,
                Mount=>p.Attachment!=null,Mass=>p.Mass!=null,
                _=>Channel>=0?layout.Points[Channel].Count>0:p.Offset!=default
            };
        }
        internal void Set(ModelLayout layout,Vector3? v,bool all=false)
        {
            if((Property==Move||all)&&Channel>=0)
            {
                var list=layout.Points[Channel];list.Clear();
                if(v.HasValue&&!all)list.Add(v.Value);
                if(!all)return;
            }
            var p=layout.Pose(Key);
            layout.SetPose(Key,all?default:Property switch {
                Rotate=>p with {Degrees=v??default},Grip=>p with {Reference=v},Axis=>p with {Pivot=v},
                Mount=>p with {Attachment=v},Mass=>p with {Mass=v},_=>p with {Offset=v??default}
            });
        }
        internal Vector3 Handle(ModelLayout layout)
        {
            var p=layout.Pose(Key);
            var at=Property switch {
                Move=>p.Reference??Node.GeometricCenter,Rotate=>p.Pivot??Node.Origin,_=>Value(layout)
            };
            // Edit the grip on the unshifted part. The second cross shows
            // where this point actually lands after assembly.
            return Vector3.Transform(at,Property==Mount?
                (p with {Attachment=null}).Local(Node.Origin)*plan.ParentSpace[Index]:plan.World[Index]);
        }
        internal Matrix4x4 Inverse()
        {
            // Changing the pivot itself moves its handle in parent axes, even
            // on a rotated object. Attachment uses the unshifted local frame.
            Matrix4x4 m=Property is Move or Axis?plan.ParentSpace[Index]:plan.World[Index];
            return Matrix4x4.Invert(m,out var inverse)?inverse:Matrix4x4.Identity;
        }
        internal static int RotationAxis(LayoutPane pane)=>pane.Top?2:pane.Camera.Angle==LayoutAngle.Front?0:1;
        internal static float AngleDelta(Point from,Point to,Point pivot)
        {
            var a=from-pivot;var b=to-pivot;
            return (float)(Math.Atan2(a.X*b.Y-a.Y*b.X,a.X*b.X+a.Y*b.Y)*180/Math.PI);
        }
        internal void Paint(LayoutPane pane,ModelLayout model,bool small)
        {
            var layer=pane.Overlay;
            pane.Labels.Clear();
            if(Empty)return;
            var handle=Handle(model);
            var camera=pane.Camera;
            if(!camera.InFront(handle))return;
            Point q=camera.Project(handle);
            pane.Labels.Add(q);
            double r=small?17:11;
            var center=camera.Project(Vector3.Transform(Node.GeometricCenter,plan.World[Index]));
            var other=Property==Mount?camera.Project(Vector3.Transform(Value(model),plan.World[Index])):center;
            if((q-other).Length>r*1.4)
            {
                Stroke(layer,other.X,other.Y,q.X,q.Y,Blue,small?2.5:1.5);
                Ring(layer,other.X,other.Y,r*.5,Blue).StrokeThickness=small?3:2;
            }
            if(Angle&&!pane.Orbit)
            {
                int axis=RotationAxis(pane);
                float degrees=Value(model)[axis];
                double theta=degrees*Math.PI/180;
                double edge=Math.Min(Math.Min(q.X,800-q.X),Math.Min(q.Y,540-q.Y));
                double radius=Math.Clamp(edge*.83,small?42:31,small?98:77);
                Ring(layer,q.X,q.Y,radius,Gold).StrokeThickness=small?3:2;
                var end=q+new System.Windows.Vector(Math.Cos(theta),Math.Sin(theta))*radius;
                Stroke(layer,q.X,q.Y,end.X,end.Y,Gold,small?3:2);
                var knob=Ring(layer,end.X,end.Y,r*.72,Gold);knob.Fill=Deep;knob.StrokeThickness=small?4:2;
                var tag=Note(new[]{"翻滚","俯仰","偏航"}[axis]+$"   {degrees:0.#}°",Gold,small?26:17);
                tag.Background=Deep;
                Place(layer,tag,18,10);
            }
            var ring=Ring(layer,q.X,q.Y,r,Gold);
            ring.StrokeThickness=small?3.6:2;
            Ring(layer,q.X,q.Y,r*.24,Gold).Fill=Gold;
            Stroke(layer,q.X-r*1.7,q.Y,q.X-r*.55,q.Y,Gold,small?3:2);
            Stroke(layer,q.X+r*.55,q.Y,q.X+r*1.7,q.Y,Gold,small?3:2);
            Stroke(layer,q.X,q.Y-r*1.7,q.X,q.Y-r*.55,Gold,small?3:2);
            Stroke(layer,q.X,q.Y+r*.55,q.X,q.Y+r*1.7,Gold,small?3:2);
        }
        internal void Build(Func<bool> commit,Action refresh,Action focusHandler,Action reset,Action align)
        {
            Menu.ItemsSource=plan.Labels;
            Panel.Children.Add(Menu);
            var grid=new UniformGrid{Columns=3,Margin=new Thickness(0,0,0,8)};
            for(int i=0;i<Titles.Length;i++)
            {
                int index=i;
                var b=modes[i]=Tool(Titles[i],()=>{
                    if(index==Property||!commit())return;
                    Property=index;refresh();
                });
                b.Height=32;b.FontSize=13;b.Padding=new Thickness(1,3,1,3);
                b.BorderThickness=new Thickness(0);b.Margin=new Thickness(2);grid.Children.Add(b);
            }
            Panel.Children.Add(grid);
            foreach(var b in new[]{solo,focus,Align,Reset})
            {
                b.Padding=new Thickness(2,4,2,4);b.Margin=new Thickness(2);b.Height=32;
                b.FontSize=13;Actions.Children.Add(b);
            }
            Menu.SelectionChanged+=(_,_)=>{
                if(!Ready||Menu.SelectedIndex<0||Menu.SelectedIndex==Index)return;
                int next=Menu.SelectedIndex;
                if(!commit()){Menu.SelectedIndex=Index;return;}
                Index=next;refresh();
            };
            solo.Click+=(_,_)=>{if(commit()){Isolated=!Isolated;refresh();}};
            focus.Click+=(_,_)=>{if(commit())focusHandler();};
            Reset.SetResourceReference(StyleProperty,"Danger");
            Reset.Click+=(_,_)=>reset();
            Align.Click+=(_,_)=>align();
        }
        internal void Update(ModelLayout model,TextBlock heading,TextBlock subtitle,TextBlock help,
            TextBlock hint,TextBlock gestures,TextBlock message)
        {
            Ready=false;Menu.SelectedIndex=Index;Ready=true;
            Menu.ToolTip=Node.Name;
            solo.Content=Isolated?"显示全部":"单独显示";
            solo.Background=Isolated?ColorOf("PartSelection"):Deep;solo.Foreground=Isolated?Blue:Ink;
            focus.IsEnabled=!Empty;
            Align.IsEnabled=!Empty&&Property>=Grip;
            Reset.IsEnabled=Modified(model);
            for(int i=0;i<modes.Length;i++)
            {
                modes[i].Background=i==Property?ColorOf("PartSelection"):Deep;
                modes[i].Foreground=i==Property?Blue:Ink;
            }
            heading.Text="部件   /   "+Title;
            subtitle.Text=(plan.Fragment(Index)?"坠毁分件":plan.Format)+"   ·   "+Node.SampleCount.ToString("N0")+" 体素";
            help.Text=Empty?"当前分件为空。请先在坠毁分件页分配体素。":Property switch {
                Move=>Channel>=0?"与炮塔、炮管页共用位置。拖动模型或金色十字调整位置。":"在三视图点选并拖动部件。拖动金色十字可移动整个所选组。",
                Rotate=>"拖动金色圆环旋转，或直接输入角度。旋转绕当前轴心进行。",
                Grip=>"改变移动时的抓取点。模型位置和动画轴心保持原样。",
                Axis=>"调整旋转中心。旋翼沿此轴转动，已有旋转会同步更新。",
                Mount=>"金色为调整前的挂点，蓝色为装配位置。移动挂点会改变部件相对父件的位置。",
                _=>plan.Fragment(Index)?"碎片脱离后绕此点翻滚。默认按体素计算。":
                    "用于飞行器解体时的质心计算。没有独立物理模拟的部件只保存数值。"
            };
            var c=Node.GeometricCenter;
            Details.Text=FormattableString.Invariant($"几何中心    {c.X:0.###}  /  {c.Y:0.###}  /  {c.Z:0.###}");
            hint.Text=Angle?"俯视调偏航，正视调翻滚，右视调俯仰。可输入 ±360°。":
                "前、右、上为正，单位为格。按住 Shift 可放大微调步长。";
            gestures.Text="按 Ctrl 单击模型可选部件。拖动透视图旋转视角，滚轮缩放。";
            message.Text=Empty?"空分件 · 可重置已保存的数值":(Modified(model)?"已自定义":"沿用默认")+"   ·   "+plan.Labels[Index]+
                (plan.Fragment(Index)?"   ·   仅用于解体":"");
        }
    }
}
