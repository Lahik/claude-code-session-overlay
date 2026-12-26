using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Interop;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("Claude Session Overlay")]
[assembly: AssemblyProduct("Claude Session Overlay")]
[assembly: AssemblyDescription("Shows every running Claude Code session on all virtual desktops")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Lahik")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace ClaudeSessionOverlay
{
    static class Program
    {
        // Usage: ClaudeSessionOverlay.exe [--claude-dir <folder>]
        [STAThread]
        static void Main(string[] args)
        {
            string claudeDir = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
            if (string.IsNullOrEmpty(claudeDir))
                claudeDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
            bool custom = args.Length == 2 && args[0] == "--claude-dir";
            if (custom) claudeDir = args[1];

            bool first;
            using (new Mutex(true, custom ? "ClaudeSessionOverlay.Test" : "ClaudeSessionOverlay", out first))
            {
                if (!first) return; // already running
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write(e.ExceptionObject);

                var settings = Settings.Load(custom ? "test-settings.txt" : "settings.txt");
                var monitor = new SessionMonitor(claudeDir);
                var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
                app.DispatcherUnhandledException += (s, e) => { Log.Write(e.Exception); e.Handled = true; };
                var overlay = new OverlayWindow(settings, monitor);
                using (new Tray(app, overlay))
                {
                    overlay.Show();
                    monitor.Start();
                    app.Run();
                }
            }
        }
    }

    // Tray icon, right-click menu and keyboard shortcuts.
    class Tray : IDisposable
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "ClaudeSessionOverlay";
        const int HotkeyToggle = 1, HotkeyNext = 2;

        readonly Forms.NotifyIcon icon = new Forms.NotifyIcon();
        readonly Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();
        readonly OverlayWindow overlay;
        readonly HwndSource hotkeys;
        System.Windows.Media.Color? drawn;

        public Tray(System.Windows.Application app, OverlayWindow overlay)
        {
            this.overlay = overlay;

            var toggle = new Forms.ToolStripMenuItem("Hide overlay", null, (s, e) => Toggle()) { ShortcutKeyDisplayString = "Ctrl+Alt+C" };
            var next = new Forms.ToolStripMenuItem("Go to next that needs you", null, (s, e) => overlay.JumpToNext()) { ShortcutKeyDisplayString = "Ctrl+Alt+J" };
            var autostart = new Forms.ToolStripMenuItem("Start with Windows");
            autostart.Click += (s, e) => SetAutostart(!HasAutostart());
            menu.Items.Add(toggle);
            menu.Items.Add(next);
            menu.Items.Add("Reset position", null, (s, e) => overlay.ResetPlace());
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(autostart);
            menu.Items.Add("Exit", null, (s, e) => app.Shutdown());
            menu.Opening += (s, e) =>
            {
                toggle.Text = overlay.IsVisible ? "Hide overlay" : "Show overlay";
                autostart.Checked = HasAutostart();
            };

            menu.Opened += delegate { overlay.MenuOpen = true; };
            menu.Closed += delegate { overlay.MenuOpen = false; };

            icon.ContextMenuStrip = menu;
            icon.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) Toggle(); };
            Draw(State.Idle);
            icon.Text = "Claude Session Overlay";
            icon.Visible = true;

            overlay.MenuRequested += delegate
            {
                Native.SetForegroundWindow(overlay.Handle); // lets the menu close when clicking elsewhere
                menu.Show(Forms.Cursor.Position);
            };
            overlay.SessionsChanged += Refresh;

            hotkeys = new HwndSource(new HwndSourceParameters("ClaudeSessionOverlay hotkeys") { ParentWindow = new IntPtr(-3) });
            hotkeys.AddHook(OnMessage);
            const uint ctrlAltNoRepeat = 0x4003;
            if (!Native.RegisterHotKey(hotkeys.Handle, HotkeyToggle, ctrlAltNoRepeat, 'C')) Taken(toggle);
            if (!Native.RegisterHotKey(hotkeys.Handle, HotkeyNext, ctrlAltNoRepeat, 'J')) Taken(next);
        }

        static void Taken(Forms.ToolStripMenuItem item)
        {
            Log.Write("Another program already uses " + item.ShortcutKeyDisplayString);
            item.ShortcutKeyDisplayString = "";
        }

        IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == Native.WM_HOTKEY)
            {
                handled = true;
                if (w.ToInt32() == HotkeyToggle) Toggle();
                else overlay.JumpToNext();
            }
            return IntPtr.Zero;
        }

        void Toggle()
        {
            if (overlay.IsVisible) overlay.Hide();
            else { overlay.Show(); overlay.Place(); Native.KeepOnTop(overlay.Handle); }
        }

        void Refresh(List<SessionView> views)
        {
            var top = views.Count == 0 ? State.Idle : views.Min(v => v.State);
            Draw(top);
            var parts = new List<string>();
            foreach (var g in views.GroupBy(v => v.State).OrderBy(g => g.Key))
                parts.Add(g.Count() + " " + (g.Key == State.NeedsYou ? "need you" : g.Key.ToString().ToLowerInvariant()));
            string text = parts.Count == 0 ? "No Claude Code sessions" : "Claude: " + string.Join(", ", parts);
            icon.Text = text.Length > 63 ? text.Substring(0, 63) : text;
        }

        // The tray dot has the colour of the most urgent session.
        void Draw(State s)
        {
            var c = ((System.Windows.Media.SolidColorBrush)Theme.For(s)).Color;
            if (drawn == c) return;
            drawn = c;
            using (var bmp = new Bitmap(32, 32))
            {
                using (var g = Graphics.FromImage(bmp))
                using (var fill = new SolidBrush(Color.FromArgb(c.R, c.G, c.B)))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.FillEllipse(fill, 3, 3, 26, 26);
                }
                IntPtr handle = bmp.GetHicon();
                var old = icon.Icon;
                using (var temp = Icon.FromHandle(handle)) icon.Icon = (Icon)temp.Clone();
                Native.DestroyIcon(handle);
                if (old != null) old.Dispose();
            }
        }

        static string ExePath { get { return Assembly.GetExecutingAssembly().Location; } }

        static bool HasAutostart()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                return key != null && string.Equals(key.GetValue(RunName) as string, "\"" + ExePath + "\"", StringComparison.OrdinalIgnoreCase);
        }

        static void SetAutostart(bool on)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                if (on) key.SetValue(RunName, "\"" + ExePath + "\"");
                else key.DeleteValue(RunName, false);
        }

        public void Dispose()
        {
            Native.UnregisterHotKey(hotkeys.Handle, HotkeyToggle);
            Native.UnregisterHotKey(hotkeys.Handle, HotkeyNext);
            hotkeys.Dispose();
            icon.Visible = false;
            icon.Dispose();
            menu.Dispose();
        }
    }

    class Settings
    {
        public double X = 12, Y = 12;
        public bool FromRight = true, FromBottom = true, Collapsed;
        public string Screen = "";
        string file;

        public static string Folder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClaudeSessionOverlay"); }
        }

        public static Settings Load(string fileName)
        {
            var s = new Settings { file = Path.Combine(Folder, fileName) };
            try
            {
                if (!File.Exists(s.file)) return s;
                foreach (string line in File.ReadAllLines(s.file))
                {
                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    string key = line.Substring(0, eq), value = line.Substring(eq + 1);
                    double number;
                    bool isNumber = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number);
                    if (key == "x" && isNumber) s.X = number;
                    else if (key == "y" && isNumber) s.Y = number;
                    else if (key == "fromRight") s.FromRight = value == "True";
                    else if (key == "fromBottom") s.FromBottom = value == "True";
                    else if (key == "collapsed") s.Collapsed = value == "True";
                    else if (key == "screen") s.Screen = value;
                }
            }
            catch (IOException ex) { Log.Write(ex); }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllLines(file, new[]
                {
                    "x=" + X.ToString(CultureInfo.InvariantCulture), "y=" + Y.ToString(CultureInfo.InvariantCulture),
                    "fromRight=" + FromRight, "fromBottom=" + FromBottom, "collapsed=" + Collapsed, "screen=" + Screen
                });
            }
            catch (IOException ex) { Log.Write(ex); }
            catch (UnauthorizedAccessException ex) { Log.Write(ex); }
        }
    }

    static class Log
    {
        static string last;

        // Same error every second would fill the disk, so repeats are skipped.
        public static void Write(object error)
        {
            string text = Convert.ToString(error);
            if (text == last) return;
            last = text;
            try
            {
                Directory.CreateDirectory(Settings.Folder);
                string file = Path.Combine(Settings.Folder, "errors.log");
                if (File.Exists(file) && new FileInfo(file).Length > 1024 * 1024) File.Delete(file);
                File.AppendAllText(file, DateTime.Now.ToString("s") + " " + text + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
