using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.IO;
using System.Diagnostics;
using System.Text.Json;
using Nex.Engine;
using Nex.Engine.Formats;
using System.Security.Cryptography;
using System.Numerics;
using Profile=Nex.Engine.MeshUnitProfile;

namespace LightStudio;
public partial class MainWindow
{
    void FailTest(Exception e){
        File.WriteAllText(Path.Combine(testDir!,"error.txt"),e.ToString());Application.Current.Shutdown(1);
    }
    async Task Verify(string folder){
        var events=new List<string>();
        void Assert(bool ok,string msg){if(!ok)throw new Exception(msg);events.Add(msg);}
        async Task Idle(){if(renderTask!=null)await renderTask;await Dispatcher.InvokeAsync(UpdateLayout,DispatcherPriority.ApplicationIdle);}
        void Snap(string label){
            var el=(FrameworkElement)Content;
            var bmp=new RenderTargetBitmap((int)Math.Ceiling(el.ActualWidth+40),(int)Math.Ceiling(el.ActualHeight+28),96,96,PixelFormats.Pbgra32);
            bmp.Render(this);var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
            using var f=File.Open(Path.Combine(folder,label+".png"),FileMode.CreateNew);
            enc.Save(f);
        }
        async Task Click(Button b){
            var peer=new ButtonAutomationPeer(b);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
            await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);await Idle();
        }
        static string Digest(string file){using var stream=File.OpenRead(file);return Convert.ToHexString(SHA256.HashData(stream));}
        if(!File.Exists(Path.Combine(lib.Root,"test-only.txt")))throw new Exception("Must use isolated fixture");
        var paths=lib.Settings.Sources.Select(x=>lib.Absolute(x.Path)).ToArray();
        Assert(paths.Length==4&&paths.All(s=>s.StartsWith(Path.Combine(lib.Root,"assets")+Path.DirectorySeparatorChar)),"isolated fixtures");
        var hashes=paths.Select(Digest).ToArray();
        await Idle();
        Assert(rig!.Asset==paths[0]&&rig.Joint&&rig.NormalCount==3&&current.CenterBody&&!Dirty,"V9 centered");
        Assert(sliders.All(x=>x.Slider.IsEnabled==x.Active(rig!,current))&&Faction.IsEnabled&&Faction.Content.ToString()!.Contains("蓝队"),"initial control states");
        var prep=Stopwatch.StartNew();
        await turnTask!;
        prep.Stop();
        Assert(preparing is {Count:64} batch&&batch.Nearest(pose).Distinct().Count()==64&&batch.Nearest(pose).All(a=>cache.ContainsKey((current,a))),"all 64 body poses cached");
        var cached=Stopwatch.StartNew();
        for(int i=0;i<64;i++)SetPose(pose.Turn(1,false));
        cached.Stop();
        Assert(!rendering&&pose==new Pose()&&cache.Count==64,"cached turn without asynchronous redraw");
        await Idle();
        Snap("start");
        await Click(Axes);Assert(Tank.ShowAxes,"axes overlay");Snap("pivot");
        var idle=pose;
        double dx=Tank.DragStep;
        Tank.Drag(dx*.6);Tank.Drag(dx*.6);Assert(pose.Hull==1 && pose.Aim==2,"positive accumulated drag");
        Tank.Drag(-dx*1.3);Assert(pose==idle,"negative accumulated drag");
        Tank.EndDrag();await Click(HeadOnly);Angle.Value=23;await Idle();var off=pose;
        Assert(preparing is {Count:128} head&&head.Nearest(pose).Distinct().Count()==128&&head.Nearest(pose).All(a=>a.Hull==pose.Hull),"turret turn plan maintains chassis position");
        await Click(Together);Assert(pose==off,"no jump switching modes");
        var cycle=preparing!.Value;
        Assert(cycle.Nearest(pose).All(a=>Pose.Wrap(a.Aim-2*a.Hull,128)==23),"whole turn plan maintains offset");
        await Click(TurnStatus);Assert(preparing==null&&!autoPrepare,"stop background preview");
        await Click(TurnStatus);Assert(autoPrepare&&preparing==cycle,"resume correct poses");
        for(int i=0;i<64;i++)Tank.Drag(dx*1.00002);
        await Idle();Assert(pose==off,"complete turn with independent turret offset");
        Angle.Value=63;Assert(pose.Hull==63&&pose.Aim==21,"turn across seam");
        await Click(Zero);await Click(Axes);
        var unit=rig.UnitFor(current);int joints=0;
        await Task.Run(()=>{
            var all=unit.Model.RenderSlidingDirections(Profile.IsTurret,Profile.IsBarrel,Rig.Cell,128,Rig.Recoil,current.RecoilSteps);
            Parallel.For(0,128,new ParallelOptions{MaxDegreeOfParallelism=3},i=>{
                for(int j=0;j<=current.RecoilSteps;j++){
                    var pair=unit.Model.RenderSlidingDirections(Profile.IsTurret,Profile.IsBarrel,Rig.Cell,128,Rig.Recoil,current.RecoilSteps,i,j)[0][0];
                    if(!pair.Frame.Pixels.SequenceEqual(all[j][i].Frame.Pixels)||!pair.Detail.Pixels.SequenceEqual(all[j][i].Detail.Pixels))throw new Exception("partial mismatch");
                    Interlocked.Increment(ref joints);
                }
            });
        });
        Assert(joints==896,"equivalent single/bulk poses");
        await Click(ModelTab);Snap("parts");await Click(LightTab);
        await Click(Soft);Assert(current==presetItems[1].Apply(Saved,rig),"soft preset");
        await Click(Hard);Assert(current==presetItems[2].Apply(Saved,rig),"hard preset");
        await Click(Natural);Assert(current==presetItems[0].Apply(Saved,rig)&&current.NaturalLight,"natural preset");
        if(Dirty)await Click(Undo);
        await Click(Faction);await Click(Floor);await Click(GridButton);await Click(Actual);
        Assert(pose.Enemy&&Tank.Ground=="草地"&&!Tank.ShowGrid&&!Tank.Close&&!Dirty,"preview controls do not write");
        await Click(Faction);await Click(Floor);await Click(GridButton);await Click(Near);
        var first=rig.Render(Saved,pose);
        Sun.Set(new Point(133,76));sliders[0].Slider.Value=1.034;
        foreach(var entry in sliders){
            if(!entry.Slider.IsEnabled)continue;
            var old=entry.Slider.Value;entry.Slider.Value=.713*entry.Slider.Maximum;
            Assert(Math.Abs(entry.Read(current)-entry.Slider.Value)<.0001,"slider "+events.Count);
            entry.Slider.Value=old;
        }
        await Idle();
        Assert(current.LightDirection?.X>0&&current.KeyLight>1&&Dirty,"custom direction");
        var second=rig.Render(current,pose);
        Assert(!first.Layers[0].Image.Pixels.SequenceEqual(second.Layers[0].Image.Pixels),"actual lighting response");
        Compare(true);await Idle();Assert(Sun.Direction==Saved.LightDirection,"momentary saved comparison");
        Compare(false);await Idle();CopyLight();
        var transfer=Path.Combine(folder,"shared.json");
        Library.ExportPreset(copied!,transfer);
        var round=Library.ImportPreset(transfer);
        Assert(round.Apply(Saved,rig)==current,"preset roundtrip");
        await Click(SaveBtn);Assert(!Dirty&&Profile.Load(paths[0])==current,"saved and read back using NEX");
        string changed=Digest(rig.Config.PathName);
        var original=rig.Config.Previous();
        Assert(original!=Saved && original.LightDirection==null && original.CenterBody,"restore history");
        await Click(Link);Assert(current.LightDirection==null&&current.KeyLight==1.034f,"link direction preserving other sliders");
        await Click(Undo);
        Search.Text="IFV";Assert(Models.Items.Count==1,"search");Search.Clear();
        await OpenPath(paths[1]);await Idle();
        Assert(!rig.HasMount&&!rig.Mask.HasValue&&!rig.Surface.HasValue&&rig.NormalCount>0 && Stroke.Visibility==Visibility.Collapsed,"IFV without runtime turret/mask");
        Assert(sliders[0].Row.Opacity==1&&sliders[3].Slider.IsEnabled&&!sliders[4].Slider.IsEnabled,"IFV supports normal controls without ORM");
        Snap("ifv");PasteLight();await Idle();
        Assert(current.NormalStrength>0&&current.LightDirection!=null&&!current.SurfaceMap&&!current.CenterBody,"capability based reuse");
        if(File.Exists(Path.Combine(lib.Root,"run-game-test.txt"))){
            var shot=Path.Combine(folder,"IFV-in-game.bmp");
            using var test=Trial.Prepare(lib,rig,current,"gtnk",shot);
            test.Info.RedirectStandardOutput=true;
            test.Info.RedirectStandardError=true;
            using var process=Process.Start(test.Info)!;
            var log=process.StandardOutput.ReadToEndAsync();var err=process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            File.WriteAllText(Path.Combine(folder,"ifv-console.txt"),(await log)+"\n"+(await err));
            Assert(process.ExitCode==0&&File.Exists(shot),"IFV game launch and screenshot");
            var trace=File.ReadAllText(Path.Combine(test.Folder,"nex-mesh.log"));
            File.WriteAllText(Path.Combine(folder,"ifv-game.txt"),trace);
            Assert(trace.Contains("normals=120/120")&&trace.Contains("key=1.034")&&trace.Contains("gtnk <- "),"IFV correctly loaded in target slot");
        }
        await Click(SaveBtn);Assert(Profile.Load(paths[1])==current,"new config creation");
        await OpenPath(paths[2]);await Idle();
        Assert(current.VisualScale==1.06f&&current.FitBody&&!rig.HasHead,"miner loads configured shape");
        Snap("miner");PasteLight();await Idle();
        Assert(current.VisualScale==1.06f&&current.FitBody&&current.LightDirection!=null,"miner geometry preserved");
        await Click(SaveBtn);
        var content=File.ReadAllText(rig.Config.PathName);
        Assert(content.Contains("[Unrelated]\nKind=preserved")&&content.Contains("; user comment")&&content.Contains("[Other]\nValue=keep"),"retains comments and settings");
        Assert(Digest(Path.ChangeExtension(paths[0],".mesh.ini"))==changed,"independent saves");
        await OpenPath(paths[3]);await Idle();
        Assert(!rig.Config.Exists&&rig.NormalCount==0&&rig.HasMount&&!sliders[3].Slider.IsEnabled,"duplicate stem and no normal fallback");
        Snap("plain");
        await Click(SaveBtn);
        Assert(Profile.Load(paths[3])==current,"untextured model roundtrip");
        Assert(Digest(Path.ChangeExtension(paths[0],".mesh.ini"))==changed,"same name in two directories is isolated");
        await OpenPath(paths[0]);await Idle();
        var plans=await Task.Run(()=>BatchLighting.Validate(Preset.Defaults[1],paths[1..],paths[0]));
        int written=BatchLighting.Commit(plans);
        Assert(written==3&&paths.Skip(1).All(f=>Profile.Load(f).FillLight==Preset.Defaults[1].Fill),"apply to selected models");
        Assert(Profile.Load(paths[2]).VisualScale==1.06f&&Profile.Load(paths[3]).NormalStrength==0,"batch no shape or unsupported normal changes");
        var oldGuard=new ProfileFile(paths[1]);
        File.AppendAllText(oldGuard.PathName,"\n; outside edit");
        bool rejected=false;try{oldGuard.Save(current);}catch(IOException){rejected=true;}
        Assert(rejected,"external modification rejected");
        Assert(paths.Select(Digest).SequenceEqual(hashes),"all GLB files untouched");
        Width=1000;Height=670;await Idle();Snap("compact");
        Assert(hideSide&&Settings.Visibility==Visibility.Visible,"compact layout");
        await Click(LibraryToggle);Snap("library");
        var prod=Trial.Prepare(lib,rig,current,"gtnk",Path.Combine(folder,"unused.bmp"));
        Assert(Profile.Load(Path.Combine(prod.Folder,"mesh","gtnk.glb"))==current,"isolated trial match");
        var mesh=Path.Combine(prod.Folder,"mesh");
        var extra=Path.Combine(mesh,"extra.txt");
        var map=Path.Combine(mesh,"gtnk.mesh.ini");
        File.WriteAllText(extra,"leave this file alone");
        File.AppendAllText(map,"\n; external edit");
        prod.Dispose();
        Assert(!File.Exists(Path.Combine(mesh,"gtnk.glb"))&&File.Exists(map)&&File.Exists(extra),"preview cleanup respects edits and unrelated files");
        Assert(paths.Select(Digest).SequenceEqual(hashes),"cleanup did not change originals");
        var info=new{tests=events.Count,events,joints,prepareMs=prep.ElapsedMilliseconds,cachedDispatchMs=cached.ElapsedMilliseconds,models=paths.Select(Path.GetFileName),trial=prod.Folder,bin=prod.Info.WorkingDirectory};
        File.WriteAllText(Path.Combine(folder,"result.json"),JsonSerializer.Serialize(info,new JsonSerializerOptions{WriteIndented=true}));
        Application.Current.Shutdown(0);
    }
}
