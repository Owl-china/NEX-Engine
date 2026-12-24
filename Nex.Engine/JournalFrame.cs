#if NEX_BETA
using System;
using System.Diagnostics;
using System.IO;

namespace Nex.Engine;

// Only the interactive development build writes to the journal inbox.
internal static class JournalFrame
{
    private static readonly string? Inbox = Locate();
    private static bool held;

    private static string? Locate()
    {
        try
        {
            if (Environment.GetEnvironmentVariable("NEX_JOURNAL_CAPTURE") == "1" ||
                Array.Exists(Environment.GetCommandLineArgs(), x => x.StartsWith("--shot") || x.StartsWith("--crash"))) return null;
            var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../.."));
            var launcher = Path.Combine(root, "tools", "Journal", "start.cmd");
            if (!File.Exists(launcher) || !File.Exists(Path.Combine(root, "NexEngine.slnx"))) return null;
            var inbox = Path.Combine(root, "docs", "Journal", "inbox");
            Directory.CreateDirectory(inbox);
            Process.Start(new ProcessStartInfo("cmd.exe", "/d /c start.cmd")
            {
                WorkingDirectory = Path.GetDirectoryName(launcher)!,
                UseShellExecute = false, CreateNoWindow = true
            })?.Dispose();
            return inbox;
        }
        catch (Exception ex) { Debug.WriteLine(ex); return null; }
    }

    public static void Tick(InputState input, int width, int height)
    {
        if (Inbox == null) return;
        bool down = input.IsKeyDown(0x7B); // F12
        bool pressed = down && !held;
        held = down;
        if (!pressed || width < 1 || height < 1) return;
        try
        {
            var path = Path.Combine(Inbox, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}");
            Screenshot.SaveBmp(path+".part", width, height);
            File.Move(path+".part",path+".bmp");
        }
        catch (Exception ex) { Debug.WriteLine(ex); }
    }
}
#endif
