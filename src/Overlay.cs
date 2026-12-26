using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ClaudeSessionOverlay
{
    static class Theme
    {
        public static readonly Brush Clear = Brushes.Transparent;
        public static Brush Panel, Border, Hover, Text, Muted, Chip, ChipHere, Orange, Blue, Green, Gray;
        static bool? light;

        static Theme() { Refresh(); }

        // Follows the light or dark choice in the Windows settings. Returns true when the colours changed.
        public static bool Refresh()
        {
            bool now = 1.Equals(Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0));
            if (light == now) return false;
            light = now;
            Panel = Pick("#FA1B1C20", "#FAF6F6F8");
            Border = Pick("#FF3A3C44", "#FFD0D2D9");
            Hover = Pick("#FF2B2D34", "#FFE6E7EC");
            Text = Pick("#FFF2F2F4", "#FF1B1C20");
            Muted = Pick("#FFA4A7B0", "#FF595C66");
            Chip = Pick("#FF2F323A", "#FFDDDFE5");
            ChipHere = Pick("#FF3D5A80", "#FFC5D9F2");
            Orange = Pick("#FFFFA033", "#FFB05A00");
            Blue = Pick("#FF5AA9FF", "#FF1A68C4");
            Green = Pick("#FF4CD37B", "#FF12803E");
            Gray = Pick("#FF80838C", "#FF6E717B");
            return true;
        }

        static Brush Pick(string dark, string bright) { return Make(light == true ? bright : dark); }

        static Brush Make(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        public static Brush For(State s)
        {
            switch (s)
            {
                case State.NeedsYou: return Orange;
                case State.Working: return Blue;
                case State.Done: return Green;
                default: return Gray;
            }
        }

        public static string Label(SessionView v)
        {
            switch (v.State)
            {
                case State.NeedsYou: return "Needs you";
                case State.Working: return "Working";
                case State.Done: return "Done";
                case State.Idle: return v.BackgroundTask ? "Background task" : "Idle";
                default: return v.RawStatus.Length > 0 ? v.RawStatus : "Unknown";
            }
        }

        public static ToolTip Tip(object content)
        {
            return new ToolTip
            {
                Content = content, Background = Panel, Foreground = Text, BorderBrush = Border, Padding = new Thickness(10, 8, 10, 8)
            };
        }

        public static TextBlock Block(double size, Brush color, FontWeight weight)
        {
            return new TextBlock
            {
                FontSize = size, Foreground = color, FontWeight = weight,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
            };
        }
    }

    class Row : Border
    {
        readonly Ellipse dot = new Ellipse { Width = 10, Height = 10, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock project = Theme.Block(13.5, Theme.Text, FontWeights.SemiBold);
        readonly TextBlock name = Theme.Block(12, Theme.Muted, FontWeights.Normal);
        readonly TextBlock status = Theme.Block(12, Theme.Text, FontWeights.SemiBold);
        readonly TextBlock activity = Theme.Block(12, Theme.Muted, FontWeights.Normal);
        readonly TextBlock desktop = Theme.Block(11, Theme.Text, FontWeights.Normal);
        readonly TextBlock details = new TextBlock { MaxWidth = 380, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        readonly Border chip;
        State? shown;
        bool pulsing;

        public SessionView View;

        public Row()
        {
            Padding = new Thickness(12, 7, 12, 7);
            Background = Theme.Clear;
            CornerRadius = new CornerRadius(6);
            Cursor = Cursors.Hand;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });

            dot.HorizontalAlignment = HorizontalAlignment.Left;
            Put(grid, dot, 0, 0);

            var title = new DockPanel { LastChildFill = true };
            name.Margin = new Thickness(8, 1, 0, 0);
            DockPanel.SetDock(project, Dock.Left);
            title.Children.Add(project);
            title.Children.Add(name);
            Put(grid, title, 0, 1);

            status.Margin = new Thickness(10, 0, 0, 0);
            status.HorizontalAlignment = HorizontalAlignment.Right;
            Put(grid, status, 0, 2);
            Put(grid, activity, 1, 1);

            chip = new Border
            {
                CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 0, 6, 1), Height = 17,
                Margin = new Thickness(10, 1, 0, 0), HorizontalAlignment = HorizontalAlignment.Right, Child = desktop
            };
            Put(grid, chip, 1, 2);
            Child = grid;

            // Opens beside the overlay so it never covers the other rows.
            ToolTip = Theme.Tip(details);
            ToolTipService.SetPlacement(this, PlacementMode.Left);
            ToolTipService.SetInitialShowDelay(this, 500);
            ToolTipService.SetShowDuration(this, 20000);
            IsVisibleChanged += delegate { Pulse(); };
            MouseEnter += delegate { Background = Theme.Hover; };
            MouseLeave += delegate { Background = Theme.Clear; };
        }

        static void Put(Grid g, UIElement e, int row, int col)
        {
            Grid.SetRow(e, row);
            Grid.SetColumn(e, col);
            g.Children.Add(e);
        }

        public void Show(SessionView v)
        {
            View = v;
            project.Text = v.Project;
            name.Text = v.Name;
            activity.Text = v.BackgroundTask && v.State == State.Done ? "Background task still running · " + v.Activity : v.Activity;
            activity.Foreground = v.State == State.NeedsYou ? Theme.Text : Theme.Muted;
            status.Text = Theme.Label(v) + "  " + Elapsed(v.Since);
            status.Foreground = Theme.For(v.State);
            desktop.Text = v.Desktop.Length == 0 ? "Window not found" : v.Desktop;
            chip.Background = v.OnCurrentDesktop ? Theme.ChipHere : Theme.Chip;
            dot.Fill = Theme.For(v.State);

            string tip = v.Folder;
            if (v.Name.Length > 0) tip = v.Name + "\n" + tip;
            if (v.Prompt.Length > 0) tip += "\n\nYou asked: " + v.Prompt;
            tip += "\n\nNow: " + v.Activity;
            tip += v.Window == IntPtr.Zero ? "\n\nCould not find this session's window." : "\n\nClick to go to this window.";
            if (details.Text != tip) details.Text = tip;

            if (shown != v.State)
            {
                bool changed = shown != null;
                shown = v.State;
                Pulse();
                if (changed && (v.State == State.NeedsYou || v.State == State.Done)) Flash(v.State);
            }
        }

        // Only animates while it can be seen, at a low frame rate, to stay light on the processor.
        void Pulse()
        {
            bool on = IsVisible && shown == State.Working;
            if (on == pulsing) return;
            pulsing = on;
            DoubleAnimation fade = null;
            if (on)
            {
                fade = new DoubleAnimation(1, 0.3, TimeSpan.FromSeconds(0.9)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
                Timeline.SetDesiredFrameRate(fade, 8);
            }
            dot.BeginAnimation(OpacityProperty, fade);
        }

        void Flash(State s)
        {
            var color = ((SolidColorBrush)Theme.For(s)).Color;
            color.A = 130;
            var brush = new SolidColorBrush(color);
            Background = brush;
            var fade = new ColorAnimation(Color.FromArgb(0, color.R, color.G, color.B), TimeSpan.FromSeconds(0.8))
            { RepeatBehavior = new RepeatBehavior(4) };
            brush.BeginAnimation(SolidColorBrush.ColorProperty, fade);
        }

        static string Elapsed(DateTime since)
        {
            var t = DateTime.UtcNow - since;
            if (t.TotalSeconds < 1) return "0s";
            if (t.TotalMinutes < 1) return (int)t.TotalSeconds + "s";
            if (t.TotalHours < 1) return (int)t.TotalMinutes + "m";
            if (t.TotalDays < 1) return (int)t.TotalHours + "h " + t.Minutes + "m";
            return (int)t.TotalDays + "d " + t.Hours + "h";
        }
    }

    class OverlayWindow : Window
    {
        const double FullWidth = 400, Edge = 12;

        readonly Settings settings;
        readonly StackPanel rows = new StackPanel { Margin = new Thickness(4, 0, 4, 4) };
        readonly StackPanel summary = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock arrow = Theme.Block(10, Theme.Muted, FontWeights.Normal);
        readonly TextBlock empty = Theme.Block(12, Theme.Muted, FontWeights.Normal);
        readonly Grid header;
        readonly Dictionary<int, Row> byPid = new Dictionary<int, Row>();
        readonly SessionMonitor monitor;
        List<SessionView> views = new List<SessionView>();
        bool pressed, dragged;
        Point pressPoint, pressOrigin;
        int ticks, lastJump;

        public event Action<List<SessionView>> SessionsChanged;
        public event Action MenuRequested;

        public IntPtr Handle { get; private set; }
        public bool MenuOpen; // raising the overlay now would cover its own menu

        public OverlayWindow(Settings settings, SessionMonitor monitor)
        {
            this.settings = settings;
            this.monitor = monitor;
            Title = "Claude Session Overlay";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Theme.Clear;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            FontFamily = new FontFamily("Segoe UI");
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            Left = -10000;

            empty.Text = "No Claude Code sessions running";
            empty.Margin = new Thickness(12, 4, 12, 10);

            header = new Grid { Background = Theme.Clear, Height = 32, Cursor = Cursors.SizeAll };
            header.Children.Add(summary);
            summary.Margin = new Thickness(12, 0, 34, 0);
            arrow.HorizontalAlignment = HorizontalAlignment.Right;
            arrow.Margin = new Thickness(0, 0, 13, 0);
            header.Children.Add(arrow);
            header.ToolTip = Theme.Tip("Click to shrink or expand. Drag to move. Right-click for the menu.");
            ToolTipService.SetPlacement(header, PlacementMode.Left);
            header.MouseLeftButtonDown += HeaderDown;
            header.MouseMove += HeaderMove;
            header.MouseLeftButtonUp += HeaderUp;

            var body = new StackPanel();
            body.Children.Add(header);
            body.Children.Add(empty);
            body.Children.Add(rows);
            Content = new Border
            {
                Background = Theme.Panel, BorderBrush = Theme.Border, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9), Child = body
            };

            SourceInitialized += delegate
            {
                Handle = new WindowInteropHelper(this).Handle;
                // A tool window without a taskbar button is not tied to one virtual desktop, so it shows on all of them.
                int style = Native.GetWindowLong(Handle, Native.GWL_EXSTYLE);
                style = (style | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE) & ~Native.WS_EX_APPWINDOW;
                Native.SetWindowLong(Handle, Native.GWL_EXSTYLE, style);
            };
            SizeChanged += delegate { Place(); };
            MouseRightButtonUp += delegate { if (MenuRequested != null) MenuRequested(); };

            monitor.Updated += delegate(List<SessionView> list)
            {
                Dispatcher.BeginInvoke(new Action(delegate { Render(list); }));
            };
            Render(views);
            ApplyCollapsed();
        }

        // ---- content ----

        void Render(List<SessionView> list)
        {
            views = list;
            if (Theme.Refresh()) Repaint();
            foreach (int gone in byPid.Keys.Where(p => list.All(v => v.Pid != p)).ToList())
            {
                rows.Children.Remove(byPid[gone]);
                byPid.Remove(gone);
            }
            for (int i = 0; i < list.Count; i++)
            {
                Row row;
                if (!byPid.TryGetValue(list[i].Pid, out row))
                {
                    row = new Row();
                    Row captured = row;
                    row.MouseLeftButtonUp += delegate { Jump(captured.View); };
                    byPid[list[i].Pid] = row;
                    rows.Children.Insert(i, row);
                }
                else if (rows.Children.IndexOf(row) != i)
                {
                    rows.Children.Remove(row);
                    rows.Children.Insert(i, row);
                }
                row.Show(list[i]);
            }
            RenderSummary();
            ApplyCollapsed();
            if (++ticks % 5 == 0 && IsVisible && !MenuOpen) Native.KeepOnTop(Handle);
            if (SessionsChanged != null) SessionsChanged(list);
        }

        // Gives the new colours to everything that is built only once. The rows are built again by Render.
        void Repaint()
        {
            arrow.Foreground = empty.Foreground = Theme.Muted;
            var panel = (Border)Content;
            panel.Background = Theme.Panel;
            panel.BorderBrush = Theme.Border;
            var tip = (ToolTip)header.ToolTip;
            tip.Background = Theme.Panel;
            tip.Foreground = Theme.Text;
            tip.BorderBrush = Theme.Border;
            rows.Children.Clear();
            byPid.Clear();
        }

        void RenderSummary()
        {
            summary.Children.Clear();
            Count(State.NeedsYou, settings.Collapsed ? "" : views.Count(v => v.State == State.NeedsYou) == 1 ? " needs you" : " need you");
            Count(State.Working, settings.Collapsed ? "" : " working");
            Count(State.Done, settings.Collapsed ? "" : " done");
            Count(State.Idle, settings.Collapsed ? "" : " idle");
            Count(State.Other, settings.Collapsed ? "" : " other");
            if (summary.Children.Count == 0)
                summary.Children.Add(Theme.Block(12, Theme.Muted, FontWeights.SemiBold));
            if (views.Count == 0) ((TextBlock)summary.Children[0]).Text = "Claude";
        }

        void Count(State s, string label)
        {
            int n = views.Count(v => v.State == s);
            if (n == 0) return;
            summary.Children.Add(new Ellipse
            {
                Width = 8, Height = 8, Fill = Theme.For(s), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(summary.Children.Count == 0 ? 0 : 12, 1, 5, 0)
            });
            var text = Theme.Block(12, s == State.Idle || s == State.Other ? Theme.Muted : Theme.Text, FontWeights.SemiBold);
            text.Text = n + label;
            summary.Children.Add(text);
        }

        void ApplyCollapsed()
        {
            bool c = settings.Collapsed;
            rows.Visibility = c || views.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            empty.Visibility = c || views.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
            ((FrameworkElement)Content).Width = c ? double.NaN : FullWidth;
            arrow.Text = c ? "▲" : "▼";
        }

        // ---- jumping to a session ----

        public void Jump(SessionView v)
        {
            if (v == null) return;
            monitor.MarkSeen(v.Pid);
            Native.JumpTo(v.Window);
        }

        // Longest-waiting first, then sessions that finished. Pressing it again moves on to the next one.
        public void JumpToNext()
        {
            var waiting = views.Where(v => v.Window != IntPtr.Zero && (v.State == State.NeedsYou || v.State == State.Done))
                .OrderBy(v => v.State).ThenBy(v => v.Since).ToList();
            if (waiting.Count == 0) return;
            int next = (waiting.FindIndex(v => v.Pid == lastJump) + 1) % waiting.Count;
            if (waiting[next].Window == Native.GetForegroundWindow()) next = (next + 1) % waiting.Count;
            lastJump = waiting[next].Pid;
            Jump(waiting[next]);
        }

        // ---- moving and shrinking ----

        Point Cursor_()
        {
            Native.POINT p;
            Native.GetCursorPos(out p);
            var source = PresentationSource.FromVisual(this);
            return source == null ? new Point(p.X, p.Y) : source.CompositionTarget.TransformFromDevice.Transform(new Point(p.X, p.Y));
        }

        void HeaderDown(object sender, MouseButtonEventArgs e)
        {
            pressed = true;
            dragged = false;
            pressPoint = Cursor_();
            pressOrigin = new Point(Left, Top);
            ((UIElement)sender).CaptureMouse();
        }

        void HeaderMove(object sender, MouseEventArgs e)
        {
            if (!pressed) return;
            var delta = Cursor_() - pressPoint;
            if (!dragged && delta.Length < 5) return;
            dragged = true;
            Left = pressOrigin.X + delta.X;
            Top = pressOrigin.Y + delta.Y;
        }

        void HeaderUp(object sender, MouseButtonEventArgs e)
        {
            if (!pressed) return;
            pressed = false;
            ((UIElement)sender).ReleaseMouseCapture();
            if (dragged) RememberPlace();
            else
            {
                settings.Collapsed = !settings.Collapsed;
                settings.Save();
                RenderSummary();
                ApplyCollapsed();
            }
        }

        Rect WorkArea()
        {
            var source = PresentationSource.FromVisual(this);
            if (source == null || settings.Screen.Length == 0) return SystemParameters.WorkArea;
            var screen = System.Windows.Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == settings.Screen);
            if (screen == null) return SystemParameters.WorkArea;
            var m = source.CompositionTarget.TransformFromDevice;
            var a = screen.WorkingArea;
            return new Rect(m.Transform(new Point(a.Left, a.Top)), m.Transform(new Point(a.Right, a.Bottom)));
        }

        // Stores the distance to the nearest screen corner, so the overlay grows away from that corner.
        void RememberPlace()
        {
            var p = new Native.POINT();
            Native.GetCursorPos(out p);
            settings.Screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(p.X, p.Y)).DeviceName;
            Rect area = WorkArea();
            settings.FromRight = Left + ActualWidth / 2 > area.Left + area.Width / 2;
            settings.FromBottom = Top + ActualHeight / 2 > area.Top + area.Height / 2;
            settings.X = settings.FromRight ? area.Right - Left - ActualWidth : Left - area.Left;
            settings.Y = settings.FromBottom ? area.Bottom - Top - ActualHeight : Top - area.Top;
            settings.Save();
            Place();
        }

        public void Place()
        {
            if (dragged && pressed || ActualWidth == 0) return;
            Rect area = WorkArea();
            double left = settings.FromRight ? area.Right - settings.X - ActualWidth : area.Left + settings.X;
            double top = settings.FromBottom ? area.Bottom - settings.Y - ActualHeight : area.Top + settings.Y;
            Left = Math.Max(area.Left, Math.Min(left, area.Right - ActualWidth));
            Top = Math.Max(area.Top, Math.Min(top, area.Bottom - ActualHeight));
        }

        public void ResetPlace()
        {
            settings.Screen = "";
            settings.FromRight = settings.FromBottom = true;
            settings.X = settings.Y = Edge;
            settings.Save();
            Place();
        }
    }
}
