using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace ClaudeSessionOverlay
{
    enum State { NeedsYou, Working, Done, Idle, Other }

    // One row on the overlay.
    class SessionView
    {
        public int Pid;
        public string Project = "", Name = "", Activity = "", Prompt = "", Folder = "", RawStatus = "";
        public State State;
        public bool BackgroundTask;
        public DateTime Since;
        public long StartedAt;
        public IntPtr Window;
        public int DesktopIndex = int.MaxValue;
        public string Desktop = "";
        public bool OnCurrentDesktop;
    }

    // Polls Claude Code's own session files about once a second on a background thread.
    class SessionMonitor
    {
        class Tracked
        {
            public Dictionary<string, object> Data;
            public Transcript Transcript;
            public List<int> Ancestors;
            public IntPtr Window;
            public string Status;
            public bool Unseen; // finished since the user last looked at it
        }

        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        readonly string sessionsDir, projectsDir;
        readonly Dictionary<int, Tracked> tracked = new Dictionary<int, Tracked>();
        readonly object gate = new object();
        IVirtualDesktopManager desktops;

        public event Action<List<SessionView>> Updated;

        public SessionMonitor(string claudeDir)
        {
            sessionsDir = Path.Combine(claudeDir, "sessions");
            projectsDir = Path.Combine(claudeDir, "projects");
        }

        public void Start()
        {
            var thread = new Thread(Loop) { IsBackground = true, Name = "session monitor" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        public void MarkSeen(int pid)
        {
            lock (gate)
            {
                Tracked t;
                if (tracked.TryGetValue(pid, out t)) t.Unseen = false;
            }
        }

        void Loop()
        {
            while (true)
            {
                try
                {
                    var views = Poll();
                    var handler = Updated;
                    if (handler != null) handler(views);
                }
                catch (Exception ex) { Log.Write(ex); }
                Thread.Sleep(1000);
            }
        }

        List<SessionView> Poll()
        {
            var views = new List<SessionView>();
            var alive = new HashSet<int>();
            var windows = Native.ListWindows();
            var desktopNames = ReadDesktops();
            IntPtr foreground = Native.GetForegroundWindow();

            string[] files = Directory.Exists(sessionsDir) ? Directory.GetFiles(sessionsDir, "*.json") : new string[0];
            foreach (string file in files)
            {
                int pid;
                if (!int.TryParse(Path.GetFileNameWithoutExtension(file), out pid)) continue;
                Tracked t;
                lock (gate)
                    if (!tracked.TryGetValue(pid, out t)) t = new Tracked();

                t.Data = ReadSession(file) ?? t.Data;
                if (t.Data == null || !IsAlive(pid, Json.Long(t.Data, "procStart"))) continue;
                string sessionId = Json.Str(t.Data, "sessionId");
                if (t.Transcript == null || t.Transcript.SessionId != sessionId)
                    t.Transcript = new Transcript(projectsDir, sessionId);
                t.Transcript.Refresh();
                lock (gate) tracked[pid] = t;
                alive.Add(pid);
                if (IsUnusedExtensionSession(t)) continue;

                views.Add(BuildView(pid, t, windows, desktopNames, foreground));
            }

            lock (gate)
                foreach (int gone in tracked.Keys.Where(p => !alive.Contains(p)).ToList()) tracked.Remove(gone);

            return views.OrderBy(v => v.DesktopIndex).ThenBy(v => v.StartedAt).ToList();
        }

        SessionView BuildView(int pid, Tracked t, List<TopWindow> windows,
            List<KeyValuePair<Guid, string>> desktopNames, IntPtr foreground)
        {
            var d = t.Data;
            string cwd = Json.Str(d, "cwd"), status = Json.Str(d, "status");
            string name = Json.Str(d, "nameSource") == "derived" ? "" : Json.Str(d, "name");

            t.Window = FindWindow(pid, t, cwd, name, windows);

            bool finished = status == "idle" || status == "shell";
            lock (gate)
            {
                bool wasActive = t.Status == "busy" || t.Status == "waiting";
                if (finished && wasActive) t.Unseen = true;
                if (!finished || (t.Window != IntPtr.Zero && t.Window == foreground)) t.Unseen = false;
                t.Status = status;
            }

            long since = Json.Long(d, "statusUpdatedAt");
            if (since == 0) since = Json.Long(d, "startedAt");
            string project = Path.GetFileName(cwd.TrimEnd('\\', '/'));

            var v = new SessionView
            {
                Pid = pid,
                Project = project.Length > 0 ? project : cwd,
                Name = name,
                Folder = cwd,
                Prompt = t.Transcript.LastPrompt,
                RawStatus = status,
                BackgroundTask = status == "shell",
                Since = Epoch.AddMilliseconds(since),
                StartedAt = Json.Long(d, "startedAt"),
                Window = t.Window
            };

            if (status == "waiting")
            {
                v.State = State.NeedsYou;
                string reason = Sentence(Json.Str(d, "waitingFor"));
                string step = t.Transcript.Activity;
                v.Activity = reason.Length == 0 ? step : step.Length == 0 ? reason : reason + ": " + step;
            }
            else if (status == "busy") { v.State = State.Working; v.Activity = t.Transcript.Activity; }
            else if (finished)
            {
                v.State = t.Unseen ? State.Done : State.Idle;
                v.Activity = t.Transcript.LastText;
            }
            else { v.State = State.Other; v.Activity = t.Transcript.Activity; }
            if (v.Activity.Length == 0) v.Activity = v.State == State.Working ? "Starting…" : "Nothing asked yet";

            LocateDesktop(v, desktopNames);
            return v;
        }

        // The VS Code extension keeps an empty session open in the background that was never used.
        static bool IsUnusedExtensionSession(Tracked t)
        {
            return Json.Str(t.Data, "entrypoint") == "claude-vscode" && Json.Str(t.Data, "status") == "idle"
                && Json.Long(t.Data, "promptedAt") == 0 && !t.Transcript.Exists;
        }

        static string Sentence(string s)
        {
            return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        static Dictionary<string, object> ReadSession(string file)
        {
            try
            {
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(fs, Encoding.UTF8))
                    return Json.Object(reader.ReadToEnd());
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        // Windows reuses process ids, so the start time has to match as well.
        static bool IsAlive(int pid, long procStart)
        {
            long started = Native.ProcessStart(pid);
            if (started == 0) return false;
            return started < 0 || procStart == 0 || Math.Abs(started - procStart) < TimeSpan.TicksPerSecond * 2;
        }

        // ---- which window is this session in? ----

        static List<int> FindAncestors(int pid)
        {
            var table = Native.ProcessTable();
            var chain = new List<int> { pid };
            long childStart = Native.ProcessStart(pid);
            KeyValuePair<int, string> entry;
            int current = pid;
            while (chain.Count < 16 && table.TryGetValue(current, out entry))
            {
                int parent = entry.Key;
                KeyValuePair<int, string> parentEntry;
                if (parent <= 4 || chain.Contains(parent) || !table.TryGetValue(parent, out parentEntry)) break;
                if (parentEntry.Value.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)) break;
                long parentStart = Native.ProcessStart(parent);
                if (childStart > 0 && parentStart > childStart) break; // id was reused by an unrelated process
                chain.Add(parent);
                if (parentStart > 0) childStart = parentStart;
                current = parent;
            }
            return chain;
        }

        static IntPtr FindWindow(int pid, Tracked t, string cwd, string name, List<TopWindow> windows)
        {
            if (t.Ancestors == null) t.Ancestors = FindAncestors(pid);
            foreach (int ancestor in t.Ancestors)
            {
                var owned = windows.Where(w => w.Pid == ancestor).ToList();
                if (owned.Count == 0) continue;
                if (owned.Count == 1) return owned[0].Handle;
                IntPtr match = MatchTitle(owned, cwd, name);
                if (match != IntPtr.Zero) return match;
                return owned.Any(w => w.Handle == t.Window) ? t.Window : IntPtr.Zero;
            }
            // The chain can be cut when a parent has exited: fall back to editor titles.
            return MatchTitle(windows.Where(w => w.Title.Contains("Visual Studio Code")).ToList(), cwd, "");
        }

        // VS Code runs all windows in one process, so they are told apart by "file - folder - Visual Studio Code".
        static IntPtr MatchTitle(List<TopWindow> windows, string cwd, string name)
        {
            string path = cwd.TrimEnd('\\', '/');
            while (!string.IsNullOrEmpty(path))
            {
                string folder = Path.GetFileName(path);
                if (string.IsNullOrEmpty(folder)) break;
                foreach (var w in windows)
                {
                    string title = " - " + w.Title.TrimStart('●', ' ') + " - ";
                    if (title.IndexOf(" - " + folder + " - ", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        title.IndexOf(" - " + folder + " (Workspace) - ", StringComparison.OrdinalIgnoreCase) >= 0)
                        return w.Handle;
                }
                path = Path.GetDirectoryName(path);
            }
            // Terminals such as Windows Terminal show the session name as their title.
            if (name.Length > 0)
                foreach (var w in windows)
                    if (w.Title.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) return w.Handle;
            return IntPtr.Zero;
        }

        // ---- virtual desktops ----

        static List<KeyValuePair<Guid, string>> ReadDesktops()
        {
            var list = new List<KeyValuePair<Guid, string>>();
            const string root = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops";
            using (var key = Registry.CurrentUser.OpenSubKey(root))
            {
                var ids = key == null ? null : key.GetValue("VirtualDesktopIDs") as byte[];
                if (ids == null) return list;
                for (int i = 0; i + 16 <= ids.Length; i += 16)
                {
                    var bytes = new byte[16];
                    Array.Copy(ids, i, bytes, 0, 16);
                    var id = new Guid(bytes);
                    string label = null;
                    using (var named = key.OpenSubKey(@"Desktops\" + id.ToString("B")))
                        if (named != null) label = named.GetValue("Name") as string;
                    list.Add(new KeyValuePair<Guid, string>(id,
                        string.IsNullOrEmpty(label) ? "Desktop " + (i / 16 + 1) : label));
                }
            }
            return list;
        }

        void LocateDesktop(SessionView v, List<KeyValuePair<Guid, string>> names)
        {
            if (v.Window == IntPtr.Zero) return;
            try
            {
                if (desktops == null) desktops = Native.CreateDesktopManager();
                Guid id;
                if (desktops.GetWindowDesktopId(v.Window, out id) != 0) return;
                desktops.IsWindowOnCurrentVirtualDesktop(v.Window, out v.OnCurrentDesktop);
                int index = names.FindIndex(n => n.Key == id);
                if (index >= 0) { v.DesktopIndex = index; v.Desktop = names[index].Value; }
            }
            catch (COMException) { desktops = null; } // Explorer restarted: reconnect next time
            catch (InvalidComObjectException) { desktops = null; }
        }
    }
}
