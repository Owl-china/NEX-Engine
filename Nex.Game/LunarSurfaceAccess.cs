#if NEX_BETA
using System;
using System.Threading;

namespace Nex.App;

// 只在读写高度和光照数组时持锁。修改前先换代，扫描任务在下一行就能让出读锁。
internal sealed class LunarSurfaceAccess : IDisposable
{
    private readonly ReaderWriterLockSlim gate=new();
    private int revision;
    internal int Revision=>Volatile.Read(ref revision);

    internal bool TryRead(int expected)
    {
        if(expected!=Revision)return false;
        gate.EnterReadLock();
        if(expected==Revision)return true;
        gate.ExitReadLock();
        return false;
    }
    internal void EndRead()=>gate.ExitReadLock();
    internal void Invalidate()=>Interlocked.Increment(ref revision);
    internal void BeginEdit()
    {
        Invalidate();
        gate.EnterWriteLock();
    }
    internal void EndEdit()=>gate.ExitWriteLock();
    public void Dispose()=>gate.Dispose();
}
#endif
