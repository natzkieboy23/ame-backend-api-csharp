using Serilog;
using System.Collections.Concurrent;
using System.Windows.Threading;

namespace AmeSync.Qb;

/// <summary>How a call dispatched into an <see cref="StaComApartment"/> ended.</summary>
internal enum StaCallStatus
{
    /// <summary>The delegate ran to completion. It may still have thrown — check the error.</summary>
    Completed,

    /// <summary>The delegate did not finish in time. The apartment is abandoned from here on.</summary>
    TimedOut,

    /// <summary>An earlier call already abandoned this apartment; nothing was run.</summary>
    Wedged,
}

/// <summary>
/// One STA thread that owns every QuickBooks COM object for the life of a session.
///
/// QBXMLRP2.RequestProcessor is registered <c>InprocServer32</c> with
/// <c>ThreadingModel = Apartment</c>, so the object belongs to the apartment that created it and
/// COM will not let another apartment touch it directly. Before this class the wrapper was
/// created on whichever thread-pool thread happened to run the cycle (the orchestrator's STA
/// thread only ever blocks waiting on the async cycle, so it is not the caller), requests went
/// out from a different pool thread again, and the release came from the GC finalizer thread —
/// three apartments for one object. Each of those crossings is a COM proxy hop into a host STA
/// that we neither own nor pump, and the last of them ran after the release ladder had already
/// terminated QuickBooks. Releasing a proxy whose server is gone faults inside QBXMLRP2.dll, and
/// an access violation is not a .NET exception: no catch runs, Serilog writes nothing, and the
/// whole sync-hub process — Kestrel and every branch's sync with it — disappears.
///
/// Owning a real STA fixes that at the root: create, call, and release all happen on this one
/// thread, so there is no proxy and no cross-apartment release. <see cref="Dispatcher.Run"/> is
/// what makes it a genuine apartment rather than just a thread with a flag — COM needs the
/// message pump to service the window messages QuickBooks posts back.
///
/// The timeout stays where it was: a blocking COM call cannot be cancelled, so the bound is on
/// the *wait*, not the call. When it expires this thread is parked inside QuickBooks for as long
/// as that process lives, so the apartment is marked wedged and never used again. The release
/// ladder killing QuickBooks is what eventually frees it.
/// </summary>
internal sealed class StaComApartment : IDisposable
{
    /// <summary>
    /// COM wrappers belonging to wedged apartments, rooted for the life of the process.
    ///
    /// This is a deliberate leak, and the leak is the point. An orphaned RCW that merely goes
    /// out of scope stays finalizable, and the finalizer thread then releases it — the exact
    /// cross-apartment release against a terminated QuickBooks described above. A rooted
    /// reference is never finalized, so that release never happens. One wrapper per wedged
    /// session is a few hundred bytes; the alternative is losing the process.
    /// </summary>
    private static readonly ConcurrentBag<object> Stranded = [];

    private readonly Dispatcher _dispatcher;
    private readonly Thread _thread;
    private readonly string _name;

    private volatile bool _wedged;
    private bool _disposed;
    private Task? _stuck;

    /// <summary>
    /// True once a call blew its timeout. Every later call is refused rather than queued: the
    /// thread is still inside the call that hung, so anything queued behind it would wait on
    /// QuickBooks too and report a timeout of its own after another full wait.
    /// </summary>
    public bool Wedged => _wedged;

    public StaComApartment(string name)
    {
        _name = name;

        var ready = new ManualResetEventSlim(false);
        Dispatcher? dispatcher = null;

        _thread = new Thread(() =>
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        })
        {
            // Background: a wedged apartment is parked inside QuickBooks with no way to end it,
            // and that must never be able to hold up sync-hub's own shutdown.
            IsBackground = true,
            Name         = name,
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait();

        _dispatcher = dispatcher!;
    }

    /// <summary>
    /// Runs <paramref name="work"/> on the apartment thread and waits up to
    /// <paramref name="timeout"/> for it. A delegate that throws still counts as
    /// <see cref="StaCallStatus.Completed"/> — the exception comes back in
    /// <paramref name="error"/>, because a QuickBooks error is an answer and a hang is not.
    /// </summary>
    public StaCallStatus Run<T>(Func<T> work, TimeSpan timeout, out T? result, out Exception? error)
    {
        result = default;
        error  = null;

        if (_wedged) return StaCallStatus.Wedged;

        // A delegate already running inside the apartment must not queue behind itself: the
        // dispatcher is single-threaded, so that is a self-deadlock resolved only by the timeout.
        if (Thread.CurrentThread == _thread)
        {
            try { result = work(); }
            catch (Exception ex) { error = ex; }
            return StaCallStatus.Completed;
        }

        DispatcherOperation<T> op;
        try
        {
            op = _dispatcher.InvokeAsync(work, DispatcherPriority.Send);
        }
        catch (Exception ex)
        {
            // The dispatcher is shutting down or already gone — treat it as wedged rather than
            // as a QuickBooks error, since nothing was sent to QuickBooks at all.
            _wedged = true;
            error   = ex;
            return StaCallStatus.Wedged;
        }

        bool finished;
        try
        {
            finished = op.Task.Wait(timeout);
        }
        catch (Exception ex)
        {
            // Wait only throws when the delegate faulted, which is an answer, not a hang.
            error = ex is AggregateException agg ? agg.GetBaseException() : ex;
            return StaCallStatus.Completed;
        }

        if (!finished)
        {
            _wedged = true;
            _stuck  = op.Task;
            Log.Error("[QB] STA apartment '{Name}' did not answer within {Seconds}s — the thread is "
                    + "parked inside QuickBooks and is abandoned; QuickBooks must be released before "
                    + "another session can open", _name, timeout.TotalSeconds);
            return StaCallStatus.TimedOut;
        }

        result = op.Task.Result;
        return StaCallStatus.Completed;
    }

    /// <inheritdoc cref="Run{T}"/>
    public StaCallStatus Run(Action work, TimeSpan timeout, out Exception? error) =>
        Run<object?>(() => { work(); return null; }, timeout, out _, out error);

    /// <summary>
    /// Roots a COM wrapper that can no longer be released safely, so the GC finalizer thread
    /// never releases it from the wrong apartment against a QuickBooks that is already gone.
    /// See <see cref="Stranded"/>.
    /// </summary>
    public static void Strand(object comObject)
    {
        Stranded.Add(comObject);
        Log.Warning("[QB] a request-processor wrapper was stranded (never released) — "
                  + "{Count} stranded so far this run", Stranded.Count);
    }

    /// <summary>How many wrappers this process has stranded. Surfaced for diagnostics only.</summary>
    public static int StrandedCount => Stranded.Count;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (!_wedged)
        {
            _dispatcher.InvokeShutdown();
            return;
        }

        // Wedged: the thread is inside a COM call that only QuickBooks dying will end, so there is
        // nothing to shut down yet. Arrange for the apartment to retire itself if that ever
        // happens — the release ladder terminating QuickBooks is what unblocks it — so a hub that
        // runs for months does not accumulate one parked thread per wedged cycle.
        _stuck?.ContinueWith(
            _ => { try { _dispatcher.InvokeShutdown(); } catch { /* already gone */ } },
            TaskScheduler.Default);
    }
}
