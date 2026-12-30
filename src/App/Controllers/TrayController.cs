using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.Controllers
{
    public sealed class TrayController : IDisposable
    {
        private readonly bool _isLabProfile;
        private readonly bool _showInstantReplay;
        private NotifyIcon _trayIcon;
        private ContextMenuStrip _trayMenu;
        private ToolStripMenuItem _itemShow;
        private ToolStripMenuItem _itemToggle;
        private ToolStripMenuItem _itemSaveIr;
        private ToolStripMenuItem _itemBookmark;
        private ToolStripMenuItem _itemViewer;
        private ToolStripMenuItem _itemFolder;
        private ToolStripMenuItem _itemAbout;
        private ToolStripMenuItem _itemExit;
        private Icon _appIcon;
        private bool _ownsIcon;
        private bool _authorized = true;
        private bool _disposed;

        public event Action ShowRequested;
        public event Action ToggleRecordRequested;
        public event Action SaveReplayRequested;
        public event Action BookmarkRequested;
        public event Action OpenViewerRequested;
        public event Action OpenFolderRequested;
        public event Action AboutRequested;
        public event Action ExitRequested;

        public Icon AppIcon { get { return _appIcon ?? SystemIcons.Application; } }
        public bool Visible
        {
            get { return _trayIcon != null && _trayIcon.Visible; }
            set { if (_trayIcon != null) _trayIcon.Visible = value; }
        }

        public TrayController() : this("en", false, false) { }

        public TrayController(string lang, bool isLabProfile, bool isRunning) : this(lang, isLabProfile, isRunning, isLabProfile) { }

        public TrayController(string lang, bool isLabProfile, bool isRunning, bool showInstantReplay)
        {
            _isLabProfile = isLabProfile;
            _showInstantReplay = showInstantReplay;
            LoadAppIcon();
            BuildMenu();
            _trayIcon = new NotifyIcon
            {
                Icon = AppIcon,
                Text = _isLabProfile ? ("Apsil Agent Lab " + AppInfo.TagVersion) : ("Apsil Agent " + AppInfo.TagVersion),
                ContextMenuStrip = _trayMenu,
                Visible = true
            };
            _trayIcon.DoubleClick += delegate { ShowRequested?.Invoke(); };
            UpdateState(isRunning, lang);
        }

        public void SetAuthorized(bool authorized)
        {
            _authorized = authorized;
            if (_itemToggle != null) _itemToggle.Enabled = authorized;
            if (_itemSaveIr != null) _itemSaveIr.Enabled = authorized;
            if (_itemBookmark != null) _itemBookmark.Enabled = authorized;
        }

        public void UpdateState(bool isRunning, string lang)
        {
            if (_disposed) return;
            string code = UiStrings.NormalizeLang(lang);

            if (_itemShow != null) _itemShow.Text = UiStrings.Get(code, "tray_open_short");
            if (_itemToggle != null) _itemToggle.Text = isRunning ? UiStrings.Get(code, "tray_stop") : UiStrings.Get(code, "tray_start");
            if (_itemSaveIr != null)
            {
                _itemSaveIr.Text = UiStrings.Get(code, "tray_save_ir");
                _itemSaveIr.Visible = _showInstantReplay;
            }
            if (_itemBookmark != null) _itemBookmark.Text = UiStrings.Get(code, "tray_bookmark");
            if (_itemViewer != null) _itemViewer.Text = UiStrings.Get(code, "tray_viewer");
            if (_itemFolder != null) _itemFolder.Text = UiStrings.Get(code, "tray_folder");
            if (_itemAbout != null) _itemAbout.Text = UiStrings.Get(code, "tray_about");
            if (_itemExit != null) _itemExit.Text = UiStrings.Get(code, "tray_exit");

            if (_trayIcon != null)
            {
                string title = _isLabProfile ? ("Apsil Agent Lab " + AppInfo.TagVersion) : ("Apsil Agent " + AppInfo.TagVersion);
                _trayIcon.Text = isRunning ? (title + " — REC") : title;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_trayIcon != null)
            {
                try { _trayIcon.Visible = false; } catch { }
                try { _trayIcon.Dispose(); } catch { }
                _trayIcon = null;
            }
            if (_trayMenu != null) { try { _trayMenu.Dispose(); } catch { } _trayMenu = null; }
            if (_ownsIcon && _appIcon != null) { try { _appIcon.Dispose(); } catch { } _appIcon = null; }
        }

        private void BuildMenu()
        {
            _trayMenu = new ContextMenuStrip
            {
                Renderer = new DarkMenuRenderer(),
                ShowImageMargin = false,
                BackColor = Color.FromArgb(20, 24, 32),
                ForeColor = Color.FromArgb(230, 234, 240)
            };

            _itemShow = new ToolStripMenuItem("Open", null, delegate { ShowRequested?.Invoke(); });
            _itemToggle = new ToolStripMenuItem("Start", null, delegate { if (_authorized) ToggleRecordRequested?.Invoke(); });
            _itemSaveIr = new ToolStripMenuItem("Instant Replay", null, delegate { if (_authorized) SaveReplayRequested?.Invoke(); });
            _itemBookmark = new ToolStripMenuItem("Bookmark", null, delegate { if (_authorized) BookmarkRequested?.Invoke(); });
            _itemViewer = new ToolStripMenuItem("Open Viewer", null, delegate { OpenViewerRequested?.Invoke(); });
            _itemFolder = new ToolStripMenuItem("Open Captures Folder", null, delegate { OpenFolderRequested?.Invoke(); });
            _itemAbout = new ToolStripMenuItem("About", null, delegate { AboutRequested?.Invoke(); });
            _itemExit = new ToolStripMenuItem("Exit", null, delegate { ExitRequested?.Invoke(); });

            _trayMenu.Items.AddRange(new ToolStripItem[]
            {
                _itemShow, _itemToggle, _itemSaveIr, _itemBookmark,
                new ToolStripSeparator(),
                _itemViewer, _itemFolder, _itemAbout,
                new ToolStripSeparator(),
                _itemExit
            });
        }

        private void LoadAppIcon()
        {
            string icoPath = FindAssetIconPath();
            if (!string.IsNullOrEmpty(icoPath))
            {
                try { _appIcon = new Icon(icoPath); _ownsIcon = true; return; } catch { }
            }
            try
            {
                string exe = Application.ExecutablePath;
                if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                {
                    Icon extracted = Icon.ExtractAssociatedIcon(exe);
                    if (extracted != null) { _appIcon = extracted; _ownsIcon = true; return; }
                }
            }
            catch { }
            _appIcon = SystemIcons.Application;
            _ownsIcon = false;
        }

        private static string FindAssetIconPath()
        {
            try
            {
                DirectoryInfo dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
                for (int level = 0; level <= 3 && dir != null; level++)
                {
                    string candidate = Path.Combine(dir.FullName, "assets", "apsil.ico");
                    if (File.Exists(candidate)) return candidate;
                    dir = dir.Parent;
                }
            }
            catch { }
            return null;
        }

        private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
        {
            public DarkMenuRenderer() : base(new DarkMenuColorTable()) { }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Enabled
                    ? (e.Item.Selected ? Color.FromArgb(245, 158, 11) : Color.FromArgb(230, 234, 240))
                    : Color.FromArgb(100, 116, 139);
                base.OnRenderItemText(e);
            }

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                int y = e.Item.ContentRectangle.Height / 2;
                using (Pen pen = new Pen(Color.FromArgb(37, 44, 58)))
                {
                    e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
                }
            }
        }

        private sealed class DarkMenuColorTable : ProfessionalColorTable
        {
            private static readonly Color Surface1 = Color.FromArgb(20, 24, 32);
            private static readonly Color Surface2 = Color.FromArgb(29, 34, 45);
            private static readonly Color Border = Color.FromArgb(37, 44, 58);

            public override Color ToolStripDropDownBackground { get { return Surface1; } }
            public override Color MenuBorder { get { return Border; } }
            public override Color MenuItemBorder { get { return Border; } }
            public override Color MenuItemSelected { get { return Surface2; } }
            public override Color ImageMarginGradientBegin { get { return Surface1; } }
            public override Color ImageMarginGradientMiddle { get { return Surface1; } }
            public override Color ImageMarginGradientEnd { get { return Surface1; } }
            public override Color SeparatorDark { get { return Border; } }
            public override Color SeparatorLight { get { return Border; } }
        }
    }
}
