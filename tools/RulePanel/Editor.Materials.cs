using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nex.Tools;

internal partial class Editor
{
    // Keep a single editable model in memory. A building's turret is a nested
    // layer of the same canvas. The existing property workspace stays intact.
    sealed class MaterialDocument(Page actor,Field field,MaterialDocument? parent=null)
    {
        public readonly Page Actor=actor;
        public readonly Field Field=field;
        public readonly MaterialDocument? Parent=parent;
        public readonly DockPanel Body=new(){LastChildFill=true};
        public Func<bool> Pending=()=>false,Commit=()=>false,Conflict=()=>false,Stale=()=>false,Applied=()=>false;
        public Action Undo=()=>{};
        public Action<bool> ShowControls=_=>{};
        public bool Replace;
        public MaterialDocument Root=>Parent??this;
        public bool Dirty=>Pending()||Parent?.Pending()==true;
    }

    MaterialDocument? material;
    bool materialOpen,hideMaterialControls,selectingMaterial;
    Action? materialApply,materialDrop;
    bool PendingMaterials=>material?.Dirty==true;
    bool PickingMaterial=>MaterialLibrary.Visibility==Visibility.Visible;
    bool MaterialQuestion=>MaterialNotice.Visibility==Visibility.Visible;
    static readonly string[] materialCategories=["全部素材","载具","步兵","飞行器","海军","建筑"];
    string MaterialClass(Page p)=>p.Group=="飞机"||p.Group=="载具"&&Airframe(p)?"飞行器":GroupName(p.Group);
    Page? previousSelection;
    Page[]? materialPages;
    Page[] EditableActors()=>materialPages??=data.Pages.Where(p=>p.Module=="Rules"&&Actor(p)&&LayoutField(p)!=null)
        .OrderBy(p=>Array.IndexOf(materialCategories,MaterialClass(p))).ThenBy(p=>p.Display).ToArray();

    void SetupMaterials()
    {
        MaterialNav.Click+=(_,_)=>RunAction(()=>{
            if(materialOpen){ToggleMaterialShelf();return;}
            var actor=Objects.SelectedItem as Page;
            var f=actor==null?null:LayoutField(actor);
            if(material!=null&&(material.Dirty||f==null||ReferenceEquals(actor,previousSelection)))
            {ShowMaterial(material);return;}
            var page=f!=null?data.Index.Owner(f):EditableActors().FirstOrDefault(p=>p.Code=="MTNK")??EditableActors().FirstOrDefault();
            if(page==null){Status.Text="本工程没有可编辑的单位素材";return;}
            SelectMaterial(page);
            if(f==null)ToggleMaterialShelf(true);
        });
        ChooseMaterial.Click+=(_,_)=>ToggleMaterialShelf();
        ReturnFromMaterial.Click+=(_,_)=>LeaveMaterials();
        ToggleMaterialControls.Click+=(_,_)=>ShowMaterialControls(hideMaterialControls);
        MaterialGroup.ItemsSource=materialCategories;MaterialGroup.SelectedIndex=0;
        MaterialGroup.SelectionChanged+=(_,_)=>BrowseMaterials();
        MaterialSearch.TextChanged+=(_,_)=>BrowseMaterials();
        ClearMaterialSearch.Click+=(_,_)=>{MaterialSearch.Clear();MaterialSearch.Focus();};
        ResetMaterialSearch.Click+=(_,_)=>ResetMaterialList();
        CloseMaterialLibrary.Click+=(_,_)=>ToggleMaterialShelf(false);
        MaterialScrim.MouseLeftButtonDown+=(_,e)=>{e.Handled=true;ToggleMaterialShelf(false);};
        MaterialSearch.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Down&&MaterialObjects.SelectedItem is {} item)
            {
                MaterialObjects.ScrollIntoView(item);
                (MaterialObjects.ItemContainerGenerator.ContainerFromItem(item) as ListBoxItem)?.Focus();
                e.Handled=true;
            }
        };
        MaterialObjects.PreviewMouseLeftButtonUp+=(_,e)=>{
            if(e.OriginalSource is DependencyObject target &&
                ItemsControl.ContainerFromElement(MaterialObjects,target) is ListBoxItem {DataContext:Page page})
            {e.Handled=true;RunAction(()=>SelectMaterial(page));}
        };
        KeepMaterial.Click+=(_,_)=>ClearMaterialNotice();
        DropMaterial.Click+=(_,_)=>RunAction(()=>RunNotice(false));
        ApplyMaterial.Click+=(_,_)=>RunAction(()=>RunNotice(true));
    }
    void BrowseMaterials()
    {
        if(selectingMaterial||!PickingMaterial)return;
        string q=MaterialSearch.Text.Trim();
        string group=MaterialGroup.SelectedItem?.ToString()??"";
        var matches=EditableActors().Where(p=>MaterialGroup.SelectedIndex<=0||MaterialClass(p)==group)
            .Where(p=>q.Length==0||Contains(p.Title,q)||Contains(p.Code,q)||Contains(p.English,q)||
                Contains(ArtId(p),q)||Contains(LayoutField(p)!.Key,q)||Contains(MaterialClass(p),q)||Contains(p.Group,q))
            .OrderByDescending(p=>Store.Eq.Equals(p.Display,q)||Store.Eq.Equals(p.Code,q)).ToArray();
        MaterialObjects.ItemsSource=matches;MaterialTotal.Text=matches.Length+" 项";
        MaterialNone.Visibility=ShowIf(matches.Length==0);
        MaterialObjects.Visibility=ShowIf(matches.Length>0);
        if(matches.Length==0)return;
        var selected=q.Length==0?matches.FirstOrDefault(p=>ReferenceEquals(p,material?.Actor)):null;
        MaterialObjects.SelectedItem=selected??matches[0];
        MaterialObjects.ScrollIntoView(MaterialObjects.SelectedItem);
    }
    void ResetMaterialList()
    {
        selectingMaterial=true;MaterialSearch.Clear();MaterialGroup.SelectedIndex=0;selectingMaterial=false;
        BrowseMaterials();
    }
    void ToggleMaterialShelf(bool? show=null)
    {
        bool open=materialOpen&&(show??!PickingMaterial);
        MaterialLibrary.Visibility=ShowIf(open);
        MaterialSurface.IsEnabled=!open;
        if(!open)
        {
            if(MaterialLibrary.IsKeyboardFocusWithin)ChooseMaterial.Focus();
            return;
        }
        ClearMaterialNotice();
        ResetMaterialList();
        Dispatcher.InvokeAsync(()=>{if(PickingMaterial)MaterialSearch.Focus();},DispatcherPriority.Loaded);
    }
    void UpdateNavigation()
    {
        foreach(var btn in new[]{Rules,Art,AI,WeatherNav,MaterialNav})
        {
            bool active=materialOpen?btn==MaterialNav:(btn==WeatherNav?WeatherBook.Module:btn.Name)==module;
            Brush accent=btn==MaterialNav?ThemeBrush("Mauve"):Blue;
            btn.BorderBrush=active?ColorOf(btn==MaterialNav?"RailMaterial":"RailMarker"):Brushes.Transparent;
            btn.Foreground=active?accent:ColorOf("RailText");
            btn.Background=active?ThemeBrush(btn==MaterialNav?"MaterialSurfaceBrush":"Selected"):Brushes.Transparent;
        }
    }
    void SetMaterialMode(bool open)
    {
        materialOpen=open;
        MenuPop.IsOpen=false;
        EditingGrid.Visibility=TableTools.Visibility=EditTools.Visibility=ShowIf(!open);
        MaterialHeader.Visibility=MaterialTools.Visibility=MaterialView.Visibility=ShowIf(open);
        UpdateNavigation();
        FitMaterialHeader();
    }
    void FitMaterialHeader()
    {
        bool shortView=workspaceHeight<585;
        foreach(var button in new[]{Rules,Art,AI,WeatherNav,MaterialNav,Shortcuts})
            button.Height=shortView?57:66;
        MaterialNav.FontSize=workspaceWidth<1120?12:13;
        if(!materialOpen)return;
        bool compact=workspaceWidth<1000;
        MaterialTitle.MaxWidth=Math.Clamp(workspaceWidth-685,92,290);
        MaterialContext.Visibility=ShowIf(workspaceWidth>=1040);
        SetSymbol(ReturnFromMaterial,compact?null:"Back");
        ReturnFromMaterial.Content=compact?"返回":preview?"返回改动":"返回"+ModuleName(module);
        MaterialSurface.Padding=compact?new Thickness(7,2,7,7):new Thickness(13,6,13,11);
        MaterialShelf.Width=Math.Clamp(workspaceWidth*.245,288,398);
    }
    void ShowMaterialControls(bool show)
    {
        hideMaterialControls=!show;
        material?.ShowControls(show);
        ToggleMaterialControls.Background=show?ThemeBrush("Raised"):Brushes.Transparent;
        ToggleMaterialControls.Foreground=show?Blue:Grey;
        ToggleMaterialControls.ToolTip=show?"收起参数，扩大画布   Ctrl+J":"展开素材参数   Ctrl+J";
    }
    void MarkMaterial(bool? alreadyChecked=null)
    {
        bool pending=alreadyChecked??PendingMaterials;
        if(MaterialDot.Visibility!=ShowIf(pending))
        {
            MaterialDot.Visibility=ShowIf(pending);
            UpdateStatus(invalid.Count+weatherInvalid.Count,editedFields.Count);
        }
        MaterialNav.ToolTip=pending?"素材操作图有未应用的编辑   Ctrl+5":"素材操作图   Ctrl+5";
        if(material==null)return;
        var page=material.Actor;
        var info=material.Parent!=null?"建筑炮塔":MaterialClass(page);
        MaterialContext.Text=info+(pending?"   ·   待应用":material.Root.Applied()?"   ·   草稿已更新":"   /   切换素材");
        MaterialContext.Foreground=pending?Gold:Grey;
    }
    void ShowMaterial(MaterialDocument doc)
    {
        // A regular undo or preset may have changed the backing fields.
        if(!doc.Dirty && (doc.Root.Conflict()||doc.Root.Stale())){BuildMaterial(doc.Actor);return;}
        material=doc;
        MaterialSurface.Child=doc.Body;
        MaterialTitle.Text=doc.Actor.Display+(doc.Parent==null?"":"  /  炮塔");
        ChooseMaterial.ToolTip=MaterialTitle.Text+"   ·   切换素材   Ctrl+F";
        SetMaterialMode(true);
        ToggleMaterialShelf(false);
        ClearMaterialNotice();
        ShowMaterialControls(!hideMaterialControls);
        Summary();MarkMaterial();
    }
    void LeaveMaterials()
    {
        ToggleMaterialShelf(false);ClearMaterialNotice();
        previousSelection=Objects.SelectedItem as Page;
        SetMaterialMode(false);
        MarkMaterial();
        if(BrowserOpen)QueueReveal();
        Summary();
        if(PendingMaterials)Status.Text=material!.Actor.Display+" 的素材编辑尚未应用，按 Ctrl+5 继续";
    }
    void ClearMaterials()
    {
        if(materialOpen){ToggleMaterialShelf(false);ClearMaterialNotice();SetMaterialMode(false);}
        material=null;previousSelection=null;materialPages=null;MaterialSurface.Child=null;MaterialObjects.ItemsSource=null;
        MarkMaterial();
    }
    void OpenLayout(Field field)
    {
        if(data.Index.Owner(field) is {} actor)SelectMaterial(actor);
    }
    void SelectMaterial(Page page)
    {
        if(!CanLeave())return;
        ToggleMaterialShelf(false);
        if(material!=null && ReferenceEquals(page,material.Actor)){ShowMaterial(material);return;}
        if(PendingMaterials)
        {
            ShowMaterial(material!);
            MaterialPrompt("切换到「"+page.Display+"」前，如何处理「"+material!.Actor.Display+"」的编辑？",
                "应用并切换",()=>{if(CommitMaterialChain())BuildMaterial(page);},
                "放弃并切换",()=>BuildMaterial(page));
            return;
        }
        BuildMaterial(page);
    }
    void BuildMaterial(Page actor)
    {
        if(LayoutField(actor) is not {} f)return;
        var doc=new MaterialDocument(actor,f);
        var pads=new Dictionary<Field,string>();
        BuildLayout(doc.Body,actor,f,raw=>{
            if(raw==null){DiscardMaterial(doc);return;}
            SaveLayout(f,raw,pads);
        },deckChanges:pads,hosted:doc);
        ShowMaterial(doc);
    }
    void EnterSiteMount(MaterialDocument owner,StudioAssets.Plan plan,string draft,Action<string> accept)
    {
        var layer=new MaterialDocument(owner.Actor,owner.Field,owner);
        BuildLayout(layer.Body,owner.Actor,owner.Field,result=>{
            if(result!=null)accept(result);
            ShowMaterial(owner);
        },siteMount:plan,currentDraft:draft,hosted:layer);
        ShowMaterial(layer);
    }
    void MaterialPrompt(string text,string applyLabel,Action apply,string? dropLabel=null,Action? drop=null)
    {
        ToggleMaterialShelf(false);
        materialApply=apply;materialDrop=drop;
        MaterialNoticeText.Text=text;
        ApplyMaterial.Content=applyLabel;DropMaterial.Content=dropLabel;
        DropMaterial.Visibility=ShowIf(drop!=null);
        MaterialNotice.Visibility=Visibility.Visible;
    }
    void ClearMaterialNotice()
    {
        materialApply=materialDrop=null;
        MaterialNotice.Visibility=Visibility.Collapsed;
    }
    void RunNotice(bool apply)
    {
        var command=apply?materialApply:materialDrop;
        ClearMaterialNotice();command?.Invoke();
    }
    void DiscardMaterial(MaterialDocument doc)
    {
        if(!doc.Pending())return;
        MaterialPrompt("要撤回「"+doc.Actor.Display+"」这次还没有应用的修改吗？",
            "应用到草稿",()=>doc.Commit(),"放弃修改",()=>BuildMaterial(doc.Actor));
    }
    bool AllowMaterialSave(MaterialDocument doc)
    {
        if(doc.Parent!=null||!doc.Conflict()||doc.Replace)return true;
        MaterialPrompt("草稿中的点位已在其他页面修改。应用将覆盖这些点位。",
            "使用操作图",()=>{
                doc.Replace=true;
                try{doc.Commit();}finally{doc.Replace=false;}
            },"重新读取草稿",()=>BuildMaterial(doc.Actor));
        return false;
    }
    bool CommitMaterialChain()
    {
        var doc=material!;
        if(doc.Parent!=null&&!doc.Commit())return false;
        return !doc.Root.Pending()||doc.Root.Commit();
    }
    bool ResolveMaterials(string action,Action next)
    {
        if(!PendingMaterials)return true;
        ShowMaterial(material!);
        MaterialPrompt("「"+material!.Actor.Display+"」有未应用的素材编辑。先应用到草稿，再"+action+"。",
            "应用并继续",()=>{if(CommitMaterialChain())next();});
        return false;
    }
    void ReviewChanges()
    {
        if(!CanLeave()||!ResolveMaterials("核对改动",ReviewChanges))return;
        if(materialOpen){LeaveMaterials();preview=false;}
        preview=!preview;loading=true;Filter.Clear();loading=false;Render();
    }
    bool MaterialShortcut(KeyEventArgs e)
    {
        if(!materialOpen)return false;
        if(e.Key==Key.Escape&&Keyboard.Modifiers==ModifierKeys.None)
        {
            if(Keyboard.FocusedElement is ComboBox {IsDropDownOpen:true})return false;
            if(PickingMaterial)ToggleMaterialShelf(false);
            else if(MaterialQuestion)ClearMaterialNotice();
            else if(material?.Parent!=null)LeaveSiteLayer(material);
            else LeaveMaterials();
            return true;
        }
        if(PickingMaterial&&e.Key==Key.Enter)
        {
            if(Keyboard.FocusedElement is ComboBox {IsDropDownOpen:true})return false;
            if(MaterialObjects.SelectedItem is Page actor)RunAction(()=>SelectMaterial(actor));
            return true;
        }
        if(Keyboard.Modifiers==ModifierKeys.Alt&&e.SystemKey==Key.Left){LeaveMaterials();return true;}
        if(Keyboard.Modifiers!=ModifierKeys.Control)return false;
        switch(e.Key)
        {
            case Key.F:
                if(!PickingMaterial)ToggleMaterialShelf(true);
                else{MaterialSearch.Focus();MaterialSearch.SelectAll();}
                return true;
            case Key.B:ToggleMaterialShelf();return true;
            case Key.J:ToggleMaterialShelf(false);ShowMaterialControls(hideMaterialControls);return true;
            case Key.D0:ToggleMaterialShelf(false);ShowMaterialControls(true);ResetWorkspace();return true;
            case Key.Z:
                if(Keyboard.FocusedElement is TextBox)return false;
                if(!PickingMaterial&&!MaterialQuestion)material?.Undo();
                return true;
            default:return false;
        }
    }
    void LeaveSiteLayer(MaterialDocument layer)
    {
        if(layer.Parent is not {} parent)return;
        if(!layer.Pending()){ShowMaterial(parent);return;}
        MaterialPrompt("炮塔有未确认的调整，返回建筑底图前要保留吗？","确认部件",()=>layer.Commit(),
            "放弃部件调整",()=>ShowMaterial(parent));
    }
}
