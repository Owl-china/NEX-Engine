#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Nex.Engine.Formats;

namespace Nex.App;

// One immutable file per batch. Keep only CPU pixels, never device slots or streamed leaves.
internal sealed class GroundRootCache(string folder, byte[] stamp)
{
    internal readonly byte[] Stamp=stamp;
    internal int Hits,Misses;
    private bool writable=true;
    private static bool Unavailable(Exception e)=>e is IOException or UnauthorizedAccessException
        or InvalidDataException or NotSupportedException or System.Security.SecurityException;

    // Source hashes come from the Beta build. A custom host without the manifest
    // can still render, but must never share unidentified CPU bake results.
    internal static readonly string? BakeRevision = typeof(GroundRootCache).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a=>a.Key=="Nex.GroundBake")?.Value;

    internal static GroundRootCache? Open()
    {
        if(Environment.GetEnvironmentVariable("NEX_VT_CACHE")=="0" || string.IsNullOrWhiteSpace(BakeRevision))return null;
        try
        {
            string root=AppContext.BaseDirectory;
            string dir=Path.Combine(root,"Cache","Ground-v1");
            Directory.CreateDirectory(dir);
            return new(dir,SharedStamp(root,BakeRevision));
        }
        catch(Exception e) when(Unavailable(e)){return null;}
    }

    internal static byte[] SharedStamp(string root,string revision)
    {
        using var h=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        h.AppendData("NEX-VT-ROOT-2\0"u8);
        h.AppendData(Encoding.UTF8.GetBytes(revision));
        // INI layers have already been resolved. Hash their actual effects in
        // GroundStamp and BatchKey, not timestamps of all gameplay rules.
        foreach(string name in new[]{"NEX_CLIFF_STYLE","NEX_CLIFF_V2","NEX_GROUND_DDS"})
            h.AppendData(Encoding.UTF8.GetBytes(name+"="+Environment.GetEnvironmentVariable(name)+"\0"));
        foreach(string part in new[]{TemperatePack.Folder,"GroundV4","LabMountains"})
        {
            var source=new DirectoryInfo(Path.Combine(root,"Assets",part));
            if(!source.Exists)continue;
            foreach(var f in source.EnumerateFiles("*",SearchOption.AllDirectories).OrderBy(f=>f.FullName,StringComparer.Ordinal))
            {
                // Scenery is already keyed by its registered pixels. UI, impact and urban
                // art in sibling V3 directories do not participate in climate baking.
                if(part==TemperatePack.Folder && f.DirectoryName!=source.FullName &&
                    f.Directory?.Name is not ("des" or "tem" or "sno"))continue;
                h.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(root,f.FullName)+"\0"));
                h.AppendData(BitConverter.GetBytes(f.Length));
                h.AppendData(BitConverter.GetBytes(f.LastWriteTimeUtc.Ticks));
            }
        }
        return h.GetHashAndReset();
    }

    internal bool Contains(byte[] key)=>File.Exists(Path.Combine(folder,Convert.ToHexString(key)+".vtr"));

    // Decompress only into the exact buffers selected by the engine. A bad batch is fully rebaked.
    internal bool Read(byte[] key,byte[][] roots,byte[][] masks,bool soil,int side=0,ulong eligible=0,byte[]?[]? faces=null)
    {
        string path=Path.Combine(folder,Convert.ToHexString(key)+".vtr");
        if(!File.Exists(path))return false;
        try
        {
            using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
            Span<byte> header=stackalloc byte[64];
            file.ReadExactly(header);
            if(!header[..32].SequenceEqual(key))return false;
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var decoder=new BrotliStream(file,CompressionMode.Decompress);
            if(side is 32 or 64 or 128)
            {
                // One bit per page in this batch. Validate against the scene's
                // selected pages before allocating any enlarged buffers.
                Span<byte> bits=stackalloc byte[8];
                decoder.ReadExactly(bits);
                hash.AppendData(bits);
                ulong packed=BitConverter.ToUInt64(bits);
                if((packed&~eligible)!=0 || roots.Length<64 && packed>>roots.Length!=0)return false;
                for(int i=0;i<roots.Length;i++)
                    if((packed&(1UL<<i))!=0)roots[i]=new byte[4*256*(side+256)];
            }
            for(int i=0;i<roots.Length;i++)
            {
                decoder.ReadExactly(roots[i]);
                hash.AppendData(roots[i]);
                if(soil){decoder.ReadExactly(masks[i]);hash.AppendData(masks[i]);}
                if(faces?[i] is {} face){decoder.ReadExactly(face);hash.AppendData(face);}
            }
            if(decoder.ReadByte()!=-1 || !header[32..].SequenceEqual(hash.GetHashAndReset()))return false;
        }
        catch(Exception e) when(Unavailable(e)||e is InvalidOperationException){return false;}
        try{File.SetLastWriteTimeUtc(path,DateTime.UtcNow);}
        catch(Exception e) when(Unavailable(e)){}
        return true;
    }

    internal void Write(byte[] key,byte[][] roots,byte[][] masks,bool soil,int side=0,byte[]?[]? faces=null)
    {
        if(!writable)return;
        string path=Path.Combine(folder,Convert.ToHexString(key)+".vtr");
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                file.Position=64;
                using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                using(var encoder=new BrotliStream(file,CompressionLevel.Fastest,leaveOpen:true))
                {
                    if(side is 32 or 64 or 128)
                    {
                        ulong packed=0;
                        for(int i=0;i<roots.Length;i++)
                            if(roots[i].Length==4*256*(side+256))packed|=1UL<<i;
                        byte[] bits=BitConverter.GetBytes(packed);
                        encoder.Write(bits);
                        hash.AppendData(bits);
                    }
                    for(int i=0;i<roots.Length;i++)
                    {
                        encoder.Write(roots[i]);
                        hash.AppendData(roots[i]);
                        if(soil){encoder.Write(masks[i]);hash.AppendData(masks[i]);}
                        if(faces?[i] is {} face){encoder.Write(face);hash.AppendData(face);}
                    }
                }
                file.Position=0;
                file.Write(key);
                file.Write(hash.GetHashAndReset());
            }
            File.Move(temp,path,true);
        }
        catch(Exception e) when(Unavailable(e))
        {
            writable=false;
            try{File.Delete(temp);}catch(Exception failure) when(Unavailable(failure)){}
        }
    }

    internal void Trim(long budget=4L<<30)
    {
        try
        {
            long total=0;
            foreach(var f in new DirectoryInfo(folder).GetFiles("*.vtr").OrderByDescending(f=>f.LastWriteTimeUtc))
            {
                if(f.Name.Length!=68 || f.Name.AsSpan(0,64).ContainsAnyExcept("0123456789ABCDEF"))continue;
                total+=f.Length;
                if(total>budget)f.Delete();
            }
        }
        catch(Exception e) when(Unavailable(e)){}
    }
}

internal sealed partial class SkirmishLandscape
{
    internal void AppendGround(IncrementalHash h)
    {
        h.AppendData(BitConverter.GetBytes(Seed));
        h.AppendData(BitConverter.GetBytes(Strength));
        h.AppendData(BitConverter.GetBytes(VolcanicSoil!=null));
        if(VolcanicSoil!=null)
        {
            h.AppendData(BitConverter.GetBytes(FrontierMap.Volcano.X));
            h.AppendData(BitConverter.GetBytes(FrontierMap.Volcano.Y));
        }
        h.AppendData(MemoryMarshal.AsBytes(_soil.AsSpan()));
        h.AppendData(MemoryMarshal.AsBytes(_lakeEdge.AsSpan()));
        if(backwater!=null)h.AppendData(backwater);
    }
}

internal sealed partial class TemperateHd
{
    internal bool HasDetailSet=>detailSet!=null;
}

internal sealed partial class TemperateView
{
    // Full-size batches use ~17 MiB each. Limit read-ahead on small machines. A miss allocates
    // scratch only when it reaches the front. Iteration preserves descriptor order.
    private IEnumerable<((int,int)[] Batch,byte[]? Id,byte[][] Roots,byte[][] Masks,byte[]?[] Faces,bool Hit)>
        RootBatches(byte[]? stamp,GroundRootCache? disk,int side,bool soil,HashSet<(int,int)>? native)
    {
        var sprites=new Dictionary<byte[],byte[]>();
        var queue=new Queue<((int,int)[] Batch,byte[]? Id,Task<(byte[][],byte[][],byte[]?[],bool)>? Read)>();
        using var batches=_tiles.Keys.Chunk(64).GetEnumerator();
        int ahead=Environment.ProcessorCount>=12 && GC.GetGCMemoryInfo().TotalAvailableMemoryBytes>=16L*1024*1024*1024 ? 6 : 3;
        bool done=false;
        while(!done || queue.Count!=0)
        {
            while(!done && queue.Count<ahead)
            {
                if(!batches.MoveNext()){done=true;break;}
                var batch=batches.Current;
                ulong eligible=0;
                if(native!=null)
                    for(int i=0;i<batch.Length;i++)if(native.Contains(batch[i]))eligible|=1UL<<i;
                var id=stamp==null ? null : BatchKey(stamp,batch,sprites,eligible);
                var read=id!=null && disk!.Contains(id) ? Task.Run(()=>Allocate(batch,id,eligible)) : null;
                queue.Enqueue((batch,id,read));
            }
            if(queue.Count==0)yield break;
            var item=queue.Dequeue();
            var (roots,masks,faces,hit)=item.Read==null ? Allocate(item.Batch,null) : item.Read.GetAwaiter().GetResult();
            yield return (item.Batch,item.Id,roots,masks,faces,hit);
        }

        (byte[][],byte[][],byte[]?[],bool) Allocate((int,int)[] keys,byte[]? id,ulong eligible=0)
        {
            int count=keys.Length;
            byte[]?[] faces=new byte[count][];
            var roots=new byte[count][];
            var masks=new byte[count][];
            for(int i=0;i<count;i++)
            {
                if(side==W)roots[i]=Small.Rent(W*H*4);
                else if(id!=null)roots[i]=new byte[side*side*4];
                if(soil)masks[i]=new byte[64*64*4];
                if(_cliffs!=null && _wideCliffs.Contains(keys[i]))faces[i]=CliffPixels.Allocate(W,H,_cliffs.Settings.SolidContours);
            }
            return (roots,masks,faces,id!=null && disk!.Read(id,roots,masks,soil,side,eligible,faces));
        }
    }

    // CliffArt has internal properties. Its generated ToString does not serialize them.
    internal static void AppendCliffs(IncrementalHash h,CliffArt? art)
    {
        if(art==null){ h.AppendData([0]); return; }
        h.AppendData([1]);
        ReadOnlySpan<int> settings=[art.Style,art.Relief,art.Shade,art.Margins,art.Debris,
            art.Sandstone,art.SnowLedges,art.Temperate,art.Glacier,art.ModelStrength,
            art.Definition,art.PinCliffDetail?1:0,art.FieldModels?1:0,art.SolidContours?1:0];
        h.AppendData(MemoryMarshal.AsBytes(settings));
    }

    private byte[] GroundStamp(byte[] shared,int side,bool soil)
    {
        using var h=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        h.AppendData(shared);
        h.AppendData(BitConverter.GetBytes(StrandMaterial.Strength));
        h.AppendData(BitConverter.GetBytes(OceanOptics.Config.BeachWidth));
        h.AppendData(Encoding.UTF8.GetBytes($"{_atlas!.Climate}|{_quality.Level}|{side}|{soil}|{_atlas.HasDetailSet}|{_shore!=null}|{RepairGround}"));
        ReadOnlySpan<int> options=[_quality.CoverPercent,_quality.TerrainFactor,
            _quality.FieldDetail?1:0,_quality.MountainShadows?1:0,_quality.VolcanicAshDetail?1:0,
            transition?.West??int.MinValue,transition?.East??int.MinValue];
        h.AppendData(MemoryMarshal.AsBytes(options));
        h.AppendData(BitConverter.GetBytes(_skirmishMountains?.Strength??-1f));
        AppendCliffs(h,_cliffs?.Settings);
        h.AppendData(_palette.RgbaTable);
        if(trackPalette!=null)h.AppendData(trackPalette.RgbaTable);
        if(LabSurface is {} lab)
        {
            h.AppendData(BitConverter.GetBytes(lab.CastOpacity));
            if(lab.Corners is {Length:>0} corners)
                h.AppendData(MemoryMarshal.CreateReadOnlySpan(ref corners[0,0],corners.Length));
            h.AppendData(MemoryMarshal.AsBytes(lab.Plateaus.AsSpan()));
        }
        if(GeneratedCorners is {Length:>0} relief)
            h.AppendData(MemoryMarshal.CreateReadOnlySpan(ref relief[0,0],relief.Length));
        if(iceCrown!=null)foreach(var sheet in iceCrown.All)sheet.AppendGround(h);
        Geography?.AppendGround(h);
        if(Landscape!=null)
        {
            h.AppendData("landscape"u8);
            if(!ReferenceEquals(Landscape,Geography))Landscape.AppendGround(h);
        }
        h.AppendData(MemoryMarshal.AsBytes(MapRamps.AsSpan()));
        foreach(var curtain in curtains)h.AppendData(Encoding.UTF8.GetBytes(curtain.ToString()));
        foreach(var (family,tmp) in _templates)
        {
            h.AppendData(Encoding.UTF8.GetBytes(family+"\0"));
            Append(tmp);
            if(tracks.TryGetValue(tmp,out var road))Append(road);
        }
        return h.GetHashAndReset();

        void Append(TmpFile file)
        {
            // BC7 colors can change without changing any classification or depth values.
            if(!file.GroundRevision.IsEmpty)
            {
                h.AppendData(file.GroundRevision.Span);
                h.AppendData(BitConverter.GetBytes(file.GroundOffset));
            }
            foreach(var image in file.Images)
            {
                ReadOnlySpan<int> fields=[image.X,image.Y,image.ExtraX,image.ExtraY,image.ExtraWidth,
                    image.ExtraHeight,(int)image.Flags,image.Height,image.TerrainType,image.RampType];
                h.AppendData(MemoryMarshal.AsBytes(fields));
                h.AppendData(image.TileData);
                if(image.ZData!=null)h.AppendData(image.ZData);
                if(image.ExtraData!=null)h.AppendData(image.ExtraData);
                if(image.ExtraZData!=null)h.AppendData(image.ExtraZData);
            }
        }
    }

    private byte[] BatchKey(byte[] stamp,(int,int)[] batch,Dictionary<byte[],byte[]> sprites,ulong eligible)
    {
        using var h=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        h.AppendData(stamp);
        // Cliff batches also carry the native face and shelf plane.
        if(_cliffs!=null && Array.Exists(batch,_wideCliffs.Contains))h.AppendData("rock-face-v6"u8);
        h.AppendData(BitConverter.GetBytes(eligible));
        h.AppendData(MemoryMarshal.AsBytes(batch.AsSpan()));
        foreach(var key in batch)
        {
            h.AppendData(BitConverter.GetBytes(_wideCliffs.Contains(key)));
            var holes=gaps.GetValueOrDefault(key);
            h.AppendData(BitConverter.GetBytes(holes?.Count??0));
            if(holes!=null)h.AppendData(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(holes)));
            var tiles=_tiles[key];
            h.AppendData(BitConverter.GetBytes(tiles.Count));
            h.AppendData(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(tiles)));
            if(_shore!=null)
                foreach(var tile in tiles)
                    if(_shore.Patch(tile.Col,tile.Row) is {} patch)
                    {
                        ReadOnlySpan<short> cell=[tile.Col,tile.Row];
                        h.AppendData(MemoryMarshal.AsBytes(cell));
                        h.AppendData(MemoryMarshal.AsBytes(patch.AsSpan()));
                    }
            Add(_shadows.GetValueOrDefault(key));
            Add(_sprites.GetValueOrDefault(key));
        }
        return h.GetHashAndReset();

        void Add(List<Sprite>? list)
        {
            h.AppendData(BitConverter.GetBytes(list?.Count??0));
            if(list==null)return;
            foreach(var s in list)
            {
                ReadOnlySpan<int> rect=[s.X,s.Y,s.W,s.H];
                h.AppendData(MemoryMarshal.AsBytes(rect));
                if(!sprites.TryGetValue(s.Pixels,out var digest))
                    sprites.Add(s.Pixels,digest=SHA256.HashData(s.Pixels));
                h.AppendData(digest);
            }
        }
    }
}
#endif
