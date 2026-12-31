#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private readonly record struct Slot(BuildItem Item, Structure? Weapon = null, bool Locked = false);
    private readonly List<Slot>[] _choices = { new(), new(), new(), new() };
    private readonly int[] _firstRow = new int[4];
    private readonly float[] _flashUntil = new float[4];
    private readonly string[] _tabTitles = { "建筑物", "防御设施", "步兵", "车辆" };
    private float _refreshAt, _tipAt, _nextScroll, _fundsAlert;
    private int _heldArrow, _lastHover = -1;
    private bool _initialized;
    private List<Slot> Choices => _choices[Tab];
    private int First => _firstRow[Tab] * 2;
    private int MaxScroll => Math.Max(0, (Choices.Count + 1) / 2 - SidebarCameoRows);
    private float ArrowX(int dir) => SidebarLeft + (dir < 0 ? 38 : 84)*SidebarScale;

    private void ResetSidebar()
    {
        _initialized = _repairMode = _sellMode = false;
        ResetBuildingChoice();
        ResetFlightDeck();
        _superWeaponTargeting = null;
        _heldArrow = 0;
        _lastHover = -1;
        _fundsAlert = _refreshAt = 0;
        Array.Clear(_firstRow);
        Array.Clear(_flashUntil);
        _skillTarget = null;
        _skillCells.Clear();
        foreach (var list in _choices) list.Clear();
    }

    private void RefreshChoices()
    {
        _refreshAt = _elapsed + .15f;
        Span<int> old = stackalloc int[4];
        for (int i = 0; i < 4; i++)
        {
            old[i] = AvailableSlots(i);
            _choices[i].Clear();
        }
        bool yard = _world.HasCompletedStructure(PlayerOwner, BuildingCatalog.ConstructionYard);
        for (int t = 0; t < 4; t++)
        {
            foreach (var item in BuildTabCatalog.Items((BuildTab)t, _playerFaction))
            {
                if (item.StructureType is { } type)
                {
                    bool special = GameWorld.IsSuperWeaponStructure(type);
                    int group = special ? 1 : t;
                    if (special && WeaponFor(type) is { } source)
                    {
                        _choices[1].Add(new(item, source));
                        continue;
                    }
                    if(!special && GameWorld.SupportFor(type)!=null && WeaponFor(type) is {} attached && _world.GrantsSupport(attached))
                        _choices[1].Add(new(item,attached));
                    bool locked=!yard || !_world.IsUnlocked(PlayerOwner,type);
                    if (!locked || DeckOn && DeckRules.LockedChoices || _world.BuildingBill(PlayerOwner,type)!=null)
                        _choices[group].Add(new(item,null,locked));
                }
                else if (item.ProductType is { } unit)
                {
                    if (t==3 && SplitBranches && BranchFor(item)!=_branch) continue;
                    bool locked=!HasFactoryFor(unit) ||
                        (!_world.IsProductUnlocked(PlayerOwner,unit) && _world.QueuedCountFor(PlayerOwner,unit)==0);
                    if (!locked || DeckOn && DeckRules.LockedChoices) _choices[t].Add(new(item,null,locked));
                }
            }
        }

        // 电厂、兵营、矿场的顺序不随前置解锁重新打乱。
        if (_playerFaction != Faction.Soviet && _choices[0].Count > 1 &&
            _choices[0][0].Item.StructureType == BuildingCatalog.Refinery)
        {
            var ore = _choices[0][0];
            _choices[0].RemoveAt(0);
            _choices[0].Insert(Math.Min(2, _choices[0].Count), ore);
        }
        if (FlightUI) UpdateUnlocks();
        bool added = false;
        for (int i = 0; i < 4; i++)
        {
            if (_initialized && !_branchChanged && AvailableSlots(i) > old[i])
            {
                _flashUntil[i] = _elapsed + 3;
                added = true;
            }
            _firstRow[i] = Math.Min(_firstRow[i], Math.Max(0, (_choices[i].Count + 1) / 2 - SidebarCameoRows));
        }
        if (added) _sound?.Play("EVA_NewConstructionOptions", .8f);
        _initialized = true;
        _branchChanged=false;

    }

    private Structure? WeaponFor(string type)
    {
        if (!_world.AllowSuperWeapons && GameWorld.IsSuperWeaponStructure(type)) return null;
        foreach (var s in _world.Structures)
            if (!s.IsDead && s.Owner == PlayerOwner && !s.IsUnderConstruction && s.Type == type)
                return s;
        return null;
    }

    private void UpdateSidebar()
    {
        if (!_initialized || _elapsed >= _refreshAt) RefreshChoices();
        _firstRow[Tab] = Math.Min(_firstRow[Tab], MaxScroll);
        UpdateBuildingAlerts();
        if (BuildType is { } pending && !BuildPlacement.CanSelect(_world, pending)) BuildType = null;
        SidebarWheel();
        if (!Input.LeftDown || ArrowAt() != _heldArrow) _heldArrow = 0;
        if (_heldArrow != 0 && _elapsed >= _nextScroll)
        {
            Scroll(_heldArrow);
            _nextScroll = _elapsed + .09f;
        }
        if (_constructionChoice is {} request && !ConstructionIconVisible(request)) ChooseConstruction(0);
        int hover = HoverId();
        if (hover != _lastHover)
        {
            _lastHover = hover;
            _tipAt = _elapsed + .38f;
        }
        if (_elapsed >= _fundsAlert && _world.Credits < 10)
        {
            bool waiting = false;
            for (int i = 0; i < 4 && !waiting; i++)
                foreach (var slot in _choices[i])
                    if (SlotBill(slot) is { Waiting:true, Held:false }) { waiting = true; break; }
            if (waiting)
            {
                _sound?.Play("EVA_InsufficientFunds", .8f);
                _fundsAlert = _elapsed + 12;
            }
        }
    }

    private void Scroll(int delta) => _firstRow[Tab] = Math.Clamp(_firstRow[Tab] + delta, 0, MaxScroll);

    private int ArrowAt()
    {
        if (FlightUI) return 0;
        if (MaxScroll == 0 || Input.MouseY < SidebarFooterTop) return 0;
        if (Input.MouseX >= ArrowX(-1) && Input.MouseX < ArrowX(1)) return -1;
        return Input.MouseX >= ArrowX(1) && Input.MouseX < ArrowX(1) + 46*SidebarScale ? 1 : 0;
    }

    private int SlotAt()
    {
        if (Input.MouseX < SidebarLeft || Input.MouseY < SidebarCameoTop || Input.MouseY >= SidebarFooterTop) return -1;
        int row = (int)((Input.MouseY - SidebarCameoTop) / CameoCellHeight);
        if (row >= SidebarCameoRows) return -1;
        int local = 2 * row + (Input.MouseX >= SidebarLeft + CameoSlotLeft1*SidebarScale ? 1 : 0);
        var (x, y, w, h) = BuildButtonRect(local);
        return First + local < Choices.Count && Input.MouseX >= x && Input.MouseX < x + w &&
            Input.MouseY >= y && Input.MouseY < y + h ? First + local : -1;
    }

    private void SelectTab(int tab)
    {
        if (tab==3 && Tab==3 && SplitBranches) SwitchBranch((_branch+1)%3);
        _skillTarget = null;
        if (_constructionChoice!=null) ChooseConstruction(0);
        _tabs.Select((BuildTab)tab);
        _firstRow[Tab] = Math.Min(_firstRow[Tab], MaxScroll);
        _repairMode = _sellMode = false;
        _superWeaponTargeting = null;
        _flashUntil[tab] = 0;
        _sound?.PlayUi(tab: true);
    }

    private void ToggleTool(int tool)
    {
        _skillTarget = null;
        BuildType = null;
        _superWeaponTargeting = null;
        _repairMode = tool == 0 && !_repairMode;
        _sellMode = tool == 1 && !_sellMode;
        _sound?.PlayUi();
    }

    private bool TryClickTopButtons()
    {
        int tool = ToolAt();
        if (tool < 0) return false;
        ToggleTool(tool);
        return true;
    }

    private bool TryClickTabBar()
    {
        int branch = CommandBranchAt();
        if (branch >= 0) { SwitchBranch(branch); return true; }
        int tab = TabAt();
        if (tab < 0) return false;
        SelectTab(tab);
        return true;
    }

    private bool TryClickBuildPanel()
    {
        int dir = ArrowAt();
        if (dir != 0)
        {
            Scroll(dir);
            _heldArrow = dir;
            _nextScroll = _elapsed + .36f;
            return true;
        }
        int index = SlotAt();
        if (index < 0) return false;
        if (Choices[index].Locked){ Notice(Needs(Choices[index].Item));return true; }
        _repairMode = _sellMode = false;
        _skillTarget = null;
        var previous = BuildType;
        BuildType = null;
        _placementDeniedLeft = 0;
        var slot = Choices[index];
        if (slot.Weapon is { } source)
        {
            if (!source.IsDead && source.Owner == PlayerOwner && source.IsSuperWeaponReady && _world.SupportPowered(source))
                _superWeaponTargeting = source;
        }
        else if (slot.Item.StructureType is { } type)
        {
            if (previous != type) RequestConstruction(type);
        }
        else
        {
            string unit = slot.Item.ProductType!;
            if (_world.ActiveBill(PlayerOwner, unit) is { Held: true } paused)
            {
                paused.Held = false;
                _sound?.Play("EVA_Training", .8f);
            }
            else
            {
                int count = Input.IsKeyDown(Key.Shift) ? (DeckOn?DeckRules.Batch:5) : 1;
                int added = 0;
                while (added < count && OrderUnit(unit)) ++added;
                if (added > 0) _sound?.Play(Tab == 2 ? "EVA_Training" : "EVA_Building", .8f);
                if(added<count)Notice((added>0?$"已加入 {added} 单 · ":"")+LineMessage(_world.PreviewProduct(unit)));
            }
        }
        return true;
    }

    private bool OrderUnit(string unit)
    {
        return HasDrawer&&Dx.Orders ? _world.DispatchProduct(unit)!=null : _world.OrderFromSidebar(unit)!=null;
    }

    private bool TryCancelProduct()
    {
        int index = SlotAt();
        if (index < 0) return false;
        var slot = Choices[index];
        if (slot.Weapon==null && slot.Item.StructureType is {} type) return CancelBuildingGesture(type);
        if (slot.Item.ProductType is not { } unit) return false;
        return CancelProductGesture(unit);
    }
    private Texture _creditFrame = null!, _repairLit = null!, _sellLit = null!, _spacer = null!;
    private Texture[] _upArrow = null!, _downArrow = null!, _clockMasks = null!;

    private void LoadCommandArt(Ra2AssetLibrary library, Palette palette)
    {
        // 点击时直接使用已解码的开工语音，避免首次下单在输入线程读音频包。
        if (_sound is { IsAudible: true } sound)
            foreach (string cue in new[] { "EVA_Building", "EVA_Training" })
                foreach (var file in sound.FilesOf(cue))
                    sound.ReadClip(file);

        _creditFrame = FrameTexture(RequireShp(library, "credits.shp"), 0, palette);
        _repairLit = FrameTexture(RequireShp(library, "repair.shp"), 1, palette);
        _sellLit = FrameTexture(RequireShp(library, "sell.shp"), 1, palette);
        using var side = library.Root.OpenNested(_playerFaction == Faction.Soviet ? "sidec02.mix" : "sidec01.mix");
        // 原包索引按文件 ID 存储。替换素材缺帧时保留可用的滚动和进度提示。
        Texture[] Frames(uint id, bool mask = false)
        {
            if (side == null || !side.Index.TryGetValue(id, out var entry)) return [];
            try
            {
                var shp = ShpFile.Parse(side.ReadEntry(entry));
                // 原版时钟的第 0 帧是空白占位。下单当帧就从第一张有遮罩的图开始。
                int first = 0;
                if (mask)
                    while (first < shp.Frames.Count && !shp.Frames[first].Pixels.AsSpan().ContainsAnyExcept((byte)0))
                        ++first;
                var result = new Texture[shp.Frames.Count - first];
                for (int i = first; i < shp.Frames.Count; i++)
                {
                    if (!mask) result[i - first] = FrameTexture(shp, i, palette);
                    else
                    {
                        var f = shp.Frames[i];
                        var rgba = palette.Blit(f.Pixels, f.Width, f.Height, shp.CanvasWidth, shp.CanvasHeight, f.X, f.Y);
                        for (int k = 0; k < rgba.Length; k += 4)
                            rgba[k] = rgba[k + 1] = rgba[k + 2] = 0;
                        result[i - first] = Texture.FromPixels(shp.CanvasWidth, shp.CanvasHeight, rgba);
                    }
                }
                return result;
            }
            catch (InvalidDataException) { return []; }
        }
        _upArrow = Frames(0xC5C7F91C);
        _downArrow = Frames(0xD29D01C1);
        _clockMasks = Frames(0xA7F76F92, true);
        var filler = Frames(0xB0259C24);
        _spacer = filler.Length == 0 ? _sidebarCameo : filler[0];
    }

    private void DrawSidebar()
    {
        if(FlightUI){ DrawAvRail();return; }
        if(AlliedEnhanced){ DrawAlliedConsole();return; }
        float x = SidebarLeft;
        Renderer.Fill(x, 0, SidebarWidth, Height, .025f, .025f, .035f, 1);
        Renderer.Draw(_creditFrame, x, 0, 168, 16);
        Renderer.Draw(_sidebarTop, x, SidebarHudHeight, 168, 32);
        if (_sidebarRadarFrames.Length != 0)
            Renderer.Draw(_sidebarRadarFrames[_radarPower.FrameIndex(_sidebarRadarFrames.Length)],
                x, SidebarRadarTop, 168, 110);
        if (_playerFaction==Faction.Allied)
            DrawAvKeys(new OpsCanvas(Input,Width,Height,Renderer,SidebarScale),x/SidebarScale);
        else DrawClassicFactionKeys(x);
        float y = SidebarCameoTop;
        for (int i = 0; i < SidebarCameoRows; ++i, y += CameoCellHeight)
            Renderer.Draw(_sidebarCameo, x, y, 168, 50);
        if (y < SidebarFooterTop)
            Renderer.DrawRegion(_spacer, 0, 0, 168, SidebarFooterTop - y, x, y, 168, SidebarFooterTop - y);
        Renderer.Draw(_sidebarBottom, x, SidebarFooterTop, 168, 26);
        if (MaxScroll > 0)
        {
            DrawArrow(_upArrow, -1, First > 0);
            DrawArrow(_downArrow, 1, _firstRow[Tab] < MaxScroll);
        }
        DrawPowerRail();
    }

    private void DrawClassicFactionKeys(float x)
    {
        Renderer.Draw(_sidebarTabs, x, ToolbarTop, 168, 69);
        int hover = ToolAt();
        Renderer.Draw(_repairMode || hover == 0 ? _repairLit : _sidebarRepairButton, x + 21, ToolY, 64, 31);
        Renderer.Draw(_sellMode || hover == 1 ? _sellLit : _sidebarSellButton, x + 85, ToolY, 64, 31);
        for (int i = 0; i < 4; ++i)
        {
            var frames = _sidebarTabFrames[i];
            if (frames.Length == 0) continue;
            bool ready = false;
            if (i == 1)
                foreach (var entry in _choices[1])
                    if (entry.Weapon?.IsSuperWeaponReady == true) { ready = true; break; }
            bool blink = (ready || _flashUntil[i] > _elapsed) && (int)(_elapsed * 4) % 2 == 0;
            int frame = i == Tab || blink ? 1 : TabAt() == i ? 4 : 0;
            Renderer.Draw(frames[Math.Min(frames.Length - 1, frame)], TabX(i), TabsY, 28, 27,
                _choices[i].Count == 0 ? .42f : 1);
        }
    }

    private void DrawArrow(Texture[] frames, int dir, bool enabled)
    {
        int frame = !enabled ? 2 : ArrowAt() == dir ? 1 : 0;
        if (frames.Length > 0)
            Renderer.Draw(frames[Math.Min(frame, frames.Length - 1)], ArrowX(dir), SidebarFooterTop + SidebarScale, 46*SidebarScale, 25*SidebarScale);
        else if (enabled)
            UiText.Draw(Renderer, dir < 0 ? "▲" : "▼", ArrowX(dir) + 16*SidebarScale, SidebarFooterTop + 4*SidebarScale, 14*SidebarScale, (255,255,255));
    }

    private void DrawHud()
    {
        if(AlliedEnhanced)return;
        int credits = _world.Credits;
        float left = SidebarLeft + MathF.Round((SidebarWidth - NumberWidth(credits, 2)) / 2);
        DrawNumber(credits, left, 4, 2, 1, 1, .93f);
    }

    private void DrawPowerRail()
    {
        if (_powerCells.Length < 4) return;
        int supply = _world.PowerOutputFor(PlayerOwner), load = _world.PowerUsageFor(PlayerOwner);
        if (supply == 0 && load == 0) return;
        int cells = (int)((SidebarFooterTop - SidebarCameoTop) / 2);
        int capacity = Math.Max(500, (Math.Max(supply, load) / 500 + 1) * 500);
        int filled = (int)Math.Round(supply * (double)cells / capacity);
        int used = (int)Math.Round(load * (double)cells / capacity);
        int color = load > supply ? 3 : load > supply * .8f ? 2 : 1;
        for (int i = 0; i < cells; ++i)
            Renderer.Draw(_powerCells[i < filled ? color : i < used ? 3 : 0],
                SidebarLeft + 5, SidebarFooterTop - (i + 1) * 2, 12, 2);
        if (used > 0)
        {
            float y = SidebarFooterTop - 2 * used;
            Renderer.Fill(SidebarLeft + 3, y, 16, 2, 1, 1, .9f, 1);
            Renderer.FillTriangle(SidebarLeft + 20, y - 3, SidebarLeft + 14, y + 1,
                SidebarLeft + 20, y + 5, 1, 1, .9f, 1);
        }
    }

    private bool NoBerth(string type) => ProductCatalog.NeedsBerth(type) &&
        !(ProductCatalog.IsCarrierDeckVariant(type) ? _world.HasFreeCarrierBerth(PlayerOwner) :
            _world.HasFreeAirfieldBerth(PlayerOwner));

    // 原版相邻扇形逐渐缩小。只让两帧之间的扇区渐变，重叠区保持同一暗度。
    private void DrawProgressClock(float x, float y, float w, float h, float progress)
    {
        const float opacity = .60f;
        if (_clockMasks.Length == 0)
        {
            Renderer.Fill(x, y, w, h * (1 - progress), 0, 0, 0, opacity);
            return;
        }
        float position = progress * _clockMasks.Length;
        int frame = Math.Min((int)position, _clockMasks.Length - 1);
        float current = opacity * (1 - (position - frame));
        Renderer.Draw(_clockMasks[frame], x, y, w, h, current);
        if (frame + 1 < _clockMasks.Length && current < opacity)
            Renderer.Draw(_clockMasks[frame + 1], x, y, w, h, (opacity - current) / (1 - current));
    }

    private ProductionBill? SlotBill(Slot slot) => slot.Weapon!=null ? null :
        slot.Item.ProductType is {} unit ? _world.ActiveBill(PlayerOwner,unit) :
        _world.BuildingBill(PlayerOwner,slot.Item.StructureType!);

    private void DrawBuildPanel()
    {
        bool full = Tab < 2 && !_world.CanStartConstruction(PlayerOwner);
        int hover = SlotAt();
        int end = Math.Min(Choices.Count, First + SidebarCameoRows * 2);
        for (int i = First; i < end; ++i)
        {
            var slot = Choices[i];
            var item = slot.Item;
            int local = i - First;
            var (x, y, w, h) = BuildButtonRect(local);
            string? unit = item.ProductType;
            int count = unit == null ? 0 : _world.QueuedCountFor(PlayerOwner, unit);
            var bill = SlotBill(slot);
            bool dim = slot.Weapon == null && (unit != null ? count == 0 && NoBerth(unit) :
                bill==null && (full || item.Cost>_world.Credits) &&
                (BattleRules.Active?.ConstructionChoice!=true || _world.BuildingLine(PlayerOwner,Tab==1)!=null));
            dim |= slot.Locked;
            bool choosing=_constructionChoice?.Slot==i && !_matchOver && !CampaignInputLocked;
            float travel=!choosing && DeckOn && i==hover && Input.LeftDown ? KeyTravel*SidebarScale : 0;
            y+=travel;
            if (slot.Weapon != null && _cameos.TryGetValue("action_" + slot.Weapon.Type, out var action))
                Renderer.Draw(action, x, y, w, h);
            else if(DeckOn && _cameos.TryGetValue(item.StructureType ?? BaseAircraftArtType(unit!),out var original))
                Renderer.Draw(original,x,y,w,h,dim?.35f:1);
            else if(!DeckOn || item.StructureType==BuildingCatalog.GunTurret)
                DrawBuildIcon(item, local, x, y, w, h, true, true, dim, dim);
            else
            {
                Renderer.Draw(_alliedSocket??=ConsoleMaterial(true),x,y,w,h);
                // 没有原版图标的新单位，复用已缓存的模型缩略图。
                if (unit != null)
                    DrawBuildIcon(item, local, x, y, w, h, true, true, dim, dim);
            }
            if (choosing && _constructionChoice is {} request)
            {
                DrawConstructionButtons(request,x,y,w,h);
                continue; // No badge, rebuild link or normal press animation over these buttons.
            }
            if (AlliedEnhanced && CommandSettings.Labels && !(DeckOn && DeckRules.OriginalLabels && _cameos.ContainsKey(item.StructureType ?? BaseAircraftArtType(unit!))) && slot.Weapon==null)
            {
                float s=SidebarScale;
                var g=new OpsCanvas(Input,Width,Height,Renderer,s);
                string title=Title(item);
                g.Box(x/s,y/s+34,60,14,(3,12,27),.98f);
                g.Text(title,x/s+30,y/s+34,title.Length>5?8.5f:10,dim?OpsCanvas.Mist:OpsCanvas.Snow,1,.5f,60);
            }
            else if (slot.Weapon == null && !_cameos.ContainsKey(item.StructureType ?? BaseAircraftArtType(unit!)))
                Caption(Title(item), x, y + 34*SidebarScale, 11);
            float progress = slot.Weapon?.SuperWeaponCharge ?? bill?.Progress ?? -1;
            if (progress >= 0 && progress < 1)
                DrawProgressClock(x, y, w, h, progress);
            if (slot.Weapon==null && unit==null && bill!=null && slot.Locked)
                Caption("待恢复", x, y + 12*SidebarScale, 13);
            else if (unit==null && bill?.Ready==true)
                Caption("待放置", x, y + 12*SidebarScale, 13);
            else if (slot.Weapon?.IsSuperWeaponReady == true || bill?.Ready == true)
                Caption("就绪", x, y + 11*SidebarScale, 15);
            else if (bill?.Held == true) Caption("暂停", x, y + 11*SidebarScale, 15);
            else if (bill?.Waiting == true) Caption("资金不足", x, y + 12*SidebarScale, 12);
            if (count > 0)
            {
                if(AlliedEnhanced)
                {
                    var g=new OpsCanvas(Input,Width,Height,Renderer,SidebarScale);
                    g.Box(x/SidebarScale,y/SidebarScale,21,14,Lens,.96f);
                    g.Text(count.ToString(),x/SidebarScale+10,y/SidebarScale,10,OpsCanvas.Snow,1,.5f);
                }
                else
                {
                    DrawNumber(count, x + 4, y + 4, 2, 0, 0, 0);
                    DrawNumber(count, x + 3, y + 3, 2, 1, 1, 1);
                }
            }
            if(DeckOn)DrawSlotSignals(slot,x,y,w,h);
            if(FlightUI) HighlightUnlock(slot,x,y,w,h);
            if(HasDrawer)DrawDxSlot(slot,x,y,w,h);
            if (unit != null && ProductCatalog.IsCarrierDeckVariant(unit)) DrawCarrierBadge(x + 50*SidebarScale, y + 3);
            if (i == hover || BuildType != null && BuildType == item.StructureType)
            {
                if(AlliedEnhanced)
                {
                    var g=new OpsCanvas(Input,Width,Height,Renderer,1);
                    g.Corners(x,y,w,h,BuildType!=null&&BuildType==item.StructureType?OpsCanvas.Amber:OpsCanvas.Ice,12*SidebarScale,1);
                    g.Line(x,y+h-1,x+w,y+h-1,OpsCanvas.Ice,.88f,2);
                    continue;
                }
                Renderer.Fill(x-1, y-1, w+2, 1, 1, 1, 1, 1);
                Renderer.Fill(x-1, y+h, w+2, 1, 1, 1, 1, 1);
                Renderer.Fill(x-1, y, 1, h, 1, 1, 1, 1);
                Renderer.Fill(x+w, y, 1, h, 1, 1, 1, 1);
            }
        }
    }

    private void Caption(string text, float x, float y, int font)
    {
        if(AlliedEnhanced)
        {
            var g=new OpsCanvas(Input,Width,Height,Renderer,SidebarScale);
            g.Box(x/SidebarScale,y/SidebarScale,60,18,Lens,.91f);
            g.Text(text,x/SidebarScale+30,y/SidebarScale,Math.Min(12,font),OpsCanvas.Amber,1,.5f,60);
            return;
        }
        float left = x + (60*SidebarScale - UiText.Measure(text, font).Width) * .5f;
        UiText.Draw(Renderer, text, left + 1, y + 1, font, (0, 0, 0));
        UiText.Draw(Renderer, text, left, y, font, (255, 245, 132));
    }

    private int HoverId()
    {
        if (Input.MouseX < SidebarLeft) return -1;
        int tab = TabAt(), tool = ToolAt(), slot = SlotAt();
        if (tool >= 0) return tool;
        if (tab >= 0) return 2 + tab;
        if(FlightUI && AvRules.RailShortcuts && Input.MouseY<46*SidebarScale)
            return AvPick() switch
            {
                {Id:"fold"}=>9,
                {Id:"page",N:MarkPage}=>10,
                {Id:"page",N:SkyPage}=>11,
                {Id:"dxTab",N:5} or {Id:"page",N:CashPage}=>6,
                _=>-1
            };
        int deckHit = DeckOn ? DeckHit() : 0;
        int branch = CommandBranchAt();
        if (branch >= 0) return 12 + branch;
        if (deckHit == 6) return 8;
        if (Input.MouseY < SidebarHudHeight || deckHit == 4) return 6;
        if (Input.MouseY >= SidebarCameoTop && Input.MouseY < SidebarFooterTop && Input.MouseX < SidebarLeft + 21*SidebarScale)
            return 7;
        return slot < 0 ? -1 : 100 * (Tab + 1) + slot;
    }

    private void DrawSidebarTip()
    {
        if (_lastHover < 0 || _elapsed < _tipAt || _lastHover != HoverId()) return;
        if(FlightUI && _lastHover==7)return;
        if(HasDrawer&&(_deckPage==DrawerPage||_dxPress!=PressKind.None))return;
        if (_lastHover == 6 && TryDrawLedgerTip()) return;
        string text;
        if (_lastHover < 15)
            text = _lastHover switch
            {
                0 => "维修"+(DeckOn&&DeckRules.RepairSweep?"   拖过多处建筑，松开维修":""),
                1 => "出售",
                6 => FlightUI?"点击查看本局收支与余额走势":DeckOn?"双击查看本局收支与余额走势":"可用资金",
                7 => $"电力消耗 {_world.PowerUsageFor(PlayerOwner)} / 产量 {_world.PowerOutputFor(PlayerOwner)}"+
                    (DeckOn?"   按住查看电网，双击定位最大负载":""),
                8 => "点击军徽进行设备自检",
                >=12 and <=14 => BranchNames[_lastHover-12],
                9 => _avWeatherFold?"展开天气与风力":"收起天气与风力",
                10 => "选择进攻、防守或集结标记",
                11 => $"{SkyLabel(LocalWeather)}  {WindNames[_world.WindDirection]}风 {WindForces.Strength(LocalWeather.Type,LocalWeather.Intensity):0%}    点击查看气象观测",
                _ => _tabTitles[_lastHover - 2]
            };
        else
        {
            var slot = Choices[_lastHover % 100];
            var item = slot.Item;
            if (slot.Weapon is { } weapon)
            {
                string ability = weapon.Type switch
                {
                    BuildingCatalog.BattleLab or BuildingCatalog.SovietBattleLab => "力场护盾",
                    BuildingCatalog.Airfield => "美国伞兵",
                    BuildingCatalog.SovietRadar => "侦察机支援",
                    BuildingCatalog.WeatherControl => "闪电风暴",
                    BuildingCatalog.Chronosphere => "超时空传送",
                    BuildingCatalog.SovietIronCurtain => "铁幕",
                    _ => "核弹攻击"
                };
                int sec = (int)Math.Ceiling((1 - weapon.SuperWeaponCharge) * GameWorld.SuperWeaponChargeSecondsFor(weapon.Type));
                text = ability + (!_world.SupportPowered(weapon) ? "  电力不足" : weapon.IsSuperWeaponReady ? "  就绪" : $"  {sec / 60:D2}:{sec % 60:D2}");
            }
            else if (_constructionChoice is {} request && request.Slot==_lastHover%100)
                text=ConstructionHint(request);
            else if (ShowProductionTimes || slot.Item.StructureType!=null && SlotBill(slot)!=null)
            {
                DrawProductionTip(item,slot.Locked);
                return;
            }
            else
            {
                int price = item.ProductType is { } unit && ProductCatalog.Get(unit) is { } product
                    ? _world.ProductionCostFor(PlayerOwner, product) : item.Cost;
                text = $"{Title(item)}  ${price}";
                if (DeckOn && slot.Locked) text+="  ·  "+Needs(item);
                else if (DeckOn && DeckRules.ForecastPower)
                    text+=$"   预计余额 ${_world.Credits-price:N0}";
                if (item.ProductType is { } plane && NoBerth(plane)) text += "  暂无停机位";
                if (!slot.Locked && item.StructureType is { } type)
                {
                    if(DeckOn && DeckRules.ForecastPower)
                    {
                        int delta=BuildingCatalog.Get(type).Power;
                        int reserve=_world.PowerOutputFor(PlayerOwner)-_world.PowerUsageFor(PlayerOwner)+delta;
                        if(delta!=0)text+=$"   上线后余电 {reserve:+0;-0;0} MW";
                    }
                    if (!BuildPlacement.CanSelect(_world, type)) text += "  建造中";
                    else if (BattleRules.Active?.ConstructionChoice==true) text+="  点击选择建造方式";
                    else if (!_world.CanStartConstruction(PlayerOwner)) text += "  已达同时施工上限";
                    else if (price > _world.Credits) text += "  资金不足";
                }
            }
        }
        if(AlliedEnhanced)
        {
            var g=new OpsCanvas(Input,Width,Height,Renderer,1);
            if(DeckOn && (_gridHeld || _holdProduct!=null && _elapsed-_holdAt>=DeckRules.HoldMs*.001f))return;
            float w=Math.Min(SidebarLeft-14,UiText.Measure(text,16).Width+26),top=Math.Clamp(Input.MouseY-18,4,Height-44);
            g.Box(SidebarLeft-w-9,top,w,38,OpsCanvas.Night,.96f);
            g.Box(SidebarLeft-12,top,3,38,OpsCanvas.Ice);
            g.Text(text,SidebarLeft-w+1,top+7,16,OpsCanvas.Snow,max:w-21);
            return;
        }
        var size = UiText.Measure(text, 14);
        float x = SidebarLeft - size.Width - 15;
        float y = Math.Clamp(Input.MouseY - 10, 2, Height - size.Height - 10);
        Renderer.Fill(x, y, size.Width + 12, size.Height + 8, .94f, .81f, .36f, 1);
        Renderer.Fill(x+1, y+1, size.Width + 10, size.Height + 6, 0, 0, 0, .98f);
        UiText.Draw(Renderer, text, x + 6, y + 4, 14, (255, 237, 140));
    }

    private string Title(BuildItem item) => (item.StructureType ?? item.ProductType) switch
    {
        "gacnst" => "盟军建造场", "nacnst" => "苏联建造场",
        "atesla" => "光棱塔", "gtgcan" => "巨炮", "nasam" => "爱国者导弹",
        "power" => "发电厂", "barracks" => "兵营", "refinery" => "矿石精炼厂", "warfactory" => "战车工厂",
        "gaairc" => "空指部", "gatech" => "作战实验室", "gaweat" => "天气控制机", "gadept" => "维修厂",
        "garobo" => "控制中心", "gaspysat" => "间谍卫星", "gaorep" => "矿石精炼器", "gacsph" => "超时空传送仪",
        "gayard" => "造船厂", "gapill" => "机枪碉堡", "gagun" => "机枪塔", "gagap" => "裂缝产生器",
        "gawall" or "nawall" => "围墙", "napowr" => "磁能反应炉", "nahand" => "兵营", "narefn" => "矿石精炼厂",
        "naweap" => "战车工厂", "naradr" => "雷达站", "nayard" => "造船厂", "nadept" => "维修厂",
        "natech" => "作战实验室", "nanrct" => "核子反应炉", "naindp" => "工业工厂", "nairon" => "铁幕装置",
        "namisl" => "核弹发射井", "nalasr" => "哨戒炮", "naflak" => "防空炮", "tesla" => "磁暴线圈",
        "nabnkr" => "战斗碉堡", "gi" => "美国大兵", "engineer" => "工程师", "adog" => "警犬",
        "ggi" => "重装大兵", "jumpjet" => "火箭飞行兵", "spy" => "间谍", "ghost" => "海豹部队",
        "tnkd" => "坦克杀手", "dlph" => "海豚", "civan" => "超时空伊文", "dog" => "警犬",
        "tany" => "谭雅", "cleg" => "超时空军团兵", "ccomand" => "超时空突击队", "ptroop" => "心灵突击队",
        "snipe" => "狙击手", "gtnk" => "灰熊坦克", "harv" => _playerFaction == Faction.Soviet ? "武装采矿车" : "超时空采矿车",
        "fv" => "多功能步兵车", "mirage" => "幻影坦克", "prism" => "光棱坦克", "robo" => "遥控坦克",
        "bfort" => "战斗要塞", "amcv" => "盟军基地车", "lcrf" or "sapc" => "两栖运输艇",
        "dest" => "驱逐舰", "aegis" => "神盾巡洋舰", "carrier" => "航空母舰", "sub" => "台风攻击潜艇",
        "orca" => "入侵者战机", "beag" => "黑鹰战机", "shad" => "夜鹰直升机", "orca_cv" => "舰载入侵者",
        "f22" => "F-22 猛禽",
        "beag_cv" => "舰载黑鹰", "cons" => "动员兵", "flakt" => "防空步兵", "shk" => "磁爆步兵",
        "ivan" => "疯狂伊文", "deso" => "辐射工兵", "terror" => "恐怖分子", "boris" => "鲍里斯",
        "lunr" => "登月火箭员", "htnk" => "犀牛坦克", "mtnk" => "天启坦克", "ttnk" => "磁能坦克",
        "v3" => "V3火箭发射车", "dron" => "恐怖机器人", "htk" => "防空履带车", "zep" => "基洛夫空艇",
        "schp" => "武装直升机", "dtruck" => "自爆卡车", "smcv" => "苏联基地车", "hind" => "雌鹿直升机",
        "hyd" => "海蝎", "dred" => "无畏级战舰", "sqd" => "巨型乌贼", "spyp" => "侦察机",
        _ => item.StructureType ?? item.ProductType ?? ""
    };
}
#endif

