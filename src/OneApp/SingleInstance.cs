using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace OneApp;

internal sealed class SingleInstance : IDisposable
{
    private readonly Mutex? mutex;
    private readonly string pipeName;
    private readonly CancellationTokenSource shutdown = new();
    private Task? listener;

    public bool IsPrimary { get; private set; }

    // Construct and dispose on the startup/UI thread, which owns the mutex.
    public SingleInstance(string name)
    {
        pipeName = name;
        try { mutex = new Mutex(false, @"Local\" + name); }
        catch (UnauthorizedAccessException)
        {
            // One App already runs as administrator; this copy may not open its mutex.
            return;
        }
        TryTakeOver();
    }

    private void TryTakeOver()
    {
        if (IsPrimary || mutex is null) return;
        try { IsPrimary = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { IsPrimary = true; }
    }

    /// <summary>
    /// Shows the running copy, or becomes the primary copy when the running one is closing.
    /// Returns false when neither happened in time.
    /// </summary>
    public bool ActivateExistingOrTakeOver(TimeSpan timeout)
    {
        var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        do
        {
            if (ActivateExistingAsync(TimeSpan.FromMilliseconds(500)).GetAwaiter().GetResult()) return true;
            TryTakeOver();
            // A refused connection returns at once; do not spin until the deadline.
            if (!IsPrimary) Thread.Sleep(50);
        } while (!IsPrimary && Environment.TickCount64 < deadline);
        return IsPrimary;
    }

    /// <summary>A copy that is closing must not accept a new launch, which would then show nothing.</summary>
    public void StopListening() => shutdown.Cancel();

    public void Listen(Action activate)
    {
        if (!IsPrimary || listener is not null)
            throw new InvalidOperationException("Only the primary instance can listen once.");

        listener = Task.Run(async () =>
        {
            while (!shutdown.IsCancellationRequested)
            {
                try
                {
                    using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await pipe.WaitForConnectionAsync(shutdown.Token);
                    // A connected but silent client must not block later launches.
                    using var request = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token);
                    request.CancelAfter(TimeSpan.FromSeconds(2));
                    var message = new byte[1];
                    await pipe.ReadExactlyAsync(message, request.Token);
                    if (message[0] == 1)
                    {
                        activate();
                        await pipe.WriteAsync(new byte[] { 1 }, request.Token);
                    }
                }
                catch (OperationCanceledException)
                {
                    // Shutdown or a stalled client. Check shutdown before retrying.
                }
                catch (IOException)
                {
                    // A launching process may exit before the request finishes.
                }
            }
        });
    }

    public async Task<bool> ActivateExistingAsync(TimeSpan timeout)
    {
        using var deadline = new CancellationTokenSource(timeout);
        while (!deadline.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.ConnectAsync(deadline.Token).ConfigureAwait(false);
                // Transfer foreground permission from the shortcut launch to the running app.
                // Windows may refuse a background launch; restoration still works.
                if (GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var processId))
                    AllowSetForegroundWindow(processId);
                await pipe.WriteAsync(new byte[] { 1 }, deadline.Token).ConfigureAwait(false);
                var acknowledgement = new byte[1];
                await pipe.ReadExactlyAsync(acknowledgement, deadline.Token).ConfigureAwait(false);
                return acknowledgement[0] == 1;
            }
            catch (OperationCanceledException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (IOException)
            {
                // Rapid launches can connect while the previous pipe is closing.
                try { await Task.Delay(50, deadline.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { return false; }
            }
        }
        return false;
    }

    public void Dispose()
    {
        shutdown.Cancel();
        // The listener only queues UI work, so it never waits on the UI thread.
        listener?.GetAwaiter().GetResult();
        shutdown.Dispose();
        if (IsPrimary) mutex?.ReleaseMutex();
        mutex?.Dispose();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint processId);
}
