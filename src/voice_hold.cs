// Hold the right mouse button over Claude for 0.5 seconds to dictate.
// Release over the mic to keep the draft, or elsewhere to send it.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;

static class Native
{
    public const int VK_RCONTROL = 0xA3;
    public const int WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104;
    public const uint LLKHF_EXTENDED = 0x01, LLKHF_INJECTED = 0x10;
    public const uint KEYEVENTF_EXTENDEDKEY = 1, KEYEVENTF_KEYUP = 2;
    public const uint MOUSEEVENTF_LEFTDOWN = 2, MOUSEEVENTF_LEFTUP = 4, MOUSEEVENTF_RIGHTDOWN = 8, MOUSEEVENTF_RIGHTUP = 0x10, MOUSEEVENTF_MIDDLEDOWN = 0x20;
    public const int WM_LBUTTONDOWN = 0x201, WM_RBUTTONDOWN = 0x204, WM_RBUTTONUP = 0x205, WM_MBUTTONDOWN = 0x207;
    public const uint LLMHF_INJECTED = 0x01;

    [StructLayout(LayoutKind.Sequential)] public struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Explicit)] public struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public InputUnion u; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] public struct MSG { public IntPtr hwnd; public uint msg; public IntPtr w, l; public uint time; public POINT pt; }

    public delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr mod, uint tid);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr h, int n, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern int GetMessage(out MSG m, IntPtr h, uint a, uint b);
    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern bool ClipCursor(ref RECT r);
    [DllImport("user32.dll", EntryPoint = "ClipCursor")] public static extern bool UnclipCursor(IntPtr zero);
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
    [DllImport("kernel32.dll")] public static extern IntPtr GetModuleHandle(string n);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr DispatchMessage(ref MSG m);
    [DllImport("user32.dll")] public static extern bool PostThreadMessage(uint tid, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] public static extern bool TerminateProcess(IntPtr h, uint code);
    [StructLayout(LayoutKind.Sequential)] public struct RAWINPUTDEVICE { public ushort usUsagePage, usUsage; public uint dwFlags; public IntPtr hwndTarget; }
    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] d, uint n, uint size);
    [DllImport("user32.dll")] public static extern uint GetRawInputData(IntPtr h, uint cmd, IntPtr data, ref uint size, uint header);
    [DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool QueryFullProcessImageName(IntPtr h, uint flags, System.Text.StringBuilder sb, ref uint size);
}

static class Log
{
    // Keep logs beside the executable.
    public static string Dir = AppDomain.CurrentDomain.BaseDirectory;
    public static string Name = "log.txt";
    static readonly object L = new object();
    public static void W(string s)
    {
        try { lock (L) Append(Name, s); } catch { }
    }
    // Keep file I/O off the hook thread.
    public static void Later(string s) { ThreadPool.QueueUserWorkItem(_ => W(s)); }
    // Allow both instances to append during takeover.
    static void Append(string file, string s)
    {
        var b = new System.Text.UTF8Encoding(false).GetBytes(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + s + Environment.NewLine);
        using (var fs = new FileStream(Path.Combine(Dir, file), FileMode.Append, System.Security.AccessControl.FileSystemRights.AppendData, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.None))
            fs.Write(b, 0, b.Length);
    }
    // Use a separate file if the main thread holds the log lock too long.
    public static void TryW(string s)
    {
        bool got = false;
        try
        {
            Monitor.TryEnter(L, 1000, ref got);
            Append(got ? Name : "watchdog.txt", s);
        }
        catch { }
        finally { if (got) Monitor.Exit(L); }
    }
}

// Track where the main thread was last active.
static class Crumb
{
    // Format the details only when the watchdog reads them.
    static string now = "start"; static long at; static int a = -1, b = -1;
    public static void Set(string s) { Set(s, -1, -1); }
    public static void Set(string s, int x, int y) { Volatile.Write(ref at, Watchdog.Clock.ElapsedMilliseconds); Volatile.Write(ref a, x); Volatile.Write(ref b, y); Volatile.Write(ref now, s); }
    public static string Now { get { int x = Volatile.Read(ref a), y = Volatile.Read(ref b); return Volatile.Read(ref now) + (x >= 0 ? " 0x" + x.ToString("X") : "") + (y >= 0 ? " state=" + (HoldLogic.S)y : "") + " (for " + (Watchdog.Clock.ElapsedMilliseconds - Volatile.Read(ref at)) + "ms)"; } }
}

// Pass in elapsed times so tests can simulate a stall or resume.
static class WatchRule
{
    public const int PingMs = 2000, StuckMs = 10000, GapMs = 6000;
    public enum D { Ok, Resumed, Stuck }
    public static D Decide(long now, long lastPong, long loopGap)
    {
        if (loopGap > GapMs) return D.Resumed;   // Reset the timer after sleep.
        if (now - lastPong > StuckMs) return D.Stuck;
        return D.Ok;
    }

    // Limit restarts so stuck processes cannot pile up.
    public const int MaxTakeovers = 3; public const long ChainWindowMs = 600000;
    public static void NextChain(int count, long first, long nowUnix, out int nextCount, out long nextFirst)
    {
        if (count <= 0 || nowUnix - first > ChainWindowMs) { nextCount = 1; nextFirst = nowUnix; }
        else { nextCount = count + 1; nextFirst = first; }
    }
}

// Ping the message loop every two seconds and replace a stalled instance.
static class Watchdog
{
    public static readonly Stopwatch Clock = Stopwatch.StartNew();
    public const uint WM_PING = 0x8055;   // WM_APP + 0x55
    public static string SpawnArgs = "--takeover";   // Use a dry run in the watchdog test.
    public static Thread MainThread;
    public static Func<IntPtr> HookHandle = () => IntPtr.Zero;
    public static int ChainCount; public static long ChainFirst;   // Inherit the restart count and window start from the previous instance.
    static long lastPong; static uint mainTid; static string exe; static int me;

    public static void Pong() { Interlocked.Exchange(ref lastPong, Clock.ElapsedMilliseconds); }

    public static void Start()
    {
        mainTid = Native.GetCurrentThreadId(); MainThread = Thread.CurrentThread; Pong();
        var cur = Process.GetCurrentProcess(); exe = cur.MainModule.FileName; me = cur.Id;   // Cache these before a possible stall.
        new Thread(Loop) { IsBackground = true, Name = "watchdog" }.Start();
    }

    static void Loop()
    {
        long prev = Clock.ElapsedMilliseconds;
        while (true)
        {
            Native.PostThreadMessage(mainTid, WM_PING, IntPtr.Zero, IntPtr.Zero);
            Thread.Sleep(WatchRule.PingMs);
            long now = Clock.ElapsedMilliseconds, gap = now - prev; prev = now;
            var d = WatchRule.Decide(now, Interlocked.Read(ref lastPong), gap);
            if (d == WatchRule.D.Resumed) { Pong(); continue; }
            if (d == WatchRule.D.Stuck)
            {
                if (TakeOver(now - Interlocked.Read(ref lastPong))) return;
                Thread.Sleep(30000); prev = Clock.ElapsedMilliseconds;   // Retry if the thread is still stuck.
            }
        }
    }

    // Return false only if the watchdog should retry.
    static bool TakeOver(long silentMs)
    {
        long nowUnix = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        int nextCount; long nextFirst;
        WatchRule.NextChain(ChainCount, ChainFirst, nowUnix, out nextCount, out nextFirst);
        if (nextCount > WatchRule.MaxTakeovers)
        {
            // Remove the stalled hook even if we have reached the restart limit.
            Log.TryW("main thread stuck " + silentMs + "ms; doing=" + Crumb.Now + "; gave up (" + ChainCount + " takeovers in 10 min)");
            try { var h = HookHandle(); if (h != IntPtr.Zero) Native.UnhookWindowsHookEx(h); } catch { }
            return true;   // Stop the watchdog and leave the process running.
        }
        // Start the replacement first in case logging or unhooking stalls.
        bool started = false; string err = "";
        for (int i = 0; i < 3 && !started; i++)
        {
            try { Process.Start(new ProcessStartInfo(exe, SpawnArgs + " " + me + " " + nextCount + " " + nextFirst) { UseShellExecute = false }); started = true; }
            catch (Exception e) { err = e.Message; Thread.Sleep(500); }
        }
        Log.TryW("main thread stuck " + silentMs + "ms; doing=" + Crumb.Now + (started ? "; started a new instance (takeover " + nextCount + ")" : "; takeover start failed " + err));
        if (!started) return false;
        try { var h = HookHandle(); if (h != IntPtr.Zero) Native.UnhookWindowsHookEx(h); } catch { }
        Log.TryW("stuck stack: " + MainStack());
        Native.TerminateProcess(Native.GetCurrentProcess(), 3);
        return true;
    }

#pragma warning disable 618
    // Give stack capture less time than the new instance waits for us to exit.
    public const int StackWaitMs = 1500, TakeoverWaitMs = 6000;
    static string MainStack()
    {
        string r = "unavailable"; var t = MainThread;
        var h = new Thread(() =>
        {
            try { t.Suspend(); try { r = new StackTrace(t, false).ToString().Replace(Environment.NewLine, " | "); } finally { t.Resume(); } }
            catch (Exception e) { r = "unavailable (" + e.GetType().Name + ")"; }
        }) { IsBackground = true };
        h.Start();
        if (!h.Join(StackWaitMs)) r = "unavailable (timeout)";
        return r;
    }
#pragma warning restore 618
}

// Tests substitute fake actions for Windows calls.
interface IActions
{
    bool IsClaudeAt(int x, int y);
    void Prepare(int x, int y);
    bool StartPress(Func<bool> held);   // Check held again after the lookup.
    void EndPress(int x, int y);   // Use the coordinates from the release event.
    void SendMouse(uint first, uint second, bool now);   // Send both events together, either now or on the input worker.
    void Schedule(int ms, Action a);   // Run press and release actions on the same worker.
}

class HoldLogic
{
    public enum S { Idle, Ignored, Pending, Pressing, Pass }
    public S State = S.Idle;
    public int HoldMs = 500, ReleaseDelayMs = 250, LostUpMs = 500;
    readonly IActions act;
    readonly object lk = new object();
    int pressId = 0;
    bool lateUp;   // Swallow a late release already handled via Raw Input.

    public HoldLogic(IActions a) { act = a; }

    // Return true to suppress this event.
    public bool OnMouse(int msg, bool injected) { return OnMouse(msg, injected, 0, 0); }
    public bool OnMouse(int msg, bool injected, int x, int y)
    {
        if (injected) return false;
        lock (lk)
        {
            if (msg == Native.WM_RBUTTONDOWN) return OnRight(true, x, y);
            if (msg == Native.WM_RBUTTONUP) return OnRight(false, x, y);
            if (State == S.Pending && (msg == Native.WM_LBUTTONDOWN || msg == Native.WM_MBUTTONDOWN))
            {
                // Replay both presses before the physical release can reach the app.
                State = S.Pass; pressId++;
                Crumb.Set("SendMouse right+other");
                act.SendMouse(Native.MOUSEEVENTF_RIGHTDOWN, msg == Native.WM_LBUTTONDOWN ? Native.MOUSEEVENTF_LEFTDOWN : Native.MOUSEEVENTF_MIDDLEDOWN, true);
                return true;
            }
            return false;
        }
    }

    bool OnRight(bool down, int x, int y)
    {
        if (down) lateUp = false;
        switch (State)
        {
            case S.Pass:
            case S.Ignored:
                if (!down) { State = S.Idle; return false; }
                // Treat a new press as a fresh gesture if we missed the last release.
                State = S.Idle;
                goto case S.Idle;
            case S.Idle:
                if (!down)
                {
                    if (lateUp) { lateUp = false; return true; }
                    return false;
                }
                Crumb.Set("IsClaudeAt");
                if (!act.IsClaudeAt(x, y)) { State = S.Ignored; return false; }
                State = S.Pending; int pid = ++pressId;
                Crumb.Set("Prepare");
                act.Prepare(x, y);
                act.Schedule(HoldMs, () => OnTimeout(pid));
                return true;
            case S.Pending:
                if (down) return true;
                // Replay a short click off the hook thread.
                State = S.Idle; pressId++;
                Crumb.Set("SendMouse right click");
                act.SendMouse(Native.MOUSEEVENTF_RIGHTDOWN, Native.MOUSEEVENTF_RIGHTUP, false);
                return true;
            case S.Pressing:
                if (down) return true;
                State = S.Idle; pressId++;
                act.Schedule(ReleaseDelayMs, () => act.EndPress(x, y));
                return true;
        }
        return false;
    }

    void OnTimeout(int pid)
    {
        lock (lk)
        {
            if (State != S.Pending || pid != pressId) return;
            State = S.Pressing;
        }
        // Skip the click if the user released during lookup.
        if (!act.StartPress(() => Held(pid))) Log.W("mic button not found");
    }

    public bool Held(int pid) { lock (lk) return State == S.Pressing && pid == pressId; }

    // Give the hook time to handle a release seen by Raw Input.
    public void RawRightUp(int x, int y)
    {
        lock (lk)
        {
            if (State != S.Pending && State != S.Pressing) return;
            int pid = pressId;
            act.Schedule(LostUpMs, () => LostUp(pid, x, y));
        }
    }

    void LostUp(int pid, int x, int y)
    {
        bool pressing;
        lock (lk)   // The hook uses this lock, so log outside it.
        {
            if (pid != pressId || (State != S.Pending && State != S.Pressing)) return;   // The gesture already ended.
            pressing = State == S.Pressing;
            State = S.Idle; pressId++; lateUp = true;
        }
        Log.W("hook missed right button up (" + (pressing ? "pressing" : "pending") + ") at " + x + "," + y);
        if (pressing) act.EndPress(x, y);
    }
}

class RealActions : IActions
{
    static readonly Regex MicName = new Regex("長押しして録音|録音|音声入力|hold to record|dictat|voice", RegexOptions.IgnoreCase);
    // English labels are best-effort. Exclude settings and active dictation.
    static readonly Regex MicIdleName = new Regex(@"長押しして録音|^\s*音声入力\s*$|hold to record|^\s*(voice input|dictation|dictate)\s*$", RegexOptions.IgnoreCase);
    public static bool IsMicIdleName(string n) { return n != null && MicIdleName.IsMatch(n) && n.IndexOf("設定", StringComparison.Ordinal) < 0 && n.IndexOf("setting", StringComparison.OrdinalIgnoreCase) < 0; }
    AutomationElement cached, cachedEdit, pressEdit;
    IntPtr cachedWin;
    string beforeText;
    int sendGen = 0;   // A new press cancels the previous watcher.
    public bool AutoSend = true;
    public int AutoSendWaitMs = 20000;
    volatile bool pressing;   // Also read by the auto-send watcher.
    readonly ManualResetEvent ready = new ManualResetEvent(true);
    Native.POINT target; bool targetOk;
    int findSeq;   // Ignore results from earlier lookups.
    public string Last = "";
    // Separate workers keep short clicks responsive during UI Automation calls.
    readonly Worker uia = new Worker("uia"), input = new Worker("input");
    volatile int stopOnlyGen;   // Never send a gesture released over the mic.

    // Pick the window under the pointer at button-down.
    static IntPtr WindowAt(int x, int y)
    {
        var pt = new Native.POINT { X = x, Y = y };
        return Native.GetAncestor(Native.WindowFromPoint(pt), 2);
    }
    static bool IsClaude(IntPtr w)
    {
        // Query just this process to keep the hook fast.
        uint pid; Native.GetWindowThreadProcessId(w, out pid);
        IntPtr h = Native.OpenProcess(0x1000, false, pid);   // PROCESS_QUERY_LIMITED_INFORMATION
        if (h == IntPtr.Zero) return false;
        try { var sb = new System.Text.StringBuilder(520); uint n = 520; return Native.QueryFullProcessImageName(h, 0, sb, ref n) && Path.GetFileName(sb.ToString()).Equals("claude.exe", StringComparison.OrdinalIgnoreCase); }
        finally { Native.CloseHandle(h); }
    }
    public bool IsClaudeAt(int x, int y) { return IsClaude(WindowAt(x, y)); }

    public void Prepare(int x, int y)
    {
        int s = Interlocked.Increment(ref findSeq);
        ready.Reset(); targetOk = false;
        IntPtr win = WindowAt(x, y);
        ThreadPool.QueueUserWorkItem(_ => { try { Find(win, s); } catch (Exception e) { Last = "find error " + e.Message; } finally { if (s == Volatile.Read(ref findSeq)) ready.Set(); } });
    }

    // Prefer the mic nearest the focused control in the chosen window.
    public void Find(IntPtr win) { Find(win, -1); }
    bool Stale(int s) { return s >= 0 && s != Volatile.Read(ref findSeq); }
    void Find(IntPtr win, int s)
    {
        var sw = Stopwatch.StartNew();
        var focus = SafeRect(AutomationElement.FocusedElement);
        if (cached != null && cachedWin == win && !focus.HasValue)
        {
            var r0 = SafeRect(cached);
            if (r0.HasValue && MicName.IsMatch(SafeName(cached))) { if (Stale(s)) return; SetTarget(r0.Value); Last = "cached " + sw.ElapsedMilliseconds + "ms"; return; }
        }
        var root = AutomationElement.FromHandle(win);
        var btns = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
        AutomationElement best = null; double bestD = double.MaxValue; System.Windows.Rect bestR = System.Windows.Rect.Empty;
        var near = new List<string>();   // Log possible label changes if no idle mic matches.
        foreach (AutomationElement b in btns)
        {
            string n = SafeName(b);
            if (!IsMicIdleName(n)) { if (near.Count < 5 && MicName.IsMatch(n) && n.Length <= 30) near.Add(n); continue; }
            var r = SafeRect(b); if (!r.HasValue) continue;
            double d = 0;
            if (focus.HasValue) { double dx = (r.Value.X + r.Value.Width / 2) - (focus.Value.X + focus.Value.Width / 2), dy = (r.Value.Y + r.Value.Height / 2) - (focus.Value.Y + focus.Value.Height / 2); d = dx * dx + dy * dy; }
            if (d < bestD) { bestD = d; best = b; bestR = r.Value; }
        }
        if (Stale(s)) { Last = "superseded"; return; }
        if (best != null) { var ed = FindEdit(root, bestR); if (Stale(s)) { Last = "superseded"; return; } cached = best; cachedWin = win; cachedEdit = ed; SetTarget(bestR); }
        Last = (best != null ? "found " + SafeName(best) + " " + bestR : "not found" + (near.Count > 0 ? " (mic-like names: " + string.Join(" / ", near.ToArray()) + ")" : "")) + " buttons=" + btns.Count + " edit=" + (cachedEdit != null) + " " + sw.ElapsedMilliseconds + "ms";
    }

    // Find the edit control nearest the mic.
    static AutomationElement FindEdit(AutomationElement root, System.Windows.Rect mic)
    {
        AutomationElement best = null; double bestD = double.MaxValue;
        foreach (AutomationElement e in root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)))
        {
            var r = SafeRect(e); if (!r.HasValue) continue;
            double dy = (r.Value.Y + r.Value.Height / 2) - (mic.Y + mic.Height / 2);
            double dx = Math.Max(0, r.Value.Left - mic.Right) + Math.Max(0, mic.Left - r.Value.Right);
            double d = dx * dx + dy * dy;
            if (d < bestD) { bestD = d; best = e; }
        }
        return best;
    }

    static string ReadText(AutomationElement e)
    {
        if (e == null) return null;
        try { object p; if (e.TryGetCurrentPattern(ValuePattern.Pattern, out p)) { var v = ((ValuePattern)p).Current.Value; if (!string.IsNullOrEmpty(v)) return v; } } catch { }
        try { object p; if (e.TryGetCurrentPattern(TextPattern.Pattern, out p)) return ((TextPattern)p).DocumentRange.GetText(-1); } catch { }
        try { object p; if (e.TryGetCurrentPattern(ValuePattern.Pattern, out p)) return ((ValuePattern)p).Current.Value ?? ""; } catch { }
        return null;
    }

    // Read the button label at the click target as dictation progresses.
    string NameAtTarget()
    {
        try
        {
            var e = AutomationElement.FromPoint(new System.Windows.Point(target.X, target.Y));
            for (int i = 0; e != null && i < 4; i++)
            {
                if (e.Current.ControlType == ControlType.Button) return e.Current.Name ?? "";
                e = TreeWalker.ControlViewWalker.GetParent(e);
            }
        }
        catch { }
        return null;
    }

    // Wake on release, mic label changes or edits. Check once a second as a fallback.
    volatile AutoResetEvent curWake;
    // Require the original Claude window in front before sending Enter.
    internal static bool BringToFront(IntPtr win)
    {
        if (win == IntPtr.Zero) { Log.W("autosend: claude window unknown, not sent"); return false; }
        IntPtr fg = Native.GetAncestor(Native.GetForegroundWindow(), 2);
        if (fg == win) return true;
        string who = "?"; try { uint pid; Native.GetWindowThreadProcessId(fg, out pid); using (var p = Process.GetProcessById((int)pid)) who = p.ProcessName; } catch { }
        Native.SetForegroundWindow(win);
        bool ok = Native.GetAncestor(Native.GetForegroundWindow(), 2) == win;
        Log.W("autosend: front was " + who + (ok ? "; brought claude back" : "; could not bring claude back, not sent"));
        return ok;
    }

    void Watch(AutomationElement edit, AutomationElement mic, string before, string idle, int gen, IntPtr win)
    {
        if (edit == null) { Log.W("autosend: no edit"); return; }
        var wake = new AutoResetEvent(false);
        int evName = 0, evValue = 0, evText = 0, ticks = 0;
        AutomationPropertyChangedEventHandler onProp = (s, e) =>
        {
            if (e.Property == AutomationElement.NameProperty) Interlocked.Increment(ref evName); else Interlocked.Increment(ref evValue);
            wake.Set();
        };
        AutomationEventHandler onText = (s, e) => { Interlocked.Increment(ref evText); wake.Set(); };
        var subSw = Stopwatch.StartNew();
        try { if (mic != null) Automation.AddAutomationPropertyChangedEventHandler(mic, TreeScope.Element, onProp, AutomationElement.NameProperty); } catch (Exception e) { Log.W("sub mic: " + e.Message); }
        try { Automation.AddAutomationPropertyChangedEventHandler(edit, TreeScope.Subtree, onProp, ValuePattern.ValueProperty); } catch (Exception e) { Log.W("sub value: " + e.Message); }
        try { Automation.AddAutomationEventHandler(TextPattern.TextChangedEvent, edit, TreeScope.Subtree, onText); } catch (Exception e) { Log.W("sub text: " + e.Message); }
        if (gen == sendGen) curWake = wake;   // A newer watcher may have started.
        Log.W("watch: subscribed in " + subSw.ElapsedMilliseconds + "ms");
        try
        {
            var sw = Stopwatch.StartNew(); long releasedAt = -1; string prevName = idle;
            while (true)
            {
                bool byEvent = wake.WaitOne(1000);
                if (!byEvent) ticks++;
                if (gen != sendGen) { Log.W("autosend: stopped (" + (stopReason ?? "pressed again") + ")"); return; }
                string n = NameAtTarget();
                // Skip the extra UI tree walk when the mic returns to idle.
                if (n != null && n != prevName) { Log.W("mic name [" + prevName + "] -> [" + n + "] at " + sw.ElapsedMilliseconds + "ms" + (n != idle && mic != null ? "  around: " + Around(mic) : "")); prevName = n; }
                if (pressing) continue;
                if (releasedAt < 0) releasedAt = sw.ElapsedMilliseconds;
                // Check the release decision before sending any text.
                bool stopOnly = stopOnlyGen == gen;
                if (sw.ElapsedMilliseconds - releasedAt > AutoSendWaitMs)
                {
                    Log.W((stopOnly ? "autosend: stop only (released on mic); text did not come" : "autosend: gave up") + " (name=[" + n + "] events name/value/text=" + evName + "/" + evValue + "/" + evText + ")");
                    return;
                }
                if (n != idle) continue;   // Wait for the original idle label.
                string t = ReadText(edit);
                if (t == null || t.Trim() == "" || t.Trim() == (before ?? "").Trim()) continue;   // Wait for new text.
                if (stopOnly) { Log.W("autosend: stop only (released on mic), not sent; len=" + t.Trim().Length + " " + (sw.ElapsedMilliseconds - releasedAt) + "ms after release"); return; }
                if (!BringToFront(win)) return;
                try { edit.SetFocus(); } catch { }
                Thread.Sleep(30);
                Key(0x0D, false); Key(0x0D, true);
                Log.W("autosend: enter len=" + t.Trim().Length + " " + (byEvent ? "by event" : "by tick") + " " + (sw.ElapsedMilliseconds - releasedAt) + "ms after release (events name/value/text=" + evName + "/" + evValue + "/" + evText + " ticks=" + ticks + ")");
                return;
            }
        }
        finally
        {
            if (curWake == wake) curWake = null;
            try { if (mic != null) Automation.RemoveAutomationPropertyChangedEventHandler(mic, onProp); } catch { }
            try { Automation.RemoveAutomationPropertyChangedEventHandler(edit, onProp); } catch { }
            try { Automation.RemoveAutomationEventHandler(TextPattern.TextChangedEvent, edit, onText); } catch { }
        }
    }

    // Some buttons lack InvokePattern. Move, click and restore in one input batch.
    string PressMic(bool start, string idle) { ClickAt(target.X, target.Y); return "click"; }

    static void ClickAt(int x, int y)
    {
        Native.POINT p; Native.GetCursorPos(out p);
        int vx = Native.GetSystemMetrics(76), vy = Native.GetSystemMetrics(77), vw = Native.GetSystemMetrics(78), vh = Native.GetSystemMetrics(79);
        Func<int, int, uint, Native.INPUT> mv = (px, py, extra) =>
        {
            var i = new Native.INPUT(); i.type = 0;
            i.u.mi.dx = (int)Math.Round((px - vx) * 65535.0 / (vw - 1));
            i.u.mi.dy = (int)Math.Round((py - vy) * 65535.0 / (vh - 1));
            i.u.mi.dwFlags = 0x0001 | 0x8000 | 0x4000 | extra;   // MOVE | ABSOLUTE | VIRTUALDESK
            return i;
        };
        var a = new[] { mv(x, y, 0), mv(x, y, Native.MOUSEEVENTF_LEFTDOWN), mv(x, y, Native.MOUSEEVENTF_LEFTUP), mv(p.X, p.Y, 0) };
        Native.SendInput((uint)a.Length, a, Marshal.SizeOf(typeof(Native.INPUT)));
    }

    // Log nearby control names to help diagnose changes in the UI.
    static string Around(AutomationElement mic)
    {
        try
        {
            var w = TreeWalker.ControlViewWalker; var up = w.GetParent(mic); if (up != null) up = w.GetParent(up) ?? up;
            var names = new List<string>();
            foreach (AutomationElement e in up.FindAll(TreeScope.Descendants, Condition.TrueCondition))
            {
                string n = SafeName(e); if (n == "" || n.Length > 30) continue;
                names.Add(e.Current.ControlType.ProgrammaticName.Replace("ControlType.", "") + ":" + n);
                if (names.Count >= 25) break;
            }
            return string.Join(" | ", names.ToArray());
        }
        catch (Exception e) { return "around error " + e.GetType().Name; }
    }

    static void Key(ushort vk, bool up)
    {
        var a = new Native.INPUT[1]; a[0].type = 1; a[0].u.ki.wVk = vk; a[0].u.ki.dwFlags = up ? Native.KEYEVENTF_KEYUP : 0;
        Native.SendInput(1, a, Marshal.SizeOf(typeof(Native.INPUT)));
    }

    System.Windows.Rect micRect = System.Windows.Rect.Empty;
    volatile string stopReason;
    static readonly Regex MicNow = new Regex("録音|音声入力|hold to record|dictat|voice|stop recording", RegexOptions.IgnoreCase);
    // Use the last known bounds only if UI Automation fails.
    bool IsMicAt(int x, int y, out string what)
    {
        what = "";
        try
        {
            var e = AutomationElement.FromPoint(new System.Windows.Point(x, y));
            for (int i = 0; e != null && i < 4; i++)
            {
                if (e.Current.ControlType == ControlType.Button)
                {
                    what = e.Current.Name ?? "";
                    return (cached != null && Automation.Compare(e, cached)) || MicNow.IsMatch(what);
                }
                e = TreeWalker.ControlViewWalker.GetParent(e);
            }
            what = "no button";
            return false;
        }
        catch (Exception ex)
        {
            var r = SafeRect(cached) ?? micRect; what = "rect(" + ex.GetType().Name + ")";
            if (r.IsEmpty) return false;
            r.Inflate(4, 4); return r.Contains(new System.Windows.Point(x, y));
        }
    }
    void SetTarget(System.Windows.Rect r) { micRect = r; target.X = (int)(r.X + r.Width / 2); target.Y = (int)(r.Y + r.Height / 2); targetOk = true; }
    static string SafeName(AutomationElement e) { try { return e.Current.Name ?? ""; } catch { return ""; } }
    static System.Windows.Rect? SafeRect(AutomationElement e)
    {
        try { if (e == null || e.Current.IsOffscreen) return null; var r = e.Current.BoundingRectangle; if (r.IsEmpty || r.Width <= 0) return null; return r; } catch { return null; }
    }

    public bool StartPress(Func<bool> held)
    {
        ready.WaitOne(1500);
        if (!targetOk) { Log.W(Last); return false; }
        // Recheck the gesture after waiting for the button.
        if (held != null && !held()) { Log.W("released before the mic was found; not pressed (" + Last + ")"); return true; }
        stopReason = null;
        int gen = Interlocked.Increment(ref sendGen);
        var ow = curWake; if (ow != null) ow.Set();   // Wake the previous watcher so it can exit.
        pressEdit = cachedEdit; beforeText = ReadText(pressEdit);
        string idle = NameAtTarget() ?? SafeName(cached);
        pressing = true;
        string how = PressMic(true, idle);   // Click once to start dictation.
        Log.W("press(" + how + ") " + Last + " idle=[" + idle + "]");
        if (AutoSend) { var ed = pressEdit; var mc = cached; var bf = beforeText; var wn = Native.GetAncestor(cachedWin, 2); ThreadPool.QueueUserWorkItem(_ => { try { Watch(ed, mc, bf, idle, gen, wn); } catch (Exception e) { Log.W("autosend error " + e.Message); } }); }
        return true;
    }

    public void EndPress(int x, int y)
    {
        if (!pressing) return;
        string at = null; bool onMic = false;
        try
        {
            // Releasing over the mic leaves the text in the editor.
            onMic = IsMicAt(x, y, out at);
            if (onMic) { stopReason = "released on mic"; stopOnlyGen = sendGen; }
        }
        finally { pressing = false; }   // Publish the stop-only decision before waking the watcher.
        string how = PressMic(false, null);   // Click again to stop dictation.
        Log.W("release(" + how + ") at " + x + "," + y + " [" + at + "] (before len=" + (beforeText ?? "null").Trim().Length + ")" + (onMic ? " on mic: stop only, not sent" : " -> send"));
        var w = curWake; if (w != null) w.Set();
    }

    static readonly int InputSize = Marshal.SizeOf(typeof(Native.INPUT));
    // Keep the two events together.
    static void Mouse2(uint first, uint second)
    {
        var a = new Native.INPUT[2]; a[0].type = 0; a[0].u.mi.dwFlags = first; a[1].type = 0; a[1].u.mi.dwFlags = second;
        Native.SendInput(2, a, InputSize);
    }

    public void SendMouse(uint first, uint second, bool now)
    {
        if (now) Mouse2(first, second);
        else input.After(0, () => Mouse2(first, second));
    }

    public void Schedule(int ms, Action a) { uia.After(ms, a); }
}

// Queue work on a single thread so the hook never has to start one.
sealed class Worker
{
    sealed class Item { public long Due; public Action A; }
    readonly object k = new object();
    readonly List<Item> q = new List<Item>();
    public Worker(string name) { new Thread(Loop) { IsBackground = true, Name = name }.Start(); }
    public void After(int ms, Action a)
    {
        var it = new Item { Due = Watchdog.Clock.ElapsedMilliseconds + ms, A = a };
        lock (k) { q.Add(it); Monitor.Pulse(k); }
    }
    void Loop()
    {
        while (true)
        {
            Action run = null;
            lock (k)
            {
                while (run == null)
                {
                    int bi = -1;
                    for (int i = 0; i < q.Count; i++) if (bi < 0 || q[i].Due < q[bi].Due) bi = i;   // Break ties in insertion order.
                    if (bi < 0) { Monitor.Wait(k); continue; }
                    long wait = q[bi].Due - Watchdog.Clock.ElapsedMilliseconds;
                    if (wait > 0) { Monitor.Wait(k, (int)Math.Min(wait, int.MaxValue)); continue; }
                    run = q[bi].A; q.RemoveAt(bi);
                }
            }
            try { run(); } catch (Exception e) { Log.W("timer error " + e.Message); }
        }
    }
}

class FakeActions : IActions
{
    public bool Fg = true, Found = true;
    public List<string> Sent = new List<string>();
    public List<Action> Timers = new List<Action>();
    public bool IsClaudeAt(int x, int y) { return Fg; }
    public void Prepare(int x, int y) { Sent.Add("prepare"); }
    public Action WhileFinding;   // Simulate a release during lookup.
    public bool StartPress(Func<bool> held)
    {
        if (WhileFinding != null) WhileFinding();
        if (Found && held != null && !held()) { Sent.Add("press skipped"); return true; }
        Sent.Add("press"); return Found;
    }
    public int RelX, RelY;
    public void EndPress(int x, int y) { Sent.Add("release"); RelX = x; RelY = y; }
    public List<bool> SentNow = new List<bool>();
    public void SendMouse(uint a, uint b, bool now) { One(a); One(b); SentNow.Add(now); }
    void One(uint f) { Sent.Add(f == Native.MOUSEEVENTF_RIGHTDOWN ? "Rd" : f == Native.MOUSEEVENTF_RIGHTUP ? "Ru" : f == Native.MOUSEEVENTF_LEFTDOWN ? "Ld" : "M" + f); }
    public void Schedule(int ms, Action a) { Timers.Add(a); }
}

static class Program
{
    static Native.HookProc proc;   // Keep the delegate alive.
    static HoldLogic logic;
    static IntPtr hook;
    static int rawDowns, hookAt;   // Compare physical presses with the count at the last hook event.
    static RawSink sink;

    // Raw Input and the hook run on the same thread.
    class RawSink : System.Windows.Forms.NativeWindow
    {
        public RawSink()
        {
            CreateHandle(new System.Windows.Forms.CreateParams { Parent = new IntPtr(-3) });   // HWND_MESSAGE
            var d = new[] { new Native.RAWINPUTDEVICE { usUsagePage = 1, usUsage = 2, dwFlags = 0x100, hwndTarget = Handle } };   // Mouse, RIDEV_INPUTSINK
            if (!Native.RegisterRawInputDevices(d, 1, (uint)Marshal.SizeOf(typeof(Native.RAWINPUTDEVICE)))) Log.W("rawinput failed " + Marshal.GetLastWin32Error());
        }
        protected override void WndProc(ref System.Windows.Forms.Message m)
        {
            if (m.Msg == 0x00FF) OnRaw(m.LParam);   // WM_INPUT
            base.WndProc(ref m);
        }
    }

    static readonly IntPtr rawBuf = Marshal.AllocHGlobal(64);
    static readonly int RawHdr = IntPtr.Size * 2 + 8;   // RAWINPUTHEADER
    public const int RawLeftDown = 0x1, RawRightDown = 0x4, RawRightUp = 0x8, RawMiddleDown = 0x10;
    // Ignore synthetic clicks, which have no device handle.
    internal static bool IsRealDown(int flags, IntPtr device) { return device != IntPtr.Zero && (flags & (RawLeftDown | RawRightDown | RawMiddleDown)) != 0; }
    static void OnRaw(IntPtr lp)
    {
        uint size = 64;
        if (Native.GetRawInputData(lp, 0x10000003, rawBuf, ref size, (uint)RawHdr) == unchecked((uint)-1)) return;   // RID_INPUT
        if (Marshal.ReadInt32(rawBuf) != 0) return;   // RIM_TYPEMOUSE
        int flags = Marshal.ReadInt16(rawBuf, RawHdr + 4) & 0xFFFF;   // usButtonFlags
        if ((flags & (RawLeftDown | RawRightDown | RawRightUp | RawMiddleDown)) == 0) return;
        IntPtr device = Marshal.ReadIntPtr(rawBuf, 8);   // hDevice
        if (device == IntPtr.Zero) return;
        if ((flags & RawRightUp) != 0) { Native.POINT p; Native.GetCursorPos(out p); logic.RawRightUp(p.X, p.Y); }
        if (!IsRealDown(flags, device)) return;
        rawDowns++;
        if (rawDowns - hookAt >= 3) Rehook("hook missed " + (rawDowns - hookAt) + " clicks", true);
    }

    // Defer logging when called on the hook thread.
    static bool Rehook(string why, bool later)
    {
        Crumb.Set("rehook");
        if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook);
        hook = Native.SetWindowsHookEx(14, proc, Native.GetModuleHandle(null), 0);
        hookAt = rawDowns;
        string s = why + (hook == IntPtr.Zero ? "; hook failed " + Marshal.GetLastWin32Error() : "; hook set");
        if (later) Log.Later(s); else Log.W(s);
        return hook != IntPtr.Zero;
    }

    [STAThread]
    static int Main(string[] args)
    {
        try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
        Directory.CreateDirectory(Log.Dir);
        if (args.Length > 0 && args[0] == "--selftest") return SelfTest();
        if (args.Length > 0 && args[0] == "--find")
        {
            var ra = new RealActions();
            foreach (var p in Process.GetProcessesByName("claude"))
                if (p.MainWindowHandle != IntPtr.Zero) { ra.Find(p.MainWindowHandle); Log.W("find: " + ra.Last); }
            return 0;
        }

        if (args.Length > 0 && args[0] == "--stucktest") return StuckTest();
        if (args.Length > 1 && args[0] == "--dryrun-takeover") { Log.Name = "stucktest.txt"; Log.W("dryrun takeover from pid " + args[1]); return 0; }

        // A replacement receives the stalled process ID and restart history.
        int oldPid = 0;
        if (args.Length > 3 && args[0] == "--takeover")
        {
            int.TryParse(args[1], out oldPid); int.TryParse(args[2], out Watchdog.ChainCount); long.TryParse(args[3], out Watchdog.ChainFirst);
            try
            {
                using (var old = Process.GetProcessById(oldPid))
                    if (!old.WaitForExit(Watchdog.TakeoverWaitMs)) { old.Kill(); old.WaitForExit(2000); }   // Allow time to log the stack first.
            }
            catch { }
        }

        // Serialize startup until the resident marker is visible.
        // Keep all mutex handles open, including those held by exited processes.
        int me = Process.GetCurrentProcess().Id;
        bool created;
        var mutexes = new List<Mutex>();
        EventWaitHandle residentMark;
        using (var gate = new Mutex(false, "Local\\voice_hold_startup"))
        {
            bool gotGate;
            try { gotGate = gate.WaitOne(5000); } catch (AbandonedMutexException) { gotGate = true; }
            if (!gotGate) Log.W("startup gate busy; going on");
            try
            {
                mutexes.Add(new Mutex(true, "Local\\voice_hold_claude_mic", out created));
                if (!created)
                {
                    // Use a fallback mutex only if no other resident is alive.
                    if (OtherResidentAlive(me, oldPid)) { Log.W("already running; exit"); return 0; }
                    mutexes.Add(new Mutex(true, "Local\\voice_hold_claude_mic_alt", out created));
                    if (!created) mutexes.Add(new Mutex(true, "Local\\voice_hold_claude_mic_" + me, out created));
                    Log.W(oldPid != 0 ? "takeover from stuck pid " + oldPid + " (takeover " + Watchdog.ChainCount + ")" : "old instance is a zombie (exited but stuck); starting anyway");
                }
                // Diagnostic commands never create this marker.
                residentMark = new EventWaitHandle(false, EventResetMode.ManualReset, "Local\\voice_hold_resident_" + me);
            }
            finally { if (gotGate) gate.ReleaseMutex(); }
        }

        logic = new HoldLogic(new RealActions());
        proc = Hook;
        Log.W("started pid=" + Process.GetCurrentProcess().Id);
        if (!Rehook("start", false)) return 1;
        sink = new RawSink();
        Watchdog.HookHandle = () => hook;
        Watchdog.Start();
        Pump();
        GC.KeepAlive(mutexes); GC.KeepAlive(residentMark);
        return 0;
    }

    // Skip the instance being replaced, exited processes and diagnostic runs.
    static bool OtherResidentAlive(int me, int oldPid)
    {
        foreach (var p in Process.GetProcessesByName("voice_hold"))
        {
            using (p)
            {
                try
                {
                    if (p.Id == me || p.Id == oldPid || p.HasExited) continue;
                    EventWaitHandle h;
                    if (EventWaitHandle.TryOpenExisting("Local\\voice_hold_resident_" + p.Id, out h)) { h.Dispose(); return true; }
                }
                catch { return true; }   // Avoid duplicates if the check fails.
            }
        }
        return false;
    }

    // Answer watchdog pings on the hook thread.
    static void Pump()
    {
        Native.MSG m;
        while (true)
        {
            Crumb.Set("GetMessage");
            if (Native.GetMessage(out m, IntPtr.Zero, 0, 0) <= 0) break;
            if (m.hwnd == IntPtr.Zero && m.msg == Watchdog.WM_PING) { Watchdog.Pong(); continue; }
            Crumb.Set("dispatch", (int)m.msg, -1);
            Native.DispatchMessage(ref m);
        }
    }

    // Simulate a stall without installing a hook or starting a real replacement.
    static int StuckTest()
    {
        Log.Name = "stucktest.txt";
        Watchdog.SpawnArgs = "--dryrun-takeover";
        Log.W("stucktest start pid=" + Process.GetCurrentProcess().Id);
        Watchdog.Start();
        var until = Watchdog.Clock.ElapsedMilliseconds + 3000;
        Native.MSG m;
        while (Watchdog.Clock.ElapsedMilliseconds < until)   // Answer pings briefly before the stall.
        {
            Crumb.Set("GetMessage");
            if (Native.GetMessage(out m, IntPtr.Zero, 0, 0) <= 0) break;
            if (m.hwnd == IntPtr.Zero && m.msg == Watchdog.WM_PING) Watchdog.Pong();
        }
        Crumb.Set("stucktest sleep");
        Thread.Sleep(30000);   // Simulate a blocked message loop.
        Log.W("stucktest: watchdog did not fire");
        return 1;
    }

    static IntPtr Hook(int nCode, IntPtr w, IntPtr l)
    {
        if (nCode == 0)
        {
            try
            {
                int msg = w.ToInt32();
                if (msg == Native.WM_LBUTTONDOWN || msg == Native.WM_RBUTTONDOWN || msg == Native.WM_MBUTTONDOWN) hookAt = rawDowns;
                if (msg == Native.WM_RBUTTONDOWN || msg == Native.WM_RBUTTONUP || msg == Native.WM_LBUTTONDOWN || msg == Native.WM_MBUTTONDOWN)
                {
                    var k = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(l, typeof(Native.MSLLHOOKSTRUCT));
                    Crumb.Set("hook", msg, (int)logic.State);
                    try
                    {
                        if (logic.OnMouse(msg, (k.flags & Native.LLMHF_INJECTED) != 0, k.pt.X, k.pt.Y))
                            return new IntPtr(1);
                    }
                    finally { Crumb.Set("GetMessage (after hook)"); }
                }
            }
            catch (Exception e) { Log.Later("hook error " + e.Message); }
        }
        return Native.CallNextHookEx(IntPtr.Zero, nCode, w, l);
    }

    static int SelfTest()
    {
        Log.Name = "selftest_log.txt";   // Keep test output separate.
        int ng = 0; var lines = new List<string>();
        Action<string, bool> ck = (n, c) => { if (!c) ng++; lines.Add((c ? "OK " : "NG ") + n); };
        const int RD = Native.WM_RBUTTONDOWN, RU = Native.WM_RBUTTONUP, LD = Native.WM_LBUTTONDOWN;
        Func<HoldLogic, int, bool> ev = (L, m) => L.OnMouse(m, false);

        var f = new FakeActions(); var L1 = new HoldLogic(f);
        ck("1 Capture right button down", ev(L1, RD));
        f.Timers[0](); ck("1 Click the mic after 0.5 seconds", f.Sent[f.Sent.Count - 1] == "press");
        ck("1 Capture right button up", L1.OnMouse(RU, false, 120, 340)); f.Timers[1](); ck("1 End dictation and return to idle", f.Sent[f.Sent.Count - 1] == "release" && L1.State == HoldLogic.S.Idle);
        ck("1 Forward the release coordinates", f.RelX == 120 && f.RelY == 340);

        f = new FakeActions(); var L2 = new HoldLogic(f);
        ev(L2, RD); ev(L2, RU);
        ck("2 Replay a short right click", string.Join(",", f.Sent) == "prepare,Rd,Ru");
        ck("2 Replay once outside the hook", f.SentNow.Count == 1 && !f.SentNow[0]);
        f.Timers[0](); ck("2 Ignore the delayed timer", !f.Sent.Contains("press"));

        f = new FakeActions(); var L3 = new HoldLogic(f);
        ev(L3, RD); ck("3 Replay right and left presses in order", ev(L3, LD) && string.Join(",", f.Sent) == "prepare,Rd,Ld");
        ck("3 Replay both presses immediately in the hook", f.SentNow.Count == 1 && f.SentNow[0]);
        f.Timers[0](); ck("3 Skip the mic click", !f.Sent.Contains("press"));
        ck("3 Pass through right button up", !ev(L3, RU) && L3.State == HoldLogic.S.Idle);

        f = new FakeActions { Fg = false }; var L4 = new HoldLogic(f);
        ck("4 Pass through clicks outside Claude", !ev(L4, RD) && !ev(L4, RU) && f.Sent.Count == 0 && L4.State == HoldLogic.S.Idle);

        f = new FakeActions(); var L5 = new HoldLogic(f);
        ck("5 Ignore injected clicks", !L5.OnMouse(RD, true) && L5.State == HoldLogic.S.Idle);

        f = new FakeActions(); var L6 = new HoldLogic(f);
        ev(L6, RD); ev(L6, RU); ev(L6, RD);
        f.Timers[0](); ck("6 Ignore the previous timer", L6.State == HoldLogic.S.Pending);
        f.Timers[1](); ck("6 Start on the current timer", L6.State == HoldLogic.S.Pressing);

        f = new FakeActions { Found = false }; var L7 = new HoldLogic(f);
        ev(L7, RD); f.Timers[0](); ev(L7, RU);
        ck("7 Return to idle if the mic is missing", L7.State == HoldLogic.S.Idle);

        f = new FakeActions(); var L8 = new HoldLogic(f);
        ev(L8, RD); ck("8 Pass through a lone left click", !new HoldLogic(new FakeActions()).OnMouse(LD, false));

        ck("9 Accept a recent watchdog reply", WatchRule.Decide(20000, 15000, 2000) == WatchRule.D.Ok);
        ck("9 Detect a stall after ten seconds", WatchRule.Decide(30000, 15000, 2000) == WatchRule.D.Stuck);
        ck("9 Reset the watchdog after sleep", WatchRule.Decide(300000, 15000, 280000) == WatchRule.D.Resumed);
        ck("9 Keep waiting at exactly ten seconds", WatchRule.Decide(25000, 15000, 2000) == WatchRule.D.Ok);

        int cc; long fst;
        WatchRule.NextChain(0, 0, 1000000, out cc, out fst); ck("10 Count the first takeover", cc == 1 && fst == 1000000);
        WatchRule.NextChain(2, 1000000, 1300000, out cc, out fst); ck("10 Count takeovers within ten minutes", cc == 3 && fst == 1000000);
        WatchRule.NextChain(3, 1000000, 1400000, out cc, out fst); ck("10 Reject a fourth takeover in ten minutes", cc > WatchRule.MaxTakeovers);
        WatchRule.NextChain(3, 1000000, 1700000, out cc, out fst); ck("10 Reset the count after ten minutes", cc == 1 && fst == 1700000);

        f = new FakeActions(); var L11 = new HoldLogic(f);
        ev(L11, RD); f.WhileFinding = () => L11.OnMouse(RU, false, 5, 6);
        f.Timers[0](); ck("11 Skip the mic if released during lookup", f.Sent.Contains("press skipped") && !f.Sent.Contains("press") && L11.State == HoldLogic.S.Idle);

        f = new FakeActions(); var L12 = new HoldLogic(f);
        ev(L12, RD); L12.RawRightUp(7, 8);   // Only Raw Input saw the release.
        f.Timers[1](); ck("12 Reset a pending gesture after a missed release", L12.State == HoldLogic.S.Idle && !f.Sent.Contains("release"));
        f.Timers[0](); ck("12 Ignore a late timer after a missed release", !f.Sent.Contains("press"));
        ck("12 Suppress the delayed release", L12.OnMouse(RU, false, 7, 8));
        ck("12 Pass through the next release", !L12.OnMouse(RU, false, 7, 8));

        f = new FakeActions(); var L13 = new HoldLogic(f);
        ev(L13, RD); f.Timers[0](); L13.RawRightUp(30, 40);   // The hook missed the release during dictation.
        f.Timers[1](); ck("13 Stop dictation at the release coordinates from Raw Input", f.Sent[f.Sent.Count - 1] == "release" && f.RelX == 30 && f.RelY == 40 && L13.State == HoldLogic.S.Idle);
        f.Fg = false; ck("13 Pass through the next click outside Claude", !ev(L13, RD) && !ev(L13, RU) && L13.State == HoldLogic.S.Idle);

        f = new FakeActions(); var L14 = new HoldLogic(f);
        ev(L14, RD); f.Timers[0](); L14.RawRightUp(1, 2); L14.OnMouse(RU, false, 1, 2);   // Both paths saw the release.
        f.Timers[1](); f.Timers[2]();
        ck("14 Handle a release reported by both paths only once", f.Sent.FindAll(s => s == "release").Count == 1 && L14.State == HoldLogic.S.Idle);

        f = new FakeActions(); var L15 = new HoldLogic(f);
        ev(L15, RD); ev(L15, LD);   // The hook missed the release after a button combination.
        ck("15 Start a new gesture after a missed release", ev(L15, RD) && L15.State == HoldLogic.S.Pending);
        f = new FakeActions { Fg = false }; var L15b = new HoldLogic(f);
        ev(L15b, RD); ck("15 Keep passing through clicks outside Claude after a missed release", !ev(L15b, RD) && !ev(L15b, RU) && f.Sent.Count == 0 && L15b.State == HoldLogic.S.Idle);

        var w = new Worker("selftest"); var order = new List<string>(); var done = new ManualResetEvent(false);
        w.After(120, () => { lock (order) order.Add("b"); done.Set(); });
        w.After(30, () => { lock (order) order.Add("a"); });
        w.After(30, () => { lock (order) order.Add("a2"); });
        var wsw = Stopwatch.StartNew(); bool fin = done.WaitOne(3000);
        ck("16 Run jobs in due order and break ties by insertion order", fin && string.Join(",", order) == "a,a2,b");
        ck("16 Wait until the job is due", fin && wsw.ElapsedMilliseconds >= 100);
        var w2 = new Worker("selftest2"); var hit = new ManualResetEvent(false);
        w2.After(0, () => { throw new Exception("test"); }); w2.After(0, () => hit.Set());
        ck("16 Continue after a failed job", hit.WaitOne(3000));

        ck("17 Skip Enter if the target window is unknown", !RealActions.BringToFront(IntPtr.Zero));

        ck("18 Count physical right button presses", Program.IsRealDown(Program.RawRightDown, new IntPtr(1)));
        ck("18 Ignore injected button presses", !Program.IsRealDown(Program.RawLeftDown | Program.RawRightDown, IntPtr.Zero));
        ck("18 Exclude releases from the press count", !Program.IsRealDown(Program.RawRightUp, new IntPtr(1)));
        // Check both idle labels and reject nearby controls.
        ck("19 Accept the hold-to-record label", RealActions.IsMicIdleName("長押しして録音"));
        ck("19 Accept the dictation label", RealActions.IsMicIdleName("音声入力"));
        ck("19 Exclude dictation settings", !RealActions.IsMicIdleName("音声入力設定"));
        ck("19 Exclude the stop button", !RealActions.IsMicIdleName("音声入力を停止"));
        // English labels as shipped in the Claude desktop app (19.x): "Dictation", "Stop dictation", "Press and hold to record".
        ck("19 Accept the English dictation label", RealActions.IsMicIdleName("Dictation"));
        ck("19 Accept the English hold-to-record label", RealActions.IsMicIdleName("Press and hold to record"));
        ck("19 Exclude English dictation settings", !RealActions.IsMicIdleName("Dictation settings"));
        ck("19 Exclude the English stop button", !RealActions.IsMicIdleName("Stop dictation"));

        string lp = Path.Combine(Log.Dir, Log.Name);
        using (var other = new FileStream(lp, FileMode.Append, System.Security.AccessControl.FileSystemRights.AppendData, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.None))
        {
            var ob = System.Text.Encoding.ASCII.GetBytes("other process line" + Environment.NewLine); other.Write(ob, 0, ob.Length); other.Flush();
            Log.W("selftest shared append");   // Append while another writer holds the file open.
        }
        string[] ll = File.ReadAllLines(lp, System.Text.Encoding.UTF8);
        ck("19 Preserve both log entries with concurrent writers", ll.Length >= 2 && ll[ll.Length - 1].EndsWith("selftest shared append") && Array.IndexOf(ll, "other process line") >= 0);

        lines.Add(ng == 0 ? "ALL OK" : "FAILED " + ng);
        File.WriteAllLines(Path.Combine(Log.Dir, "selftest.txt"), lines.ToArray(), new System.Text.UTF8Encoding(false));
        return ng;
    }
}
