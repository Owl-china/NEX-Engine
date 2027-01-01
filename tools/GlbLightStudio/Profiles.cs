using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Numerics;
using Nex.Engine;
using Nex.Engine.Formats;
using Profile=Nex.Engine.MeshUnitProfile;

namespace LightStudio;

internal sealed record Preset(string Name, float Direct, float Fill, float Gloss, float Normal,
    float Occlusion, float Shade, float Contrast, float Length, float[]? Sun=null, bool NaturalLight=false, float GearFill=0f)
{
    public static Preset From(string name,Profile p)=>new(name,p.KeyLight,p.FillLight,p.Gloss,p.NormalStrength,
        p.OcclusionStrength,p.SelfShadow,p.SkyContrast,p.ShadowLength,
        p.LightDirection is {} n?[n.X,n.Y,n.Z]:null,p.NaturalLight,p.GearFill);
    public static Preset[] Defaults => [
        new("自然光",.96f,.57f,.32f,.87f,.46f,.68f,.48f,.25f,NaturalLight:true,GearFill:.42f),
        new("柔光",.78f,.655f,.22f,.72f,.46f,.56f,.43f,.21f,NaturalLight:true,GearFill:.42f),
        new("硬光",1.04f,.48f,.4f,.94f,.40f,.75f,.55f,.25f,NaturalLight:true,GearFill:.42f)
    ];
    public Profile Apply(Profile p,Rig rig)
    {
        Vector3? dir=Sun is {Length:3}?new Vector3(Sun[0],Sun[1],Sun[2]):null;
        bool normals=rig.NormalCount>0, surface=normals && rig.Surface.HasValue;
        return p with{
            BuildingLight=true,LightDirection=dir,KeyLight=Direct, FillLight=Fill, Gloss=Gloss,
            NormalStrength=normals?Normal:p.NormalStrength,
            SurfaceMap=surface || p.SurfaceMap, NaturalLight=surface && NaturalLight,
            GearFill=surface && rig.HasGear ? GearFill : p.GearFill,
            SelfShadow=surface?Shade:p.SelfShadow,
            SkyContrast=surface?Contrast:p.SkyContrast, OcclusionStrength=surface?Occlusion:p.OcclusionStrength,
            ShadowLength=Length
        };
    }
}

internal sealed class ProfileFile
{
    readonly string path;
    byte[]? disk;
    string text;
    Encoding encoding;
    public Profile Original {get;private set;}
    public bool Exists=>disk!=null;
    public string PathName=>path;
    public string History=>Path.Combine(Path.GetDirectoryName(path)!,".nex-light-history",Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(path)));
    public ProfileFile(string model)
    {
        path=Path.ChangeExtension(model,".mesh.ini");
        if(File.Exists(path))disk=File.ReadAllBytes(path);
        (text,encoding)=Decode(disk??[]);
        Original=Profile.Parse(IniFile.ParseText(text));
    }
    public static (string,Encoding) Decode(byte[] bytes)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        foreach(var enc in new Encoding[]{new UTF8Encoding(true,true),new UnicodeEncoding(false,true,true),new UnicodeEncoding(true,true,true)}){
            var sig=enc.GetPreamble();
            if(bytes.AsSpan().StartsWith(sig))return(enc.GetString(bytes,sig.Length,bytes.Length-sig.Length),enc);
        }
        var utf=new UTF8Encoding(false,true);
        try{return(utf.GetString(bytes),utf);}
        catch(DecoderFallbackException){
            var gb=Encoding.GetEncoding(936,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);
            var s=gb.GetString(bytes);
            if(!gb.GetBytes(s).SequenceEqual(bytes))throw new IOException("原配置编码无法安全回写。");
            return(s,gb);
        }
    }
    // Only these presentation keys belong to the editor. The engine is the parser of record.
    static Dictionary<string,string?> Values(Profile p)
    {
        static string N(float f)=>f.ToString("R",CultureInfo.InvariantCulture);
        static string B(bool enabled)=>enabled?"yes":"no";
        return new(StringComparer.OrdinalIgnoreCase){
            ["GearFill"]=N(p.GearFill),["NaturalLight"]=B(p.NaturalLight),["BuildingLight"]=B(p.BuildingLight),["LightDirection"]=p.LightDirection is {} n ? string.Join(",",N(n.X),N(n.Y),N(n.Z)):null,
            ["KeyLight"]=N(p.KeyLight),["FillLight"]=N(p.FillLight),["Gloss"]=N(p.Gloss),
            ["NormalStrength"]=N(p.NormalStrength),["SurfaceMap"]=B(p.SurfaceMap),
            ["SelfShadow"]=N(p.SelfShadow),["SkyContrast"]=N(p.SkyContrast),["OcclusionStrength"]=N(p.OcclusionStrength),
            ["GroundShadow"]=B(p.GroundShadow),["ShadowLength"]=N(p.ShadowLength),["TeamMask"]=B(p.TeamMask),["UnlitMask"]=B(p.UnlitMask),
            ["CenterBody"]=B(p.CenterBody),["TurretPivot"]=B(p.TurretPivot),["DepthMount"]=B(p.DepthMount),
            ["DetailTexture"]=B(p.DetailTexture),["DetailSamples"]=p.DetailSamples.ToString(CultureInfo.InvariantCulture)
        };
    }
    public byte[] Serialize(Profile desired)
    {
        if(desired==Original&&disk!=null)return disk;
        var before=Values(Original);var updates=Values(desired);
        foreach(var k in before.Keys)if(updates[k]==before[k] && (disk!=null || k is not ("BuildingLight" or "KeyLight" or "FillLight" or "Gloss")))updates.Remove(k);
        var nl=text.Contains("\r\n")?"\r\n":"\n";
        var lines=Regex.Split(text,@"\r?\n").ToList();
        bool finalNewline=text.EndsWith("\n")||text.Length==0;
        if(finalNewline)lines.RemoveAt(lines.Count-1);
        int start=-1,end=lines.Count;
        for(int i=0;i<lines.Count;i++){
            var t=lines[i].Trim();
            if(!t.StartsWith('[')||t.IndexOf(']') is not >1)continue;
            if(start>=0 && end==lines.Count)end=i;
            if(!t[1..t.IndexOf(']')].Trim().Equals("Mesh",StringComparison.OrdinalIgnoreCase))continue;
            if(start>=0)throw new InvalidDataException("检测到多个 [Mesh] 段。请先合并，当前文件未改变。");
            start=i;
        }
        if(start<0){if(lines.Count>0&&lines[^1].Trim()!="")lines.Add("");start=lines.Count;lines.Add("[Mesh]");end=lines.Count;}
        var result=new List<string>();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for(int i=0;i<end;i++){
            string line=lines[i];int eq=line.IndexOf('=');
            string key=eq>0?line[..eq].Trim():"";
            if(i<=start || !updates.TryGetValue(key,out string? val)){result.Add(line);continue;}
            if(!seen.Add(key))throw new InvalidDataException("配置项重复，未覆盖文件。请检查 "+key);
            string tail=line[(eq+1)..];
            int comment=tail.IndexOfAny([';','#']);
            if(comment>=0)result.Add(tail[comment..]);
            if(val!=null)result.Add(line[..(eq+1)]+tail[..(tail.Length-tail.TrimStart().Length)]+val);
        }
        foreach(var kv in updates)if(kv.Value!=null&&!seen.Contains(kv.Key))result.Add(kv.Key+"="+kv.Value);
        result.AddRange(lines.Skip(end));
        string updated=string.Join(nl,result)+(finalNewline?nl:"");
        var data=encoding.GetPreamble().Concat(encoding.GetBytes(updated)).ToArray();
        if(Profile.Parse(IniFile.Parse(data))!=desired)
            throw new InvalidDataException("引擎回读与预览参数不一致，原文件已保留。");
        return data;
    }
    public void CheckExternal(){
        if(File.Exists(path)!=(disk!=null) || disk!=null&&!File.ReadAllBytes(path).SequenceEqual(disk))
            throw new IOException("同名配置已被其他窗口修改。请重新载入，避免覆盖新设置。");
    }
    public void Save(Profile desired)
    {
        CheckExternal();if(desired==Original && disk!=null)return;
        var data=Serialize(desired);
        var tmp=Path.Combine(Path.GetDirectoryName(path)!,".light-"+Guid.NewGuid().ToString("N")+".tmp");
        try{
            using(var s=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){s.Write(data);s.Flush(true);}
            CheckExternal();
            if(disk==null)File.Move(tmp,path);
            else{
                Directory.CreateDirectory(History);
                string backup=Path.Combine(History,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N")[..6]+".ini");
                File.Replace(tmp,path,backup);
            }
            disk=data;(text,encoding)=Decode(data);Original=desired;
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    public Profile Previous()
    {
        if(Directory.Exists(History))
        foreach(var f in Directory.EnumerateFiles(History,"*.ini").OrderByDescending(x=>x)){
            var p=Profile.Parse(IniFile.Parse(File.ReadAllBytes(f)));
            var result=Original with{
                GearFill=p.GearFill,NaturalLight=p.NaturalLight,BuildingLight=p.BuildingLight,LightDirection=p.LightDirection,KeyLight=p.KeyLight,FillLight=p.FillLight,
                Gloss=p.Gloss,NormalStrength=p.NormalStrength,SurfaceMap=p.SurfaceMap,SelfShadow=p.SelfShadow,
                SkyContrast=p.SkyContrast,OcclusionStrength=p.OcclusionStrength,GroundShadow=p.GroundShadow,
                ShadowLength=p.ShadowLength,TeamMask=p.TeamMask,UnlitMask=p.UnlitMask,CenterBody=p.CenterBody,
                TurretPivot=p.TurretPivot,DepthMount=p.DepthMount,DetailTexture=p.DetailTexture,DetailSamples=p.DetailSamples
            };
            if(result!=Original)return result;
        }
        throw new IOException("这个模型还没有其他已保存的版本。");
    }
}
