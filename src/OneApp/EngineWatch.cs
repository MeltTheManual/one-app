using System.ComponentModel;
using System.Diagnostics;
using System.Threading;

namespace OneApp;

/// <summary>
/// Keeps a frozen web engine from freezing One App. Closing, showing or hiding a WebView2 view waits
/// for its browser process with no time limit. When a close takes too long, this ends One App's own
/// engine and then One App; when the window stops answering, it ends only the engine.
/// </summary>
internal static class EngineWatch
{
    /// <summary>How long a close may take before the engine is ended.</summary>
    internal static readonly TimeSpan CloseLimit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ExitLimit = TimeSpan.FromSeconds(2);
    private const int EngineEndWait = 1000;
    private static readonly object Gate = new();
    // The open handle keeps the process ID from being reused, so only our own engine can be ended.
    private static Process? engine;
    private static int isArmed;

    /// <summary>Remembers the browser process that One App's views use now.</summary>
    internal static void Track(uint browserProcessId)
    {
        lock (Gate)
        {
            try
            {
                if (engine is { HasExited: false } && engine.Id == (int)browserProcessId) return;
                var process = Process.GetProcessById((int)browserProcessId);
                _ = process.SafeHandle;
                engine?.Dispose();
                engine = process;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
            {
                // The engine already ended; there is nothing to watch.
            }
        }
    }

    /// <summary>
    /// Starts the time limit. Only the app calls this, when a real close begins. It runs on its own
    /// thread and touches no view, because the UI thread may be the one that is blocked.
    /// </summary>
    internal static void Arm()
    {
        if (Interlocked.Exchange(ref isArmed, 1) != 0) return;
        new Thread(() =>
        {
            Thread.Sleep(CloseLimit);
            EndEngine();
            Thread.Sleep(ExitLimit);
            using var current = Process.GetCurrentProcess();
            current.Kill();
        })
        { IsBackground = true, Name = "One App close limit" }.Start();
    }

    /// <summary>
    /// Ends the engine when the UI thread misses every signal for a while; the thread then continues
    /// and One App offers Try again. It counts missed signals, not time, so sleep of the PC does not
    /// count. The limit is long, because a busy PC can also make a healthy engine slow.
    /// </summary>
    /// <param name="post">Runs its argument on the UI thread, without waiting for it.</param>
    internal static void WatchUiThread(Action<Action> post, TimeSpan interval, int missesAllowed)
    {
        new Thread(() =>
        {
            var answered = 1;
            var misses = 0;
            while (true)
            {
                if (Interlocked.Exchange(ref answered, 0) == 1) misses = 0;
                else if (++misses >= missesAllowed)
                {
                    misses = 0;
                    EndEngine();
                }
                post(() => Interlocked.Exchange(ref answered, 1));
                Thread.Sleep(interval);
            }
        })
        { IsBackground = true, Name = "One App window watch" }.Start();
    }

    /// <summary>
    /// Gives the engine a moment to end after its views closed, so a new start or Setup rarely meets
    /// it. It never ends the engine: views that closed prove that it answers, and a healthy engine
    /// can take several seconds to finish by itself.
    /// </summary>
    internal static void WaitBriefly()
    {
        Process? process;
        lock (Gate) process = engine;
        try
        {
            process?.WaitForExit(EngineEndWait);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // The engine already ended.
        }
    }

    private static void EndEngine()
    {
        lock (Gate)
        {
            try
            {
                // Not the whole process tree: a program that a page opened, such as an editor with a
                // downloaded file, is a child of the engine too. The engine's own helper processes
                // end with it.
                if (engine is { HasExited: false }) engine.Kill();
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                // It ended by itself.
            }
        }
    }
}
