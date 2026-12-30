using System.Diagnostics;
using System.IO.Pipes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Nex.Studio;

namespace Nex.Tools;

internal partial class Editor
{
    bool trialMode,trialSync,ready;
    CancellationTokenSource? trialCancel;
    readonly DispatcherTimer sendDelay=new(){Interval=TimeSpan.FromMilliseconds(280)};
    SemaphoreSlim? changed;
    int version;
    bool retryTrial;
    bool SupportsTrial(Field f)=>StudioProtocol.Live(f.File.Name,f.Section,f.Key)
        && (!f.Section.StartsWith("Drive.",StringComparison.OrdinalIgnoreCase)||f.DriveOwner!=null||f.Key.StartsWith("Flight."))
        && (f.Module!="AI"||TrialAi.SelectedIndex>0)
        && (f.Key!="Strength"||f.Section!="WildlifeShadows");
    void TrialMessage(string msg,bool warning=false)
    {
        TrialLed.Fill=warning?Gold:ready?Pale:Grey;TrialStatus.Text=msg;TrialStatus.ToolTip=new TextBlock{Text=msg,MaxWidth=540,TextWrapping=TextWrapping.Wrap};TrialStatus.Foreground=warning?Gold:Pale;
    }
    void SetUpTrial()
    {
        TrialAi.ItemsSource=new[]{"无电脑对手","电脑 · 简单","电脑 · 中等","电脑 · 困难","电脑 · 噩梦"};
        TrialAi.SelectedIndex=0;
        TrialAi.SelectionChanged+=(_,_)=>{if(trialMode&&!loading&&CanLeave())Render();};
        sendDelay.Tick+=(_,_)=>{
            sendDelay.Stop();
            if(changed is {CurrentCount:0} signal)signal.Release();
        };
        LaunchTrial.Click+=async (_,_)=>{
            if(trialCancel!=null){EndTrial();return;}
            if(!CanLeave()||!ResolveMaterials("启动测试",()=>LaunchTrial.RaiseEvent(new RoutedEventArgs(Button.ClickEvent))))return;
            if(!data.Files.Any(f=>f.Name=="rulesmd.beta.ini"&&f.Fields.Any(x=>x.Section=="Frontier"&&x.Key=="StudioLive"&&
                x.Original.ToLowerInvariant() is "1" or "yes" or "true")))
            {TrialMessage("正式配置未开启五境前哨实时调试。",true);return;}
            if(data.Files.Any(f=>f.Restore!=null)){TrialMessage("请先完成备份恢复，或重新载入。",true);return;}
            if(data.Changes.Any()&&!trialMode&&!Question("临时调试",
                "把当前草稿用于本次五境前哨测试。正式文件保持原样，退出测试后仍可继续编辑。","启动测试"))return;
            await RunTrial();
        };
        SyncTrial.Click+=(_,_)=>{
            trialSync=!trialSync;
            SyncTrial.Content=trialSync?"暂停同步":"恢复同步";
            if(trialSync)QueueTrial();
            else{sendDelay.Stop();TrialMessage("暂停同步 · 保留上次已应用的数值",true);}
        };
        ResetTrial.Click+=(_,_)=>RunAction(()=>{
            if(!trialMode)return;
            if(PendingMaterials){ShowMaterial(material!);MaterialPrompt("有未应用的素材编辑。应用或放弃后，再重置测试数据。","应用到草稿",()=>CommitMaterialChain(),"放弃修改",()=>BuildMaterial(material!.Actor));return;}
            if(data.Changes.Any()&&!Question("重置测试数据",
                "将放弃所有未输出的改动并恢复正式参数。本局已发生的战斗不会倒退。","确认重置",true))return;
            Refresh(false);
            if(ready){trialSync=true;SyncTrial.Content="暂停同步";QueueTrial();}
            else{trialMode=trialCancel!=null;TrialControls();TrialMessage(trialMode?"准备试验局 · 已还原参数":"未连接 · 已还原参数");}
        });
        Closed+=(_,_)=>EndTrial();
        TrialControls();
    }
    void TrialControls()
    {
        bool active=trialCancel!=null;
        LaunchTrial.Content=active?"结束测试":"启动五境前哨";
        LaunchTrial.Style=(Style)FindResource(active?"Danger":"Trial");
        SetSymbol(LaunchTrial,active?"Stop":"Play");
        TrialLed.Fill=ready?Pale:active?Gold:Grey;
        UpdateFooterLayout();
        Output.Content=trialMode?"应用到正式版":"输出到 NEX";
        TrialAi.IsEnabled=!active;
        ResetTrial.IsEnabled=trialMode;
        SyncTrial.IsEnabled=ready;
        SyncTrial.Content=ready?trialSync?"暂停同步":"恢复同步":"实时调试";
        Reload.IsEnabled=Restore.IsEnabled=!active;
    }
    void EndTrial()
    {
        sendDelay.Stop();
        trialCancel?.Cancel();
        ready=false;
    }
    void QueueTrial()
    {
        if(!ready||!trialSync)return;
        retryTrial=false;version++;
        sendDelay.Stop();sendDelay.Start();
    }
    StudioFrame MakeFrame(int revision,out int live,out string pending)
    {
        var edits=data.Changes.ToList();
        var unsupported=edits.Where(f=>!SupportsTrial(f)).ToList();
        live=edits.Count-unsupported.Count;
        pending=unsupported.Count==0?"":$" · 未发送 {unsupported.Count} 项（"+string.Join("、",unsupported.Take(4).Select(Caption))+"）";
        var tables=new Dictionary<string,string>();
        foreach(var source in edits.Where(SupportsTrial).Select(f=>f.File).Distinct())
        {
            Tuning.Validate(source);
            string text=source.Codec.GetString(source.BuildChanges(SupportsTrial)).TrimStart('\uFEFF');
            tables.Add(source.Name,text);
        }
        return new(revision,tables);
    }

    async Task RunTrial()
    {
        using var cancel=new CancellationTokenSource();
        var ct=cancel.Token;
        trialMode=true;
        trialCancel=cancel;trialSync=true;TrialControls();Render();
        var folder=Path.Combine(data.Root,"Nex.Game","bin","FrontierStudio","current");
        var bin=Path.Combine(folder,"bin","Nex.Game","beta");
        using var signal=new SemaphoreSlim(0,1);
        using var game=new Process();
        string message="已断开 · 测试局已结束，未输出的改动留在面板中";
        try
        {
            TrialMessage("正在构建独立测试版…");
            var build=new ProcessStartInfo("dotnet"){UseShellExecute=false,CreateNoWindow=true,
                WorkingDirectory=data.Root,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var arg in new[]{"build","Nex.Game/Nex.Game.csproj","-c","Beta","--artifacts-path",folder,"-p:NuGetAudit=false","-v:q"})
                build.ArgumentList.Add(arg);
            using(var b=Process.Start(build)??throw new IOException("无法启动 Beta 构建"))
            {
                var output=b.StandardOutput.ReadToEndAsync();var error=b.StandardError.ReadToEndAsync();
                await b.WaitForExitAsync();
                string details=(await output)+" "+(await error);
                ct.ThrowIfCancellationRequested();
                if(b.ExitCode!=0)throw new IOException("独立构建失败，请检查工程或上次测试进程是否已退出。"+details.Trim());
            }
            foreach(string name in StudioProtocol.Files)
            {
                var src=data.Files.Single(s=>s.Name==name);
                var built=Path.Combine(bin,"rules",name);
                if(!File.ReadAllBytes(src.PathName).AsSpan().SequenceEqual(src.Bytes)||
                   !File.ReadAllBytes(built).AsSpan().SequenceEqual(src.Bytes))
                    throw new IOException(name+" 与测试版不一致，请先重新载入。");
            }
            string token=Guid.NewGuid().ToString("N");
            using var pipe=new NamedPipeServerStream(StudioProtocol.Prefix+token,PipeDirection.InOut,1,
                PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            var start=new ProcessStartInfo(Path.Combine(bin,"Nex.exe")){WorkingDirectory=bin,UseShellExecute=false};
            if(!IsVisible||Opacity==0)start.WindowStyle=ProcessWindowStyle.Hidden;
            start.Environment["RA2_DIR"]=Path.Combine(data.Root,"assets","YR");
            start.Environment[StudioProtocol.Variable]=token;
            start.Environment[StudioProtocol.Opponent]=TrialAi.SelectedIndex>0?"1":"0";
            string level=new[]{"normal","easy","normal","hard","nightmare"}[TrialAi.SelectedIndex];
            foreach(string arg in new[]{"--mode","frontier","--map","0","--difficulty",level})start.ArgumentList.Add(arg);
            ct.ThrowIfCancellationRequested();
            game.StartInfo=start;
            if(!game.Start())throw new IOException("无法启动五境前哨");
            var exited=game.WaitForExitAsync(ct);
            TrialMessage("正在载入五境前哨…");
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                deadline.CancelAfter(TimeSpan.FromMinutes(4));
                var connect=pipe.WaitForConnectionAsync(deadline.Token);
                if(await Task.WhenAny(connect,exited)==exited)
                    throw new IOException("测试局未连接，请检查五境前哨实时调试开关和测试版 crash.log。");
                await connect;
                var hello=await StudioProtocol.Read<StudioReply>(pipe,deadline.Token);
                if(!hello.Accepted||hello.Revision!=0||hello.Message!="五境前哨")throw new IOException("拒绝非五境前哨连接");
            }
            changed=signal;
            ready=true;TrialControls();QueueTrial();
            int lastSent=-1;
            while(!ct.IsCancellationRequested)
            {
                var tick=signal.WaitAsync(ct);
                if(await Task.WhenAny(tick,exited)==exited)break;
                await tick;
                if(!trialSync)continue;
                if(!CanLeave()){TrialMessage("五境前哨 · 输入待修正，暂未发送",true);retryTrial=true;continue;}
                int rev=version;int count;string pending;
                if(lastSent==rev)continue;
                StudioFrame frame;
                try{frame=MakeFrame(rev,out count,out pending);}
                catch(Exception e){TrialMessage("未发送 · "+Friendly(e),true);continue;}
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                await StudioProtocol.Send(pipe,frame,timeout.Token);
                lastSent=rev;
                var reply=await StudioProtocol.Read<StudioReply>(pipe,timeout.Token);
                if(reply.Revision!=rev)throw new IOException("测试版本号不一致");
                if(rev==version&&trialSync)
                    TrialMessage("五境前哨 · "+(reply.Accepted?count+" 项 · ":"")+reply.Message+pending,!reply.Accepted||pending!="");
            }
        }
        catch(OperationCanceledException){if(!ct.IsCancellationRequested)message="连接超时，已断开测试局";}
        catch(Exception ex){if(!ct.IsCancellationRequested)message="未连接 · "+ex.GetBaseException().Message;}
        finally
        {
            ready=false;sendDelay.Stop();trialCancel=null;changed=null;
            trialMode=data.Changes.Any()||invalid.Count>0||weatherInvalid.Count>0;
            TrialControls();TrialMessage(message,true);
            if(IsLoaded&&CanLeave())Render();
        }
    }

    void PromoteTrial()
    {
        var edits=data.Changes.ToList();
        if(edits.Count==0){TrialMessage("没有待应用的改动");return;}
        var dock=new DockPanel();
        var dialog=Dialog("选择要正式输出的参数",dock,650,628,"Changes");
        var prompt=Note("只勾选准备写入的改动，其他值会保留在草稿中。",Blue,14);
        prompt.Margin=new Thickness(0,0,0,9);DockAt(dock,prompt,Dock.Top);
        var picker=new TargetPicker(this,dock,dialog,"核对改动");
        picker.Set(edits.Select(f=>new PickRow(f,SectionName(f)+"  /  "+Caption(f),"原值    "+BeforeValue(f),AfterValue(f))));
        if(dialog.ShowDialog()!=true)return;
        var selected=picker.Selection.ToHashSet();
        if(selected.Count==0||!ConfirmChanges(selected,true))return;
        var copy=new Store(data.Root);
        ApplyToStore(copy,selected,true);
        copy.Save(backups);
        EndTrial();
        var remaining=edits.Except(selected).ToArray();
        Refresh(false);
        ApplyToStore(data,remaining,false);
        trialMode=remaining.Length>0||trialCancel!=null;
        TrialControls();Render();Status.Text=$"已备份并正式写入 {selected.Count} 项，保留 {remaining.Length} 项草稿";
    }
    static void ApplyToStore(Store destination,IEnumerable<Field> list,bool verify)
    {
        var updates=new List<RestoredField>();
        foreach(var group in list.GroupBy(f=>f.File))
        {
            var src=group.Key;
            var file=destination.Files.Single(f=>Store.Eq.Equals(f.PathName,src.PathName));
            if(verify&&!src.Bytes.AsSpan().SequenceEqual(file.Bytes))throw new IOException(src.Name+" 已被修改，请先重新载入。");
            var index=file.Fields.ToLookup(f=>(f.Section,f.Key));
            foreach(var old in group)
            {
                int occurrence=src.Fields.Where(f=>f.Section==old.Section&&f.Key==old.Key).TakeWhile(f=>f!=old).Count();
                var row=index[(old.Section,old.Key)].ElementAt(occurrence);
                updates.Add(new(row,old.Value,old.Present));
            }
        }
        destination.Weather?.Restore(updates);
        foreach(var u in updates){u.Field.Value=u.Value;u.Field.RestorePresence=u.Present;}
    }
}
