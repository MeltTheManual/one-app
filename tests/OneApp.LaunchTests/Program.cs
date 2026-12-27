using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Security.Principal;
using OneApp;

internal static class Program
{
    // No WebViews, profile access, registry changes or production instance names.
    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "app-secondary")
            return CheckAppSecondary(args[1]);
        if (args.Length == 2 && args[0] == "frozen-close")
        {
            // Stands for One App with a blocked UI thread; args[1] is its stand-in engine.
            EngineWatch.Track(uint.Parse(args[1]));
            EngineWatch.Arm();
            Thread.Sleep(Timeout.Infinite);
        }
        if (args.Length == 3 && args[0] == "watch-ui")
        {
            // A UI thread that answers or not; args[1] is its stand-in engine.
            EngineWatch.Track(uint.Parse(args[1]));
            EngineWatch.WatchUiThread(answer => { if (args[2] == "answers") answer(); }, TimeSpan.FromMilliseconds(300), 5);
            Thread.Sleep(Timeout.Infinite);
        }
        if (args.Length > 0)
        {
            using var instance = new SingleInstance(args[1]);
            if (args[0] is "hold" or "hold-with-program")
            {
                if (!instance.IsPrimary) return 2;
                Console.WriteLine("READY");
                if (args[0] == "hold-with-program")
                {
                    // Like a page that opens a downloaded file in another program.
                    using var program = Start("hold", args[1] + ".program");
                    program.StandardOutput.ReadLine();
                    Console.WriteLine(program.Id);
                }
                Thread.Sleep(Timeout.Infinite);
            }
            if (instance.IsPrimary) return 3;
            if (args[0] == "launch")
            {
                Console.WriteLine("WAITING");
                return !instance.ActivateExistingOrTakeOver(TimeSpan.FromSeconds(10)) ? 4 : instance.IsPrimary ? 5 : 0;
            }
            return instance.ActivateExistingAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult() ? 0 : 4;
        }

        try
        {
            var name = "OneApp.LaunchTests." + Guid.NewGuid().ToString("N");
            var count = 0;
            using (var primary = new SingleInstance(name))
            {
                Check(primary.IsPrimary, "first launch owns the instance");
                using var early = Start("activate", name);
                Thread.Sleep(250);
                primary.Listen(() => Interlocked.Increment(ref count));
                Check(Exit(early) == 0 && count == 1, "second launch waits for startup and activates");

                var rapid = Enumerable.Range(0, 20).Select(_ => Start("activate", name)).ToArray();
                try
                {
                    Check(rapid.All(p => Exit(p) == 0) && count == 21,
                        "twenty simultaneous launches all activate the primary and exit");
                }
                finally { foreach (var p in rapid) p.Dispose(); }

                using (var stalled = new NamedPipeClientStream(".", name, PipeDirection.InOut))
                {
                    stalled.Connect(5000);
                    using var next = Start("activate", name);
                    Check(Exit(next) == 0 && count == 22, "silent client cannot block subsequent launches");
                }

                using (var invalid = new NamedPipeClientStream(".", name, PipeDirection.InOut))
                {
                    invalid.Connect(5000);
                    invalid.WriteByte(99);
                }
                using var afterInvalid = Start("activate", name);
                Check(Exit(afterInvalid) == 0 && count == 23, "invalid messages do not activate or poison the listener");
            }

            using (var restarted = new SingleInstance(name))
                Check(restarted.IsPrimary, "fresh launch succeeds after normal disposal");

            var crashName = name + ".crash";
            using (var crashed = Start("hold", crashName))
            {
                Check(crashed.StandardOutput.ReadLine() == "READY", "crash-test primary is ready");
                using var keepMutexAlive = Mutex.OpenExisting(@"Local\" + crashName);
                crashed.Kill(); // Only this test-owned process; no app/profile is involved.
                Check(crashed.WaitForExit(5000), "crash-test primary exited");
                using var recovered = new SingleInstance(crashName);
                Check(recovered.IsPrimary, "abandoned instance mutex is recoverable");
            }

            var closingName = name + ".closing";
            var accepted = 0;
            {
                var closing = new SingleInstance(closingName);
                closing.Listen(() => Interlocked.Increment(ref accepted));
                using (var shown = Start("launch", closingName))
                    Check(Exit(shown) == 0 && accepted == 1, "launch shows the running copy");
                closing.StopListening();
                using var relaunch = Start("launch", closingName);
                Check(relaunch.StandardOutput.ReadLine() == "WAITING" && !relaunch.WaitForExit(1500),
                    "launch during a close waits for the closing copy");
                closing.Dispose();
                Check(Exit(relaunch) == 5 && accepted == 1, "launch during a close becomes the new primary");
            }

            using (var engine = Start("hold-with-program", name + ".engine"))
            {
                Check(engine.StandardOutput.ReadLine() == "READY", "stand-in engine is ready");
                using var bystander = Process.GetProcessById(int.Parse(engine.StandardOutput.ReadLine()!));
                _ = bystander.SafeHandle;
                try
                {
                    using var frozen = Start("frozen-close", engine.Id.ToString());
                    var elapsed = Stopwatch.StartNew();
                    Check(frozen.WaitForExit(15000) && engine.WaitForExit(1000),
                        "a frozen close ends its own engine and then itself");
                    Check(elapsed.Elapsed >= EngineWatch.CloseLimit, "a close gets its full time before it is ended");
                    Check(!bystander.HasExited, "a frozen close does not end a program that the engine opened");
                }
                finally
                {
                    if (!engine.HasExited) engine.Kill();
                    bystander.Kill();
                }
            }

            foreach (var state in new[] { "answers", "frozen" })
            {
                using var engine = Start("hold", $"{name}.{state}");
                Check(engine.StandardOutput.ReadLine() == "READY", $"stand-in engine is ready ({state})");
                using var window = Start("watch-ui", engine.Id.ToString(), state);
                try
                {
                    if (state == "answers") Check(!engine.WaitForExit(4000), "an answering window keeps its engine");
                    else Check(engine.WaitForExit(15000) && !window.HasExited, "a frozen window loses only its engine");
                }
                finally
                {
                    if (!engine.HasExited) engine.Kill();
                    window.Kill();
                }
            }

            using (var absent = new SingleInstance(name + ".absent"))
            {
                var elapsed = Stopwatch.StartNew();
                Check(!absent.ActivateExistingAsync(TimeSpan.FromMilliseconds(300)).GetAwaiter().GetResult()
                    && elapsed.Elapsed < TimeSpan.FromSeconds(3), "missing listener returns within deadline");
            }
            Console.WriteLine("All launch coordination checks passed.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static int CheckAppSecondary(string executable)
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        var name = $"OneApp.Instance.{identity.User!.Value}.{process.SessionId}";
        using var primary = new SingleInstance(name);
        Check(primary.IsPrimary, "no production single-instance listener is running");
        var count = 0;
        primary.Listen(() => Interlocked.Increment(ref count));
        var launches = Enumerable.Range(0, 8).Select(_ => Process.Start(new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
        }) ?? throw new InvalidOperationException("Could not launch app candidate.")).ToArray();
        try
        {
            Check(launches.All(p => Exit(p) == 0) && count == 8,
                "eight real WPF secondary launches signal and exit without creating the main window");
            return 0;
        }
        finally { foreach (var launch in launches) launch.Dispose(); }
    }

    private static Process Start(string mode, params string[] values)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
        };
        info.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        info.ArgumentList.Add(mode);
        foreach (var value in values) info.ArgumentList.Add(value);
        return Process.Start(info) ?? throw new InvalidOperationException("Could not start test process.");
    }

    private static int Exit(Process process)
    {
        if (!process.WaitForExit(15000))
        {
            process.Kill();
            throw new TimeoutException("Test-owned launch process did not exit.");
        }
        return process.ExitCode;
    }

    private static void Check(bool passed, string name)
    {
        if (!passed) throw new InvalidOperationException("FAIL: " + name);
        Console.WriteLine("PASS: " + name);
    }
}
