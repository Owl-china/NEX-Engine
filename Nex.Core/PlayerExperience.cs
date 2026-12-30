#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed record PlayerExperience
{
    public static PlayerExperience Active { get; set; } = new();
    public int? SharedOnlineMs { get; init; }
    public bool SiteAlerts { get; init; } = true;
    public int AlertRadius { get; init; } = 6;
    public int AlertSeconds { get; init; } = 20;
    public int AlertCount { get; init; } = 6;
    public int GuideSeconds { get; init; } = 180;
    public string[] GuardTypes { get; init; } = [];
    public bool CenterMcv { get; init; } = true;
    public bool KeepMcvHealth { get; init; }
    public bool RespectSelection { get; init; }
    public int MinStartCells { get; init; }
    public int HideNoticeSeconds { get; init; } = 4;
    public bool ConfirmExit { get; init; } = true;
    public int ReviewKey { get; init; } = 32;
    public int NearStartCells { get; init; } = 25;
    public bool StopOnNoPath { get; init; }
    public bool OrderFeedback { get; init; } = true;

    public PlayerExperience Apply(Dictionary<string,Dictionary<string,string>> sections)
    {
        if (!sections.TryGetValue(nameof(PlayerExperience), out var row)) return this;
        int Number(string name, int fallback, int min, int max) =>
            int.TryParse(row.GetValueOrDefault(name), out var n) ? Math.Clamp(n,min,max) : fallback;
        bool Flag(string name, bool fallback) => row.GetValueOrDefault(name)?.Trim().ToLowerInvariant() switch
        {
            "yes" or "true" or "1" => true, "no" or "false" or "0" => false, _ => fallback
        };
        return this with
        {
            SharedOnlineMs = int.TryParse(row.GetValueOrDefault(nameof(SharedOnlineMs)),out int ms)
                ? Math.Clamp(ms,0,30000) : SharedOnlineMs,
            SiteAlerts = Flag(nameof(SiteAlerts), SiteAlerts),
            AlertRadius = Number(nameof(AlertRadius),AlertRadius,0,30),
            AlertSeconds = Number(nameof(AlertSeconds),AlertSeconds,1,120),
            AlertCount = Number(nameof(AlertCount),AlertCount,1,16),
            GuideSeconds = Number(nameof(GuideSeconds),GuideSeconds,0,600),
            GuardTypes = row.TryGetValue(nameof(GuardTypes),out var names)
                ? names.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries) : GuardTypes,
            CenterMcv = Flag(nameof(CenterMcv),CenterMcv),
            KeepMcvHealth = Flag(nameof(KeepMcvHealth),KeepMcvHealth),
            RespectSelection = Flag(nameof(RespectSelection),RespectSelection),
            MinStartCells = Number(nameof(MinStartCells),MinStartCells,0,100),
            HideNoticeSeconds = Number(nameof(HideNoticeSeconds),HideNoticeSeconds,0,30),
            ConfirmExit = Flag(nameof(ConfirmExit), ConfirmExit),
            ReviewKey = Number(nameof(ReviewKey),ReviewKey,0,255),
            NearStartCells = Number(nameof(NearStartCells),NearStartCells,1,100),
            StopOnNoPath = Flag(nameof(StopOnNoPath),StopOnNoPath),
            OrderFeedback = Flag(nameof(OrderFeedback),OrderFeedback)
        };
    }
}

public sealed partial class Unit
{
    internal void InheritStructureHealth(Structure s) => Hp = MaxHp * Math.Clamp(s.Hp / s.MaxHp,0f,1f);
}

public sealed partial class GameWorld
{
    // A match keeps its initial clock even if the user opens a different command deck.
    public PlayerExperience Experience { get; set; } = PlayerExperience.Active;
    public float SiteOnlineSeconds => (Experience.SharedOnlineMs ?? Avionics?.OnlineMs ?? 0) * .001f;
}
#endif
