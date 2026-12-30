using System.Windows;
using Profile=Nex.Engine.MeshUnitProfile;
using Unit=Nex.Core.Unit;
namespace LightStudio;

// 只缓存当前整车相对朝向或当前车体下的炮组。整圈沿用同一个坐标系。
internal readonly record struct TurnSet(Rig Rig,Profile Light,Pose AtZero,bool Turret)
{
    public int Count=>Turret?Unit.TurretFacings:Unit.Facings;
    public Pose At(int index)=>AtZero.Turn(index,Turret);
    public IEnumerable<Pose> Nearest(Pose p)
    {
        int first=Turret?p.Aim:p.Hull;
        for(int i=0;i<Count;i++){
            int d=(i+1)/2;
            yield return At(first+(i%2==1?d:-d));
        }
    }
}
public partial class MainWindow
{
    TurnSet? preparing;
    CancellationTokenSource? turnCancel;
    Task? turnTask;
    bool autoPrepare=true;
    void CancelTurns(){
        preparing=null;
        turnCancel?.Cancel();
        turnCancel=null;
    }
    void ToggleTurns(object sender,RoutedEventArgs e){
        autoPrepare=!autoPrepare;
        PrepareTurns();
    }
    void PrepareTurns(){
        if(!autoPrepare||rig==null||closing||busy||WindowState==WindowState.Minimized){
            CancelTurns();
            TurnStatus.Content=autoPrepare?"转向缓存":"缓存已停";
            return;
        }
        if(hold)return;
        var set=new TurnSet(rig,current,pose.At(0,turret),turret);
        if(set==preparing)return;
        CancelTurns();
        preparing=set;
        var stop=turnCancel=new CancellationTokenSource();
        turnTask=FillTurns(set,stop);
    }
    async Task FillTurns(TurnSet set,CancellationTokenSource stop){
        var token=stop.Token;
        try{
            int count=set.Count;
            TurnStatus.Content="准备转向";
            // 连续拖动太阳或材质滑块时不做整圈工作。
            await Task.Delay(720,token);
            int parallel=Environment.ProcessorCount>=4&&set.Rig.Triangles<=1500000?2:1;
            var requested=new HashSet<Pose>();
            while(!token.IsCancellationRequested && preparing==set){
                var needed=new List<Pose>(parallel);
                int ready=0;
                long bytes=0;
                foreach(var next in set.Nearest(pose)){
                    if(cache.TryGetValue((set.Light,next),out var frame)){
                        ready++;bytes+=Cost(frame);
                    }else if(needed.Count<parallel&&!requested.Contains(next))needed.Add(next);
                }
                if(ready==count){TurnStatus.Content=$"已缓存 {count} 帧";return;}
                TurnStatus.Content=$"缓存 {ready}/{count}";
                // 单组明显超过预算时保留手动查看帧，避免反复淘汰重绘。
                if(needed.Count==0||ready>=4&&bytes*count>ready*44L*1024*1024){
                    TurnStatus.Content="按需缓存";return;
                }
                foreach(var target in needed)requested.Add(target);
                var jobs=needed.Select(target=>Task.Run(()=>set.Rig.Render(set.Light,target),token));
                var frames=await Task.WhenAll(jobs);
                if(token.IsCancellationRequested||preparing!=set||closing)return;
                for(int i=0;i<frames.Length;i++)Cache((set.Light,needed[i]),frames[i]);
            }
        }catch(OperationCanceledException)when(token.IsCancellationRequested){}
        catch(Exception)when(!token.IsCancellationRequested){TurnStatus.Content="按需缓存";}
        catch(Exception)when(token.IsCancellationRequested){}
        finally{
            if(ReferenceEquals(turnCancel,stop))turnCancel=null;
            stop.Dispose();
        }
    }
}
