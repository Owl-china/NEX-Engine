#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Buffers.Binary;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Nex.Studio;

// One client, one in-flight revision. No file paths or executable commands on this channel.
internal sealed record StudioFrame(int Revision,Dictionary<string,string> Tables,bool Close=false);
internal sealed record StudioReply(int Revision,bool Accepted,string Message);
internal static class StudioProtocol
{
    public const string Variable="NEX_FRONTIER_STUDIO_SESSION";
    public const string Opponent="NEX_FRONTIER_STUDIO_OPPONENT";
    public const string Prefix="Nex-Frontier-";
    public static readonly string[] Files=["OriginalUnits.beta.ini","OriginalBuildings.beta.ini","rulesmd.beta.ini",
        "rulesmd.ini","artmd.ini","SkirmishAi.beta.ini"];
    public static bool Live(string file,string section,string key)
    {
        if(file=="rulesmd.beta.ini" && section=="ModelLayout")return true;
        if(file=="SkirmishAi.beta.ini")return true;
        if(file=="rulesmd.beta.ini" && section is "GyreSpawn" or "GyreDrift" or "GyreAudio" or "SeaGyre" or "ShipWeights")return true;
        if(file=="artmd.ini")return key is "ModelScale" or "DockScale" or "EmptyFireUsesReady"
            or "VoxelDeckPad0" or "VoxelDeckPad1" or "VoxelDeckPad2";
        if(file is "rulesmd.beta.ini" or "rulesmd.ini" && (section.StartsWith("Weather.",StringComparison.OrdinalIgnoreCase)
            || section is "UnitHealthBar" or "UnitDetails" or "RankInsignia" or "WadingStyle"))return true;
        if(file is not ("OriginalUnits.beta.ini" or "OriginalBuildings.beta.ini" or "rulesmd.beta.ini"))return false;
        if(section=="Frontier")return key=="Reveal";
        if(file=="rulesmd.beta.ini" && section.StartsWith("Drive.",StringComparison.OrdinalIgnoreCase) &&
            Nex.Core.FlightDriveTuning.Supports(key))return true;
        if(key.StartsWith("Motion.")||section.StartsWith("Motion.")||key.StartsWith("Flight."))return true;
        return key is "Strength" or "Speed" or "Cost" or "Armor" or "TechLevel" or "BuildLimit" or "BuildTimeMultiplier" or "BuildTimeSeconds" or "DeploySeconds"
            or "Sight" or "Primary" or "Secondary" or "Damage" or "Range" or "ROF" or "MinimumRange" or "Burst"
            or "Projectile" or "Warhead" or "Verses" or "CellSpread" or "PercentAtMax" or "MaxAltitude" or "Salvo"
            or "FlightAltitude" or "JetHeight" or "ROT" or "TurretRot" or "IdleTurretRot" or "ArriveRadius"
            or "BombRunDistance" or "BombReleaseCone" or "LoiterSeconds" or "MustFaceTarget" or "TurnWhileMoving"
            or "FireOnMove" or "FireRecovery" or "FireWindup" or "RollingTurnDegrees" or "Weight" or "Size";
    }

    const int Limit=4*1024*1024;
    public static async Task Send<T>(Stream stream,T message,CancellationToken token)
    {
        var data=JsonSerializer.SerializeToUtf8Bytes(message);
        if(data.Length>Limit)throw new InvalidDataException("临时规则超过传输上限");
        var header=new byte[4];BinaryPrimitives.WriteInt32LittleEndian(header,data.Length);
        await stream.WriteAsync(header,token);
        await stream.WriteAsync(data,token);
        await stream.FlushAsync(token);
    }
    public static async Task<T> Read<T>(Stream stream,CancellationToken token)
    {
        var header=new byte[4];
        await stream.ReadExactlyAsync(header,token);
        int size=BinaryPrimitives.ReadInt32LittleEndian(header);
        if(size<=0||size>Limit)throw new InvalidDataException("无效调试消息");
        var data=new byte[size];
        await stream.ReadExactlyAsync(data,token);
        return JsonSerializer.Deserialize<T>(data)??throw new InvalidDataException("调试消息为空");
    }
}
#endif
