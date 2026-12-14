using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Principal;
using System.ServiceProcess;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ZapretDesktop
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if(args.Length==2&&args[0]=="--service-host"){
                ServiceBase.Run(new ZapretService(args[1]));return;
            }
            if (args.Length > 0 && String.Equals(args[0], "--elevated", StringComparison.Ordinal))
            {
                Environment.ExitCode = AdminActions.Run(args.Skip(1).ToArray());
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (UnifiedEntry.Handle(args)) return;
            try{if(DesktopInstallation.Forward(args))return;}catch(Exception ex){MessageBox.Show("Не удалось открыть установленное приложение: "+ex.Message,"Zapret + TG");return;}
            if (!UnifiedEntry.Acquire()) return;
            string bundle = BundleSetup.EnsureInstalled();
            if (bundle == null) return;
            try{if(DesktopInstallation.Forward(args))return;}catch(Exception ex){MessageBox.Show("Не удалось открыть установленную копию: "+ex.Message,"Zapret + TG");return;}
            NativeProxy.Start();
            Application.Run(new MainForm(bundle, false,args.Contains("--tray")));
        }
    }

    internal sealed class Strategy
    {
        public string FilePath;
        public string FileName;

        public override string ToString()
        {
            if (String.Equals(FileName, "general.bat", StringComparison.OrdinalIgnoreCase))
                return "General — основная стратегия";

            string label = Path.GetFileNameWithoutExtension(FileName);
            label = Regex.Replace(label, @"^general\s*", "", RegexOptions.IgnoreCase).Trim();
            label = label.Trim('(', ')', ' ');
            if (label.Length == 0) label = "General";
            return "General " + label;
        }
    }

    internal sealed class FakeFile
    {
        public string FileName;

        public override string ToString()
        {
            return Path.GetFileNameWithoutExtension(FileName);
        }
    }

    internal sealed class UpdateCheckResult
    {
        public string LocalVersion;
        public string LatestVersion;
        public bool UpdateAvailable;
    }

    internal static class UpdateChecker
    {
        internal const string VersionUrl = "https://raw.githubusercontent.com/Flowseal/zapret-discord-youtube/main/.service/version.txt";
        internal const string ReleaseUrl = "https://github.com/Flowseal/zapret-discord-youtube/releases/latest";

        internal static Version ParseVersion(string text)
        {
            string value = (text ?? "").Trim().TrimStart('\uFEFF');
            if (value.StartsWith("v", StringComparison.OrdinalIgnoreCase)) value = value.Substring(1);
            Version parsed;
            if (!Regex.IsMatch(value, @"^\d+\.\d+(?:\.\d+){0,2}$") || !Version.TryParse(value, out parsed))
                throw new InvalidDataException("Не удалось распознать номер версии: " + (value.Length > 40 ? value.Substring(0, 40) : value));
            return new Version(parsed.Major, parsed.Minor, Math.Max(0, parsed.Build), Math.Max(0, parsed.Revision));
        }

        internal static UpdateCheckResult Check(string localVersion, Func<string> fetchVersion)
        {
            Version local = ParseVersion(localVersion);
            string latest = fetchVersion().Trim().TrimStart('\uFEFF');
            Version remote = ParseVersion(latest);
            return new UpdateCheckResult { LocalVersion = localVersion, LatestVersion = latest, UpdateAvailable = remote > local };
        }

        internal static string FetchLatestVersion()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(VersionUrl);
            request.Timeout = 6000;
            request.ReadWriteTimeout = 6000;
            request.UserAgent = "ZapretDesktop/1.0";
            request.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
            using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            {
                char[] buffer = new char[129];
                int length = reader.ReadBlock(buffer, 0, buffer.Length);
                if (length == 0 || length == buffer.Length) throw new InvalidDataException("GitHub вернул некорректный номер версии.");
                string version = new string(buffer, 0, length).Trim();
                ParseVersion(version);
                return version;
            }
        }
    }

    internal static class UiShapes
    {
        public static GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int diameter = Math.Max(2, radius * 2);
            Rectangle arc = new Rectangle(bounds.X, bounds.Y, diameter, diameter);
            path.AddArc(arc, 180, 90);
            arc.X = bounds.Right - diameter;
            path.AddArc(arc, 270, 90);
            arc.Y = bounds.Bottom - diameter;
            path.AddArc(arc, 0, 90);
            arc.X = bounds.X;
            path.AddArc(arc, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    // Move the content ourselves: no native scrollbar is ever created.
    internal sealed class HiddenScrollPanel : Panel
    {
        private int scrollOffset;
        private bool movingContent;
        private bool draggingThumb;
        private int dragStartY;
        private int dragStartOffset;
        private int wheelRemainder;

        public HiddenScrollPanel()
        {
            DoubleBuffered = true;
            AutoScroll = false;
            SetStyle(ControlStyles.ResizeRedraw, true);
        }

        private int ContentHeight
        {
            get
            {
                int bottom = 0;
                foreach (Control card in Controls)
                    if (card.Visible) bottom = Math.Max(bottom, card.Bottom + scrollOffset);
                return bottom + AutoScrollMargin.Height;
            }
        }

        internal void Reveal(Control child){ScrollTo(child.Top + scrollOffset - 10);}
        private int MaximumOffset { get { return Math.Max(0, ContentHeight - ClientSize.Height); } }

        private void ScrollTo(int value)
        {
            int next = Math.Max(0, Math.Min(MaximumOffset, value));
            int delta = scrollOffset - next;
            if (delta == 0) { Invalidate(); return; }
            movingContent = true;
            SuspendLayout();
            try
            {
                scrollOffset = next;
                foreach (Control card in Controls) card.Top += delta;
            }
            finally { ResumeLayout(false); movingContent = false; }
            Invalidate();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (!movingContent) ScrollTo(scrollOffset);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (!movingContent) Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int lines = SystemInformation.MouseWheelScrollLines;
            int distance = lines < 0 ? ClientSize.Height : lines * 20;
            wheelRemainder += e.Delta * distance;
            int movement = wheelRemainder / 120;
            wheelRemainder %= 120;
            ScrollTo(scrollOffset - movement);
            HandledMouseEventArgs handled = e as HandledMouseEventArgs;
            if (handled != null) handled.Handled = true;
        }

        private Rectangle ThumbBounds
        {
            get
            {
                int track = Math.Max(0, ClientSize.Height - 8);
                if (MaximumOffset == 0 || track == 0) return Rectangle.Empty;
                int height = Math.Min(track, Math.Max(28, track * ClientSize.Height / Math.Max(1, ContentHeight)));
                int top = 4 + (int)((long)scrollOffset * (track - height) / MaximumOffset);
                return new Rectangle(ClientSize.Width - 5, top, 2, height);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Rectangle thumb = ThumbBounds;
            if (!thumb.IsEmpty)
                using (SolidBrush brush = new SolidBrush(Color.FromArgb(96, 98, 102)))
                    e.Graphics.FillRectangle(brush, thumb);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Rectangle thumb = ThumbBounds;
            if (e.Button == MouseButtons.Left && !thumb.IsEmpty && e.X >= ClientSize.Width - 12)
            {
                draggingThumb = true;
                dragStartY = e.Y;
                dragStartOffset = scrollOffset;
                Capture = true;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (draggingThumb)
            {
                int travel = Math.Max(1, ClientSize.Height - 8 - ThumbBounds.Height);
                ScrollTo(dragStartOffset + (int)((long)(e.Y - dragStartY) * MaximumOffset / travel));
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            draggingThumb = false;
            Capture = false;
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) draggingThumb = false;
        }
    }
    internal sealed class RoundedCardPanel : Panel
    {
        public Color BorderColor { get; set; }
        public int HeaderSpace { get; set; }

        public RoundedCardPanel()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (Width < 2 || Height < 2) return;
            using (GraphicsPath path = UiShapes.RoundedRectangle(new Rectangle(0, 0, Width - 1, Height - 1), 10))
            {
                Region old = Region;
                Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (Width < 2 || Height < 2) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if(HeaderSpace>0)e.Graphics.Clear(Parent==null?BackColor:Parent.BackColor);
            using (GraphicsPath path = UiShapes.RoundedRectangle(new Rectangle(0, HeaderSpace, Width - 1, Height - 1 - HeaderSpace), 10))
            using (SolidBrush fill = new SolidBrush(BackColor))
            using (Pen border = new Pen(BorderColor, 1F))
            {
                e.Graphics.FillPath(fill, path);
                e.Graphics.DrawPath(border, path);
            }
        }
    }

    internal sealed class RoundedButton : Button
    {
        private bool hovering;
        private bool pressing;

        public RoundedButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hovering = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hovering = false;
            pressing = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) pressing = true;
            Invalidate();
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            pressing = false;
            Invalidate();
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Parent == null ? SystemColors.Control : Parent.BackColor);
            Rectangle bounds = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = UiShapes.RoundedRectangle(bounds, 7))
            {
                Color fill = BackColor;
                if (!Enabled) fill = Color.FromArgb(58, fill);
                else if (pressing) fill = ControlPaint.Dark(fill, 0.12F);
                else if (hovering) fill = ControlPaint.Light(fill, 0.08F);
                using (SolidBrush brush = new SolidBrush(fill)) e.Graphics.FillPath(brush, path);
            }

            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Enabled ? ForeColor : Color.FromArgb(142, 146, 152),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            if (Focused && ShowFocusCues)
            {
                Rectangle focus = Rectangle.Inflate(ClientRectangle, -5, -4);
                ControlPaint.DrawFocusRectangle(e.Graphics, focus, ForeColor, BackColor);
            }
        }
    }

    internal sealed class DarkCheckBox : CheckBox
    {
        public Color SurfaceColor { get; set; }
        public Color AccentColor { get; set; }
        public Color BorderColor { get; set; }
        public Color TextColor { get; set; }

        public DarkCheckBox()
        {
            AutoSize = false;
            FlatStyle = FlatStyle.Flat;
            UseVisualStyleBackColor = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Parent == null ? SurfaceColor : Parent.BackColor);
            Rectangle box = new Rectangle(0, Math.Max(1, (Height - 15) / 2), 15, 15);
            using (GraphicsPath path = UiShapes.RoundedRectangle(box, 3))
            using (SolidBrush fill = new SolidBrush(Checked ? AccentColor : SurfaceColor))
            using (Pen border = new Pen(Checked ? AccentColor : BorderColor, 1F))
            {
                e.Graphics.FillPath(fill, path);
                e.Graphics.DrawPath(border, path);
            }
            if (Checked)
            {
                using (Pen check = new Pen(Color.White, 1.7F))
                {
                    check.StartCap = LineCap.Round;
                    check.EndCap = LineCap.Round;
                    e.Graphics.DrawLines(check, new Point[] { new Point(4, box.Y + 8), new Point(7, box.Y + 11), new Point(12, box.Y + 4) });
                }
            }
            Color text = Enabled ? TextColor : Color.FromArgb(142, 146, 152);
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(23, 0, Math.Max(0, Width - 23), Height), text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
    }

    internal sealed class DarkComboBox : Control
    {
        public bool DrawArrowPanel {get;set;}
        private sealed class PopupListControl : Control
        {
            private readonly DarkComboBox owner;
            private readonly List<object> values;
            private readonly int visibleRows;
            private int activeIndex;
            private int firstIndex;
            private bool draggingScrollbar;
            private const int RowHeight = 25;
            private const int ScrollbarWidth = 10;

            public PopupListControl(DarkComboBox owner, List<object> items, int selectedIndex, int visibleRows)
            {
                this.owner = owner;
                values = items;
                this.visibleRows = visibleRows;
                activeIndex = selectedIndex >= 0 ? selectedIndex : 0;
                firstIndex = Math.Max(0, Math.Min(activeIndex, values.Count - visibleRows));
                BackColor = owner.SurfaceColor;
                Font = owner.Font;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
                TabStop = true;
                Cursor = Cursors.Hand;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(owner.SurfaceColor);
                int rowWidth = Math.Max(0, Width - ScrollbarWidth - 2);
                for (int row = 0; row < visibleRows; row++)
                {
                    int index = firstIndex + row;
                    if (index >= values.Count) break;
                    Rectangle bounds = new Rectangle(1, 1 + row * RowHeight, rowWidth, RowHeight);
                    using (SolidBrush fill = new SolidBrush(index == activeIndex ? owner.SelectionColor : owner.SurfaceColor))
                        e.Graphics.FillRectangle(fill, bounds);
                    Rectangle textBounds = Rectangle.Inflate(bounds, -8, 0);
                    TextRenderer.DrawText(e.Graphics, values[index].ToString(), Font, textBounds, owner.TextColor,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                }

                if (values.Count > visibleRows)
                {
                    Rectangle track = new Rectangle(Width - ScrollbarWidth + 2, 3, ScrollbarWidth - 5, Math.Max(1, Height - 6));
                    using (SolidBrush trackFill = new SolidBrush(owner.SurfaceColor)) e.Graphics.FillRectangle(trackFill, track);
                    int thumbHeight = Math.Max(22, track.Height * visibleRows / values.Count);
                    int thumbRange = Math.Max(0, track.Height - thumbHeight);
                    int maxFirst = Math.Max(1, values.Count - visibleRows);
                    int thumbY = track.Top + (thumbRange * firstIndex / maxFirst);
                    Rectangle thumb = new Rectangle(track.Left, thumbY, track.Width, thumbHeight);
                    using (GraphicsPath path = UiShapes.RoundedRectangle(thumb, Math.Max(2, track.Width / 2)))
                    using (SolidBrush fill = new SolidBrush(owner.BorderColor)) e.Graphics.FillPath(fill, path);
                }
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                if (draggingScrollbar) SetScrollFromPoint(e.Y);
                else if (e.X < Width - ScrollbarWidth)
                {
                    int row = (e.Y - 1) / RowHeight;
                    int next = e.Y < 1 || row < 0 || row >= visibleRows ? -1 : firstIndex + row;
                    if (next >= values.Count) next = -1;
                    if (activeIndex != next) { activeIndex = next; Invalidate(); }
                }
                base.OnMouseMove(e);
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                Focus();
                if (e.Button != MouseButtons.Left) return;
                if (e.X >= Width - ScrollbarWidth && values.Count > visibleRows)
                {
                    draggingScrollbar = true;
                    Capture = true;
                    SetScrollFromPoint(e.Y);
                    return;
                }

                int row = (e.Y - 1) / RowHeight;
                int index = firstIndex + row;
                if (row >= 0 && row < visibleRows && index >= 0 && index < values.Count)
                {
                    activeIndex = index;
                    owner.SelectedIndex = index;
                    owner.ClosePopup();
                    owner.Focus();
                }
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                draggingScrollbar = false;
                Capture = false;
                base.OnMouseUp(e);
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                int next = firstIndex + (e.Delta < 0 ? 2 : -2);
                SetFirstIndex(next);
                base.OnMouseWheel(e);
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape)
                {
                    owner.ClosePopup();
                    owner.Focus();
                    e.Handled = true;
                }
                else if (e.KeyCode == Keys.Enter)
                {
                    if (activeIndex >= 0 && activeIndex < values.Count) owner.SelectedIndex = activeIndex;
                    owner.ClosePopup();
                    owner.Focus();
                    e.Handled = true;
                }
                else if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)
                {
                    int direction = e.KeyCode == Keys.Down ? 1 : -1;
                    activeIndex = Math.Max(0, Math.Min(values.Count - 1, activeIndex + direction));
                    if (activeIndex < firstIndex) SetFirstIndex(activeIndex);
                    if (activeIndex >= firstIndex + visibleRows) SetFirstIndex(activeIndex - visibleRows + 1);
                    Invalidate();
                    e.Handled = true;
                }
                else base.OnKeyDown(e);
            }

            private void SetScrollFromPoint(int y)
            {
                int trackHeight = Math.Max(1, Height - 6);
                int thumbHeight = Math.Max(22, trackHeight * visibleRows / values.Count);
                int thumbRange = Math.Max(1, trackHeight - thumbHeight);
                int relative = Math.Max(0, Math.Min(thumbRange, y - 3 - thumbHeight / 2));
                int maxFirst = Math.Max(0, values.Count - visibleRows);
                SetFirstIndex(relative * maxFirst / thumbRange);
            }

            private void SetFirstIndex(int value)
            {
                int next = Math.Max(0, Math.Min(Math.Max(0, values.Count - visibleRows), value));
                if (firstIndex == next) return;
                firstIndex = next;
                Invalidate();
            }
        }

        private sealed class ComboPopup : ToolStripDropDown
        {
            public ComboPopup()
            {
                AutoClose = true;
                AutoSize = false;
                DropShadowEnabled = false;
                Padding = new Padding(1);
                Margin = Padding.Empty;
                RenderMode = ToolStripRenderMode.Professional;
                Renderer = new ToolStripProfessionalRenderer(new ZapretColorTable());
            }
        }

        private readonly List<object> items = new List<object>();
        private int selectedIndex = -1;
        private bool hovering;
        private ComboPopup popup;
        private PopupListControl popupList;

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string applicationName, string idList);

        public Color SurfaceColor { get; set; }
        public Color BorderColor { get; set; }
        public Color ArrowColor { get; set; }
        public Color SelectionColor { get; set; }
        public Color TextColor { get; set; }
        public List<object> Items { get { return items; } }
        public event EventHandler SelectedIndexChanged;

        public int SelectedIndex
        {
            get { return selectedIndex; }
            set
            {
                int next = value >= 0 && value < items.Count ? value : -1;
                if (selectedIndex == next) return;
                selectedIndex = next;
                Invalidate();
                EventHandler changed = SelectedIndexChanged;
                if (changed != null) changed(this, EventArgs.Empty);
            }
        }

        public object SelectedItem
        {
            get { return selectedIndex >= 0 && selectedIndex < items.Count ? items[selectedIndex] : null; }
            set
            {
                int index = items.FindIndex(item => Object.ReferenceEquals(item, value) || Object.Equals(item, value));
                SelectedIndex = index;
            }
        }

        public DarkComboBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = true;
            Cursor = Cursors.Hand;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Parent == null ? SurfaceColor : Parent.BackColor);
            Rectangle bounds = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = UiShapes.RoundedRectangle(bounds, 7))
            using (SolidBrush fill = new SolidBrush(SurfaceColor))
            using (Pen border = new Pen(BorderColor, 1F))
            {
                e.Graphics.FillPath(fill, path);
                if (hovering && Enabled)
                {
                    using (SolidBrush hover = new SolidBrush(Color.FromArgb(12, Color.White)))
                        e.Graphics.FillPath(hover, path);
                }
                if(DrawArrowPanel){var saved=e.Graphics.Save();e.Graphics.SetClip(path);using(var arrowFill=new SolidBrush(BorderColor))e.Graphics.FillRectangle(arrowFill,Width-32,0,32,Height);e.Graphics.Restore(saved);}                e.Graphics.DrawPath(border, path);
            }

            int arrowWidth = Math.Min(Math.Max(22, Height - 4), Math.Max(0, Width - 8));
            float centerX = Width - arrowWidth / 2F - 2F;
            float centerY = Height / 2F + 1F;
            using (Pen arrow = new Pen(Enabled ? ArrowColor : Color.FromArgb(120, ArrowColor), 1.5F))
            {
                arrow.StartCap = LineCap.Round;
                arrow.EndCap = LineCap.Round;
                e.Graphics.DrawLines(arrow, new PointF[]
                {
                    new PointF(centerX - 3.5F, centerY - 1.5F),
                    new PointF(centerX, centerY + 2F),
                    new PointF(centerX + 3.5F, centerY - 1.5F)
                });
            }

            object selected = SelectedItem;
            if (selected != null)
            {
                Rectangle textBounds = new Rectangle(9, 1, Math.Max(0, Width - arrowWidth - 15), Height - 2);
                TextRenderer.DrawText(e.Graphics, selected.ToString(), Font, textBounds, Enabled ? TextColor : SystemColors.GrayText,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hovering = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hovering = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && Enabled)
            {
                Focus();
                OpenPopup();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.F4 || (e.Alt && e.KeyCode == Keys.Down) || e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                OpenPopup();
                e.Handled = true;
                return;
            }
            if ((e.KeyCode == Keys.Down || e.KeyCode == Keys.Up) && items.Count > 0)
            {
                int direction = e.KeyCode == Keys.Down ? 1 : -1;
                SelectedIndex = selectedIndex < 0 ? 0 : (selectedIndex + direction + items.Count) % items.Count;
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }

        private void OpenPopup()
        {
            if (!Enabled || items.Count == 0 || Width < 30 || Height < 10) return;
            ClosePopup();

            int rowHeight = 25;
            int visibleRows = Math.Min(items.Count, 9);
            int popupHeight = visibleRows * rowHeight + 2;
            popup = new ComboPopup();
            popup.BackColor = BorderColor;
            popup.Size = new Size(Width, popupHeight);
            popup.Font = Font;

            popupList = new PopupListControl(this, items, selectedIndex, visibleRows);
            popupList.Size = new Size(Math.Max(40, Width - 2), popupHeight - 2);
            ToolStripControlHost host = new ToolStripControlHost(popupList);
            host.AutoSize = false;
            host.Margin = Padding.Empty;
            host.Padding = Padding.Empty;
            host.Size = popupList.Size;
            popup.Items.Add(host);
            popup.Closed += delegate { Invalidate(); };
            popup.Show(this, new Point(0, Height));
            popupList.Focus();
        }

        private void ClosePopup()
        {
            if (popup != null)
            {
                ComboPopup old = popup;
                popup = null;
                popupList = null;
                old.Close();
                old.Dispose();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) ClosePopup();
            base.Dispose(disposing);
        }
    }

    internal sealed class ZapretColorTable : ProfessionalColorTable
    {
        private static readonly Color Surface = Color.FromArgb(43, 43, 43);
        private static readonly Color Hover = Color.FromArgb(54, 57, 62);
        private static readonly Color Border = Color.FromArgb(58, 58, 58);

        public override Color ToolStripDropDownBackground { get { return Surface; } }
        public override Color MenuStripGradientBegin { get { return Surface; } }
        public override Color MenuStripGradientEnd { get { return Surface; } }
        public override Color ImageMarginGradientBegin { get { return Surface; } }
        public override Color ImageMarginGradientMiddle { get { return Surface; } }
        public override Color ImageMarginGradientEnd { get { return Surface; } }
        public override Color MenuItemSelected { get { return Hover; } }
        public override Color MenuItemBorder { get { return Border; } }
        public override Color MenuBorder { get { return Border; } }
        public override Color SeparatorDark { get { return Border; } }
        public override Color SeparatorLight { get { return Surface; } }
    }

    internal sealed partial class MainForm : Form
    {
        private static Color BackgroundColor = Color.FromArgb(30, 30, 30);
        private static Color CardColor = Color.FromArgb(43, 43, 43);
        private static Color CardAltColor = Color.FromArgb(30, 30, 30);
        private static Color BorderColor = Color.FromArgb(58, 58, 58);
        private static Color TextColor = Color.FromArgb(235, 236, 239);
        private static Color MutedColor = Color.FromArgb(164, 167, 173);
        private static Color AccentColor = Color.FromArgb(51, 144, 236);
        private static Color WarningColor = Color.FromArgb(211, 169, 94);

        private readonly string root;
        private string binaryPath { get { return BundleSetup.EnginePath(root); } }
        private readonly List<Strategy> strategies;
        private readonly DarkComboBox strategyBox;
        private readonly Label statusLabel;
        private readonly Label statusDetailLabel;
        private readonly Label serviceLabel;
        private readonly Button startButton;
        private readonly Button stopButton;
        private readonly DarkComboBox gameModeBox;
        private readonly TextBox tcpRangeBox;
        private readonly TextBox udpRangeBox;
        private readonly DarkComboBox ipsetModeBox;
        private readonly DarkComboBox discordFakeBox;
        private readonly DarkComboBox gameFakeBox;
        private readonly TelegramCheckBox updatesCheckBox;
        private readonly Label gameSaveStatusLabel = new Label();
        private readonly Label gameApplyHintLabel = new Label();
        private readonly Label updateStatusLabel = new Label();
        private readonly Label updatePreferenceLabel = new Label();
        private readonly Button saveGameButton = new RoundedButton();
        private bool loadingSettings;
        private bool gameSavePending;
        private string[] pendingGameSettings;
        private string savedGameMode;
        private string savedGameTcp;
        private string savedGameUdp;
        private bool appUpdateChecksEnabled;
        private bool pendingUpdatePreference;
        private bool updateCheckRunning;
        private bool updateCheckManualRequest;
        private string lastNotifiedVersion;
        private readonly RichTextBox logBox;
        private readonly NotifyIcon trayIcon;
        private readonly System.Windows.Forms.Timer refreshTimer;
        private Process elevatedProcess;
        private string elevatedResultPath;
        private string elevatedAction;
        private bool allowClose;
        private bool closeAfterStop;
        private bool stopAfterStart;
        private bool exitRequested;
        private bool startInTray;
        private static readonly int ShowExistingMessage=UnifiedEntry.WindowMessage;
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int RegisterWindowMessage(string name);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int valueSize);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string applicationName, string idList);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr iconHandle);

        public MainForm() : this(FindBundleRoot(), true) { }

        internal MainForm(string bundleRoot, bool checkUpdatesOnShown):this(bundleRoot,checkUpdatesOnShown,false){}
        internal MainForm(string bundleRoot, bool checkUpdatesOnShown,bool hiddenStart)
        {
            startInTray=hiddenStart;
            root = Path.GetFullPath(bundleRoot);
            strategies = DiscoverStrategies(root);

            Text = "Zapret + TG WS Proxy";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(480, 650);
            Size = new Size(490, 740);
            BackColor = BackgroundColor;
            ForeColor = TextColor;
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular);
            Icon = CreateZapretIcon();

            strategyBox = new DarkComboBox();
            statusLabel = new Label();
            statusDetailLabel = new Label();
            serviceLabel = new Label();
            startButton = new RoundedButton();
            stopButton = new RoundedButton();
            gameModeBox = new DarkComboBox();
            tcpRangeBox = new TextBox();
            udpRangeBox = new TextBox();
            ipsetModeBox = new DarkComboBox();
            discordFakeBox = new DarkComboBox();
            gameFakeBox = new DarkComboBox();
            updatesCheckBox = new TelegramCheckBox();
            logBox = new RichTextBox();
            refreshTimer = new System.Windows.Forms.Timer();
            StyleComboBox(strategyBox);
            StyleComboBox(gameModeBox);
            StyleComboBox(ipsetModeBox);
            StyleComboBox(discordFakeBox);
            StyleComboBox(gameFakeBox);
            RoundNativeControl(tcpRangeBox, 6);
            RoundNativeControl(udpRangeBox, 6);
            updatesCheckBox.FlatStyle = FlatStyle.Flat;
            updatesCheckBox.UseVisualStyleBackColor = false;
            updatesCheckBox.BackColor = CardColor;
            updatesCheckBox.FieldColor = CardAltColor;
            updatesCheckBox.Accent = AccentColor;
            updatesCheckBox.LineColor = BorderColor;
            updatesCheckBox.ForeColor = TextColor;

            BuildWindow();
            LoadSettings();
            Shown += delegate
            {
                ApplyDarkControlTheme(this);
                if (checkUpdatesOnShown && appUpdateChecksEnabled) StartUpdateCheck(true);
            };

            ContextMenuStrip trayMenu = new ContextMenuStrip();
            trayMenu.BackColor = CardColor;
            trayMenu.ForeColor = TextColor;
            trayMenu.Renderer = new ToolStripProfessionalRenderer(new ZapretColorTable());
            trayMenu.ShowImageMargin = false;
            trayMenu.Items.Add("Открыть Zapret", null, delegate { ShowWindow(); });
            trayMenu.Items.Add("Включить движок", null, delegate { StartSelectedStrategy(); });
            trayMenu.Items.Add("Остановить движок", null, delegate { StopEngine(); });
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("Настройки Telegram", null, delegate { ShowWindow(); OpenTelegramSettings(); });
            trayMenu.Items.Add("Открыть в Telegram",null,delegate{try{OpenEmbeddedTelegram();}catch(Exception ex){TrayNotice(ex.Message);}});
            trayMenu.Items.Add("Скопировать ссылку",null,delegate{try{CopyEmbeddedTelegram();TrayNotice("Ссылка скопирована.");}catch(Exception ex){TrayNotice(ex.Message);}});
            trayMenu.Items.Add("Журнал Telegram",null,delegate{ShowWindow();OpenTelegramLog();});
            trayMenu.Items.Add("Перезапустить Telegram", null, delegate { NativeProxy.Send("restart"); });
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("Закрыть приложение", null, delegate { ExitApplication(); });

            trayIcon = new NotifyIcon();
            trayIcon.Icon = Icon;
            trayIcon.Text = "Zapret + TG WS Proxy";
            trayIcon.ContextMenuStrip = trayMenu;
            trayIcon.Visible = true;
            trayIcon.MouseClick += delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left)ShowWindow();};

            refreshTimer.Interval = 2000;
            refreshTimer.Tick += delegate { RefreshStatus(); };
            refreshTimer.Tick += delegate { SaveOperationResult(); };
            refreshTimer.Start();
            RefreshStatus();
            Shown += delegate { CheckBundleAtStartup(); };
            FormClosed += delegate { NativeProxy.Shutdown(); trayIcon.Visible = false; trayIcon.Dispose(); };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int enabled = 1;
                DwmSetWindowAttribute(Handle, 20, ref enabled, sizeof(int));
                int captionColor = BackgroundColor.R | (BackgroundColor.G << 8) | (BackgroundColor.B << 16);
                DwmSetWindowAttribute(Handle, 35, ref captionColor, sizeof(int));
                int textColor = TextColor.R | (TextColor.G << 8) | (TextColor.B << 16);
                DwmSetWindowAttribute(Handle, 36, ref textColor, sizeof(int));
                int borderColor = BackgroundColor.R | (BackgroundColor.G << 8) | (BackgroundColor.B << 16);
                DwmSetWindowAttribute(Handle, 34, ref borderColor, sizeof(int));
                int rounded = 2;
                DwmSetWindowAttribute(Handle, 33, ref rounded, sizeof(int));
            }
            catch { }
        }

        private void BuildWindow()
        {
            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 64;
            header.BackColor = BackgroundColor;
            header.Padding = new Padding(18, 6, 18, 6);

            TableLayoutPanel headerLayout = new TableLayoutPanel();
            headerLayout.Dock = DockStyle.Fill;
            headerLayout.BackColor = BackgroundColor;
            headerLayout.Margin = Padding.Empty;
            headerLayout.ColumnCount = 2;
            headerLayout.RowCount = 2;
            headerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            headerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            headerLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 65));
            headerLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 35));
            header.Controls.Add(headerLayout);

            Label title = new Label();
            title.Text = "Zapret + TG";
            title.Font = new Font("Segoe UI Semibold", 18F, FontStyle.Bold);
            title.ForeColor = TextColor;
            title.AutoSize = true;
            title.Anchor = AnchorStyles.Left;
            title.Margin = new Padding(0, 0, 12, 0);
            headerLayout.Controls.Add(title, 0, 0);

            Label subtitle = new Label();
            string version = ReadBundleVersion(root);
            subtitle.Text = "Настольное управление Flowseal Zapret" + (version.Length > 0 ? " " + version : "");
            subtitle.Font = new Font("Segoe UI", 8.5F);
            subtitle.ForeColor = MutedColor;
            subtitle.AutoSize = false;
            subtitle.AutoEllipsis = true;
            subtitle.Dock = DockStyle.Fill;
            subtitle.Margin = Padding.Empty;
            subtitle.TextAlign = ContentAlignment.MiddleLeft;
            headerLayout.Controls.Add(subtitle, 0, 1);
            headerLayout.SetColumnSpan(subtitle, 2);

            statusLabel.Text = "Проверка состояния…";
            statusLabel.Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold);
            statusLabel.ForeColor = WarningColor;
            statusLabel.AutoSize = false;
            statusLabel.Dock = DockStyle.Fill;
            statusLabel.Margin = Padding.Empty;
            statusLabel.TextAlign = ContentAlignment.MiddleRight;
            headerLayout.Controls.Add(statusLabel, 1, 0);

            Panel navigation = new Panel();
            navigation.Dock = DockStyle.Top;
            navigation.Height = 38;
            navigation.BackColor = BackgroundColor;

            Panel pageHost = new Panel();
            pageHost.Dock = DockStyle.Fill;
            pageHost.BackColor = BackgroundColor;

            Panel[] pages = new Panel[] { BuildControlPage(), BuildSettingsPage(), BuildToolsPage(), BuildTelegramPage() };
            string[] pageNames = new string[] { "Управление", "Параметры", "Диагностика", "Telegram" };
            Button[] navigationButtons = new Button[pageNames.Length];
            for (int i = 0; i < pages.Length; i++)
            {
                pages[i].Dock = DockStyle.Fill;
                pages[i].Visible = false;
                pageHost.Controls.Add(pages[i]);

                Button button = new RoundedButton();
                button.Text = pageNames[i];
                StyleButton(button, CardAltColor, TextColor);
                button.Location = new Point(10 + i * 113, 4);
                button.Size = new Size(108, 28);
                navigation.Controls.Add(button);
                navigationButtons[i] = button;
            }

            Action<int> selectPage = delegate(int selectedIndex)
            {
                for (int i = 0; i < pages.Length; i++)
                {
                    pages[i].Visible = i == selectedIndex;
                    if (i == selectedIndex) pages[i].BringToFront();
                    navigationButtons[i].BackColor = i == selectedIndex ? AccentColor : CardAltColor;
                    navigationButtons[i].Invalidate();
                }
            };
            for (int i = 0; i < navigationButtons.Length; i++)
            {
                int index = i;
                navigationButtons[i].Click += delegate { selectPage(index); if(index==3)ShowTelegramPage(telegramSettings);if(index==2)CloseTelegramLog(); };
            }
            selectMainTelegramPage = delegate { selectPage(3); };
            selectMainDiagnosticsPage = delegate { selectPage(2); };
            selectPage(0);

            Controls.Add(pageHost);
            Controls.Add(navigation);
            Controls.Add(header);
        }

        private static System.Drawing.Icon CreateZapretIcon()
        {
            try
            {
                using (System.Drawing.Icon embedded = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location))
                {
                    if (embedded != null) return (System.Drawing.Icon)embedded.Clone();
                }
            }
            catch { }

            using (Bitmap bitmap = new Bitmap(32, 32))
            using (Graphics graphics = Graphics.FromImage(bitmap))
            using (SolidBrush fill = new SolidBrush(AccentColor))
            using (Font glyph = new Font("Segoe UI Semibold", 17F, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.Clear(Color.Transparent);
                graphics.FillEllipse(fill, 1, 1, 30, 30);
                TextRenderer.DrawText(graphics, "Z", glyph, new Rectangle(1, 1, 30, 30), TextColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                IntPtr handle = bitmap.GetHicon();
                try
                {
                    using (System.Drawing.Icon icon = System.Drawing.Icon.FromHandle(handle)) return (System.Drawing.Icon)icon.Clone();
                }
                finally { DestroyIcon(handle); }
            }
        }

        private static void ApplyDarkControlTheme(Control parent)
        {
            foreach (Control control in parent.Controls)
            {
                if (control is Panel || control is ComboBox || control is TextBox || control is RichTextBox || control is TabControl)
                {
                    EventHandler applyTheme = delegate
                    {
                        try { SetWindowTheme(control.Handle, "DarkMode_Explorer", null); }
                        catch { }
                    };
                    control.HandleCreated += applyTheme;
                    if (control.IsHandleCreated) applyTheme(control, EventArgs.Empty);
                }
                if (control.HasChildren) ApplyDarkControlTheme(control);
            }
        }

        private static void RoundNativeControl(Control control, int radius)
        {
            EventHandler updateRegion = delegate
            {
                if (control.Width < 2 || control.Height < 2) return;
                using (GraphicsPath path = UiShapes.RoundedRectangle(new Rectangle(0, 0, control.Width - 1, control.Height - 1), radius))
                {
                    Region old = control.Region;
                    control.Region = new Region(path);
                    if (old != null) old.Dispose();
                }
            };
            control.Resize += updateRegion;
            control.HandleCreated += updateRegion;
            if (control.IsHandleCreated) updateRegion(control, EventArgs.Empty);
        }

        private Panel BuildControlPage()
        {
            Panel page = MakePage();
            Panel flow = MakeScrollPanel();

            Panel connection = MakeCard(164);
            connection.Location = new Point(12, 10);
            Label cardTitle = MakeLabel("Подключение", 11F, true);
            cardTitle.Location = new Point(16, 9);
            connection.Controls.Add(cardTitle);

            statusDetailLabel.Text = "Движок перехватывает трафик только пока он запущен.";
            statusDetailLabel.ForeColor = MutedColor;
            statusDetailLabel.Location = new Point(16, 32);
            statusDetailLabel.Size = new Size(420, 28);
            statusDetailLabel.AutoSize = false;
            connection.Controls.Add(statusDetailLabel);

            Label strategyCaption = MakeLabel("Стратегия", 8.5F, true);
            strategyCaption.Location = new Point(16, 61);
            strategyCaption.AutoSize = true;
            connection.Controls.Add(strategyCaption);

            strategyBox.Location = new Point(16, 79);
            strategyBox.Size = new Size(420, 28);
            strategyBox.Font = Font;
            strategyBox.BackColor = CardAltColor;
            strategyBox.ForeColor = TextColor;
            foreach (Strategy strategy in strategies) strategyBox.Items.Add(strategy);
            if (strategyBox.Items.Count > 0) strategyBox.SelectedIndex = 0;
            strategyBox.SelectedIndexChanged += delegate { SaveSelectedStrategy(); };
            connection.Controls.Add(strategyBox);

            TableLayoutPanel buttons = new TableLayoutPanel();
            buttons.Location = new Point(12, 115);buttons.Size = new Size(224, 36);buttons.BackColor=CardColor;
            buttons.ColumnCount=2;buttons.RowCount=1;buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            startButton.Text="Включить";StyleButton(startButton,AccentColor,TextColor);startButton.Margin=new Padding(4);startButton.Dock=DockStyle.Fill;startButton.Click+=delegate{StartSelectedStrategy();};buttons.Controls.Add(startButton,0,0);
            stopButton.Text="Остановить";StyleButton(stopButton,CardAltColor,TextColor);stopButton.Margin=new Padding(4);stopButton.Dock=DockStyle.Fill;stopButton.Click+=delegate{StopEngine();};buttons.Controls.Add(stopButton,1,0);            connection.Controls.Add(buttons);

            connection.Resize += delegate
            {
                int width = Math.Max(280, connection.ClientSize.Width - 32);
                statusDetailLabel.Width = width;
                strategyBox.Width = width;
            };
            flow.Controls.Add(connection);

            Panel service = MakeCard(110);
            service.Location = new Point(12, 188);
            Label serviceTitle = MakeLabel("Автозапуск Windows", 11F, true);
            serviceTitle.Location = new Point(16, 10);
            service.Controls.Add(serviceTitle);

            serviceLabel.Text = "Состояние службы проверяется автоматически.";
            serviceLabel.ForeColor = MutedColor;
            serviceLabel.Location = new Point(16, 34);
            serviceLabel.Size = new Size(420, 20);
            serviceLabel.AutoSize = false;
            serviceLabel.AutoEllipsis = true;
            service.Controls.Add(serviceLabel);

            Button install = new RoundedButton();
            install.Text = "Установить автозапуск";
            StyleButton(install, CardAltColor, TextColor);
            install.Location = new Point(16, 66);
            install.Size = new Size(142, 28);
            install.Click += delegate { InstallService(); };
            service.Controls.Add(install);

            Button remove = new RoundedButton();
            remove.Text = "Удалить автозапуск";
            StyleButton(remove, CardAltColor, TextColor);
            remove.Location = new Point(166, 66);
            remove.Size = new Size(118, 28);
            remove.Click += delegate { RemoveService(); };
            service.Controls.Add(remove);

            Action arrangeService=delegate{int width=(service.ClientSize.Width-42)/2;install.SetBounds(16,66,width,28);remove.SetBounds(26+width,66,width,28);serviceLabel.Width=service.ClientSize.Width-32;};
            service.Resize += delegate {arrangeService();};arrangeService();
            flow.Controls.Add(service);

            Panel files = MakeCard(116);
            files.Location = new Point(12, 312);
            Label filesTitle = MakeLabel("Файлы и списки", 11F, true);
            filesTitle.Location = new Point(16, 9);
            files.Controls.Add(filesTitle);

            AddCompactButton(files, "Домены", 16, 36, 194, delegate { OpenPath(Path.Combine(root, "lists", "list-general-user.txt")); });
            AddCompactButton(files, "Исключения", 220, 36, 194, delegate { OpenPath(Path.Combine(root, "lists", "list-exclude-user.txt")); });
            AddCompactButton(files, "IP-список", 16, 72, 194, delegate { OpenIpSetFile(); });
            AddCompactButton(files, "Папка Zapret", 220, 72, 194, delegate { OpenApplicationFolder(); });
            Action arrangeFiles=delegate{
                int width=(files.ClientSize.Width-42)/2;
                Button[] fileButtons=files.Controls.OfType<Button>().ToArray();
                for(int i=0;i<fileButtons.Length;i++)fileButtons[i].SetBounds(16+(i%2)*(width+10),36+(i/2)*36,width,28);
            };
            files.Resize+=delegate{arrangeFiles();};arrangeFiles();
            flow.Controls.Add(files);

            page.Controls.Add(flow);
            return page;
        }

        private Panel BuildSettingsPage()
        {
            Panel page = MakePage();
            Panel flow = MakeScrollPanel();

            Panel game = MakeCard(278);
            game.Location = new Point(12, 10);
            Label title = MakeLabel("Фильтр игр", 11F, true);
            title.Location = new Point(16, 10);
            game.Controls.Add(title);

            Label help = MakeLabel("Выберите протоколы и порты для игрового фильтра.", 8F, false);
            help.ForeColor = MutedColor;
            help.Location = new Point(16, 33);
            help.Size = new Size(420, 20);
            help.AutoSize = false;
            game.Controls.Add(help);

            Label modeLabel = MakeLabel("Режим", 8F, true);
            modeLabel.Location = new Point(16, 59);
            modeLabel.AutoSize = true;
            game.Controls.Add(modeLabel);

            gameModeBox.Items.AddRange(new object[] { "Выключен", "TCP и UDP", "Только TCP", "Только UDP" });
            gameModeBox.Location = new Point(16, 76);
            gameModeBox.Size = new Size(220, 27);
            gameModeBox.BackColor = CardAltColor;
            gameModeBox.ForeColor = TextColor;
            game.Controls.Add(gameModeBox);

            Label tcpLabel = MakeLabel("Порты TCP", 8F, true);
            tcpLabel.Location = new Point(16, 110);
            tcpLabel.AutoSize = true;
            game.Controls.Add(tcpLabel);
            tcpRangeBox.Location = new Point(16, 128);
            tcpRangeBox.Size = new Size(195, 26);
            tcpRangeBox.BackColor = CardAltColor;
            tcpRangeBox.ForeColor = TextColor;
            tcpRangeBox.BorderStyle = BorderStyle.None;
            game.Controls.Add(tcpRangeBox);

            Label udpLabel = MakeLabel("Порты UDP", 8F, true);
            udpLabel.Location = new Point(222, 110);
            udpLabel.AutoSize = true;
            game.Controls.Add(udpLabel);
            udpRangeBox.Location = new Point(222, 128);
            udpRangeBox.Size = new Size(195, 26);
            udpRangeBox.BackColor = CardAltColor;
            udpRangeBox.ForeColor = TextColor;
            udpRangeBox.BorderStyle = BorderStyle.None;
            game.Controls.Add(udpRangeBox);

            saveGameButton.Text = "Сохранить";
            StyleButton(saveGameButton, AccentColor, TextColor);
            saveGameButton.Location = new Point(16, 162);
            saveGameButton.Size = new Size(104, 28);
            saveGameButton.Click += delegate { SaveGameFilter(); };
            game.Controls.Add(saveGameButton);
            gameSaveStatusLabel.Location = new Point(16, 198);
            gameSaveStatusLabel.Size = new Size(380, 18);
            gameSaveStatusLabel.ForeColor = MutedColor;
            game.Controls.Add(gameSaveStatusLabel);
            gameApplyHintLabel.Location = new Point(16, 220);
            gameApplyHintLabel.Size = new Size(380, 46);
            gameApplyHintLabel.ForeColor = MutedColor;
            gameApplyHintLabel.Visible = false;
            gameModeBox.SelectedIndexChanged += delegate { UpdateGameEditState(); };
            tcpRangeBox.TextChanged += delegate { UpdateGameEditState(); };
            udpRangeBox.TextChanged += delegate { UpdateGameEditState(); };
            Action layoutGame = delegate
            {
                int innerWidth = Math.Max(300, game.ClientSize.Width - 32);
                help.Width = innerWidth;
                gameModeBox.Width = Math.Min(240, innerWidth);
                int fieldWidth = Math.Max(120, (innerWidth - 10) / 2);
                tcpRangeBox.Width = fieldWidth;
                udpLabel.Left = 16 + fieldWidth + 10;
                udpRangeBox.Left = udpLabel.Left;
                udpRangeBox.Width = fieldWidth;
                gameSaveStatusLabel.Width = innerWidth;
                gameApplyHintLabel.Width = innerWidth;
                gameApplyHintLabel.Height = Math.Max(30, TextRenderer.MeasureText(gameApplyHintLabel.Text,
                    gameApplyHintLabel.Font, new Size(innerWidth, Int32.MaxValue), TextFormatFlags.WordBreak).Height + 4);
                game.Height = gameSaveStatusLabel.Bottom + 16;
            };
            game.Resize += delegate { layoutGame(); };
            gameApplyHintLabel.TextChanged += delegate { layoutGame(); };
            layoutGame();
            flow.Controls.Add(game);

            Panel ipset = MakeCard(204);
            ipset.Location = new Point(12, 222);
            Label ipTitle = MakeLabel("Фильтр по IP-списку", 11F, true);
            ipTitle.Location = new Point(16, 10);
            ipset.Controls.Add(ipTitle);

            Label ipHelp = MakeLabel("Файл lists\\ipset-all.txt · одна сеть или CIDR на строку.\r\nРежим «Список» использует этот файл.", 8F, false);
            ipHelp.ForeColor = MutedColor;
            ipHelp.Location = new Point(16, 34);
            ipHelp.Size = new Size(420, 32);
            ipHelp.AutoSize = false;
            ipset.Controls.Add(ipHelp);

            Label ipModeLabel = MakeLabel("Режим", 8F, true);
            ipModeLabel.Location = new Point(16, 69);
            ipset.Controls.Add(ipModeLabel);
            ipsetModeBox.Items.AddRange(new object[] { "Список", "Без фильтра", "Любой IP" });
            ipsetModeBox.Location = new Point(16, 86);
            ipsetModeBox.Size = new Size(210, 27);
            ipsetModeBox.BackColor = CardAltColor;
            ipsetModeBox.ForeColor = TextColor;
            ipset.Controls.Add(ipsetModeBox);

            Button saveIp = new RoundedButton();
            saveIp.Text = "Применить";
            StyleButton(saveIp, CardAltColor, TextColor);
            saveIp.Location = new Point(238, 86);
            saveIp.Size = new Size(96, 28);
            saveIp.Click += delegate { SaveIpSetMode(); };
            ipset.Controls.Add(saveIp);

            Button openIpSet = new RoundedButton();
            openIpSet.Text = "Открыть IP-список";
            StyleButton(openIpSet, CardAltColor, TextColor);
            openIpSet.Location = new Point(16, 121);
            openIpSet.Size = new Size(148, 28);
            openIpSet.Click += delegate { OpenIpSetFile(); };
            ipset.Controls.Add(openIpSet);

            Label ipEditHint = MakeLabel("После правки перезапустите движок.\r\n«Обновить IP-список» сохраняет прежний файл в .backup.", 8F, false);
            ipEditHint.ForeColor = MutedColor;
            ipEditHint.Location = new Point(16, 155);
            ipEditHint.Size = new Size(420, 42);
            ipEditHint.AutoSize = false;
            ipset.Controls.Add(ipEditHint);
            ipset.Resize += delegate
            {
                int width = Math.Max(300, ipset.ClientSize.Width - 32);
                ipHelp.Width = width;
                ipEditHint.Width = width;
            };
            flow.Controls.Add(ipset);

            Panel ui=BuildInterfaceSettings(flow);
            Panel updates = MakeCard(102);
            updates.Location = new Point(12, 440);
            Label updateTitle = MakeLabel("Обновления", 10.5F, true);
            updateTitle.Location = new Point(16, 8);
            updates.Controls.Add(updateTitle);
            updatesCheckBox.Text = "Проверять обновления при запуске приложения";
            updatesCheckBox.ForeColor = TextColor;
            updatesCheckBox.BackColor = CardColor;
            updatesCheckBox.Location = new Point(16, 29);
            updatesCheckBox.Size = new Size(400, 26);
            updatesCheckBox.Font = new Font("Segoe UI",9.5F);
            updates.Controls.Add(updatesCheckBox);

            AddCompactButton(updates, "Обновить Zapret", 16, 60, 194, delegate { CheckForUpdates(); });
            AddCompactButton(updates,"Обновить TG WS Proxy",220,60,194,delegate{UpdateEmbeddedTelegram();});
            updatesCheckBox.CheckedChanged += delegate
            {
                if (!loadingSettings) SaveUpdatePreference();
            };
            updates.Resize += delegate
            {
                int width = Math.Max(280, updates.ClientSize.Width - 32);
                updatesCheckBox.Width = width;
                Button[] updateButtons=updates.Controls.OfType<Button>().ToArray();int buttonWidth=(updates.ClientSize.Width-42)/2;
                for(int i=0;i<updateButtons.Length;i++)updateButtons[i].SetBounds(16+i*(buttonWidth+10),60,buttonWidth,28);
            };
            flow.Controls.Add(updates);

            Panel appStartup=MakeCard(78);
            var appStartupTitle=MakeLabel("Запуск Windows",10.5F,true);appStartupTitle.Location=new Point(16,10);appStartup.Controls.Add(appStartupTitle);
            TgCheck(appStartup,"autostart","Автозапуск при включении компьютера",38,"label.autostart");
            tgFlags["autostart"].Click+=delegate{SaveApplicationAutostart();};flow.Controls.Add(appStartup);

            Panel fakes = MakeCard(204);
            fakes.Location = new Point(12, 616);
            Label fakeTitle = MakeLabel("Шаблоны поддельных пакетов", 11F, true);
            fakeTitle.Location = new Point(16, 9);
            fakes.Controls.Add(fakeTitle);
            Label fakeHelp = MakeLabel("Выбор сохраняется для следующего запуска.\r\nПеред заменой остановите движок.", 8F, false);
            fakeHelp.ForeColor = MutedColor;
            fakeHelp.Location = new Point(16, 31);
            fakeHelp.Size = new Size(420, 28);
            fakeHelp.AutoSize = false;
            fakes.Controls.Add(fakeHelp);

            Label discordFakeLabel = MakeLabel("Discord UDP", 8F, true);
            discordFakeLabel.Location = new Point(16, 62);
            discordFakeLabel.AutoSize = true;
            fakes.Controls.Add(discordFakeLabel);
            SetupFakeCombo(discordFakeBox, new Point(16, 79), 250);
            fakes.Controls.Add(discordFakeBox);

            Label gameFakeLabel = MakeLabel("Игры UDP", 8F, true);
            gameFakeLabel.Location = new Point(16, 111);
            gameFakeLabel.AutoSize = true;
            fakes.Controls.Add(gameFakeLabel);
            SetupFakeCombo(gameFakeBox, new Point(16, 128), 250);
            fakes.Controls.Add(gameFakeBox);

            Button saveFakes = new RoundedButton();
            saveFakes.Text = "Применить";
            StyleButton(saveFakes, CardAltColor, TextColor);
            saveFakes.Location = new Point(16, 165);
            saveFakes.Size = new Size(102, 27);
            saveFakes.Click += delegate { SaveFakeReplacements(); };
            fakes.Controls.Add(saveFakes);

            Button restoreFakes = new RoundedButton();
            restoreFakes.Text = "Восстановить";
            StyleButton(restoreFakes, CardAltColor, TextColor);
            restoreFakes.Location = new Point(128, 165);
            restoreFakes.Size = new Size(112, 27);
            restoreFakes.Click += delegate { RestoreFakeReplacements(); };
            fakes.Controls.Add(restoreFakes);
            fakes.Resize += delegate
            {
                int width = Math.Max(280, Math.Min(300, fakes.ClientSize.Width - 32));
                fakeHelp.Width = Math.Max(280, fakes.ClientSize.Width - 32);
                discordFakeBox.Width = width;
                gameFakeBox.Width = width;
            };
            flow.Controls.Add(fakes);
            flow.AutoScrollMargin = new Size(0, 16);
            Action arrangeSettings = delegate
            {

                ipset.Top = game.Bottom + 14;
                fakes.Top = ipset.Bottom + 14;
                ui.Top=fakes.Bottom+14;
                updates.Top = ui.Bottom + 14;
                appStartup.Top=updates.Bottom+14;
            };
            game.SizeChanged += delegate { arrangeSettings(); };
            flow.Resize += delegate { arrangeSettings(); };
            arrangeSettings();

            page.Controls.Add(flow);
            return page;
        }

        private Panel BuildToolsPage()
        {
            Panel page = MakePage();
            diagnosticsHome=page;diagnosticsContainer=MakePage();diagnosticsContainer.Controls.Add(page);
            Panel outer = MakeScrollPanel();
            outer.AutoScrollMargin = new Size(0, 16);

            Panel checks = MakeToolsCard("Проверки", 114,
                new string[] { "Файлы и службы", "Тест стратегий" },
                new Action[] { RunDiagnostics, RunStrategyTests });
            checks.Location = new Point(12, 10);
            Button telegramLogButton=new RoundedButton();telegramLogButton.Text="Журнал Telegram";
            StyleButton(telegramLogButton,CardAltColor,TextColor);
            Action arrangeTelegramLog=delegate{telegramLogButton.SetBounds(16,74,2*((checks.ClientSize.Width-42)/2)+10,28);};
            checks.Resize+=delegate{arrangeTelegramLog();};arrangeTelegramLog();
            telegramLogButton.Click+=delegate{OpenTelegramLog();};checks.Controls.Add(telegramLogButton);
            outer.Controls.Add(checks);

            Panel maintenance = MakeToolsCard("Обновление и обслуживание", 114,
                new string[] { "Очистить кэш Discord", "Обновить IP-список", "Обновить hosts", "Откатить hosts" },
                new Action[] { ClearDiscordCache, UpdateIpSet, UpdateHosts, RestoreHosts });
            maintenance.Location = new Point(12, checks.Bottom + 14);
            outer.Controls.Add(maintenance);

            Panel logCard = MakeCard(260);
            logCard.Location = new Point(12, maintenance.Bottom + 14);
            logCard.Padding = new Padding(12, 38, 12, 12);
            Label logTitle = MakeLabel("Диагностический журнал", 11F, true);
            logTitle.Location = new Point(16, 10);
            logCard.Controls.Add(logTitle);
            logBox.Dock = DockStyle.Fill;
            logBox.ReadOnly = true;
            logBox.BackColor = CardAltColor;
            logBox.ForeColor = TextColor;
            logBox.BorderStyle = BorderStyle.None;
            logBox.Font = new Font("Consolas", 8.5F);
            logCard.Controls.Add(logBox);
            outer.Controls.Add(logCard);
            outer.Resize += delegate
            {
                logCard.Height = Math.Max(220, outer.ClientSize.Height - 256);
            };
            page.Controls.Add(outer);
            Log("Окно готово. Выберите стратегию и нажмите «Включить».");
            return diagnosticsContainer;
        }

        private Panel MakeToolsCard(string title, int height, string[] captions, Action[] actions)
        {
            Panel card = MakeCard(height);
            Label heading = MakeLabel(title, 11F, true);
            heading.Location = new Point(16, 10);
            card.Controls.Add(heading);
            Button[] buttons = new Button[captions.Length];
            for (int i = 0; i < captions.Length; i++)
            {
                Button button = new RoundedButton();
                button.Text = captions[i];
                StyleButton(button, CardAltColor, TextColor);
                Action action = actions[i];
                button.Click += delegate { action(); };
                buttons[i] = button;
                card.Controls.Add(button);
            }
            Action arrange = delegate
            {
                int width = (card.ClientSize.Width - 42) / 2;
                for (int i = 0; i < buttons.Length; i++)
                    buttons[i].Bounds = new Rectangle(16 + (i % 2) * (width + 10), 38 + (i / 2) * 36, width, 28);
            };
            card.Resize += delegate { arrange(); };
            arrange();
            return card;
        }
        private static Panel MakePage()
        {
            Panel page = new Panel();
            page.Dock = DockStyle.Fill;
            page.BackColor = BackgroundColor;
            page.ForeColor = TextColor;
            return page;
        }

        private static Panel MakeScrollPanel()
        {
            Panel panel = new HiddenScrollPanel();
            panel.Dock = DockStyle.Fill;
            panel.AutoScroll = false;
            panel.BackColor = BackgroundColor;
            panel.Resize += delegate
            {
                int width = Math.Max(420, panel.ClientSize.Width - 32);
                foreach (Control card in panel.Controls)
                {
                    card.Left = 12;
                    card.Width = width;
                }
            };
            return panel;
        }

        private static Panel MakeCard(int height)
        {
            Panel card = new RoundedCardPanel();
            card.Height = height;
            card.Width = 452;
            card.Margin = new Padding(0, 0, 0, 14);
            card.Padding = new Padding(0);
            card.BackColor = CardColor;
            ((RoundedCardPanel)card).BorderColor = BorderColor;
            card.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            return card;
        }

        private static Label MakeLabel(string value, float size, bool bold)
        {
            Label label = new Label();
            label.Text = value;
            label.Font = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", Math.Min(size, 11F), bold ? FontStyle.Bold : FontStyle.Regular);
            label.ForeColor = TextColor;
            label.AutoSize = true;
            return label;
        }

        private static void StyleButton(Button button, Color background, Color foreground)
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.BackColor = background;
            button.ForeColor = foreground;
            button.Font = new Font("Segoe UI Semibold", 8.5F, FontStyle.Bold);
            button.Cursor = Cursors.Hand;
            button.UseVisualStyleBackColor = false;
        }

        private static void StyleComboBox(DarkComboBox combo)
        {
            combo.BackColor = CardAltColor;
            combo.ForeColor = TextColor;
            combo.SurfaceColor = CardAltColor;
            combo.BorderColor = BorderColor;
            combo.ArrowColor = MutedColor;
            combo.SelectionColor = Color.FromArgb(51, 55, 61);
            combo.TextColor = TextColor;
            combo.Font = new Font("Segoe UI", 8.5F, FontStyle.Regular);
        }

        private static void AddCompactButton(Control parent, string text, int x, int y, int width, EventHandler onClick)
        {
            Button button = new RoundedButton();
            button.Text = text;
            StyleButton(button, CardAltColor, TextColor);
            button.Location = new Point(x, y);
            button.Size = new Size(width, 28);
            button.Click += onClick;
            parent.Controls.Add(button);
        }

        internal static List<Strategy> DiscoverStrategies(string folder)
        {
            List<Strategy> result = new List<Strategy>();
            if (!Directory.Exists(folder)) return result;

            string engine = Path.GetFileName(BundleSetup.EnginePath(folder));
            foreach (string path in Directory.GetFiles(folder, "*.bat"))
            {
                string name = Path.GetFileName(path);
                if (name.StartsWith("service", StringComparison.OrdinalIgnoreCase)) continue;
                if (!String.Equals(StrategyLauncher.EngineForStrategy(path), engine, StringComparison.OrdinalIgnoreCase)) continue;
                result.Add(new Strategy { FilePath = path, FileName = name });
            }

            return result.OrderBy(
                item => Regex.Replace(item.FileName, @"(\d+)", match => match.Value.PadLeft(8, '0')),
                StringComparer.OrdinalIgnoreCase).ToList();
        }

        private void LoadSettings()
        {
            loadingSettings = true;
            string remembered = ReadRememberedStrategy();
            Strategy selected = strategies.FirstOrDefault(item => String.Equals(item.FileName, remembered, StringComparison.OrdinalIgnoreCase));
            if (selected != null) strategyBox.SelectedItem = selected;

            string mode;
            string tcp;
            string udp;
            ReadGameSettings(out mode, out tcp, out udp);
            tcpRangeBox.Text = tcp;
            udpRangeBox.Text = udp;
            gameModeBox.SelectedIndex = mode == "all" ? 1 : mode == "tcp" ? 2 : mode == "udp" ? 3 : 0;
            savedGameMode = mode;
            savedGameTcp = tcp;
            savedGameUdp = udp;

            appUpdateChecksEnabled = File.Exists(Path.Combine(root, "utils", "check_updates.enabled"));
            updatesCheckBox.Checked = appUpdateChecksEnabled;
            updatePreferenceLabel.Text = "Настройка сохранена.";
            updateStatusLabel.Text = appUpdateChecksEnabled ? "Проверка обновлений при открытии приложения." : "Автопроверка выключена.";
            ipsetModeBox.SelectedIndex = GetIpSetMode() == "loaded" ? 0 : GetIpSetMode() == "none" ? 1 : 2;
            LoadFakeSelections();
            loadingSettings = false;
            UpdateGameEditState();
            UpdateGameApplyHint();
        }

        private string ReadRememberedStrategy()
        {
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZapretTGUnified", "profile.txt");
                if (File.Exists(path)) return File.ReadAllText(path).Trim();
            }
            catch { }

            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\zapret_unified", false))
                {
                    if (key != null) return Convert.ToString(key.GetValue("zapret-discord-youtube", ""));
                }
            }
            catch { }

            return "";
        }

        internal static string ReadBundleVersion(string folder)
        {
            try
            {
                string servicePath = Path.Combine(folder, "service.bat");
                if (!File.Exists(servicePath)) return "";
                foreach (string line in File.ReadLines(servicePath))
                {
                    string trimmed = line.Trim();
                    const string prefix = "set \"LOCAL_VERSION=";
                    if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        int end = trimmed.IndexOf('"', prefix.Length);
                        if (end > prefix.Length) return trimmed.Substring(prefix.Length, end - prefix.Length);
                    }
                }
            }
            catch { }
            return "";
        }

        private static string FindBundleRoot()
        {
            string executableDirectory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            if (BundleSetup.Valid(executableDirectory)) return executableDirectory;
            string nestedBundle = Path.Combine(executableDirectory, "Zapret");
            if (BundleSetup.Valid(nestedBundle)) return nestedBundle;
            return executableDirectory;
        }

        private void SaveSelectedStrategy()
        {
            Strategy selected = strategyBox.SelectedItem as Strategy;
            if (selected == null) return;
            try
            {
                string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZapretTGUnified");
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "profile.txt"), selected.FileName);
            }
            catch { }
        }

        private void ReadGameSettings(out string mode, out string tcp, out string udp)
        {
            mode = "disabled";
            tcp = "1024-65535";
            udp = "1024-65535";
            string path = Path.Combine(root, "utils", "game_filter.enabled");
            if (!File.Exists(path)) return;
            try
            {
                foreach (string line in File.ReadAllLines(path))
                {
                    string[] pair = line.Split(new char[] { '=' }, 2);
                    if (pair.Length != 2) continue;
                    string key = pair[0].Trim();
                    string value = pair[1].Trim();
                    if (key.Equals("mode", StringComparison.OrdinalIgnoreCase)) mode = value.ToLowerInvariant();
                    else if (key.Equals("tcp", StringComparison.OrdinalIgnoreCase)) tcp = value;
                    else if (key.Equals("udp", StringComparison.OrdinalIgnoreCase)) udp = value;
                    else if (key.Equals("all", StringComparison.OrdinalIgnoreCase)) mode = "all";
                }
            }
            catch { }
        }

        private string GetIpSetMode()
        {
            string path = Path.Combine(root, "lists", "ipset-all.txt");
            if (!File.Exists(path)) return "any";
            try
            {
                FileInfo info = new FileInfo(path);
                if (info.Length == 0) return "any";
                string contents = File.ReadAllText(path);
                if (HasNonMarkerIpEntries(contents)) return "loaded";
                if (contents.IndexOf("203.0.113.113/32", StringComparison.Ordinal) >= 0) return "none";
                return "any";
            }
            catch { return "unknown"; }
        }

        private static void SetupFakeCombo(DarkComboBox combo, Point location, int width)
        {
            combo.Location = location;
            combo.Size = new Size(width, 26);
            combo.BackColor = CardAltColor;
            combo.ForeColor = TextColor;
        }

        private void LoadFakeSelections()
        {
            List<FakeFile> candidates = new List<FakeFile>();
            string bin = Path.Combine(root, "bin");
            if (Directory.Exists(bin))
            {
                foreach (string path in Directory.GetFiles(bin, "*.bin"))
                {
                    string name = Path.GetFileName(path);
                    if (name.StartsWith("ACTIVE_", StringComparison.OrdinalIgnoreCase)) continue;
                    candidates.Add(new FakeFile { FileName = name });
                }
            }
            candidates = candidates.OrderBy(item => item.FileName, StringComparer.OrdinalIgnoreCase).ToList();

            string discordHash = FileHash(Path.Combine(bin, "ACTIVE_DISCORD_UDP.bin"));
            string gameHash = FileHash(Path.Combine(bin, "ACTIVE_GAME_UDP.bin"));
            discordFakeBox.SelectedIndex = -1;
            gameFakeBox.SelectedIndex = -1;
            discordFakeBox.Items.Clear();
            gameFakeBox.Items.Clear();
            foreach (FakeFile item in candidates)
            {
                discordFakeBox.Items.Add(item);
                gameFakeBox.Items.Add(new FakeFile { FileName = item.FileName });
                string hash = FileHash(Path.Combine(bin, item.FileName));
                if (hash.Length > 0 && hash.Equals(discordHash, StringComparison.OrdinalIgnoreCase))
                    discordFakeBox.SelectedIndex = discordFakeBox.Items.Count - 1;
                if (hash.Length > 0 && hash.Equals(gameHash, StringComparison.OrdinalIgnoreCase))
                    gameFakeBox.SelectedIndex = gameFakeBox.Items.Count - 1;
            }
            if (discordFakeBox.SelectedIndex < 0 && discordFakeBox.Items.Count > 0) discordFakeBox.SelectedIndex = 0;
            if (gameFakeBox.SelectedIndex < 0 && gameFakeBox.Items.Count > 0) gameFakeBox.SelectedIndex = 0;
        }

        private static string FileHash(string path)
        {
            try
            {
                using (FileStream stream = File.OpenRead(path))
                using (SHA256 sha = SHA256.Create())
                    return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
            }
            catch { return ""; }
        }

        private void SaveFakeReplacements()
        {
            if (RuntimeInfo.Read(root).IsRunning)
            {
                MessageBox.Show(this, "Перед заменой шаблонов остановите движок.", "Шаблоны пакетов", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            FakeFile discord = discordFakeBox.SelectedItem as FakeFile;
            FakeFile game = gameFakeBox.SelectedItem as FakeFile;
            if (discord == null || game == null) return;
            if (MessageBox.Show(this, "Сохранить выбранные шаблоны для Discord UDP и игр UDP? Исходные файлы будут сохранены для восстановления.", "Шаблоны пакетов", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            InvokeElevated("replace-active-fakes", discord.FileName, game.FileName);
        }

        private void RestoreFakeReplacements()
        {
            if (RuntimeInfo.Read(root).IsRunning)
            {
                MessageBox.Show(this, "Перед восстановлением остановите движок.", "Шаблоны пакетов", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (MessageBox.Show(this, "Восстановить ACTIVE-файлы из сохранённых копий?", "Шаблоны пакетов", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            InvokeElevated("restore-active-fakes", "");
        }

        private void RefreshStatus()
        {
            RuntimeInfo info = RuntimeInfo.Read(root);
            gameApplyHintLabel.Text = GameFilterApplyAdvice(info.ServiceInstalled && info.ServiceMatchesRoot, info.IsRunning && !info.IsService);
            if (info.IsRunning)
            {
                statusLabel.Text = info.IsService ? "Работает как служба" : "Работает";
                statusLabel.ForeColor = AccentColor;
                statusDetailLabel.Text = info.IsService
                    ? "Работает как служба Windows — даже после закрытия окна."
                    : "Работает вручную; остановить можно кнопкой ниже.";
            }
            else if (info.ServiceInstalledElsewhere)
            {
                statusLabel.Text = "Найдена другая служба";
                statusLabel.ForeColor = WarningColor;
                statusDetailLabel.Text = "Служба из другой папки; приложение не будет её менять.";
            }
            else
            {
                statusLabel.Text = "Выключено";
                statusLabel.ForeColor = MutedColor;
                statusDetailLabel.Text = File.Exists(binaryPath)
                    ? "Выберите стратегию и нажмите «Включить»."
                    : "Не найден движок. Проверьте папку bin.";
            }

            bool operationRunning = elevatedProcess != null && !elevatedProcess.HasExited;
            serviceLabel.Text = operationRunning && elevatedAction == "install-service"
                ? "Установка автозапуска Windows…"
                : operationRunning && elevatedAction == "remove-service"
                    ? "Удаление автозапуска Windows…"
                    : info.ServiceInstalled
                ? info.ServiceMatchesRoot
                    ? !info.ServiceStartModeKnown
                        ? "Служба найдена · не удалось проверить автозапуск · стратегия: " + ReadInstalledStrategy()
                        : info.ServiceAutoStart
                            ? "Автозапуск установлен · стратегия: " + ReadInstalledStrategy() + " · " + (info.IsService ? "работает" : "остановлена")
                            : "Служба установлена, автозапуск отключён · стратегия: " + ReadInstalledStrategy()
                    : info.ServicePathKnown
                        ? "Найдена служба Zapret из другой папки."
                        : "Служба Zapret найдена, но её путь не удалось проверить."
                : "Служба не найдена.";

            startButton.Enabled = strategies.Count > 0 && File.Exists(binaryPath) && !info.IsRunning && !info.ServiceInstalledElsewhere;
            stopButton.Enabled = info.IsRunning || LegacyService.Paused(root) || (operationRunning && elevatedAction == "start-profile");
            if (stopAfterStart) statusDetailLabel.Text = "Остановка запрошена; завершаю запуск…";
        }

        private string ReadInstalledStrategy()
        {
            try
            {
                string profile = "";
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\zapret_unified", false))
                {
                    if (key != null) profile = Convert.ToString(key.GetValue("zapret-discord-youtube", ""));
                }
                Strategy strategy = strategies.FirstOrDefault(item => String.Equals(
                    Path.GetFileNameWithoutExtension(item.FileName), profile, StringComparison.OrdinalIgnoreCase));
                if (strategy != null) return strategy.ToString();
                if (!String.IsNullOrWhiteSpace(profile)) return profile;
            }
            catch { }
            return "не указан";
        }

        private void StartSelectedStrategy()
        {
            Strategy selected = strategyBox.SelectedItem as Strategy;
            if (selected == null)
            {
                MessageBox.Show(this, "Выберите стратегию.", "Zapret", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            RuntimeInfo info = RuntimeInfo.Read(root);
            if (info.IsRunning)
            {
                MessageBox.Show(this, "Движок уже запущен. Сначала остановите текущий запуск.", "Zapret", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if(LegacyService.Running()){
                if(MessageBox.Show(this,"Сейчас работает прежняя служба Zapret. Остановить её и включить выбранную стратегию нового приложения? После нажатия «Остановить» прежняя служба будет запущена снова.","Переключение Zapret",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
                InvokeElevated("start-profile",selected.FileName,"switch-legacy");
            }else InvokeElevated("start-profile", selected.FileName);
        }

        private void StopEngine()
        {
            if (elevatedProcess != null && !elevatedProcess.HasExited && elevatedAction == "start-profile")
            {
                stopAfterStart = true;
                statusDetailLabel.Text = "Остановка запрошена; завершаю запуск…";
                Log("После завершения запуска движок будет остановлен.");
                return;
            }
            RuntimeInfo info = RuntimeInfo.Read(root);
            if (!info.IsRunning && !LegacyService.Paused(root))
            {
                Log("Движок уже остановлен.");
                RefreshStatus();
                return;
            }
            InvokeElevated("stop-engine", "");
        }

        private void InstallService()
        {
            Strategy selected = strategyBox.SelectedItem as Strategy;
            if (selected == null) return;

            RuntimeInfo info = RuntimeInfo.Read(root);
            if (info.ServiceInstalledElsewhere)
            {
                MessageBox.Show(this, "Найдена служба zapret из другой папки. Удалите или перенесите её вручную, затем повторите установку.", "Zapret", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string message = info.ServiceInstalled
                ? "Заменить существующую службу и установить стратегию «" + selected + "»?"
                : "Установить стратегию «" + selected + "» как службу Windows с запуском при старте системы?";
            if (info.ProcessCount > 0 && !info.IsService)
                message += Environment.NewLine + Environment.NewLine + "Перед установкой уже запущенный вручную движок будет остановлен.";
            if (MessageBox.Show(this, message, "Установка автозапуска", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            if(LegacyService.Running()){
                if(MessageBox.Show(this,"Для запуска новой службы нужно временно остановить прежний Zapret. После остановки нового приложения прежняя служба будет восстановлена. Продолжить?", "Переключение Zapret",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
                InvokeElevated("install-service",selected.FileName,"switch-legacy");
            }else InvokeElevated("install-service", selected.FileName);
        }

        private void RemoveService()
        {
            RuntimeInfo info = RuntimeInfo.Read(root);
            if (!info.ServiceInstalled)
            {
                MessageBox.Show(this, "Служба автозапуска не установлена.", "Zapret", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!info.ServiceMatchesRoot)
            {
                MessageBox.Show(this, "Служба zapret относится к другой папке. Это приложение её не удалит.", "Zapret", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (MessageBox.Show(this, "Удалить службу автозапуска Zapret? Ручной запуск движка также будет остановлен.", "Удаление автозапуска", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            InvokeElevated("remove-service", "");
        }

        private void SaveGameFilter()
        {
            if (gameSavePending) return;
            if (elevatedProcess != null && !elevatedProcess.HasExited)
            {
                gameSaveStatusLabel.Text = "Дождитесь завершения текущей операции.";
                return;
            }
            string mode = SelectedGameMode();
            if (!ValidPortRanges(tcpRangeBox.Text) || !ValidPortRanges(udpRangeBox.Text))
            {
                MessageBox.Show(this, "Введите диапазоны портов от 1 до 65535, например 1024-65535,1936.", "Параметры фильтра", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            pendingGameSettings = new string[] { mode, tcpRangeBox.Text.Replace(" ", ""), udpRangeBox.Text.Replace(" ", "") };
            gameSavePending = true;
            UpdateGameEditState();
            try
            {
                WriteGameSettings(root, pendingGameSettings[0], pendingGameSettings[1], pendingGameSettings[2]);
                CompleteGameSettingsSave();
            }
            catch (UnauthorizedAccessException)
            {
                InvokeElevated("save-game-filter", pendingGameSettings);
                if (elevatedProcess == null) GameSettingsSaveFailed("Сохранение не выполнено.");
            }
            catch (Exception ex)
            {
                GameSettingsSaveFailed("Не удалось сохранить настройки.");
                MessageBox.Show(this, ex.Message, "Не удалось сохранить настройки", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            RefreshStatus();
        }

        private string SelectedGameMode()
        {
            return gameModeBox.SelectedIndex == 1 ? "all" : gameModeBox.SelectedIndex == 2 ? "tcp" : gameModeBox.SelectedIndex == 3 ? "udp" : "disabled";
        }

        private void UpdateGameEditState()
        {
            if (loadingSettings) return;
            string mode = SelectedGameMode();
            gameModeBox.Enabled = !gameSavePending;
            tcpRangeBox.Enabled = !gameSavePending && (mode == "all" || mode == "tcp");
            udpRangeBox.Enabled = !gameSavePending && (mode == "all" || mode == "udp");
            saveGameButton.Enabled = !gameSavePending;
            bool changed = mode != savedGameMode || tcpRangeBox.Text.Replace(" ", "") != savedGameTcp ||
                udpRangeBox.Text.Replace(" ", "") != savedGameUdp;
            gameSaveStatusLabel.Text = gameSavePending ? "Сохраняю настройки…"
                : changed ? "Есть несохранённые изменения." : "Сохранено: " + GameFilterSummary(mode) + ".";
            gameSaveStatusLabel.ForeColor = changed ? WarningColor : MutedColor;
        }

        internal static string GameFilterSummary(string mode)
        {
            return mode == "all" ? "фильтр включён — TCP и UDP" : mode == "tcp" ? "фильтр включён — только TCP" : mode == "udp" ? "фильтр включён — только UDP" : "фильтр выключен";
        }

        internal static string GameFilterApplyAdvice(bool installedHere, bool runningManually)
        {
            string advice = installedHere
                ? "После сохранения перезапустите службу с обновлёнными настройками, чтобы применить изменения."
                : "";
            if (runningManually)
                advice = "После сохранения перезапустите текущую стратегию: «Остановить», затем «Включить»." +
                    (advice.Length > 0 ? Environment.NewLine + advice : "");
            return advice.Length > 0 ? advice : "Параметры применятся при следующем включении стратегии.";
        }

        private void UpdateGameApplyHint()
        {
            RuntimeInfo runtime = RuntimeInfo.Read(root);
            gameApplyHintLabel.Text = GameFilterApplyAdvice(runtime.ServiceInstalled && runtime.ServiceMatchesRoot,
                runtime.IsRunning && !runtime.IsService);
        }

        private void CompleteGameSettingsSave()
        {
            if (pendingGameSettings == null) return;
            string[] saved = pendingGameSettings;
            string expected = GameSettingsText(saved[0], saved[1], saved[2]);
            if (File.ReadAllText(Path.Combine(root, "utils", "game_filter.enabled")) != expected)
                throw new IOException("Не удалось подтвердить запись настроек фильтра.");
            savedGameMode = saved[0];
            savedGameTcp = saved[1];
            savedGameUdp = saved[2];
            pendingGameSettings = null;
            gameSavePending = false;
            UpdateGameEditState();
            UpdateGameApplyHint();
            string message = "Настройки сохранены: " + GameFilterSummary(savedGameMode) + "." +
                (savedGameMode == "all" || savedGameMode == "tcp" ? Environment.NewLine + "Порты TCP: " + savedGameTcp : "") +
                (savedGameMode == "all" || savedGameMode == "udp" ? Environment.NewLine + "Порты UDP: " + savedGameUdp : "") +
                Environment.NewLine + Environment.NewLine + gameApplyHintLabel.Text;
            Log(message);
            MessageBox.Show(this, message, "Фильтр игр сохранён", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void GameSettingsSaveFailed(string message)
        {
            gameSavePending = false;
            pendingGameSettings = null;
            UpdateGameEditState();
            gameSaveStatusLabel.Text = message;
            gameSaveStatusLabel.ForeColor = WarningColor;
        }

        private static bool ValidPortRanges(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return false;
            string[] parts = value.Replace(" ", "").Split(',');
            foreach (string part in parts)
            {
                if (!Regex.IsMatch(part, @"^[1-9]\d{0,4}(-[1-9]\d{0,4})?$")) return false;
                string[] ends = part.Split('-');
                int first, last;
                if (!Int32.TryParse(ends[0], out first)) return false;
                last = first;
                if (ends.Length > 1 && !Int32.TryParse(ends[1], out last)) return false;
                if (first > 65535 || last > 65535 || first > last) return false;
            }
            return true;
        }

        internal static void WriteGameSettings(string folder, string mode, string tcp, string udp)
        {
            if (mode != "disabled" && mode != "all" && mode != "tcp" && mode != "udp")
                throw new InvalidDataException("Неизвестный режим фильтра.");
            if (!ValidPortRanges(tcp) || !ValidPortRanges(udp))
                throw new InvalidDataException("Порты должны быть в диапазоне 1–65535.");
            string path = Path.Combine(folder, "utils", "game_filter.enabled");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string text = GameSettingsText(mode, tcp, udp);
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, text, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
                if (File.ReadAllText(path) != text) throw new IOException("Проверка записанных настроек не пройдена.");
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        private static string GameSettingsText(string mode, string tcp, string udp)
        {
            return "mode=" + mode + Environment.NewLine +
                "tcp=" + tcp.Replace(" ", "") + Environment.NewLine +
                "udp=" + udp.Replace(" ", "") + Environment.NewLine;
        }

        private void SaveIpSetMode()
        {
            string newMode = ipsetModeBox.SelectedIndex == 0 ? "loaded" : ipsetModeBox.SelectedIndex == 1 ? "none" : "any";
            string currentMode = GetIpSetMode();
            string ipSetPath = Path.Combine(root, "lists", "ipset-all.txt");
            string backupPath = ipSetPath + ".backup";
            if (newMode == "loaded" && !HasNonMarkerIpEntries(File.Exists(ipSetPath) ? File.ReadAllText(ipSetPath) : "") &&
                (!File.Exists(backupPath) || !HasNonMarkerIpEntries(File.ReadAllText(backupPath))))
            {
                MessageBox.Show(this, "Нет сохранённой копии IP-списка. Сначала нажмите «Обновить IP-список» на вкладке «Диагностика».", "IP-фильтр", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            try
            {
                WriteIpSetMode(root, currentMode, newMode);
                ConfirmIpSetMode();
                Log(currentMode == newMode
                    ? "Файл IP-списка сохранён; режим «" + newMode + "» уже выбран. Перезапустите движок, чтобы перечитать файл."
                    : "Режим IP-фильтра изменён на «" + newMode + "». Перезапустите движок, чтобы применить его.");
            }
            catch (UnauthorizedAccessException)
            {
                InvokeElevated("save-ipset-mode", currentMode, newMode);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Не удалось изменить IP-фильтр", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            RefreshStatus();
        }

        private void ConfirmIpSetMode()
        {
            string mode = GetIpSetMode();
            string caption = mode == "loaded" ? "Список" : mode == "none" ? "Без фильтра (IP-профили отключены)" : "Любой IP";
            MessageBox.Show(this, "Сохранён режим: " + caption + ".\r\nДля применения перезапустите движок. Остальные профили стратегии продолжают работать.",
                "IP-фильтр сохранён", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        internal static void WriteIpSetMode(string folder, string current, string next)
        {
            if (next != "none" && next != "any" && next != "loaded") throw new ArgumentException("Неизвестный режим IP-фильтра.");
            string path = Path.Combine(folder, "lists", "ipset-all.txt");
            string backup = path + ".backup";
            Directory.CreateDirectory(Path.GetDirectoryName(path));

            if (next == "none")
            {
                if (File.Exists(path) && HasNonMarkerIpEntries(File.ReadAllText(path)))
                    File.WriteAllText(backup, RemoveNoneMarker(File.ReadAllText(path)), new UTF8Encoding(false));
                File.WriteAllText(path, "203.0.113.113/32" + Environment.NewLine, new UTF8Encoding(false));
            }
            else if (next == "any")
            {
                if (File.Exists(path) && HasNonMarkerIpEntries(File.ReadAllText(path)))
                    File.WriteAllText(backup, RemoveNoneMarker(File.ReadAllText(path)), new UTF8Encoding(false));
                File.WriteAllText(path, "", new UTF8Encoding(false));
            }
            else if (next == "loaded")
            {
                string currentContents = File.Exists(path) ? File.ReadAllText(path) : "";
                if (HasNonMarkerIpEntries(currentContents))
                {
                    File.WriteAllText(path, RemoveNoneMarker(currentContents), new UTF8Encoding(false));
                }
                else
                {
                    if (!File.Exists(backup) || !HasNonMarkerIpEntries(File.ReadAllText(backup)))
                        throw new FileNotFoundException("Нет списка IP-адресов. Сначала обновите IP-список или добавьте записи в lists\\ipset-all.txt.");
                    File.WriteAllText(path, RemoveNoneMarker(File.ReadAllText(backup)), new UTF8Encoding(false));
                }
            }
        }

        private static bool HasNonMarkerIpEntries(string contents)
        {
            using (StringReader reader = new StringReader(contents ?? ""))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string trimmed = line.Trim();
                    if (trimmed.Length == 0 || trimmed.StartsWith("#", StringComparison.Ordinal) ||
                        String.Equals(trimmed, "203.0.113.113/32", StringComparison.OrdinalIgnoreCase)) continue;
                    return true;
                }
            }
            return false;
        }

        private static string RemoveNoneMarker(string contents)
        {
            List<string> lines = new List<string>();
            using (StringReader reader = new StringReader(contents ?? ""))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (String.Equals(line.Trim(), "203.0.113.113/32", StringComparison.OrdinalIgnoreCase)) continue;
                    lines.Add(line);
                }
            }
            return lines.Count == 0 ? "" : String.Join(Environment.NewLine, lines.ToArray()) + Environment.NewLine;
        }

        private void RestoreUpdatePreferenceUi()
        {
            bool previous=loadingSettings;loadingSettings=true;
            updatesCheckBox.Checked=appUpdateChecksEnabled;updatesCheckBox.Enabled=true;loadingSettings=previous;
        }
        private void SaveUpdatePreference()
        {
            if (elevatedProcess != null && !elevatedProcess.HasExited)
            {
                RestoreUpdatePreferenceUi();
                MessageBox.Show(this,"Дождитесь завершения текущей операции и повторите переключение.","Настройка обновлений",MessageBoxButtons.OK,MessageBoxIcon.Information);
                return;
            }
            bool enabled = updatesCheckBox.Checked;
            pendingUpdatePreference = enabled;
            try
            {
                WriteUpdatePreference(root, enabled);
                CompleteUpdatePreferenceSave(enabled);
            }
            catch (UnauthorizedAccessException)
            {
                updatesCheckBox.Enabled=false;
                InvokeElevated("save-update-preference", enabled ? "1" : "0");
                if (elevatedProcess == null) RestoreUpdatePreferenceUi();
            }
            catch (Exception ex)
            {
                RestoreUpdatePreferenceUi();
                MessageBox.Show(this, ex.Message, "Не удалось сохранить настройку", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void CompleteUpdatePreferenceSave(bool enabled)
        {
            if (File.Exists(Path.Combine(root, "utils", "check_updates.enabled")) != enabled)
                throw new IOException("Не удалось подтвердить сохранение настройки обновлений.");
            appUpdateChecksEnabled = enabled;
            RestoreUpdatePreferenceUi();
            Log(enabled ? "Фоновая проверка при запуске приложения включена." : "Фоновая проверка обновлений выключена.");
        }

        internal static void WriteUpdatePreference(string folder, bool enabled)
        {
            string path = Path.Combine(folder, "utils", "check_updates.enabled");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            if (enabled) File.WriteAllText(path, "ENABLED" + Environment.NewLine, new UTF8Encoding(false));
            else if (File.Exists(path)) File.Delete(path);
        }

        private void UpdateIpSet()
        {
            if (MessageBox.Show(this, "Загрузить актуальный IP-список из репозитория Flowseal?", "Обновление IP-списка", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            InvokeElevated("update-ipset", "");
        }

        private void CheckForUpdates()
        {
            StartUpdateCheck(false);
        }

        private void StartUpdateCheck(bool automatic)
        {
            StartBundleCheck(!automatic);
        }

        private void StartUpdateCheck(bool automatic, Func<string> fetchVersion)
        {
            if (automatic && !appUpdateChecksEnabled) return;
            updateCheckManualRequest |= !automatic;
            if (updateCheckRunning) return;
            updateCheckRunning = true;
            updateStatusLabel.Text = "Проверяю новую версию Flowseal на GitHub…";
            string localVersion = ReadBundleVersion(root);
            BackgroundWorker worker = new BackgroundWorker();
            worker.DoWork += delegate(object sender, DoWorkEventArgs e)
            {
                e.Result = UpdateChecker.Check(localVersion, fetchVersion);
            };
            worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e)
            {
                worker.Dispose();
                if (IsDisposed || Disposing || !IsHandleCreated) return;
                try { BeginInvoke(new Action(delegate { CompleteUpdateCheck(e); })); }
                catch (InvalidOperationException) { /* The window closed while the request finished. */ }
            };
            worker.RunWorkerAsync();
        }

        private void CompleteUpdateCheck(RunWorkerCompletedEventArgs e)
        {
                if (IsDisposed || Disposing) return;
                updateCheckRunning = false;
                bool manual = updateCheckManualRequest;
                updateCheckManualRequest = false;
                string stamp = DateTime.Now.ToString("HH:mm");
                if (e.Error != null)
                {
                    updateStatusLabel.Text = stamp + " · Проверка не удалась. Можно повторить вручную.";
                    Log("Не удалось проверить обновления: " + e.Error.Message);
                    if (manual) MessageBox.Show(this, "Не удалось проверить обновления: " + e.Error.Message,
                        "Проверка обновлений", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                UpdateCheckResult result = (UpdateCheckResult)e.Result;
                updateStatusLabel.Text = stamp + (result.UpdateAvailable
                    ? " · Доступна версия " + result.LatestVersion + " (установлена " + result.LocalVersion + ")."
                    : " · Обновление не требуется. Установлена версия " + result.LocalVersion + ".");
                Log(updateStatusLabel.Text);
                if (result.UpdateAvailable && (manual || appUpdateChecksEnabled) &&
                    (manual || result.LatestVersion != lastNotifiedVersion))
                {
                    lastNotifiedVersion = result.LatestVersion;
                    DialogResult choice = MessageBox.Show(this,
                        "Вышла новая версия Flowseal Zapret: " + result.LatestVersion + "." + Environment.NewLine +
                        "Установлена версия " + result.LocalVersion + "." + Environment.NewLine + Environment.NewLine +
                        "Открыть страницу релиза на GitHub?", "Доступно обновление", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                    if (choice == DialogResult.Yes)
                    {
                        try { Process.Start(UpdateChecker.ReleaseUrl); }
                        catch (Exception ex) { Log("Не удалось открыть страницу релиза: " + ex.Message); }
                    }
                }
                else if (manual && !result.UpdateAvailable)
                    MessageBox.Show(this, updateStatusLabel.Text, "Проверка обновлений", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void UpdateHosts()
        {
            DialogResult choice = MessageBox.Show(
                this,
                "Скачать записи hosts из репозитория Flowseal и применить их автоматически? Записи для GitHub, Telegram и Discord будут обновлены, остальные строки останутся. Перед первым изменением исходный системный файл будет сохранён в .app-backups\\hosts.original. Для записи Windows запросит права администратора.",
                "Обновление hosts",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (choice != DialogResult.Yes) return;
            InvokeElevated("update-hosts", "");
        }

        private void RestoreHosts()
        {
            string backup = Path.Combine(root, ".app-backups", "hosts.original");
            if (!File.Exists(backup))
            {
                MessageBox.Show(this, "Резервная копия не найдена. Сначала примените записи hosts из GitHub.", "Откат hosts", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (MessageBox.Show(this, "Восстановить исходный системный файл hosts из резервной копии? Для записи Windows запросит права администратора.", "Откат hosts", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            InvokeElevated("restore-hosts", "");
        }

        private void ClearDiscordCache()
        {
            DialogResult choice = MessageBox.Show(
                this,
                "Закройте Discord перед очисткой. Будут удалены только папки Cache, Code Cache и GPUCache в профилях Stable, PTB, Canary и Development. Discord создаст их заново.",
                "Очистка кэша Discord",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (choice != DialogResult.Yes) return;

            string[] profiles = new string[] { "discord", "discordptb", "discordcanary", "discorddevelopment" };
            string[] cacheNames = new string[] { "Cache", "Code Cache", "GPUCache" };
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            int removed = 0;
            int failures = 0;
            foreach (string profile in profiles)
            {
                foreach (string cacheName in cacheNames)
                {
                    string path = Path.Combine(appData, profile, cacheName);
                    if (!Directory.Exists(path)) continue;
                    try
                    {
                        Directory.Delete(path, true);
                        removed++;
                    }
                    catch { failures++; }
                }
            }

            string summary = "Удалено папок кэша: " + removed + (failures > 0 ? "; не удалось удалить: " + failures : "") + ".";
            Log(summary);
            MessageBox.Show(this, summary, "Очистка кэша Discord", MessageBoxButtons.OK,
                failures > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }

        private static string DownloadText(string url, int timeout)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "GET";
            request.Timeout = timeout;
            request.ReadWriteTimeout = timeout;
            request.UserAgent = "ZapretDesktop/1.0";
            using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
            using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                return reader.ReadToEnd();
        }

        private void RunStrategyTests()
        {
            RuntimeInfo runtime = RuntimeInfo.Read(root);
            if (runtime.ServiceInstalled)
            {
                MessageBox.Show(this, "Сценарий тестов требует, чтобы служба zapret была удалена. Остановите или удалите её и повторите.", "Тест стратегий", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            DialogResult choice = MessageBox.Show(
                this,
                "Тестирование занимает несколько минут. Сценарий временно останавливает процессы Zapret и переключает IP-фильтр, затем пытается восстановить исходное состояние. Запустить PowerShell с правами администратора?",
                "Тест стратегий",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (choice == DialogResult.Yes) InvokeElevated("run-tests", "");
        }

        private void InvokeElevated(string action, params string[] values)
        {
            if (elevatedProcess != null && elevatedProcess.HasExited) SaveOperationResult();
            if (elevatedProcess != null && !elevatedProcess.HasExited)
            {
                Log("Операция «" + elevatedAction + "» ещё выполняется.");
                return;
            }

            elevatedAction = action;
            elevatedResultPath = Path.Combine(Path.GetTempPath(), "zapret-ui-" + Guid.NewGuid().ToString("N") + ".txt");
            List<string> arguments = new List<string>();
            arguments.Add("--elevated");
            arguments.Add(action);
            arguments.Add(root);
            arguments.AddRange(values);
            arguments.Add(elevatedResultPath);

            StringBuilder command = new StringBuilder();
            foreach (string item in arguments)
            {
                if (command.Length > 0) command.Append(' ');
                command.Append('"').Append(item.Replace("\"", "\\\"")).Append('"');
            }

            try
            {
                ProcessStartInfo startInfo = new ProcessStartInfo();
                startInfo.FileName = Application.ExecutablePath;
                startInfo.Arguments = command.ToString();
                startInfo.UseShellExecute = true;
                startInfo.Verb = "runas";
                startInfo.WindowStyle = ProcessWindowStyle.Hidden;
                elevatedProcess = Process.Start(startInfo);
                Log("Запрошены права администратора: " + action + ".");
                statusDetailLabel.Text = action == "start-profile" ? "Запускаю выбранную стратегию…"
                    : action == "stop-engine" ? "Останавливаю движок…"
                    : action == "install-service" ? "Устанавливаю автозапуск Windows…"
                    : action == "remove-service" ? "Удаляю автозапуск Windows…"
                    : "Ожидаю подтверждения Windows…";
                if (action == "install-service") serviceLabel.Text = "Установка автозапуска Windows…";
                if (action == "remove-service") serviceLabel.Text = "Удаление автозапуска Windows…";
            }
            catch (Win32Exception ex)
            {
                if (ex.NativeErrorCode == 1223)
                    Log("Запрос UAC отменён. Операция не выполнена.");
                else
                    MessageBox.Show(this, ex.Message, "Не удалось запросить права администратора", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Не удалось запустить операцию", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void RunDiagnostics()
        {
            List<string> lines = new List<string>();
            lines.Add("Папка: " + root);
            lines.Add(CheckFile(binaryPath, "Движок " + Path.GetFileName(binaryPath)));
            lines.Add(CheckFile(Path.Combine(root, "bin", "WinDivert.dll"), "WinDivert.dll"));
            lines.Add(CheckFile(Path.Combine(root, "bin", "WinDivert64.sys"), "Драйвер WinDivert64.sys"));
            lines.Add(CheckFile(Path.Combine(root, "bin", "cygwin1.dll"), "cygwin1.dll"));
            lines.Add(strategies.Count + " стратегий .bat найдено.");
            lines.Add(IsAdministrator() ? "Приложение запущено с правами администратора." : "Приложение работает без прав администратора; UAC запрашивается для управляющих действий.");

            try
            {
                using (ServiceController bfe = new ServiceController("BFE"))
                    lines.Add(bfe.Status == ServiceControllerStatus.Running
                        ? "✓ Служба BFE работает."
                        : "⚠ Служба BFE остановлена; WinDivert может не запуститься.");
            }
            catch (Exception ex) { lines.Add("⚠ Не удалось проверить службу BFE: " + ex.Message); }

            RuntimeInfo runtime = RuntimeInfo.Read(root);
            lines.Add(runtime.ServiceInstalled
                ? "Служба zapret: " + runtime.ServiceStatus + (runtime.ServiceMatchesRoot ? " (эта папка)" : runtime.ServicePathKnown ? " (другая папка)" : " (путь не подтверждён)")
                : "Служба zapret: не установлена.");
            if (runtime.ServiceInstalled)
            {
                lines.Add("Путь службы: " + (runtime.ServicePathKnown ? runtime.ServiceBinaryPath : "не удалось прочитать ImagePath службы."));
                lines.Add("Автозапуск Windows: " + (!runtime.ServiceStartModeKnown ? "не удалось проверить." : runtime.ServiceAutoStart ? "включён." : "выключен."));
                lines.Add("Стратегия службы: " + (String.IsNullOrWhiteSpace(runtime.ServiceStrategy) ? "не указана." : runtime.ServiceStrategy + "."));
            }
            lines.Add("Процессы движка из этой папки: " + runtime.ProcessCount + ".");
            foreach (string otherProcessPath in runtime.OtherProcessPaths)
                lines.Add("⚠ Найден движок Zapret из другой папки: " + otherProcessPath);
            lines.Add("Режим IP-фильтра: " + GetIpSetMode() + ".");
            lines.Add("Фильтр игр: " + ReadGameModeText() + ".");
            string proxy = ReadProxyStatus();
            lines.Add(proxy == "выключен" ? "✓ Системный прокси выключен." : "⚠ Системный прокси включён: " + proxy + ".");

            string tcpState = ReadTcpTimestampState();
            lines.Add(tcpState);

            List<string> serviceNames = ReadServiceNames();
            AddServiceWarnings(lines, serviceNames);

            bool adguard = Process.GetProcessesByName("AdguardSvc").Length > 0;
            lines.Add(adguard
                ? "⚠ Найден AdGuard Service; он может конфликтовать с Discord."
                : "✓ Процесс AdguardSvc.exe не найден.");

            string hostsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "drivers", "etc", "hosts");
            if (File.Exists(hostsPath))
            {
                string hosts = File.ReadAllText(hostsPath);
                if (hosts.IndexOf("youtube.com", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    hosts.IndexOf("youtu.be", StringComparison.OrdinalIgnoreCase) >= 0)
                    lines.Add("⚠ В hosts есть записи youtube.com или youtu.be; они могут мешать доступу.");
                else
                    lines.Add("✓ Записей YouTube в hosts не найдено.");
            }

            if (root.IndexOfAny(new char[] { 'ё', 'Ё' }) >= 0 || Regex.IsMatch(root, @"[\u0430-\u044f\u0410-\u042f]"))
                lines.Add("⚠ Путь содержит кириллицу; при сбоях перенесите сборку, например, в C:\\Zapret.");
            else
                lines.Add("✓ В пути к сборке нет кириллицы.");

            string oneDrive = Environment.GetEnvironmentVariable("OneDrive");
            if (!String.IsNullOrEmpty(oneDrive) && root.StartsWith(oneDrive.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                lines.Add("⚠ Сборка находится внутри OneDrive; синхронизация может мешать работе.");
            else
                lines.Add("✓ Сборка находится вне папки OneDrive.");

            bool secureDns = HasSecureDnsConfiguration();
            lines.Add(secureDns
                ? "✓ Найдены настройки защищённого DNS Windows."
                : "⚠ В Windows не найдена настройка DNS-over-HTTPS; проверьте Secure DNS в браузере.");

            bool windivertRunning = IsServiceRunning("WinDivert");
            if (windivertRunning && runtime.ProcessCount == 0)
                lines.Add("⚠ Служба WinDivert работает без процесса winws из этой папки. Проверьте, не использует ли её другая программа.");
            else if (!windivertRunning && runtime.ProcessCount == 0)
                lines.Add("✓ Нет зависшей службы WinDivert.");

            logBox.Clear();
            foreach (string line in lines) logBox.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + line + Environment.NewLine);
            Log("Диагностика завершена. Проверки не изменяли системные настройки и службы.");
        }

        private static bool IsAdministrator()
        {
            try
            {
                WindowsPrincipal principal = new WindowsPrincipal(WindowsIdentity.GetCurrent());
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        private static string ReadTcpTimestampState()
        {
            try
            {
                ProcessStartInfo info = new ProcessStartInfo();
                info.FileName = "netsh.exe";
                info.Arguments = "interface tcp show global";
                info.UseShellExecute = false;
                info.CreateNoWindow = true;
                info.RedirectStandardOutput = true;
                using (Process process = Process.Start(info))
                {
                    string output = process.StandardOutput.ReadToEnd();
                    if (!process.WaitForExit(5000)) process.Kill();
                    string line = output.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
                        .FirstOrDefault(value => value.IndexOf("timestamp", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            value.IndexOf("временн", StringComparison.OrdinalIgnoreCase) >= 0);
                    if (line == null) return "⚠ Не удалось определить состояние TCP timestamps.";
                    return line.IndexOf("enabled", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        line.IndexOf("включ", StringComparison.OrdinalIgnoreCase) >= 0
                        ? "✓ TCP timestamps включены."
                        : "⚠ TCP timestamps выключены. Стратегии с подменой timestamp могут не работать.";
                }
            }
            catch { return "⚠ Не удалось проверить TCP timestamps."; }
        }

        private static List<string> ReadServiceNames()
        {
            List<string> values = new List<string>();
            try
            {
                foreach (ServiceController service in ServiceController.GetServices())
                {
                    try { values.Add(service.ServiceName + " " + service.DisplayName); }
                    finally { service.Dispose(); }
                }
            }
            catch { }
            return values;
        }

        private static void AddServiceWarnings(List<string> lines, List<string> services)
        {
            string[] knownConflicts = new string[] { "GoodbyeDPI", "discordfix_zapret", "winws1", "winws2" };
            List<string> found = services.Where(value => knownConflicts.Any(name => value.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            if (found.Count > 0)
                lines.Add("⚠ Возможны конфликтующие службы обхода: " + String.Join(", ", found) + ".");
            else
                lines.Add("✓ Известные конфликтующие службы обхода не найдены.");

            string[] conflictProducts = new string[] { "Killer", "Intel Connectivity Network", "TracSrvWrapper", "EPWD", "SmartByte" };
            List<string> products = services.Where(value => conflictProducts.Any(name => value.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            if (products.Count > 0)
                lines.Add("⚠ Найдены сетевые службы, которые могут конфликтовать: " + String.Join(", ", products) + ".");
            else
                lines.Add("✓ Службы Killer, Check Point и SmartByte не найдены.");

            List<string> vpn = services.Where(value =>
                value.IndexOf("VPN", StringComparison.OrdinalIgnoreCase) >= 0 ||
                value.IndexOf("HappService", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            if (vpn.Count > 0)
                lines.Add("ℹ Найдены службы VPN; при сбоях временно отключите VPN: " + String.Join(", ", vpn) + ".");
            else
                lines.Add("✓ Службы с названием VPN не найдены.");
        }

        private static bool IsServiceRunning(string name)
        {
            try
            {
                using (ServiceController service = new ServiceController(name))
                    return service.Status == ServiceControllerStatus.Running;
            }
            catch { return false; }
        }

        private static bool HasSecureDnsConfiguration()
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Dnscache\InterfaceSpecificParameters", false))
                {
                    int visited = 0;
                    return key != null && HasDohFlags(key, ref visited);
                }
            }
            catch { return false; }
        }

        private static bool HasDohFlags(RegistryKey key, ref int visited)
        {
            if (++visited > 3000) return false;
            try
            {
                object value = key.GetValue("DohFlags");
                if (value != null && Convert.ToInt32(value) > 0) return true;
            }
            catch { }

            try
            {
                foreach (string childName in key.GetSubKeyNames())
                {
                    using (RegistryKey child = key.OpenSubKey(childName, false))
                        if (child != null && HasDohFlags(child, ref visited)) return true;
                }
            }
            catch { }
            return false;
        }

        private string ReadGameModeText()
        {
            string mode, tcp, udp;
            ReadGameSettings(out mode, out tcp, out udp);
            return mode + " (TCP " + tcp + ", UDP " + udp + ")";
        }

        private static string CheckFile(string path, string caption)
        {
            return (File.Exists(path) ? "✓ " : "✗ ") + caption + ": " + (File.Exists(path) ? "найден" : "не найден");
        }

        private static string ReadProxyStatus()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings", false))
                {
                    if (key != null && Convert.ToInt32(key.GetValue("ProxyEnable", 0)) == 1)
                        return "включён (" + Convert.ToString(key.GetValue("ProxyServer", "адрес не задан")) + ")";
                }
            }
            catch { }
            return "выключен";
        }

        private void OpenApplicationFolder()
        {
            try
            {
                string directory = Path.GetFullPath(root);
                if (!Directory.Exists(directory) || !File.Exists(BundleSetup.EnginePath(directory)) ||
                    Directory.GetFiles(directory, "general*.bat").Length == 0)
                    throw new DirectoryNotFoundException("Не найдена папка Zapret со стратегиями и движком.");
                // Explicit explorer invocation avoids shell executable-name resolution
                // when a sibling Zapret.exe has the same name as the Zapret directory.
                Process.Start(new ProcessStartInfo
                {
                    FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                    Arguments = "\"" + directory + "\"",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Не удалось открыть папку", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        private void OpenPath(string path)
        {
            if (!File.Exists(path) && !Directory.Exists(path))
            {
                MessageBox.Show(this, "Не найден файл: " + path, "Zapret", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            try
            {
                Process.Start(path);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Не удалось открыть файл", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OpenIpSetFile()
        {
            string path = Path.Combine(root, "lists", "ipset-all.txt");
            if (!File.Exists(path))
            {
                MessageBox.Show(this, "Файл IP-списка не найден. Сначала нажмите «Обновить IP-список» на вкладке «Диагностика».", "IP-список", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            OpenPath(path);
        }

        private void Log(string message)
        {
            if (logBox == null || logBox.IsDisposed) return;
            logBox.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + message + Environment.NewLine);
            if (logBox.Lines.Length > 250)
            {
                string[] remaining = logBox.Lines.Skip(logBox.Lines.Length - 200).ToArray();
                logBox.Lines = remaining;
            }
            logBox.SelectionStart = logBox.TextLength;
            logBox.ScrollToCaret();
        }

        private void HideToTray()
        {
            Hide();
        }
        void TrayNotice(string text){trayIcon.BalloonTipTitle="Zapret + TG";trayIcon.BalloonTipText=text;trayIcon.ShowBalloonTip(6000);}
        void ExitApplication(){
            if(exitRequested)return;
            if(elevatedProcess!=null&&!elevatedProcess.HasExited){TrayNotice("Дождитесь завершения текущей операции.");return;}
            exitRequested=true;
            RuntimeInfo info=RuntimeInfo.Read(root);
            if((info.ProcessCount>0&&!info.IsService)||LegacyService.Paused(root)&&!info.IsService){
                StopEngine();if(elevatedProcess==null){exitRequested=false;return;}closeAfterStop=true;return;
            }
            allowClose=true;Close();
        }
        protected override void SetVisibleCore(bool value){
            if(startInTray&&!IsHandleCreated){CreateHandle();value=false;startInTray=false;BeginInvoke((Action)(()=>CheckBundleAtStartup()));}
            base.SetVisibleCore(value);
        }
        protected override void WndProc(ref Message m){if(m.Msg==ShowExistingMessage){ShowWindow();return;}base.WndProc(ref m);}

        private void ShowWindow()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            bool ending=e.CloseReason==CloseReason.WindowsShutDown||e.CloseReason==CloseReason.TaskManagerClosing||e.CloseReason==CloseReason.ApplicationExitCall;
            if(!allowClose&&!ending){
                e.Cancel=true;HideToTray();string marker=Path.Combine(NativeProxy.Data,"tray-close-notice-shown");
                if(!File.Exists(marker)){TrayNotice("Приложение продолжает работать в трее. Чтобы закрыть полностью, используйте меню значка в трее → Закрыть приложение.");try{File.WriteAllText(marker,"1");}catch{}}
                return;
            }

            allowClose = true;
            refreshTimer.Stop();
            trayIcon.Visible = false;
            base.OnFormClosing(e);
        }

        private void SaveOperationResult()
        {
            if (elevatedProcess == null) return;
            try
            {
                if (!elevatedProcess.HasExited) return;
                int code = elevatedProcess.ExitCode;
                elevatedProcess.Dispose();
                elevatedProcess = null;

                string result = "";
                if (File.Exists(elevatedResultPath))
                {
                    result = File.ReadAllText(elevatedResultPath).Trim();
                    try { File.Delete(elevatedResultPath); } catch { }
                }
                Log(result.Length > 0 ? result : "Операция завершена: " + elevatedAction + " (код " + code + ").");
                if (elevatedAction == "save-game-filter" || elevatedAction == "save-update-preference")
                {
                    try
                    {
                        if (code != 0 || result.StartsWith("Ошибка:", StringComparison.OrdinalIgnoreCase))
                            throw new IOException(result.Length > 0 ? result : "Сохранение не выполнено.");
                        if (elevatedAction == "save-game-filter") CompleteGameSettingsSave();
                        else CompleteUpdatePreferenceSave(pendingUpdatePreference);
                    }
                    catch (Exception ex)
                    {
                        if (elevatedAction == "save-game-filter") GameSettingsSaveFailed("Не удалось сохранить настройки.");
                        else RestoreUpdatePreferenceUi();
                        MessageBox.Show(this, ex.Message, "Сохранение настроек", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
                if ((elevatedAction == "install-service" || elevatedAction == "remove-service" || elevatedAction == "stop-engine" || elevatedAction == "start-profile") &&
                    result.StartsWith("Ошибка:", StringComparison.OrdinalIgnoreCase))
                    MessageBox.Show(this, result,
                        elevatedAction == "stop-engine" ? "Не удалось остановить движок" : elevatedAction == "start-profile" ? "Не удалось включить стратегию" : "Не удалось изменить автозапуск",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                if (elevatedAction == "replace-active-fakes" || elevatedAction == "restore-active-fakes")
                    LoadFakeSelections();
                if (elevatedAction == "save-ipset-mode")
                {
                    if (code == 0 && !result.StartsWith("Ошибка:", StringComparison.OrdinalIgnoreCase)) ConfirmIpSetMode();
                    else MessageBox.Show(this, result.Length > 0 ? result : "Не удалось сохранить IP-фильтр.", "IP-фильтр", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                if (elevatedAction == "update-ipset")
                    ipsetModeBox.SelectedIndex = GetIpSetMode() == "loaded" ? 0 : GetIpSetMode() == "none" ? 1 : 2;
                if (stopAfterStart && elevatedAction == "start-profile")
                {
                    stopAfterStart = false;
                    InvokeElevated("stop-engine", "");
                    return;
                }
                RefreshStatus();
                if (closeAfterStop && !RuntimeInfo.Read(root).IsRunning)
                {
                    closeAfterStop = false;
                    allowClose = true;
                    Close();
                }
            }
            catch { }
        }

    }

    internal sealed class RuntimeInfo
    {
        private const uint ProcessQueryLimitedInformation = 0x1000;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder imageName, ref int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        public bool ServiceInstalled;
        public bool ServiceMatchesRoot;
        public bool ServiceInstalledElsewhere;
        public bool ServicePathKnown;
        public bool ServiceStartModeKnown;
        public bool ServiceAutoStart;
        public bool IsService;
        public bool IsRunning;
        public string ServiceStatus;
        public string ServiceBinaryPath;
        public string ServiceStrategy;
        public int ProcessCount;
        public List<string> OtherProcessPaths = new List<string>();

        public static RuntimeInfo Read(string root)
        {
            RuntimeInfo info = new RuntimeInfo();
            info.ServiceStatus = "не установлена";
            string imagePath = "";
            int startType = -1;
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\zapret_unified", false))
                {
                    if (key != null)
                    {
                        info.ServiceInstalled = true;
                        imagePath = Convert.ToString(key.GetValue("ImagePath", "", RegistryValueOptions.DoNotExpandEnvironmentNames));
                        object startValue = key.GetValue("Start", null);
                        if (startValue != null)
                        {
                            startType = Convert.ToInt32(startValue);
                            info.ServiceStartModeKnown = true;
                        }
                        info.ServiceStrategy = Convert.ToString(key.GetValue("zapret-discord-youtube", ""));
                    }
                }
            }
            catch { }

            info.ServiceAutoStart = startType == 2;

            if (info.ServiceInstalled)
            {
                try
                {
                    using (ServiceController service = new ServiceController("zapret_unified"))
                        info.ServiceStatus = service.Status.ToString();
                }
                catch { info.ServiceStatus = "состояние неизвестно"; }
            }

            string configuredBinary = GetServiceBinaryPath(imagePath);
            info.ServicePathKnown = !String.IsNullOrEmpty(configuredBinary);
            info.ServiceBinaryPath = configuredBinary;
            info.ServiceMatchesRoot = info.ServicePathKnown && IsEnginePath(root, configuredBinary);
            if(info.ServicePathKnown&&(String.Equals(configuredBinary,Assembly.GetExecutingAssembly().Location,StringComparison.OrdinalIgnoreCase)||String.Equals(Path.GetFileName(configuredBinary),"ZapretTG.exe",StringComparison.OrdinalIgnoreCase)))
                info.ServiceMatchesRoot=imagePath.IndexOf("--service-host \""+Path.GetFullPath(root)+"\"",StringComparison.OrdinalIgnoreCase)>=0;
            info.ServiceInstalledElsewhere = info.ServiceInstalled && !info.ServiceMatchesRoot;

            List<Process> matches = FindEngineProcesses(root, info.OtherProcessPaths);
            info.ProcessCount = matches.Count;
            foreach (Process process in matches) process.Dispose();
            bool serviceRunning = info.ServiceInstalled && info.ServiceMatchesRoot &&
                String.Equals(info.ServiceStatus, "Running", StringComparison.OrdinalIgnoreCase);
            info.IsService = serviceRunning;
            info.IsRunning = serviceRunning || matches.Count > 0;
            return info;
        }

        private static string GetServiceBinaryPath(string imagePath)
        {
            if (String.IsNullOrWhiteSpace(imagePath)) return null;
            string commandLine = Environment.ExpandEnvironmentVariables(imagePath.Trim());
            string executable;

            if (commandLine[0] == '\"')
            {
                int closingQuote = commandLine.IndexOf('\"', 1);
                if (closingQuote < 0) return null;
                executable = commandLine.Substring(1, closingQuote - 1);
            }
            else
            {
                int extension = commandLine.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                executable = extension >= 0
                    ? commandLine.Substring(0, extension + 4)
                    : commandLine.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            }

            if (String.IsNullOrWhiteSpace(executable)) return null;
            executable = executable.Trim().Trim('"');
            if (executable.StartsWith("\\??\\", StringComparison.Ordinal)) executable = executable.Substring(4);
            try { return Path.GetFullPath(executable); }
            catch { return null; }
        }

        private static bool IsEnginePath(string root, string path)
        {
            return BundleSetup.EngineNames.Any(name =>
                String.Equals(Path.GetFullPath(Path.Combine(root, "bin", name)), path, StringComparison.OrdinalIgnoreCase));
        }

        internal static List<Process> FindEngineProcesses(string root, List<string> otherPaths = null)
        {
            List<Process> matches = new List<Process>();
            foreach (Process process in BundleSetup.EngineNames.SelectMany(name => Process.GetProcessesByName(Path.GetFileNameWithoutExtension(name))))
            {
                try
                {
                    string actual = ReadExecutablePath(process);
                    if (IsEnginePath(root, actual)) matches.Add(process);
                    else
                    {
                        if (otherPaths != null) otherPaths.Add(String.IsNullOrEmpty(actual) ? "PID " + process.Id + ": путь неизвестен" : actual);
                        process.Dispose();
                    }
                }
                catch (Exception ex)
                {
                    if (otherPaths != null) otherPaths.Add("PID " + process.Id + ": путь недоступен (" + ex.Message + ")");
                    process.Dispose();
                }
            }
            return matches;
        }

        private static string ReadExecutablePath(Process process)
        {
            IntPtr handle = IntPtr.Zero;
            try
            {
                handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)process.Id);
                if (handle != IntPtr.Zero)
                {
                    StringBuilder imageName = new StringBuilder(32768);
                    int size = imageName.Capacity;
                    if (QueryFullProcessImageName(handle, 0, imageName, ref size))
                        return Path.GetFullPath(imageName.ToString());
                }
            }
            catch { }
            finally { if (handle != IntPtr.Zero) CloseHandle(handle); }

            // Keep the old query as a fallback on Windows versions that do not support
            // PROCESS_QUERY_LIMITED_INFORMATION or when the native call is unavailable.
            return Path.GetFullPath(process.MainModule.FileName);
        }
    }

    internal static class AdminActions
    {
        private const string IpSetUrl = "https://raw.githubusercontent.com/Flowseal/zapret-discord-youtube/refs/heads/main/.service/ipset-service.txt";
        private const string HostsUrl = "https://raw.githubusercontent.com/Flowseal/zapret-discord-youtube/refs/heads/main/.service/hosts";
        private const string HostsBlockStart = "# BEGIN ZAPRET DESKTOP HOSTS";
        private const string HostsBlockEnd = "# END ZAPRET DESKTOP HOSTS";
        private const string NoneMarker = "203.0.113.113/32";

        public static int Run(string[] args)
        {
            if (args.Length < 3) return 2;
            string action = args[0];
            string root = Path.GetFullPath(args[1]);
            string resultPath = args[args.Length - 1];
            string[] values = args.Skip(2).Take(args.Length - 3).ToArray();
            try
            {
                if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))throw new UnauthorizedAccessException("Требуются права администратора. Подтвердите запрос Windows.");
                if((action=="start-profile"||action=="install-service")&&values.Length>1&&values[1]=="switch-legacy")LegacyService.Pause(root);
                string message = Dispatch(action, root, values);
                WriteResult(resultPath, "Готово: " + message);
                return 0;
            }
            catch (Exception ex)
            {
                try{if((action=="start-profile"||action=="install-service")&&RuntimeInfo.Read(root).ProcessCount==0)LegacyService.Restore(root);}catch(Exception restore){ex=new Exception(ex.Message+" "+restore.Message);}
                WriteResult(resultPath, "Ошибка: " + ex.Message);
                return 1;
            }
        }

        private static string Dispatch(string action, string root, string[] values)
        {
            string binary = BundleSetup.EnginePath(root);
            if (!File.Exists(binary)) throw new FileNotFoundException("Не найден движок Zapret.", binary);

            if (action == "start-profile")
            {
                string file = values.FirstOrDefault();
                if (String.IsNullOrEmpty(file)) throw new InvalidOperationException("Не выбрана стратегия.");
                string batch = Path.GetFullPath(Path.Combine(root, file));
                if (!batch.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(batch))
                    throw new FileNotFoundException("Файл стратегии не найден.", batch);
                RuntimeInfo runtime = RuntimeInfo.Read(root);
                if (runtime.ServiceInstalledElsewhere)
                    throw new InvalidOperationException("Найдена служба zapret из другой папки. Остановите её или запустите приложение из папки, к которой относится служба.");
                if (runtime.IsRunning) throw new InvalidOperationException("Движок уже запущен.");
                // START launches a long-lived child. It must not inherit captured output pipes.
                StrategyLauncher.Start(root, file);
                DateTime startDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
                do
                {
                    runtime = RuntimeInfo.Read(root);
                    if (runtime.ProcessCount > 0)
                        return "Стратегия «" + Path.GetFileNameWithoutExtension(batch) + "» запущена.";
                    Thread.Sleep(250);
                }
                while (DateTime.UtcNow < startDeadline);
                throw new InvalidOperationException("Командный файл завершился, но процесс Zapret из этой папки не появился. Проверьте диагностику и ошибки запуска.");
            }
            if (action == "stop-engine")
            {
                StopEngine(root);
                return "Движок остановлен.";
            }
            if (action == "install-service")
            {
                string selected = values.FirstOrDefault();
                if (String.IsNullOrEmpty(selected)) throw new InvalidOperationException("Не выбрана стратегия.");
                RuntimeInfo runtime = RuntimeInfo.Read(root);
                if (runtime.ServiceInstalledElsewhere)
                    throw new InvalidOperationException("Найдена служба zapret из другой папки.");
                if (!runtime.IsService && runtime.ProcessCount > 0) KillMatchingProcesses(root);
                InstallService(root, selected);
                return "Служба установлена. Профиль: " + Path.GetFileNameWithoutExtension(selected) + ".";
            }
            if (action == "remove-service")
            {
                RemoveService(root);
                RuntimeInfo removed = RuntimeInfo.Read(root);
                if (removed.ServiceInstalled && removed.ServiceMatchesRoot)
                    throw new InvalidOperationException("Служба ещё удаляется. Повторите проверку через несколько секунд.");
                return "Служба удалена. Драйвер WinDivert оставлен доступным для других программ.";
            }
            if (action == "save-game-filter")
            {
                if (values.Length < 3) throw new InvalidOperationException("Не заданы параметры фильтра.");
                MainForm.WriteGameSettings(root, values[0], values[1], values[2]);
                return "Настройки фильтра игр сохранены.";
            }
            if (action == "save-ipset-mode")
            {
                if (values.Length < 2) throw new InvalidOperationException("Не задан режим IP-фильтра.");
                MainForm.WriteIpSetMode(root, values[0], values[1]);
                return "Режим IP-фильтра изменён.";
            }
            if(action=="rebind-service"){
                RuntimeInfo service=RuntimeInfo.Read(root);
                if(!service.ServiceInstalled)return "Служба не установлена.";
                if(!service.ServiceMatchesRoot||!File.Exists(Path.Combine(root,".unified-owned")))throw new IOException("Служба относится к другой папке и не была изменена.");
                string host=Path.Combine(root,"ZapretTG.exe");if(!File.Exists(host))throw new FileNotFoundException("Установленное приложение не найдено.",host);
                string image="\""+host+"\" --service-host \""+root+"\"";
                RunHiddenCommand("sc.exe","config zapret_unified binPath= \""+image.Replace("\"","\\\"")+"\"",root,20000);
                return "Путь службы обновлён. Текущий запуск не прерывался.";
            }
            if (action == "save-update-preference")
            {
                MainForm.WriteUpdatePreference(root, values.Length > 0 && values[0] == "1");
                return "Настройка проверки обновлений сохранена.";
            }
            if (action == "update-ipset")
            {
                UpdateIpSet(root);
                return "IP-список обновлён из репозитория Flowseal.";
            }
            if (action == "update-hosts")
            {
                UpdateHosts(root);
                return "Записи hosts из репозитория применены; исходный файл сохранён в .app-backups\\hosts.original.";
            }
            if (action == "restore-hosts")
            {
                RestoreHosts(root);
                return "Исходный системный файл hosts восстановлен из резервной копии.";
            }
            if (action == "replace-active-fakes")
            {
                if (values.Length < 2) throw new InvalidOperationException("Выберите оба шаблона.");
                ReplaceActiveFake(root, "ACTIVE_DISCORD_UDP.bin", values[0]);
                ReplaceActiveFake(root, "ACTIVE_GAME_UDP.bin", values[1]);
                return "Шаблоны Discord UDP и игр UDP заменены. Исходники сохранены в .app-backups.";
            }
            if (action == "restore-active-fakes")
            {
                RestoreActiveFakes(root);
                return "Исходные ACTIVE-файлы восстановлены.";
            }
            if (action == "run-tests")
            {
                RunTests(root);
                return "Тест стратегий запущен в отдельном окне PowerShell.";
            }

            throw new InvalidOperationException("Неизвестная операция: " + action);
        }

        private static void ReplaceActiveFake(string root, string activeName, string candidateName)
        {
            if (RuntimeInfo.Read(root).IsRunning)
                throw new InvalidOperationException("Остановите движок перед заменой шаблонов.");

            string bin = Path.GetFullPath(Path.Combine(root, "bin"));
            if (Path.GetFileName(candidateName) != candidateName ||
                !candidateName.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) ||
                candidateName.StartsWith("ACTIVE_", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Недопустимый файл шаблона.");

            string candidate = Path.GetFullPath(Path.Combine(bin, candidateName));
            if (!String.Equals(Path.GetDirectoryName(candidate), bin, StringComparison.OrdinalIgnoreCase) || !File.Exists(candidate))
                throw new FileNotFoundException("Файл шаблона не найден.", candidateName);

            string target = Path.Combine(bin, activeName);
            if (!File.Exists(target)) throw new FileNotFoundException("Не найден активный файл.", target);

            string backupDirectory = Path.Combine(root, ".app-backups");
            Directory.CreateDirectory(backupDirectory);
            string backup = Path.Combine(backupDirectory, activeName + ".original");
            if (!File.Exists(backup)) File.Copy(target, backup);

            string temporary = target + ".new";
            File.Copy(candidate, temporary, true);
            if (File.Exists(target)) File.Replace(temporary, target, null, true);
            else File.Move(temporary, target);
        }

        private static void RestoreActiveFakes(string root)
        {
            if (RuntimeInfo.Read(root).IsRunning)
                throw new InvalidOperationException("Остановите движок перед восстановлением шаблонов.");

            string backupDirectory = Path.Combine(root, ".app-backups");
            string[] names = new string[] { "ACTIVE_DISCORD_UDP.bin", "ACTIVE_GAME_UDP.bin" };
            bool restored = false;
            foreach (string name in names)
            {
                string backup = Path.Combine(backupDirectory, name + ".original");
                string target = Path.Combine(root, "bin", name);
                if (!File.Exists(backup)) continue;
                File.Copy(backup, target, true);
                restored = true;
            }
            if (!restored) throw new FileNotFoundException("Сохранённые оригиналы не найдены.");
        }

        private static void RunTests(string root)
        {
            RuntimeInfo runtime = RuntimeInfo.Read(root);
            if (runtime.ServiceInstalled)
                throw new InvalidOperationException("Удалите службу zapret перед запуском тестов.");

            string testScript = Path.Combine(root, "utils", "test zapret.ps1");
            if (!File.Exists(testScript)) throw new FileNotFoundException("Не найден сценарий тестов.", testScript);

            string powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
            ProcessStartInfo info = new ProcessStartInfo();
            info.FileName = powershell;
            info.Arguments = "-NoExit -NoProfile -ExecutionPolicy Bypass -File \"" + testScript + "\"";
            info.WorkingDirectory = root;
            info.UseShellExecute = true;
            info.WindowStyle = ProcessWindowStyle.Normal;
            Process.Start(info);
        }

        private static void InstallService(string root, string selected)
        {
            if(LegacyService.AutoStartEnabled())throw new InvalidOperationException("У прежнего Zapret включён автозапуск. Два движка при включении Windows будут конфликтовать. Отключите автозапуск в прежнем приложении, затем повторите установку. Настройки прежнего Zapret не изменены.");
            List<Strategy> profiles = MainForm.DiscoverStrategies(root);
            Strategy profile = profiles.FirstOrDefault(item => String.Equals(item.FileName, selected, StringComparison.OrdinalIgnoreCase));
            if (profile == null) throw new FileNotFoundException("Стратегия не найдена.", selected);

            string arguments=StrategyLauncher.Arguments(root,profile.FileName);
            RuntimeInfo before=RuntimeInfo.Read(root);
            if(before.ServiceInstalledElsewhere)throw new InvalidOperationException("Служба относится к другой папке.");
            StopEngine(root, false);
            string image="\""+Application.ExecutablePath+"\" --service-host \""+Path.GetFullPath(root)+"\"";
            string verb=before.ServiceInstalled?"config":"create";
            RunHiddenCommand("sc.exe",verb+" zapret_unified binPath= \""+image.Replace("\"","\\\"")+"\" start= auto DisplayName= \"Zapret + TG\"",root,20000);
            using(RegistryKey key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\zapret_unified",true)){
                if(key==null)throw new IOException("Не удалось записать настройки службы.");
                key.SetValue("zapret-discord-youtube",Path.GetFileNameWithoutExtension(profile.FileName));
            }
            RunHiddenCommand("sc.exe","start zapret_unified",root,20000);            RuntimeInfo installed = WaitForServiceReady(root, TimeSpan.FromSeconds(20));
            if (!installed.ServiceInstalled || !installed.ServiceMatchesRoot)
                throw new InvalidOperationException("Сценарий завершился, но служба Zapret не появилась в системе.");
            if (!installed.ServiceAutoStart)
                throw new InvalidOperationException("Служба создана, но Windows не настроена запускать её автоматически.");
            string expectedStrategy = Path.GetFileNameWithoutExtension(profile.FileName);
            if (!String.Equals(installed.ServiceStrategy, expectedStrategy, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Служба создана, но в Windows записана другая стратегия: " + (String.IsNullOrWhiteSpace(installed.ServiceStrategy) ? "не указана" : installed.ServiceStrategy) + ".");
            if (!String.Equals(installed.ServiceStatus, "Running", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Служба установлена, но не запустилась. Состояние: " + installed.ServiceStatus + ".");
            if (installed.ProcessCount == 0)
                throw new InvalidOperationException("Служба сообщает о запуске, но процесс Zapret из выбранной папки не найден.");
        }

        internal static void UpdateServiceStrategy(string root, string previous, bool restart)
        {
            List<Strategy> profiles = MainForm.DiscoverStrategies(root);
            Strategy profile = profiles.FirstOrDefault(item =>
                String.Equals(Path.GetFileNameWithoutExtension(item.FileName), previous, StringComparison.OrdinalIgnoreCase))
                ?? profiles.FirstOrDefault(item => item.FileName.Equals("general.bat", StringComparison.OrdinalIgnoreCase))
                ?? profiles.FirstOrDefault();
            if (profile == null) throw new IOException("Не найдена стратегия службы Zapret.");
            StrategyLauncher.Arguments(root, profile.FileName);
            using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\zapret_unified", true))
            {
                if (key == null) throw new IOException("Служба Zapret недоступна.");
                key.SetValue("zapret-discord-youtube", Path.GetFileNameWithoutExtension(profile.FileName));
            }
            if (!restart) return;
            try
            {
                RunHiddenCommand("sc.exe", "start zapret_unified", root, 20000);
                RuntimeInfo info = WaitForServiceReady(root, TimeSpan.FromSeconds(20));
                if (!info.IsService || info.ProcessCount == 0)
                    throw new IOException("Служба Zapret не запустилась после обновления.");
            }
            catch
            {
                StopEngine(root, false);
                throw;
            }
        }

        private static RuntimeInfo WaitForServiceReady(string root, TimeSpan timeout)
        {
            DateTime deadline = DateTime.UtcNow + timeout;
            RuntimeInfo info;
            do
            {
                info = RuntimeInfo.Read(root);
                if (info.ServiceInstalledElsewhere) return info;
                if (info.ServiceInstalled && info.ServiceMatchesRoot &&
                    String.Equals(info.ServiceStatus, "Running", StringComparison.OrdinalIgnoreCase))
                    return info;
                Thread.Sleep(500);
            }
            while (DateTime.UtcNow < deadline);

            return RuntimeInfo.Read(root);
        }

        private static void RemoveService(string root)
        {
            RuntimeInfo info = RuntimeInfo.Read(root);
            if (info.ServiceInstalled && !info.ServiceMatchesRoot)
                throw new InvalidOperationException("Найдена служба zapret из другой папки. Она не была изменена.");

            if (info.ServiceInstalled)
            {
                RunHiddenCommand("sc.exe", "stop zapret_unified", root, 20000, true);
                if (!WaitForStopped(TimeSpan.FromSeconds(20)))
                    throw new InvalidOperationException("Служба zapret не перешла в состояние «Остановлена».");
                RunHiddenCommand("sc.exe", "delete zapret_unified", root, 20000);
            }

            KillMatchingProcesses(root);
            LegacyService.Restore(root);
        }

        internal static void StopEngine(string root, bool restoreLegacy = true)
        {
            RuntimeInfo info = RuntimeInfo.Read(root);
            if (info.ServiceInstalled && info.ServiceMatchesRoot &&
                !String.Equals(info.ServiceStatus, "Stopped", StringComparison.OrdinalIgnoreCase) &&
                !String.Equals(info.ServiceStatus, "не установлена", StringComparison.OrdinalIgnoreCase))
            {
                RunHiddenCommand("sc.exe", "stop zapret_unified", root, 20000, true);
                if (!WaitForStopped(TimeSpan.FromSeconds(20)))
                    throw new InvalidOperationException("Служба zapret не перешла в состояние «Остановлена».");
            }
            KillMatchingProcesses(root);

            DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            RuntimeInfo stopped;
            do
            {
                stopped = RuntimeInfo.Read(root);
                bool matchingServiceActive = stopped.ServiceInstalled && stopped.ServiceMatchesRoot &&
                    !String.Equals(stopped.ServiceStatus, "Stopped", StringComparison.OrdinalIgnoreCase) &&
                    !String.Equals(stopped.ServiceStatus, "не установлена", StringComparison.OrdinalIgnoreCase);
                if (!matchingServiceActive && stopped.ProcessCount == 0){LegacyService.ReleaseDriver(root);if(restoreLegacy)LegacyService.Restore(root);return;}
                Thread.Sleep(250);
            }
            while (DateTime.UtcNow < deadline);

            if (stopped.ServiceInstalled && stopped.ServiceMatchesRoot &&
                !String.Equals(stopped.ServiceStatus, "Stopped", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Движок не остановлен: состояние службы — " + stopped.ServiceStatus + ".");
            if (stopped.ProcessCount > 0)
                throw new InvalidOperationException("Не удалось завершить " + stopped.ProcessCount + " процесс(а) Zapret из этой папки.");
        }

        private static bool WaitForStopped(TimeSpan timeout)
        {
            try
            {
                using (ServiceController service = new ServiceController("zapret_unified"))
                {
                    service.Refresh();
                    if (service.Status == ServiceControllerStatus.Stopped) return true;
                    service.WaitForStatus(ServiceControllerStatus.Stopped, timeout);
                    service.Refresh();
                    return service.Status == ServiceControllerStatus.Stopped;
                }
            }
            catch (InvalidOperationException) { return true; }
            catch { return false; }
        }

        private static void KillMatchingProcesses(string root)
        {
            foreach (Process process in RuntimeInfo.FindEngineProcesses(root))
            {
                try
                {
                    process.Kill();
                    process.WaitForExit(5000);
                }
                catch { }
                finally { process.Dispose(); }
            }
        }

        private static void RunHiddenCommand(string fileName, string arguments, string workingDirectory, int timeout)
        {
            RunHiddenCommand(fileName, arguments, workingDirectory, timeout, false);
        }

        private static void RunHiddenCommand(string fileName, string arguments, string workingDirectory, int timeout, bool allowNonZero)
        {
            RunHiddenCommand(fileName, arguments, workingDirectory, timeout, allowNonZero, true);
        }

        private static void RunHiddenCommand(string fileName, string arguments, string workingDirectory, int timeout, bool allowNonZero, bool captureOutput)
        {
            RunHiddenCommand(fileName, arguments, workingDirectory, timeout, allowNonZero, captureOutput, false);
        }

        private static void RunHiddenCommand(string fileName, string arguments, string workingDirectory, int timeout, bool allowNonZero, bool captureOutput, bool suppressStrategyUpdateCheck)
        {
            ProcessStartInfo info = new ProcessStartInfo();
            info.FileName = fileName;
            info.Arguments = arguments;
            info.WorkingDirectory = workingDirectory;
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            if (suppressStrategyUpdateCheck) info.EnvironmentVariables["NO_UPDATE_CHECK"] = "1";
            info.RedirectStandardOutput = captureOutput;
            info.RedirectStandardError = captureOutput;
            StringBuilder capturedOutput = new StringBuilder();
            object outputLock = new object();
            bool outputClosed = !captureOutput;
            bool errorClosed = !captureOutput;
            using (Process process = new Process())
            {
                process.StartInfo = info;
                process.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
                {
                    lock (outputLock)
                    {
                        if (e.Data == null) outputClosed = true;
                        else
                        {
                            capturedOutput.AppendLine(e.Data);
                            if (capturedOutput.Length > 12000) capturedOutput.Remove(0, capturedOutput.Length - 12000);
                        }
                    }
                };
                process.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
                {
                    lock (outputLock)
                    {
                        if (e.Data == null) errorClosed = true;
                        else
                        {
                            capturedOutput.AppendLine(e.Data);
                            if (capturedOutput.Length > 12000) capturedOutput.Remove(0, capturedOutput.Length - 12000);
                        }
                    }
                };
                if (!process.Start()) throw new InvalidOperationException("Не удалось запустить " + fileName + ".");
                if (captureOutput)
                {
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                }
                if (!process.WaitForExit(timeout))
                {
                    try { process.Kill(); } catch { }
                    throw new System.TimeoutException("Команда не завершилась вовремя: " + fileName);
                }
                // Parameterless WaitForExit also waits for EOF on inherited pipes. A child
                // launched by a batch file may keep them open for its entire lifetime.
                if (captureOutput)
                {
                    Stopwatch drain = Stopwatch.StartNew();
                    while (drain.ElapsedMilliseconds < 500)
                    {
                        lock (outputLock) if (outputClosed && errorClosed) break;
                        Thread.Sleep(10);
                    }
                    try { process.CancelOutputRead(); } catch (InvalidOperationException) { }
                    try { process.CancelErrorRead(); } catch (InvalidOperationException) { }
                }
                if (process.ExitCode != 0 && !allowNonZero)
                {
                    string details;
                    lock (outputLock) details = capturedOutput.ToString().Trim();
                    if (details.Length > 2000) details = details.Substring(details.Length - 2000);
                    throw new InvalidOperationException(fileName + " завершился с кодом " + process.ExitCode +
                        (details.Length > 0 ? ". " + details : "."));
                }
            }
        }

        private static void UpdateIpSet(string root)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(IpSetUrl);
            request.Method = "GET";
            request.Timeout = 30000;
            request.ReadWriteTimeout = 30000;
            request.UserAgent = "ZapretDesktop/1.0";

            string contents;
            using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
            {
                if (response.StatusCode != HttpStatusCode.OK) throw new InvalidOperationException("Сервер вернул HTTP " + (int)response.StatusCode + ".");
                using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                    contents = reader.ReadToEnd();
            }
            if (String.IsNullOrWhiteSpace(contents) || contents.Length > 20 * 1024 * 1024)
                throw new InvalidDataException("Сервер вернул пустой или слишком большой IP-список.");

            string target = Path.Combine(root, "lists", "ipset-all.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            string temporary = target + ".download";
            File.WriteAllText(temporary, contents, new UTF8Encoding(false));
            if (File.Exists(target)) File.Copy(target, target + ".backup", true);
            if (File.Exists(target)) File.Replace(temporary, target, null, true);
            else File.Move(temporary, target);
        }

        private static void UpdateHosts(string root)
        {
            string downloaded = DownloadHostsSource();
            HashSet<string> managedDomains;
            string[] normalizedSourceLines = NormalizeHostsSource(downloaded, out managedDomains);

            string hostsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "drivers", "etc", "hosts");
            if (!File.Exists(hostsPath)) throw new FileNotFoundException("Не найден системный файл hosts.", hostsPath);
            if (new FileInfo(hostsPath).Length > 16 * 1024 * 1024)
                throw new InvalidDataException("Системный hosts слишком велик для безопасного обновления.");

            string backupDirectory = Path.Combine(root, ".app-backups");
            Directory.CreateDirectory(backupDirectory);
            string backupPath = Path.Combine(backupDirectory, "hosts.original");
            if (!File.Exists(backupPath)) File.Copy(hostsPath, backupPath, false);

            string current = File.ReadAllText(hostsPath);
            List<string> mergedLines = RemoveManagedHostsEntries(current, managedDomains);
            if (mergedLines.Count > 0 && mergedLines[mergedLines.Count - 1].Length > 0)
                mergedLines.Add("");
            mergedLines.Add(HostsBlockStart);
            mergedLines.AddRange(normalizedSourceLines);
            mergedLines.Add(HostsBlockEnd);
            string updated = String.Join(Environment.NewLine, mergedLines.ToArray()) + Environment.NewLine;

            WriteHostsAtomically(hostsPath, updated);
            FlushDnsCache();
        }

        private static void RestoreHosts(string root)
        {
            string backupPath = Path.Combine(root, ".app-backups", "hosts.original");
            if (!File.Exists(backupPath)) throw new FileNotFoundException("Резервная копия hosts не найдена.", backupPath);

            string hostsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "drivers", "etc", "hosts");
            if (!File.Exists(hostsPath)) throw new FileNotFoundException("Не найден системный файл hosts.", hostsPath);

            string temporary = hostsPath + ".zapret-" + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(backupPath, temporary, false);
                File.Replace(temporary, hostsPath, null, true);
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    try { File.Delete(temporary); } catch { }
                }
            }
            FlushDnsCache();
        }

        private static string DownloadHostsSource()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(HostsUrl);
            request.Method = "GET";
            request.Timeout = 20000;
            request.ReadWriteTimeout = 20000;
            request.UserAgent = "ZapretDesktop/1.0";
            using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
            {
                if (response.StatusCode != HttpStatusCode.OK)
                    throw new InvalidOperationException("Сервер вернул HTTP " + (int)response.StatusCode + ".");
                if (response.ContentLength > 2 * 1024 * 1024)
                    throw new InvalidDataException("Файл hosts из репозитория слишком велик.");

                using (Stream stream = response.GetResponseStream())
                using (MemoryStream buffer = new MemoryStream())
                {
                    byte[] chunk = new byte[8192];
                    int count;
                    while ((count = stream.Read(chunk, 0, chunk.Length)) > 0)
                    {
                        if (buffer.Length + count > 2 * 1024 * 1024)
                            throw new InvalidDataException("Файл hosts из репозитория слишком велик.");
                        buffer.Write(chunk, 0, count);
                    }
                    string text = new UTF8Encoding(false, true).GetString(buffer.ToArray());
                    return text.TrimStart('\uFEFF');
                }
            }
        }

        private static string[] NormalizeHostsSource(string contents, out HashSet<string> domains)
        {
            List<string> lines = new List<string>();
            HashSet<string> roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            domains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int mappedNames = 0;
            using (StringReader reader = new StringReader(contents))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (lines.Count >= 10000) throw new InvalidDataException("В файле hosts слишком много строк.");
                    string trimmed = line.Trim();
                    if (trimmed.Length == 0 || trimmed.StartsWith("#", StringComparison.Ordinal))
                    {
                        lines.Add(line);
                        continue;
                    }

                    int commentIndex = line.IndexOf('#');
                    string data = (commentIndex >= 0 ? line.Substring(0, commentIndex) : line).Trim();
                    string[] parts = Regex.Split(data, @"\s+");
                    IPAddress address;
                    if (parts.Length < 2 || !IPAddress.TryParse(parts[0], out address))
                        throw new InvalidDataException("Файл hosts содержит некорректную строку: " + line);

                    for (int i = 1; i < parts.Length; i++)
                    {
                        string host = parts[i].TrimEnd('.').ToLowerInvariant();
                        if (host.Length == 0 || host.Length > 253 ||
                            !Regex.IsMatch(host, @"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)*$"))
                            throw new InvalidDataException("Файл hosts содержит некорректное имя: " + parts[i]);
                        string root = HostsDomainRoot(host);
                        if (root == null)
                            throw new InvalidDataException("Файл hosts содержит домен вне списка GitHub, Telegram и Discord: " + host);
                        roots.Add(root);
                        domains.Add(host);
                        mappedNames++;
                    }
                    lines.Add(line);
                }
            }

            if (mappedNames < 10 || !roots.Contains("github.com") || !roots.Contains("githubusercontent.com") ||
                !roots.Contains("telegram.org") || !roots.Contains("discord.com"))
                throw new InvalidDataException("Файл hosts из репозитория неполон или имеет неизвестный формат.");
            return lines.ToArray();
        }

        private static string HostsDomainRoot(string host)
        {
            string[] allowed = new string[]
            {
                "github.com", "githubusercontent.com", "telegram.org", "telegram.me",
                "telegram.dog", "telegram.space", "t.me", "tg.dev", "telesco.pe", "discord.com", "discord.media"
            };
            foreach (string suffix in allowed)
            {
                if (String.Equals(host, suffix, StringComparison.OrdinalIgnoreCase) ||
                    host.EndsWith("." + suffix, StringComparison.OrdinalIgnoreCase)) return suffix;
            }
            return null;
        }

        private static List<string> RemoveManagedHostsEntries(string current, HashSet<string> managedDomains)
        {
            List<string> result = new List<string>();
            using (StringReader reader = new StringReader(current))
            {
                bool skipManagedBlock = false;
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string trimmed = line.Trim();
                    if (String.Equals(trimmed, HostsBlockStart, StringComparison.OrdinalIgnoreCase))
                    {
                        skipManagedBlock = true;
                        continue;
                    }
                    if (String.Equals(trimmed, HostsBlockEnd, StringComparison.OrdinalIgnoreCase))
                    {
                        skipManagedBlock = false;
                        continue;
                    }
                    if (skipManagedBlock) continue;

                    int commentIndex = line.IndexOf('#');
                    string data = (commentIndex >= 0 ? line.Substring(0, commentIndex) : line).Trim();
                    if (data.Length == 0)
                    {
                        result.Add(line);
                        continue;
                    }
                    string[] parts = Regex.Split(data, @"\s+");
                    IPAddress address;
                    if (parts.Length < 2 || !IPAddress.TryParse(parts[0], out address))
                    {
                        result.Add(line);
                        continue;
                    }

                    List<string> keep = new List<string>();
                    for (int i = 1; i < parts.Length; i++)
                    {
                        string host = parts[i].TrimEnd('.');
                        if (!managedDomains.Contains(host) && HostsDomainRoot(host.ToLowerInvariant()) == null) keep.Add(parts[i]);
                    }
                    if (keep.Count == parts.Length - 1)
                    {
                        result.Add(line);
                    }
                    else if (keep.Count > 0)
                    {
                        string replacement = parts[0] + "\t" + String.Join("\t", keep.ToArray());
                        if (commentIndex >= 0) replacement += " " + line.Substring(commentIndex);
                        result.Add(replacement);
                    }
                    else if (commentIndex >= 0)
                    {
                        result.Add(line.Substring(commentIndex));
                    }
                }
            }
            return result;
        }

        private static void WriteHostsAtomically(string target, string contents)
        {
            string temporary = target + ".zapret-" + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, contents, new UTF8Encoding(false));
                File.Replace(temporary, target, null, true);
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    try { File.Delete(temporary); } catch { }
                }
            }
        }

        private static void FlushDnsCache()
        {
            RunHiddenCommand("ipconfig.exe", "/flushdns", Environment.GetFolderPath(Environment.SpecialFolder.System), 30000, true);
        }

        private static void WriteResult(string path, string message)
        {
            try { File.WriteAllText(path, message, new UTF8Encoding(false)); }
            catch { }
        }
    }
}
