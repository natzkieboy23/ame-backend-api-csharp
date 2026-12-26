using Serilog;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace AmeSync.Qb;

// Late-binding QB COM through IDispatch (see Com()) — no compile-time interop assembly needed.
// Requires QuickBooks Desktop installed and QBXMLRP2 registered.
public class QbSessionService : IDisposable
{
    /// <summary>
    /// The one apartment this session's request processor lives in. QBXMLRP2 is an
    /// apartment-threaded in-process server, so the wrapper may only be created, called and
    /// released on the thread that made it — see <see cref="StaComApartment"/> for what the
    /// old free-for-all across pool threads and the finalizer thread was actually doing.
    /// </summary>
    private readonly StaComApartment _sta = new("qb-com-sta");

    private object? _rp;
    private string? _ticket;
    private bool _connected;
    private string _lastError = "";
    private string? _companyFile;   // remembered so EnsureAlive() can re-open after a drop

    /// <summary>
    /// Bound on opening the session. Far more generous than a request because a cold
    /// QuickBooks start is minutes of work before it answers anything; this exists only so a
    /// permanently wedged open cannot park the apartment with nothing to report. It was
    /// unbounded before.
    /// </summary>
    private static readonly TimeSpan OpenTimeout = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Bound on teardown. By then QuickBooks has already answered at least one request, so
    /// this is short on purpose — a dying instance must not park the cycle on the way out.
    /// </summary>
    private static readonly TimeSpan TeardownTimeout = TimeSpan.FromMinutes(2);

    public string LastError => _lastError;

    /// <summary>
    /// Ceiling for a single <see cref="SendRequest"/>. Set from config right after
    /// construction; the default stands in until then.
    /// </summary>
    public TimeSpan RequestTimeout { get; set; } = QbRequestTimeout.FromConfig(0);

    /// <summary>
    /// True once a request has blown the timeout. The session is poisoned from that
    /// point: the abandoned COM call still owns the request processor, so every later
    /// call on it would block too and leak another thread. Callers should end the
    /// cycle and let the release ladder deal with the QuickBooks process.
    /// </summary>
    public bool RequestTimedOut { get; private set; }

    // Lightweight liveness probe — HostQuery hits the SDK host, not the company data file,
    // so it succeeds whenever the session connection is alive (even if a data query is
    // erroring) and returns null only when the session itself has been dropped.
    private const string ProbeXml =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?><?qbxml version=\"10.0\"?>" +
        "<QBXML><QBXMLMsgsRq onError=\"continueOnError\"><HostQueryRq/></QBXMLMsgsRq></QBXML>";

    /// <summary>
    /// Opens the session. Creating the request processor and opening the connection both run
    /// inside <see cref="_sta"/>, because the apartment that creates an apartment-threaded COM
    /// object is the only one allowed to use it afterwards.
    /// </summary>
    public bool BeginSession(string companyFile, out string error)
    {
        error = "";

        // A connect that hangs without QuickBooks asking for permission leaves nothing else behind:
        // log who is asking and which QuickBooks processes exist, then again every 30 s while waiting
        // (a hidden second QuickBooks or a hidden prompt shows up here by its window title).
        Log.Information("[QB] Opening session for {File}. {Self}. QuickBooks now: {State}",
            companyFile, QbDiagnostics.DescribeSelf(), QbDiagnostics.Describe());
        var waited = System.Diagnostics.Stopwatch.StartNew();
        using var heartbeat = new Timer(_ =>
            Log.Warning("[QB] Still waiting for QuickBooks to open {File} ({Seconds:0} s). QuickBooks now: {State}",
                companyFile, waited.Elapsed.TotalSeconds, QbDiagnostics.Describe()),
            null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));

        var status = _sta.Run(() =>
        {
            var type = Type.GetTypeFromProgID("QBXMLRP2.RequestProcessor");
            if (type is null)
                throw new InvalidOperationException("QBXMLRP2 not registered — QuickBooks not installed?");

            _rp = Activator.CreateInstance(type);
            Com("OpenConnection2", "", QbConnectionCheck.AppName, 1 /*localQBD*/);
            Log.Information("[QB] Connection open after {Ms} ms, asking QuickBooks for the company file", waited.ElapsedMilliseconds);
            _ticket      = OpenCompanyFile(companyFile);
            _connected   = true;
            _companyFile = companyFile;
            return true;
        }, OpenTimeout, out _, out var ex);

        if (status == StaCallStatus.Completed && ex is null)
        {
            Log.Information("[QB] Session opened: {File}", companyFile);
            return true;
        }

        // A hung open is not a QuickBooks error, it is a lost apartment: the thread is inside
        // the call and no teardown can reach the wrapper any more. Poison the session the same
        // way a hung request does, so the caller ends the cycle and the release ladder runs.
        if (status != StaCallStatus.Completed)
        {
            RequestTimedOut = true;
            _connected      = false;
            error = status == StaCallStatus.TimedOut
                ? $"QuickBooks did not open the company file within {OpenTimeout.TotalMinutes:0} minutes"
                : "the QuickBooks COM apartment was abandoned by an earlier call";
            _lastError = error;
            Log.Error("[QB] BeginSession abandoned for {File}: {Err}", companyFile, error);
            return false;
        }

        error = ex!.Message;
        Log.Error("[QB] BeginSession failed for {File}: {Err}", companyFile, ex.Message);

        // Release the wrapper this failed attempt just created. EndSession() skips it
        // (_connected is still false), so without this a retry — QbSessionOpener retries
        // once QuickBooks releases another company's file — would overwrite _rp and leak
        // the old RCW, which is exactly what keeps QuickBooks resident and blocks the
        // very switch we are waiting for.
        _connected = false;
        _ticket    = null;
        ReleaseProcessor();
        return false;
    }

    /// <summary>
    /// Calls <paramref name="method"/> on the request processor. MUST run inside <see cref="_sta"/>.
    ///
    /// Through the runtime's own IDispatch marshalling, not C# <c>dynamic</c>. The <c>dynamic</c> COM binder
    /// crashed the whole process (access violation in coreclr.dll, nothing logged) inside BeginSession while
    /// QuickBooks showed its "allow this application?" dialog for 16-32 s: the apartment pumps messages during
    /// that wait, the rest of the app keeps running, and the binder's call did not survive it (DESKTOP-TJ9E3AH,
    /// 2026-10-28). QuickBooks' error comes back as the COM exception itself, so callers still match its message.
    /// </summary>
    private object? Com(string method, params object?[] args)
    {
        try
        {
            return _rp!.GetType().InvokeMember(method, BindingFlags.InvokeMethod, null, _rp, args);
        }
        catch (TargetInvocationException wrapped) when (wrapped.InnerException is not null)
        {
            ExceptionDispatchInfo.Throw(wrapped.InnerException);
            throw; // unreachable
        }
    }

    /// <summary>Put in front of QuickBooks' own path when it has a different company file open.</summary>
    public const string OpenFileMarker = "QuickBooks has this file open: ";

    /// <summary>
    /// BeginSession for <paramref name="companyFile"/>. MUST run inside <see cref="_sta"/>.
    ///
    /// QuickBooks compares paths as text, so a file it opened as \\SERVER\QB\Company.QBW is "a different
    /// company file" when asked for as Z:\Company.QBW (seen 2026-10-07: Connect never reached the
    /// permission prompt). On that refusal, open whatever file QuickBooks has open and keep it only when
    /// it is the same file by another path; otherwise close it and report the path QuickBooks has.
    /// </summary>
    private string OpenCompanyFile(string companyFile)
    {
        try
        {
            return (string)Com("BeginSession", companyFile, 2 /*qbFileOpenDoNotCare*/)!;
        }
        catch (Exception refused) when (QbErrorMapper.IsAnotherCompanyOpen(refused.Message))
        {
            string ticket;
            try
            {
                ticket = (string)Com("BeginSession", "", 2 /*the file QuickBooks has open*/)!;
            }
            catch (Exception ex)
            {
                Log.Warning("[QB] Could not open the file QuickBooks has open: {Err}", ex.Message);
                ExceptionDispatchInfo.Throw(refused);
                throw; // unreachable: keeps the compiler sure ticket is assigned
            }

            var open = "";
            try { open = (string)Com("GetCurrentCompanyFileName", ticket)!; }
            catch (Exception ex) { Log.Warning("[QB] GetCurrentCompanyFileName failed: {Err}", ex.Message); }

            if (QbFilePath.SameFile(open, companyFile))
            {
                Log.Information("[QB] QuickBooks has {Open} open: the same file as {File} by another path, using it", open, companyFile);
                return ticket;
            }

            try { Com("EndSession", ticket); }
            catch (Exception ex) { Log.Warning("[QB] EndSession error: {Err}", ex.Message); }
            Log.Warning("[QB] QuickBooks has {Open} open, not {File}", open, companyFile);
            throw new InvalidOperationException(
                $"{refused.Message} {OpenFileMarker}{(string.IsNullOrEmpty(open) ? "(unknown)" : open)}");
        }
    }

    /// <summary>
    /// Send one qbXML request, bounded by <see cref="RequestTimeout"/>.
    ///
    /// ProcessRequest is a blocking COM call that cannot be cancelled, so the bound is
    /// enforced by giving up on the *wait*, not on the call. The call itself goes to
    /// <see cref="_sta"/> — the apartment that created the request processor and the only
    /// one entitled to use it — and that thread stays parked on the wedged QuickBooks until
    /// that process dies. Which is what makes the timeout one-way: the session is marked
    /// poisoned so no further request piles another stranded call onto the same instance.
    /// Killing QuickBooks (the release ladder in SyncOrchestrator) is what finally
    /// frees the thread.
    ///
    /// The request used to run on a thread-pool thread instead, which put it in a different
    /// apartment from the wrapper and left the abandoned call in a host STA nobody owned.
    /// </summary>
    public string? SendRequest(string xmlRequest)
    {
        _lastError = "";
        if (RequestTimedOut)
        {
            _lastError = "QB session abandoned after an earlier request timed out";
            return null;
        }
        if (!_connected || _rp is null)
        {
            _lastError = "QB session not connected";
            return null;
        }
        // Traced before the call, not after: a request QuickBooks refuses to parse produces an
        // error naming nothing, and one that hangs produces no response at all. Either way the
        // request itself is the only evidence, so it has to be on disk before it is sent.
        QbXmlTrace.Request(xmlRequest);

        var status = _sta.Run(() =>
        {
            object? response = Com("ProcessRequest", _ticket, xmlRequest);
            return response as string;
        }, RequestTimeout, out var result, out var ex);

        if (status != StaCallStatus.Completed)
        {
            RequestTimedOut = true;
            _connected = false;   // nothing may be sent on this session again
            _lastError = status == StaCallStatus.TimedOut
                ? $"QuickBooks did not answer within {RequestTimeout.TotalSeconds:0}s"
                : "QB session abandoned after an earlier request timed out";
            Log.Error("[QB] ProcessRequest abandoned after {Seconds}s — abandoning this session; "
                    + "QuickBooks must be released before the next cycle", RequestTimeout.TotalSeconds);
            QbXmlTrace.Failure(_lastError);
            return null;
        }

        if (ex is not null)
        {
            _lastError = ex.Message;
            Log.Error("[QB] ProcessRequest failed: {Err}", ex.Message);
            QbXmlTrace.Failure(ex.Message);
            return null;
        }

        QbXmlTrace.Response(result);
        return result;
    }

    /// <summary>Retry once after a short pause — QB sometimes drops requests late in a session.</summary>
    public string? SendRequestWithRetry(string xmlRequest, int retries = 1)
    {
        for (var attempt = 0; attempt <= retries; attempt++)
        {
            var response = SendRequest(xmlRequest);
            if (!string.IsNullOrWhiteSpace(response))
                return response;

            if (attempt < retries)
            {
                Log.Warning("[QB] ProcessRequest empty/null — retry {N}/{Max}", attempt + 1, retries);
                Thread.Sleep(400);
            }
        }
        return null;
    }

    /// <summary>
    /// Ensure the session is usable before a sensitive read phase. Probes with HostQuery;
    /// if the session was dropped (a prior data-file error can kill it), tears it down and
    /// re-opens the same company file so the following reads are not starved. Returns true
    /// when the session is alive (already or after a successful reconnect).
    /// </summary>
    public bool EnsureAlive()
    {
        // A timed-out session is not a dropped one. Re-opening would hand a second
        // connection to the very QuickBooks that is already refusing to answer, and
        // the probe alone would park another thread on it.
        if (RequestTimedOut)
        {
            Log.Warning("[QB] session abandoned after a request timeout — not re-establishing this cycle");
            return false;
        }

        if (_connected && _rp is not null && !string.IsNullOrWhiteSpace(SendRequest(ProbeXml)))
            return true;

        Log.Warning("[QB] session not responding — re-establishing");
        return Reconnect();
    }

    private bool Reconnect()
    {
        // Capture before EndSession(): the hardened teardown clears _companyFile, so reading
        // it after would always trip the guard below and make EnsureAlive() unable to ever
        // heal a dropped session.
        var file = _companyFile;
        EndSession();
        if (string.IsNullOrEmpty(file)) return false;
        var ok = BeginSession(file, out var err);
        if (ok) Log.Information("[QB] session re-established");
        else    Log.Warning("[QB] session re-establish failed: {Err}", err);
        return ok;
    }

    public void EndSession()
    {
        // A poisoned session's request processor is still owned by the abandoned call.
        // EndSession/CloseConnection/ReleaseComObject against it would queue behind that call
        // inside the apartment and never run. Strand the wrapper and let the release ladder
        // terminate QuickBooks; the process dying is what frees both the file and the thread.
        //
        // Stranding, not merely dropping the reference. A dropped RCW is still finalizable, and
        // the GC finalizer thread then releases it — from an apartment that does not own it,
        // against a QuickBooks the ladder has already terminated. That release faults inside
        // QBXMLRP2.dll, and an access violation is not a .NET exception: nothing catches it,
        // nothing is logged, and sync-hub vanishes with Kestrel and every branch's sync.
        if (RequestTimedOut || _sta.Wedged)
        {
            if (_rp is not null) StaComApartment.Strand(_rp);
            _rp = null;
            _ticket = null;
            _connected = false;
            _companyFile = null;
            Log.Warning("[QB] session left unclosed after a request timeout — the wrapper is "
                      + "stranded and QuickBooks must be released by the process gate");
            return;
        }

        if (!_connected || _rp is null) return;

        var status = _sta.Run(() =>
        {
            try
            {
                Com("EndSession", _ticket);
                Com("CloseConnection");
                Log.Information("[QB] Session closed");
            }
            catch (Exception ex)
            {
                Log.Warning("[QB] EndSession error: {Err}", ex.Message);
            }
            finally
            {
                ReleaseWrapperCore();
            }
        }, TeardownTimeout, out _);

        _connected   = false;
        _ticket      = null;
        _companyFile = null;   // no stale file for a post-teardown Reconnect()

        if (status != StaCallStatus.Completed)
        {
            // Teardown itself hung: same rule as a hung request — never touch that wrapper again.
            if (_rp is not null) StaComApartment.Strand(_rp);
            _rp = null;
            RequestTimedOut = true;
            Log.Error("[QB] session teardown did not finish within {Seconds}s — the wrapper is "
                    + "stranded and QuickBooks must be released by the process gate",
                TeardownTimeout.TotalSeconds);
            return;
        }

        FlushComFinalizers();
    }

    /// <summary>
    /// Drops the request-processor COM wrapper so QuickBooks can shut itself down.
    /// FinalReleaseComObject, not ReleaseComObject: late-bound COM calls create extra
    /// RCW references, and a single decrement can leave the runtime callable wrapper alive —
    /// which keeps QuickBooks running with the company file loaded and starves the next
    /// company's session. The collect + finalizer wait forces those wrappers out.
    /// </summary>
    private void ReleaseProcessor()
    {
        if (_rp is not null)
        {
            var status = _sta.Run(ReleaseWrapperCore, TeardownTimeout, out _);
            if (status != StaCallStatus.Completed)
            {
                if (_rp is not null) StaComApartment.Strand(_rp);
                _rp = null;
                RequestTimedOut = true;
                Log.Error("[QB] releasing the request processor did not finish within {Seconds}s — "
                        + "the wrapper is stranded", TeardownTimeout.TotalSeconds);
                return;
            }
        }

        FlushComFinalizers();
    }

    /// <summary>
    /// The release itself. MUST run inside <see cref="_sta"/> — an apartment-threaded COM object
    /// may only be released by the apartment that created it, and releasing it from anywhere
    /// else is the crash this whole class exists to prevent.
    /// </summary>
    private void ReleaseWrapperCore()
    {
        if (_rp is null) return;

        object rp = _rp;    // release the wrapper itself, not a dynamically-dispatched call
        _rp = null;

        var references = 0;
        try
        {
            // Same end state as FinalReleaseComObject — the wrapper is dead when this
            // returns — but stepping down one reference at a time reports how many the
            // late-bound COM calls actually accumulated. A count above 1 means we,
            // not QuickBooks, are what keeps the company file loaded after EndSession,
            // and the fix belongs here rather than in the process gate.
            while (references < 1000 && Marshal.ReleaseComObject(rp) > 0) references++;
            references++;   // the call that brought the count to zero
        }
        catch (Exception ex)
        {
            Log.Warning("[QB] releasing the request processor failed: {Err}", ex.Message);
        }

        Log.Information("[QB] request processor released, references={Refs}", references);
    }

    /// <summary>
    /// Forces out the extra wrappers the late-bound COM calls accumulate, so QuickBooks
    /// can shut itself down and let go of the company file.
    ///
    /// Deliberately NOT run inside the apartment: a finalizer releasing a wrapper owned by that
    /// STA has to be serviced by it, and an STA blocked inside WaitForPendingFinalizers can
    /// service nothing — that is a deadlock, not a cleanup. Called from here the apartment stays
    /// idle and pumping, which is exactly what lets those finalizers complete.
    /// </summary>
    private static void FlushComFinalizers()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        Log.Information("[QB] QuickBooks immediately after teardown: {State}", QbDiagnostics.Describe());
    }

    public void Dispose()
    {
        EndSession();
        _sta.Dispose();
    }
}
