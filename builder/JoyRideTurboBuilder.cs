// Joy Ride Turbo: Recompiled - Legal Local PC Port Builder (WPF)
// 100% original procedural UI inspired by arcade desert racing menus.
// Zero copyrighted game assets or binaries included. Compiles locally from user's own Xbox 360 dump.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace JoyRideTurboBuilder
{
    public class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            app.DispatcherUnhandledException += (s, e) =>
            {
                try
                {
                    File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "builder_error.log"),
                        DateTime.Now.ToString("s") + " " + e.Exception.ToString() + "\r\n\r\n");
                }
                catch { }
                MessageBox.Show("Builder error:\n\n" + e.Exception.Message,
                    "Joy Ride Turbo: PC Builder", MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };
            var win = new BuilderWindow(args);
            app.Run(win);
        }
    }

    public class MenuItemEntry
    {
        public string Title;
        public string PageKey;
        public Border RowBorder;
        public Grid RibbonGrid;
        public System.Windows.Shapes.Path LabelEmbossPath;
        public System.Windows.Shapes.Path LabelShadowPath;
        public System.Windows.Shapes.Path LabelMainPath;
        public UIElement ButtonBadge;
    }

    public class BuilderWindow : Window
    {
        private readonly List<MenuItemEntry> _menuItems = new List<MenuItemEntry>();
        private int _selectedIndex = 0;
        private readonly Dictionary<string, FrameworkElement> _pages = new Dictionary<string, FrameworkElement>();
        private ContentControl _pageHost;

        // State
        private string _dumpPath = "";
        private string _dumpKind = "None"; // "STFS", "XEX2", "None"
        private string _portRoot = "";
        private string _sdkRoot = "";
        private string _assetsDir = "";
        private string _outputExe = "";
        private BitmapImage _imgBackdrop;
        private BitmapImage _imgRibbon;
        private BitmapImage _imgBtnA;
        private BitmapImage _imgBtnB;
        private BitmapImage _imgSonaBadge;
        private string _avatarGamertag = "";
        private TextBox _avatarGamertagBox;
        private string _playerName = "";
        private TextBox _playerNameBox;
        private TextBlock _avatarStatusText;
        private Image _avatarPreviewImage;
        private WriteableBitmap _avatarPreviewBitmap;
        private TextBlock _avatarPreviewOverlayText;
        private Border _avatarPreviewStage;
        private SonaPreviewEngine _sonaPreview;
        private byte[] _avatarPreviewManifest;
        private float _avatarPreviewTurn = 14f;
        private float _avatarPreviewPitch = 4f;
        private float _avatarPreviewZoom = 1.0f;
        private int _avatarPreviewPreset = 0; // 0 = Full, 2 = Bust
        private string _avatarPreviewClip = "GenericWave";
        private float _avatarPreviewTime = 1.15f;
        private bool _avatarPreviewAutoSpin = false;
        private bool _avatarPreviewDragging = false;
        private Point _avatarPreviewDragLast;
        private System.Windows.Threading.DispatcherTimer _avatarSpinTimer;
        private Button _avatarPresetBtn;
        private Button _avatarPoseBtn;
        private Button _avatarSpinBtn;
        private string _targetFps = "120.0";
        private string _resScale = "2";
        private string _gpuBackend = "d3d12";
        private string _fxaaMode = "fxaa"; // "none", "fxaa", "fxaa_extreme"
        private string _shadowQuality = "high"; // "ultra", "high", "medium", "low"
        private bool _keepMsaa = false;
        private TextBlock _gfxStatusText;
        private bool _isBuilding = false;
        private CancellationTokenSource _buildCts;

        // Controls configuration (persisted to builder_controls.ini & passed to joy_ride_turbo.exe)
        private readonly Dictionary<string, string> _keyBinds = new Dictionary<string, string>();
        private readonly Dictionary<string, string> _padBinds = new Dictionary<string, string>();
        private bool _padVibration = true;
        private string _padDeadzone = "0.05";
        private string _padDriver = "sdl3";
        private string _modelDataDir = "";
        private TextBlock _modelDataDirText;
        private bool _controlsShowPadTab = false;
        private string _capturingKeySetting = null;
        private int _capturingKeySlot = 0; // 0 = primary, 1 = alt
        private string _capturingPadAction = null;
        private TextBlock _controlsStatusText;
        private UIElement _controlsKbPanel;
        private UIElement _controlsPadPanel;
        private Border _controlsKbTabBtn;
        private Border _controlsPadTabBtn;
        private readonly Dictionary<string, Border[]> _kbBindPills = new Dictionary<string, Border[]>();
        private readonly Dictionary<string, Border> _padBindPills = new Dictionary<string, Border>();
        private StackPanel _padTuningHost;

        // Dynamic UI controls
        private bool _controllerActive = false;
        private Point _lastMousePos = new Point(-1, -1);
        private StackPanel _footerControllerPrompts;
        private StackPanel _footerMousePrompts;
        private System.Windows.Threading.DispatcherTimer _xinputTimer;
        private ushort _prevPadButtons = 0;
        private int _prevStickDir = 0;
        private DateTime _lastPadNavTime = DateTime.MinValue;

        private TextBlock _dumpTitleText;
        private TextBlock _dumpDetailText;
        private Border _dumpDropZone;
        private Border _dumpBadge;
        private TextBlock _dumpBadgeText;
        private Border _progressFill;
        private ColumnDefinition _progressFillCol;
        private ColumnDefinition _progressRestCol;
        private Grid _scaledRoot;
        private ScaleTransform _uiScale;
        private TextBlock _progressLabel;
        private TextBlock _progressPctText;
        private readonly List<Border> _stepDots = new List<Border>();
        private readonly List<TextBlock> _stepLabels = new List<TextBlock>();
        private TextBox _logBox;
        private Button _buildActionBtn;
        private Button _launchQuickBtn;
        private TextBlock _footerStatus;
        private TextBlock _launchStatusText;
        private Button _launchBigBtn;
        private StackPanel _toolchainList;

        // Colors & Typography matching Joy Ride Turbo's exact UI (chunky bold condensed grotesque & vintage slab-serif)
        private static Color C(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }
        private static SolidColorBrush B(string hex) { return new SolidColorBrush(C(hex)); }
        private static readonly FontFamily FontMenu = new FontFamily("Bahnschrift Condensed, Liberation Sans, Arial");
        private static readonly FontFamily FontMenuRow = new FontFamily("Franklin Gothic, Arial, Segoe UI");
        private static readonly FontFamily FontHeader = new FontFamily("DejaVu Serif, Georgia, Cambria, Times New Roman");
        private static readonly FontFamily FontGlyph = new FontFamily("Segoe UI Black, Arial Black, Arial");

        // Reusable menu text brushes & effects for instant crisp selection switching
        private static Brush CreateMenuUnselectedFill()
        {
            return new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1),
                GradientStops = new GradientStopCollection
                {
                    new GradientStop(C("#14110E"), 0.0),
                    new GradientStop(C("#221E1A"), 0.45),
                    new GradientStop(C("#2B2621"), 1.0)
                }
            };
        }

        private static Brush CreateMenuSelectedFill()
        {
            return new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1),
                GradientStops = new GradientStopCollection
                {
                    new GradientStop(C("#FFFFFF"), 0.0),
                    new GradientStop(C("#FFFFFF"), 0.62),
                    new GradientStop(C("#FFF3D6"), 1.0)
                }
            };
        }

        public BuilderWindow(string[] args)
        {
            Title = "Joy Ride Turbo: Recompiled - PC Builder";
            Width = 1280;
            Height = 720;
            MinWidth = 1024;
            MinHeight = 576;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = B("#090909");
            AllowDrop = true;
            DragOver += OnWindowDragOver;
            Drop += OnWindowDrop;
            PreviewKeyDown += OnWindowKeyDown;
            PreviewMouseMove += OnWindowMouseMove;
            PreviewMouseDown += (s, e) => SetInputMode(false);
            SizeChanged += (s, e) => UpdateUiScale();
            Closed += (s, e) =>
            {
                try { if (_avatarSpinTimer != null) _avatarSpinTimer.Stop(); } catch { }
                try { if (_sonaPreview != null) { _sonaPreview.Dispose(); _sonaPreview = null; } } catch { }
                try { Environment.Exit(0); } catch { }
            };

            DetectWorkspacePaths();
            InitDefaultControls();
            LoadControlsConfig();
            LoadMenuAssets();
            var appIcon = LoadAppIcon();
            if (appIcon != null) Icon = appIcon;
            BuildLayout();
            SelectMenu(0);
            StartControllerPolling();

            // Optional CLI flags: --page=N, --size=WxH, --controller, and --screenshot=path.png
            string shotPath = null;
            foreach (var a in args ?? new string[0])
            {
                if (a.StartsWith("--page=", StringComparison.OrdinalIgnoreCase))
                {
                    int idx;
                    if (int.TryParse(a.Substring(7), out idx) && idx >= 0 && idx < _menuItems.Count)
                        SelectMenu(idx);
                }
                else if (a.StartsWith("--size=", StringComparison.OrdinalIgnoreCase))
                {
                    var parts = a.Substring(7).ToLowerInvariant().Split('x');
                    int sw, sh;
                    if (parts.Length == 2 && int.TryParse(parts[0], out sw) && int.TryParse(parts[1], out sh))
                    {
                        Width = sw;
                        Height = sh;
                    }
                }
                else if (a.Equals("--controller", StringComparison.OrdinalIgnoreCase))
                {
                    SetInputMode(true);
                }
                else if (a.Equals("--controls-tab=pad", StringComparison.OrdinalIgnoreCase))
                {
                    SwitchControlsTab(true);
                }
                else if (a.StartsWith("--screenshot=", StringComparison.OrdinalIgnoreCase))
                {
                    shotPath = a.Substring(13);
                }
            }
            if (!string.IsNullOrEmpty(shotPath))
            {
                int shotDelayMs = 0;
                foreach (var a in args ?? new string[0])
                {
                    if (a.StartsWith("--delay=", StringComparison.OrdinalIgnoreCase))
                        int.TryParse(a.Substring(8), out shotDelayMs);
                }
                ContentRendered += (s, e) =>
                {
                    Action captureNow = () =>
                    {
                        try
                        {
                            var rootEl = Content as FrameworkElement;
                            if (rootEl != null)
                            {
                                int w = Math.Max(1, (int)Math.Round(rootEl.ActualWidth));
                                int h = Math.Max(1, (int)Math.Round(rootEl.ActualHeight));
                                var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                                rtb.Render(rootEl);
                                var enc = new PngBitmapEncoder();
                                enc.Frames.Add(BitmapFrame.Create(rtb));
                                Directory.CreateDirectory(Path.GetDirectoryName(shotPath));
                                using (var fs = File.Create(shotPath)) enc.Save(fs);
                            }
                        }
                        finally { Close(); }
                    };
                    if (shotDelayMs > 0)
                    {
                        var dt = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(shotDelayMs) };
                        dt.Tick += (ts, te) => { dt.Stop(); captureNow(); };
                        dt.Start();
                    }
                    else
                    {
                        Dispatcher.BeginInvoke(captureNow, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    }
                };
            }
        }

        private void DetectWorkspacePaths()
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] portCandidates = new[]
            {
                exeDir,
                Path.GetFullPath(Path.Combine(exeDir, "..")),
                Path.GetFullPath(Path.Combine(exeDir, "..", ".."))
            };
            foreach (var p in portCandidates)
            {
                if (File.Exists(Path.Combine(p, "joy_ride_turbo_manifest.toml")))
                {
                    _portRoot = p;
                    break;
                }
            }
            if (string.IsNullOrEmpty(_portRoot))
                _portRoot = exeDir;

            DirectoryInfo parentInfo = Directory.GetParent(_portRoot);
            string parentDir = (parentInfo != null) ? parentInfo.FullName : _portRoot;
            string[] sdkCandidates = new[]
            {
                Path.Combine(_portRoot, "rexglue-sdk", "win-amd64"),
                Path.Combine(parentDir, "tools", "rexglue-sdk", "win-amd64"),
                Path.Combine(exeDir, "rexglue-sdk", "win-amd64")
            };
            foreach (var s in sdkCandidates)
            {
                if (File.Exists(Path.Combine(s, "bin", "rexglue.exe")))
                {
                    _sdkRoot = s;
                    break;
                }
            }

            string builtExe = Path.Combine(_portRoot, "out", "build", "win-amd64", "Release", "joy_ride_turbo.exe");
            if (File.Exists(builtExe))
                _outputExe = builtExe;

            // Check for an already-extracted local dump next to the port folder
            string[] dumpCandidates = new[]
            {
                Path.Combine(_portRoot, "extracted", "default.xex"),
                Path.Combine(parentDir, "extracted", "default.xex")
            };
            foreach (var d in dumpCandidates)
            {
                if (File.Exists(d))
                {
                    _dumpPath = d;
                    _dumpKind = InspectDumpHeader(d);
                    break;
                }
            }
        }

        private void LoadMenuAssets()
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] dirs = new[]
            {
                Path.Combine(exeDir, "assets"),
                Path.Combine(_portRoot, "builder", "assets")
            };
            foreach (var d in dirs)
            {
                if (File.Exists(Path.Combine(d, "menu_backdrop.png")))
                {
                    _assetsDir = d;
                    break;
                }
            }
            if (!string.IsNullOrEmpty(_assetsDir))
            {
                _imgBackdrop = LoadBitmap(Path.Combine(_assetsDir, "menu_backdrop.png"));
                _imgRibbon = LoadBitmap(Path.Combine(_assetsDir, "ribbon_active.png"));
                _imgBtnA = LoadBitmap(Path.Combine(_assetsDir, "btn_a.png"));
                _imgBtnB = LoadBitmap(Path.Combine(_assetsDir, "btn_b.png"));
            }
            if (_imgBackdrop == null) _imgBackdrop = LoadEmbeddedBitmap("menu_backdrop.png");
            if (_imgRibbon == null) _imgRibbon = LoadEmbeddedBitmap("ribbon_active.png");
            if (_imgBtnA == null) _imgBtnA = LoadEmbeddedBitmap("btn_a.png");
            if (_imgBtnB == null) _imgBtnB = LoadEmbeddedBitmap("btn_b.png");

            // Load "Powered by 360sona" badge from disk or embedded assembly resource
            string[] badgePaths = new[]
            {
                Path.Combine(exeDir, "powered_by_360sona.png"),
                string.IsNullOrEmpty(_assetsDir) ? "" : Path.Combine(_assetsDir, "powered_by_360sona.png"),
                Path.Combine(_portRoot, "builder", "powered_by_360sona.png")
            };
            foreach (var bp in badgePaths)
            {
                if (string.IsNullOrEmpty(bp)) continue;
                _imgSonaBadge = LoadBitmap(bp);
                if (_imgSonaBadge != null) break;
            }
            if (_imgSonaBadge == null)
            {
                _imgSonaBadge = LoadEmbeddedBitmap("powered_by_360sona.png");
            }
        }

        private ImageSource LoadAppIcon()
        {
            try
            {
                byte[] icoBytes = null;
                if (!string.IsNullOrEmpty(_assetsDir))
                {
                    var diskIco = Path.Combine(_assetsDir, "app_icon.ico");
                    if (File.Exists(diskIco)) icoBytes = File.ReadAllBytes(diskIco);
                }
                if (icoBytes == null)
                {
                    var asm = System.Reflection.Assembly.GetExecutingAssembly();
                    using (var s = asm.GetManifestResourceStream("app_icon.ico"))
                    {
                        if (s != null)
                        {
                            using (var tmp = new MemoryStream())
                            {
                                s.CopyTo(tmp);
                                icoBytes = tmp.ToArray();
                            }
                        }
                    }
                }
                if (icoBytes != null && icoBytes.Length > 0)
                {
                    // Keep all ICO resolution frames available so WPF picks native 16/24/32/48px icons.
                    var ms = new MemoryStream(icoBytes);
                    var dec = new IconBitmapDecoder(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    if (dec.Frames.Count > 0) return dec.Frames[0];
                }
            }
            catch { }
            if (!string.IsNullOrEmpty(_assetsDir))
            {
                var diskPng = LoadBitmap(Path.Combine(_assetsDir, "app_icon.png"));
                if (diskPng != null) return diskPng;
            }
            return LoadEmbeddedBitmap("app_icon.png");
        }

        private static BitmapImage LoadEmbeddedBitmap(string resourceName)
        {
            try
            {
                var asm = System.Reflection.Assembly.GetExecutingAssembly();
                using (var stream = asm.GetManifestResourceStream(resourceName))
                {
                    if (stream == null) return null;
                    var bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.StreamSource = stream;
                    bi.EndInit();
                    bi.Freeze();
                    return bi;
                }
            }
            catch { return null; }
        }

        private static BitmapImage LoadBitmap(string path)
        {
            if (!File.Exists(path)) return null;
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.UriSource = new Uri(path, UriKind.Absolute);
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch { return null; }
        }

        private void UpdateUiScale()
        {
            if (_uiScale == null || _scaledRoot == null) return;
            double cw = ActualWidth;
            double ch = ActualHeight;
            if (cw < 100 || ch < 100) return;
            // Account for window chrome / titlebar using content host bounds if available
            var host = Content as FrameworkElement;
            if (host != null && host.ActualWidth > 100 && host.ActualHeight > 100)
            {
                cw = host.ActualWidth;
                ch = host.ActualHeight;
            }
            // Design reference is 1280x720; scale smoothly to fit ANY resolution (720p, 1080p, 1440p, 4K, maximized)
            double s = Math.Min(cw / 1280.0, ch / 720.0);
            s = Math.Max(0.6, Math.Min(4.0, s));
            _uiScale.ScaleX = s;
            _uiScale.ScaleY = s;
        }

        private void BuildLayout()
        {
            var outerHost = new Grid { Background = B("#090909"), ClipToBounds = true };
            _uiScale = new ScaleTransform(1.0, 1.0);
            _scaledRoot = new Grid { ClipToBounds = true, LayoutTransform = _uiScale };
            var root = _scaledRoot;

            // 1. Full-Window Real Joy Ride Turbo 4K Menu Screenshot Backdrop (falls back to procedural vector art if absent)
            if (_imgBackdrop != null)
            {
                var bgImg = new Image
                {
                    Source = _imgBackdrop,
                    Stretch = Stretch.Fill,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Stretch
                };
                RenderOptions.SetBitmapScalingMode(bgImg, BitmapScalingMode.HighQuality);
                root.Children.Add(bgImg);
            }
            else
            {
                root.Children.Add(CreateDesertCanyonBackdrop());
            }

            var layoutGrid = new Grid();
            layoutGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(91, GridUnitType.Star) });
            layoutGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(9, GridUnitType.Star), MinHeight = 46, MaxHeight = 66 });

            // 2. Two-column foreground layout matching exact real menu proportions (36.5% Left Paper / 63.5% Right Garage)
            var fgGrid = new Grid { ClipToBounds = false };
            fgGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36.5, GridUnitType.Star) });
            fgGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(63.5, GridUnitType.Star) });
            Grid.SetRow(fgGrid, 0);

            // Right page container (compact top-anchored card so the REAL convertible car & blue pad shine below!)
            _pageHost = new ContentControl
            {
                Margin = new Thickness(32, 18, 28, 12),
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            Grid.SetColumn(_pageHost, 1);
            fgGrid.Children.Add(_pageHost);

            // Left Menu Panel (uses real screenshot paper directly when _imgBackdrop != null!)
            var leftPanel = CreateLeftPaperMenuPanel();
            Grid.SetColumn(leftPanel, 0);
            Panel.SetZIndex(leftPanel, 10);
            fgGrid.Children.Add(leftPanel);

            layoutGrid.Children.Add(fgGrid);

            // 3. Bottom Xbox-Style Prompt Bar (transparent over real black bar when _imgBackdrop != null)
            var footer = CreateFooterBar();
            Grid.SetRow(footer, 1);
            layoutGrid.Children.Add(footer);

            root.Children.Add(layoutGrid);

            // Build all right-side pages
            _pages["build"] = CreateBuildPage();
            _pages["options"] = CreateOptionsPage();
            _pages["avatar"] = CreateAvatarPage();
            _pages["controls"] = CreateControlsPage();
            _pages["toolchain"] = CreateToolchainPage();
            _pages["launch"] = CreateLaunchPage();
            _pages["legal"] = CreateLegalPage();

            outerHost.Children.Add(_scaledRoot);
            outerHost.SizeChanged += (s, e) => UpdateUiScale();
            Content = outerHost;
            RefreshDumpUi();
            RefreshFooterStatus();
        }

        // =========================================================================
        // 1. PROCEDURAL DESERT CANYON BACKDROP (100% ORIGINAL VECTOR ART)
        // =========================================================================
        private UIElement CreateDesertCanyonBackdrop()
        {
            var vb = new Viewbox
            {
                Stretch = Stretch.UniformToFill,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Stretch
            };

            var c = new Canvas { Width = 1280, Height = 676, ClipToBounds = true };

            // Vivid turquoise-to-sky-blue desert sky gradient
            var sky = new Rectangle
            {
                Width = 1280,
                Height = 470,
                Fill = new LinearGradientBrush
                {
                    StartPoint = new Point(0.5, 0),
                    EndPoint = new Point(0.5, 1),
                    GradientStops = new GradientStopCollection
                    {
                        new GradientStop(C("#008EC4"), 0.0),
                        new GradientStop(C("#0FB3DE"), 0.45),
                        new GradientStop(C("#5DDDF5"), 0.85),
                        new GradientStop(C("#B7F2FB"), 1.0)
                    }
                }
            };
            c.Children.Add(sky);

            // Soft sunlit clouds
            AddCloud(c, 500, 35, 220, 48, 0.28);
            AddCloud(c, 820, 62, 290, 56, 0.24);
            AddCloud(c, 1080, 28, 180, 42, 0.22);

            // Subtle lens-flare bokeh rings (signature sunny arcade racing vibe)
            AddFlareRing(c, 920, 140, 150, 0.14);
            AddFlareRing(c, 985, 190, 55, 0.16);
            AddFlareRing(c, 835, 95, 36, 0.12);

            // Distant canyon haze mesa
            AddPoly(c, "640,380 760,310 910,305 1030,335 1120,380", "#E7A56B", 0.55);

            // Main Low-Poly Red-Rock Canyon Mesa & Natural Arch (Right half, echoing Joy Ride Turbo's garage canyon!)
            // Upper backlit orange plateau
            AddPoly(c, "660,18 920,40 1055,58 1190,15 1280,10 1280,355 1120,360 1050,285 900,280 785,285 710,220 670,130", "#E85B17", 1.0);
            // Sunlit top facet
            AddPoly(c, "660,18 920,40 1055,58 1015,92 850,82 670,65", "#F98827", 1.0);
            // Layered sandstone strata bands across cliff
            AddPoly(c, "680,108 860,122 1035,112 1195,95 1280,100 1280,126 1195,120 1035,140 860,148 685,134", "#F49E3B", 0.85);
            AddPoly(c, "695,146 860,158 1040,148 1280,134 1280,152 1040,164 860,174 700,160", "#B93909", 0.80);

            // Arch overhang & sunlit rock ledge
            AddPoly(c, "610,202 890,218 1110,210 1280,192 1280,248 1090,262 880,266 640,246", "#FA7C1D", 1.0);
            // Deep crimson-orange underside shadow of arch
            AddPoly(c, "640,246 880,266 1090,262 1165,288 1030,304 865,294 740,305 630,270", "#9E2206", 1.0);

            // Left cliff pillar supporting the arch
            AddPoly(c, "440,175 615,205 680,260 725,355 440,355", "#DD4D12", 1.0);
            AddPoly(c, "440,175 615,205 580,235 440,215", "#F78322", 1.0);
            AddPoly(c, "440,255 565,270 635,355 440,355", "#B33208", 1.0);

            // Right cliff pillar supporting the arch
            AddPoly(c, "1075,260 1280,245 1280,415 1035,405 1020,335", "#C73E0B", 1.0);
            AddPoly(c, "1075,260 1280,245 1280,280 1090,290", "#E96A1A", 1.0);

            // Bright sandy canyon track vanishing through the arch
            AddPoly(c, "730,355 990,348 1045,405 680,405", "#F09B4B", 1.0);
            AddPoly(c, "790,352 945,350 970,385 755,385", "#F9C57B", 0.9);

            // Stylized green saguaro cacti on cliff & ridge
            AddSaguaro(c, 650, 145, 0.95);
            AddSaguaro(c, 1020, 175, 0.52);
            AddSaguaro(c, 1185, 8, 0.48);

            // Black overhead power lines sweeping across the upper canyon sky
            AddPowerLine(c, 420, 118, 860, 128, 1280, 15);
            AddPowerLine(c, 420, 144, 880, 156, 1280, 58);

            // Guardrail along canyon road edge
            AddGuardrail(c, 430, 386, 860, 392);
            AddGuardrail(c, 985, 392, 1280, 416);

            // Asphalt road shoulder + curb
            AddPoly(c, "410,400 1280,432 1280,468 410,432", "#6C6A67", 1.0);
            AddPoly(c, "410,432 1280,468 1280,478 410,440", "#B9B2A2", 1.0);

            // Signature Blue-Painted Garage Concrete Pad!
            var pad = new Polygon
            {
                Points = PointCollection.Parse("390,438 1280,476 1280,676 390,676"),
                Fill = new LinearGradientBrush
                {
                    StartPoint = new Point(0.5, 0),
                    EndPoint = new Point(0.5, 1),
                    GradientStops = new GradientStopCollection
                    {
                        new GradientStop(C("#2878B8"), 0.0),
                        new GradientStop(C("#1E5F96"), 0.55),
                        new GradientStop(C("#164672"), 1.0)
                    }
                }
            };
            c.Children.Add(pad);

            // Concrete diagonal parking lane border stripe on lower left of garage pad
            AddPoly(c, "410,515 990,676 820,676 410,560", "#B5ACA0", 0.95);
            AddPoly(c, "410,515 990,676 965,676 410,524", "#EFECE4", 0.95);
            AddPoly(c, "410,556 832,676 815,676 410,563", "#E8E4DA", 0.85);

            // Original Stylized Low-Poly Muscle Convertible on the Blue Pad (hero lower-right placement!)
            AddStylizedGarageCar(c, 740, 488);

            // Yellow & Black hazard-striped wooden pole on far right edge
            var pole = new Rectangle { Width = 28, Height = 460, Fill = B("#613619") };
            Canvas.SetLeft(pole, 1252);
            Canvas.SetTop(pole, 0);
            c.Children.Add(pole);
            for (int i = 0; i < 6; i++)
            {
                AddPoly(c, string.Format("1252,{0} 1280,{1} 1280,{2} 1252,{3}", 270 + i * 28, 282 + i * 28, 296 + i * 28, 284 + i * 28),
                    (i % 2 == 0) ? "#F3C30F" : "#181818", 1.0);
            }

            // Orange traffic cone near bottom-right guardrail
            AddPoly(c, "1255,445 1269,445 1277,472 1247,472", "#E65214", 1.0);
            AddPoly(c, "1253,456 1271,456 1273,463 1251,463", "#F4F4F4", 0.95);

            vb.Child = c;
            return vb;
        }

        private void AddCloud(Canvas c, double x, double y, double w, double h, double opacity)
        {
            var e = new Ellipse { Width = w, Height = h, Fill = Brushes.White, Opacity = opacity };
            e.Effect = new BlurEffect { Radius = 24 };
            Canvas.SetLeft(e, x);
            Canvas.SetTop(e, y);
            c.Children.Add(e);
        }

        private void AddFlareRing(Canvas c, double cx, double cy, double r, double opacity)
        {
            var e = new Ellipse
            {
                Width = r * 2,
                Height = r * 2,
                Fill = new RadialGradientBrush
                {
                    GradientStops = new GradientStopCollection
                    {
                        new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.55),
                        new GradientStop(Color.FromArgb((byte)(opacity * 255), 255, 255, 230), 0.88),
                        new GradientStop(Color.FromArgb(0, 255, 255, 255), 1.0)
                    }
                }
            };
            Canvas.SetLeft(e, cx - r);
            Canvas.SetTop(e, cy - r);
            c.Children.Add(e);
        }

        private void AddPoly(Canvas c, string pts, string hex, double opacity)
        {
            c.Children.Add(new Polygon
            {
                Points = PointCollection.Parse(pts),
                Fill = B(hex),
                Opacity = opacity
            });
        }

        private void AddSaguaro(Canvas c, double x, double y, double s)
        {
            var g = new Canvas { RenderTransform = new ScaleTransform(s, s) };
            Canvas.SetLeft(g, x);
            Canvas.SetTop(g, y);
            // Main trunk
            var trunk = new Rectangle { Width = 18, Height = 105, RadiusX = 9, RadiusY = 9, Fill = B("#58BD1E") };
            Canvas.SetLeft(trunk, 20); Canvas.SetTop(trunk, 0); g.Children.Add(trunk);
            // Highlight strip
            var hi = new Rectangle { Width = 6, Height = 96, RadiusX = 3, RadiusY = 3, Fill = B("#78DC2E") };
            Canvas.SetLeft(hi, 23); Canvas.SetTop(hi, 4); g.Children.Add(hi);
            // Left arm
            var armL1 = new Rectangle { Width = 24, Height = 13, RadiusX = 6, RadiusY = 6, Fill = B("#4BA916") };
            Canvas.SetLeft(armL1, 0); Canvas.SetTop(armL1, 56); g.Children.Add(armL1);
            var armL2 = new Rectangle { Width = 14, Height = 48, RadiusX = 7, RadiusY = 7, Fill = B("#58BD1E") };
            Canvas.SetLeft(armL2, 0); Canvas.SetTop(armL2, 20); g.Children.Add(armL2);
            // Right arm
            var armR1 = new Rectangle { Width = 22, Height = 13, RadiusX = 6, RadiusY = 6, Fill = B("#4BA916") };
            Canvas.SetLeft(armR1, 32); Canvas.SetTop(armR1, 66); g.Children.Add(armR1);
            var armR2 = new Rectangle { Width = 14, Height = 40, RadiusX = 7, RadiusY = 7, Fill = B("#58BD1E") };
            Canvas.SetLeft(armR2, 41); Canvas.SetTop(armR2, 38); g.Children.Add(armR2);
            // Pink cactus flower on top
            var fl = new Ellipse { Width = 10, Height = 8, Fill = B("#EE4E8A") };
            Canvas.SetLeft(fl, 24); Canvas.SetTop(fl, -3); g.Children.Add(fl);
            c.Children.Add(g);
        }

        private void AddPowerLine(Canvas c, double x1, double y1, double cx, double cy, double x2, double y2)
        {
            var fig = new PathFigure { StartPoint = new Point(x1, y1) };
            fig.Segments.Add(new QuadraticBezierSegment(new Point(cx, cy), new Point(x2, y2), true));
            var geom = new PathGeometry();
            geom.Figures.Add(fig);
            c.Children.Add(new System.Windows.Shapes.Path
            {
                Data = geom,
                Stroke = B("#161616"),
                StrokeThickness = 2.2,
                Opacity = 0.85
            });
        }

        private void AddGuardrail(Canvas c, double x1, double y1, double x2, double y2)
        {
            int posts = 8;
            for (int i = 0; i <= posts; i++)
            {
                double t = i / (double)posts;
                double px = x1 + (x2 - x1) * t;
                double py = y1 + (y2 - y1) * t;
                var post = new Rectangle { Width = 5, Height = 20, Fill = B("#6B645A") };
                Canvas.SetLeft(post, px);
                Canvas.SetTop(post, py + 4);
                c.Children.Add(post);
            }
            c.Children.Add(new Line { X1 = x1, Y1 = y1 + 8, X2 = x2, Y2 = y2 + 8, Stroke = B("#D5D2CA"), StrokeThickness = 8 });
            c.Children.Add(new Line { X1 = x1, Y1 = y1 + 11, X2 = x2, Y2 = y2 + 11, Stroke = B("#8D8A82"), StrokeThickness = 2 });
        }

        private void AddStylizedGarageCar(Canvas c, double x, double y)
        {
            var g = new Canvas();
            Canvas.SetLeft(g, x);
            Canvas.SetTop(g, y);

            // Ground shadow under car
            var sh = new Ellipse { Width = 440, Height = 85, Fill = Brushes.Black, Opacity = 0.45 };
            sh.Effect = new BlurEffect { Radius = 14 };
            Canvas.SetLeft(sh, -12); Canvas.SetTop(sh, 108); g.Children.Add(sh);

            // Car body (deep metallic midnight-teal muscle roadster silhouette)
            AddPoly(g, "12,68 48,46 156,36 270,40 385,54 410,66 392,102 342,118 195,146 38,118 6,96", "#0D242C", 1.0);
            // Sunlit teal-cyan hood & fender highlights
            AddPoly(g, "18,68 156,38 258,48 168,78 44,82", "#1B4E5C", 1.0);
            AddPoly(g, "65,58 148,44 198,52 135,66", "#2A7285", 0.85);
            // Side door sheen
            AddPoly(g, "172,78 378,60 392,92 195,126", "#11323D", 1.0);
            AddPoly(g, "210,82 365,68 372,76 218,92", "#2D6B7A", 0.7);
            // Windshield glass
            AddPoly(g, "148,46 178,18 278,24 256,52", "#9CD4E6", 0.82);
            AddPoly(g, "154,44 180,22 214,24 192,46", "#D9F3FA", 0.55);
            // Interior seat & steering wheel
            AddPoly(g, "230,44 335,44 345,58 238,58", "#22201E", 1.0);
            // Chrome front bumper & grille
            AddPoly(g, "4,84 180,116 178,132 8,98", "#D7DFE2", 1.0);
            AddPoly(g, "4,84 180,116 178,122 6,90", "#FFFFFF", 0.9);
            // Twin headlights
            AddPoly(g, "16,74 44,78 42,88 14,83", "#1A1A1A", 1.0);
            AddPoly(g, "104,88 152,96 150,108 102,100", "#1A1A1A", 1.0);
            var hl1 = new Ellipse { Width = 12, Height = 9, Fill = B("#E8F6FF") }; Canvas.SetLeft(hl1, 112); Canvas.SetTop(hl1, 92); g.Children.Add(hl1);
            var hl2 = new Ellipse { Width = 12, Height = 9, Fill = B("#E8F6FF") }; Canvas.SetLeft(hl2, 130); Canvas.SetTop(hl2, 95); g.Children.Add(hl2);

            // Chrome side exhaust pipes (iconic!)
            AddPoly(g, "258,108 320,90 324,99 262,117", "#E6ECEE", 1.0);
            AddPoly(g, "256,120 318,101 322,110 260,129", "#C4CFD4", 1.0);

            // Front & Rear wheels
            AddWheel(g, 198, 92, 54, 72);
            AddWheel(g, 354, 68, 44, 58);

            c.Children.Add(g);
        }

        private void AddWheel(Canvas g, double x, double y, double w, double h)
        {
            var tire = new Ellipse { Width = w, Height = h, Fill = B("#2C2B2A"), Stroke = B("#161514"), StrokeThickness = 3 };
            Canvas.SetLeft(tire, x); Canvas.SetTop(tire, y); g.Children.Add(tire);
            var rim = new Ellipse { Width = w * 0.56, Height = h * 0.56, Fill = B("#385A70"), Stroke = B("#8A6E52"), StrokeThickness = 3 };
            Canvas.SetLeft(rim, x + w * 0.24); Canvas.SetTop(rim, y + h * 0.22); g.Children.Add(rim);
            var hub = new Ellipse { Width = w * 0.22, Height = h * 0.22, Fill = B("#A8B4BA") };
            Canvas.SetLeft(hub, x + w * 0.42); Canvas.SetTop(hub, y + h * 0.39); g.Children.Add(hub);
        }

        // =========================================================================
        // 2. LEFT TILTED PARCHMENT MENU PANEL (EXACT JOY RIDE TURBO MAIN MENU LOOK!)
        // =========================================================================
        private UIElement CreateLeftPaperMenuPanel()
        {
            var container = new Grid { ClipToBounds = false };

            // Only draw procedural paper card if real menu_backdrop.png wasn't loaded
            if (_imgBackdrop == null)
            {
                var paperCard = new Border
                {
                    Margin = new Thickness(-34, -24, 18, -24),
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = new RotateTransform(-1.35),
                    BorderBrush = B("#EAE2C8"),
                    BorderThickness = new Thickness(0, 0, 3, 0),
                    Effect = new DropShadowEffect
                    {
                        Color = Colors.Black,
                        BlurRadius = 24,
                        ShadowDepth = 8,
                        Direction = 340,
                        Opacity = 0.55
                    },
                    Background = CreatePaperBrush()
                };
                container.Children.Add(paperCard);
            }

            // Foreground Menu Stack rotated as one rigid sheet to match the exact -2.01 deg paper tilt!
            var menuStack = new StackPanel
            {
                Margin = new Thickness(0, 96, 0, 12),
                VerticalAlignment = VerticalAlignment.Top,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new RotateTransform(-2.01),
                ClipToBounds = false
            };

            // Iconic Chunky Vintage Crimson Italic Serif Header ("Main Menu") centered inside the darker header band
            var headerGrid = new Grid
            {
                Margin = new Thickness(66, 0, 24, 68),
                HorizontalAlignment = HorizontalAlignment.Left,
                RenderTransformOrigin = new Point(0.5, 0.5),
                ClipToBounds = false
            };
            var headerTg = new TransformGroup();
            headerTg.Children.Add(new ScaleTransform(0.94, 1.08));
            headerGrid.RenderTransform = headerTg;

            // Build chunky slab-serif vector geometry from DejaVu Serif (Georgia fallback) Bold Italic + matching heavy crimson stroke
            var hdrFt = new FormattedText(
                "Main Menu",
                System.Globalization.CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                new Typeface(FontHeader, FontStyles.Italic, FontWeights.Bold, FontStretches.Normal),
                47,
                Brushes.Black);
            Geometry hdrGeom = hdrFt.BuildGeometry(new Point(0, 0));
            headerGrid.Width = Math.Ceiling(hdrFt.WidthIncludingTrailingWhitespace + 12);
            headerGrid.Height = Math.Ceiling(hdrFt.Height + 6);

            // Procedural weathered rubber-stamp alpha mask applied to the composite header host
            // so worn blotches & paper-grain scratches reveal the real textured cardboard paper cleanly!
            Brush headerInkMask = CreateDistressedStampBrush(420, 110, 1337, false);

            var distressedHeaderHost = new Grid
            {
                Width = headerGrid.Width,
                Height = headerGrid.Height,
                ClipToBounds = false,
                OpacityMask = headerInkMask
            };

            // Layer 1: Warm pale-cream lower-right letterpress emboss highlight (stamped-into-cardboard rim)
            var titleEmbossPath = new System.Windows.Shapes.Path
            {
                Data = hdrGeom,
                Fill = B("#F2E9C7"),
                Stroke = B("#F2E9C7"),
                StrokeThickness = 2.5,
                StrokeLineJoin = PenLineJoin.Round,
                Margin = new Thickness(1.5, 2.2, 0, 0),
                Opacity = 0.78,
                Effect = new BlurEffect { Radius = 0.8 }
            };

            // Layer 2: Subtle warm-dark drop shadow directly beneath the crimson ink
            var titleShadowPath = new System.Windows.Shapes.Path
            {
                Data = hdrGeom,
                Fill = B("#2A0403"),
                Stroke = B("#2A0403"),
                StrokeThickness = 2.5,
                StrokeLineJoin = PenLineJoin.Round,
                Margin = new Thickness(0.8, 1.3, 0, 0),
                Opacity = 0.34,
                Effect = new BlurEffect { Radius = 1.9 }
            };

            // Layer 3: Distressed deep vintage crimson ink with subtle top-to-bottom emboss gradient
            var titleInkFill = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1),
                GradientStops = new GradientStopCollection
                {
                    new GradientStop(C("#951110"), 0.0),
                    new GradientStop(C("#800B0A"), 0.45),
                    new GradientStop(C("#640505"), 0.85),
                    new GradientStop(C("#520404"), 1.0)
                }
            };
            var titleInkStroke = new LinearGradientBrush(C("#860E0D"), C("#5B0505"), 90);
            var titleFillPath = new System.Windows.Shapes.Path
            {
                Data = hdrGeom,
                Fill = titleInkFill,
                Stroke = titleInkStroke,
                StrokeThickness = 2.4,
                StrokeLineJoin = PenLineJoin.Round
            };

            distressedHeaderHost.Children.Add(titleEmbossPath);
            distressedHeaderHost.Children.Add(titleShadowPath);
            distressedHeaderHost.Children.Add(titleFillPath);
            headerGrid.Children.Add(distressedHeaderHost);
            menuStack.Children.Add(headerGrid);

            // Only draw divider if procedural fallback is active (real screenshot already has the real pink hairline!)
            if (_imgBackdrop == null)
            {
                var divider = new Rectangle
                {
                    Height = 1.6,
                    Margin = new Thickness(0, 0, 22, 24),
                    Fill = B("#A8C46B5C")
                };
                menuStack.Children.Add(divider);
            }

            // Menu Entries - exact compact spacing, narrow condensed bold font, left-aligned column like real Main Menu!
            var defs = new[]
            {
                new[] { "Build PC Port", "build" },
                new[] { "Select Game Dump", "browse" },
                new[] { "Graphics & FPS", "options" },
                new[] { "Avatar (360sona)", "avatar" },
                new[] { "Controls", "controls" },
                new[] { "Installed Requirements", "toolchain" },
                new[] { "Launch Game", "launch" },
                new[] { "Legal & Info", "legal" },
                new[] { "Exit Builder", "exit" }
            };

            for (int i = 0; i < defs.Length; i++)
            {
                int idx = i;
                string label = defs[i][0];
                string key = defs[i][1];

                var row = new Grid
                {
                    Height = 39,
                    Margin = new Thickness(0),
                    Cursor = Cursors.Hand,
                    ClipToBounds = false
                };

                // Unselected subtle aged-paper alternating band (flush with paper tilt, matches real Main Menu!)
                var subtleBg = new Border
                {
                    Margin = new Thickness(-14, 2, 64, 2),
                    Background = (i % 2 == 0) ? B("#167A6E40") : Brushes.Transparent,
                    CornerRadius = new CornerRadius(0)
                };
                row.Children.Add(subtleBg);

                // Active Glossy Golden-Orange Protruding Ribbon (exact real sliced ribbon_active.png!)
                var ribbon = new Grid
                {
                    Margin = new Thickness(-14, -2, -8, -2),
                    Visibility = Visibility.Collapsed,
                    Effect = new DropShadowEffect
                    {
                        Color = Colors.Black,
                        BlurRadius = 10,
                        ShadowDepth = 3.5,
                        Direction = 290,
                        Opacity = 0.50
                    }
                };
                if (_imgRibbon != null)
                {
                    var rImg = new Image
                    {
                        Source = _imgRibbon,
                        Stretch = Stretch.Fill
                    };
                    RenderOptions.SetBitmapScalingMode(rImg, BitmapScalingMode.HighQuality);
                    ribbon.Children.Add(rImg);
                }
                else
                {
                    var ribbonBody = new Border
                    {
                        CornerRadius = new CornerRadius(0, 3, 3, 0),
                        BorderBrush = B("#8A4200"),
                        BorderThickness = new Thickness(0, 1, 2, 2),
                        Background = new LinearGradientBrush(C("#F8C01A"), C("#B95700"), 90)
                    };
                    ribbon.Children.Add(ribbonBody);
                }
                row.Children.Add(ribbon);

                // Row content: Xbox Green 'A' Jewel in fixed-width left column so all labels stay razor-aligned!
                var contentPanel = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(54, 0, 12, 0)
                };
                var aBadge = CreateXboxButtonBadge("A", "#C4F83A", "#56B806", 26);
                aBadge.Margin = new Thickness(0, 0, 14, 0);
                aBadge.Visibility = Visibility.Hidden;
                contentPanel.Children.Add(aBadge);

                // Chunky bold semi-condensed grotesque vector label with letterpress emboss (unselected) & rich drop shadow (selected)
                var lblFt = new FormattedText(
                    label,
                    System.Globalization.CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight,
                    new Typeface(FontMenuRow, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                    24.0,
                    Brushes.Black);
                Geometry lblGeom = lblFt.BuildGeometry(new Point(0, 0));

                var labelHost = new Grid
                {
                    Width = Math.Ceiling(lblFt.WidthIncludingTrailingWhitespace + 6),
                    Height = Math.Ceiling(lblFt.Height + 2),
                    VerticalAlignment = VerticalAlignment.Center,
                    ClipToBounds = false,
                    LayoutTransform = new ScaleTransform(0.83, 1.0)
                };

                // Unselected soft pale-cream lower-right letterpress emboss highlight (exact "Resume / Achievements" debossed look!)
                var lblEmboss = new System.Windows.Shapes.Path
                {
                    Data = lblGeom,
                    Fill = B("#EFE7C6"),
                    Stroke = B("#EFE7C6"),
                    StrokeThickness = 0.42,
                    StrokeLineJoin = PenLineJoin.Round,
                    Margin = new Thickness(0.55, 1.4, 0, 0),
                    Opacity = 0.72,
                    Effect = new BlurEffect { Radius = 0.65 }
                };

                // Selected warm burnt-brown contact drop shadow behind white letters on the glossy orange ribbon
                var lblShadow = new System.Windows.Shapes.Path
                {
                    Data = lblGeom,
                    Fill = B("#471700"),
                    Stroke = B("#471700"),
                    StrokeThickness = 0.55,
                    StrokeLineJoin = PenLineJoin.Round,
                    Margin = new Thickness(1.3, 1.8, 0, 0),
                    Opacity = 0.46,
                    Visibility = Visibility.Collapsed,
                    Effect = new BlurEffect { Radius = 1.8 }
                };

                // Main chunky bold letter face (0.42px stroke adds punchy arcade weight while preserving crisp i-dot separation)
                var lblMain = new System.Windows.Shapes.Path
                {
                    Data = lblGeom,
                    Fill = CreateMenuUnselectedFill(),
                    Stroke = B("#1E1A16"),
                    StrokeThickness = 0.42,
                    StrokeLineJoin = PenLineJoin.Round
                };

                labelHost.Children.Add(lblEmboss);
                labelHost.Children.Add(lblShadow);
                labelHost.Children.Add(lblMain);
                contentPanel.Children.Add(labelHost);
                row.Children.Add(contentPanel);

                var entry = new MenuItemEntry
                {
                    Title = label,
                    PageKey = key,
                    RowBorder = subtleBg,
                    RibbonGrid = ribbon,
                    LabelEmbossPath = lblEmboss,
                    LabelShadowPath = lblShadow,
                    LabelMainPath = lblMain,
                    ButtonBadge = aBadge
                };
                _menuItems.Add(entry);

                row.MouseEnter += (s, e) =>
                {
                    if (idx != _selectedIndex)
                        subtleBg.Background = B("#348E6C24");
                };
                row.MouseLeave += (s, e) =>
                {
                    if (idx != _selectedIndex)
                        subtleBg.Background = (idx % 2 == 0) ? B("#167A6E40") : Brushes.Transparent;
                };
                row.MouseLeftButtonDown += (s, e) => ActivateMenu(idx);

                menuStack.Children.Add(row);
            }

            container.Children.Add(menuStack);
            return container;
        }

        private Brush CreatePaperBrush()
        {
            return new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 0.9),
                GradientStops = new GradientStopCollection
                {
                    new GradientStop(C("#DFD6B4"), 0.0),
                    new GradientStop(C("#D9CEAA"), 0.45),
                    new GradientStop(C("#CFC297"), 0.88),
                    new GradientStop(C("#C4B586"), 1.0)
                }
            };
        }

        // Deterministic procedural grunge / scratchiness alpha mask matching Joy Ride Turbo's weathered rubber-stamp header ink
        private static double Clamp01(double v)
        {
            if (v < 0.0) return 0.0;
            if (v > 1.0) return 1.0;
            return v;
        }

        private static double Hash2D(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                h = h ^ (h >> 16);
                return (h & 0x00FFFFFFu) / 16777215.0;
            }
        }

        private static double ValueNoise2D(double x, double y, int seed)
        {
            int ix = (int)Math.Floor(x);
            int iy = (int)Math.Floor(y);
            double fx = x - ix;
            double fy = y - iy;
            double sx = fx * fx * (3.0 - 2.0 * fx);
            double sy = fy * fy * (3.0 - 2.0 * fy);

            double n00 = Hash2D(ix, iy, seed);
            double n10 = Hash2D(ix + 1, iy, seed);
            double n01 = Hash2D(ix, iy + 1, seed);
            double n11 = Hash2D(ix + 1, iy + 1, seed);

            double nx0 = n00 + (n10 - n00) * sx;
            double nx1 = n01 + (n11 - n01) * sx;
            return nx0 + (nx1 - nx0) * sy;
        }

        private static double Fbm2D(double x, double y, int seed)
        {
            double total = 0.0;
            double amp = 0.52;
            double freq = 1.0;
            double norm = 0.0;
            for (int o = 0; o < 4; o++)
            {
                total += ValueNoise2D(x * freq, y * freq, seed + o * 31) * amp;
                norm += amp;
                freq *= 2.08;
                amp *= 0.50;
            }
            return total / norm;
        }

        private static Brush CreateDistressedStampBrush(int width, int height, int seed, bool isEmbossPass)
        {
            var alphaField = new double[width * height];

            // Soft organic dusty rubber-stamp wear zones matching real "Main Menu" header
            // (light scuff on left M foot, dusty mottled center fade on second M, subtle edge speckling)
            double[][] patches = new double[][]
            {
                new double[] { 0.06, 0.78, 0.065, 0.24, 0.45 },
                new double[] { 0.22, 0.74, 0.060, 0.20, 0.28 },
                new double[] { 0.56, 0.52, 0.095, 0.44, 0.85 },
                new double[] { 0.78, 0.68, 0.070, 0.24, 0.32 }
            };

            for (int y = 0; y < height; y++)
            {
                double v = y / (double)(height - 1);
                int rowOff = y * width;
                for (int x = 0; x < width; x++)
                {
                    double u = x / (double)(width - 1);

                    double coarse = Fbm2D(u * 20.0, v * 11.0, seed + 17);
                    double med = Fbm2D(u * 52.0, v * 28.0, seed + 53);
                    double grain = Fbm2D(u * 38.0, v * 68.0, seed + 97);
                    double speck = ValueNoise2D(u * 145.0, v * 82.0, seed + 193);

                    double a = 0.94 + 0.06 * coarse;

                    // Subtle fine paper-tooth mottling (no harsh slashes)
                    if (med < 0.30)
                        a -= (0.30 - med) * 0.55;
                    if (speck < 0.18 && grain < 0.50)
                        a -= (0.18 - speck) * 1.45;

                    // Soft dusty worn patches with gritty crimson micro-flecks inside
                    for (int p = 0; p < patches.Length; p++)
                    {
                        double du = (u - patches[p][0]) / patches[p][2];
                        double dv = (v - patches[p][1]) / patches[p][3];
                        double d2 = du * du + dv * dv;
                        if (d2 < 1.35)
                        {
                            double dist = Math.Sqrt(d2);
                            double env = Clamp01(1.0 - dist * 0.86);
                            env = env * env;
                            double ragged = (0.30 + 1.20 * coarse) * (0.48 + 0.95 * med);
                            double erosion = env * patches[p][4] * ragged;
                            if (speck > 0.70)
                                erosion *= 0.45;
                            a -= erosion;
                        }
                    }

                    alphaField[rowOff + x] = Clamp01(a);
                }
            }

            // Pack into Pbgra32 WriteableBitmap for WPF OpacityMask
            byte[] pixels = new byte[width * height * 4];
            for (int i = 0; i < alphaField.Length; i++)
            {
                double a = alphaField[i];
                if (isEmbossPass)
                    a = 0.48 + 0.52 * a;
                else
                {
                    a = Clamp01((a - 0.04) / 0.92);
                }
                byte ab = (byte)Math.Round(a * 255.0);
                int idx = i * 4;
                pixels[idx + 0] = ab;
                pixels[idx + 1] = ab;
                pixels[idx + 2] = ab;
                pixels[idx + 3] = ab;
            }

            var wb = new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
            wb.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
            wb.Freeze();

            var brush = new ImageBrush(wb) { Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
            brush.Freeze();
            return brush;
        }

        // Razor-sharp Xbox 360 glossy jewel button orb matching Joy Ride Turbo's exact luminous dome + dark recessed glyph!
        private FrameworkElement CreateXboxButtonBadge(string letter, string hiHex, string rimHex, double size)
        {
            var g = new Grid { Width = size, Height = size };

            // Outer dark metallic ring + luminous colored jewel sphere (top-left bright hotspot!)
            var sphere = new Ellipse
            {
                Stroke = B("#2A2A2A"),
                StrokeThickness = 1.2,
                Fill = new RadialGradientBrush
                {
                    GradientOrigin = new Point(0.32, 0.24),
                    Center = new Point(0.42, 0.40),
                    RadiusX = 0.68,
                    RadiusY = 0.68,
                    GradientStops = new GradientStopCollection
                    {
                        new GradientStop(C("#FFFDF8"), 0.0),
                        new GradientStop(C(hiHex), 0.44),
                        new GradientStop(C(rimHex), 0.90),
                        new GradientStop(C("#1C1C1C"), 1.0)
                    }
                },
                Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 4, ShadowDepth = 1.2, Opacity = 0.6 }
            };

            // Crisp specular top-left glass crescent
            var gloss = new Ellipse
            {
                Width = size * 0.66,
                Height = size * 0.44,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(size * 0.12, size * 0.06, 0, 0),
                Fill = new LinearGradientBrush(Color.FromArgb(145, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90)
            };

            // Recessed chunky dark charcoal letter - exact authentic Joy Ride Turbo Xbox button glyph!
            var lbl = new TextBlock
            {
                Text = letter,
                FontFamily = FontGlyph,
                FontSize = size * 0.62,
                FontWeight = FontWeights.Black,
                Foreground = B("#1E1D1B"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, -1, 0, 0),
                Effect = new DropShadowEffect { Color = Colors.White, BlurRadius = 1.5, ShadowDepth = 0.7, Direction = 315, Opacity = 0.6 }
            };

            g.Children.Add(sphere);
            g.Children.Add(gloss);
            g.Children.Add(lbl);
            return g;
        }

        // =========================================================================
        // 3. BOTTOM XBOX 360-STYLE BLACK FOOTER BAR
        // =========================================================================
        private UIElement CreateFooterBar()
        {
            var bar = new Border
            {
                Background = (_imgBackdrop != null) ? Brushes.Transparent : B("#0A0A0A"),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(72, 0, 32, 0)
            };

            var dock = new DockPanel { VerticalAlignment = VerticalAlignment.Center };

            // Clickable "POWERED BY 360sona" badge anchored in the bottom-right corner of the PC Builder
            if (_imgSonaBadge != null)
            {
                var badgeImg = new Image
                {
                    Source = _imgSonaBadge,
                    Height = 38,
                    Stretch = Stretch.Uniform,
                    VerticalAlignment = VerticalAlignment.Center
                };
                RenderOptions.SetBitmapScalingMode(badgeImg, BitmapScalingMode.HighQuality);
                var badgeBtn = new Border
                {
                    Child = badgeImg,
                    Background = Brushes.White,
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(2, 1, 2, 1),
                    Margin = new Thickness(16, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Cursor = Cursors.Hand,
                    ToolTip = "Powered by 360sona (https://360sona.com)"
                };
                badgeBtn.MouseLeftButtonDown += (s, e) =>
                {
                    try { Process.Start(new ProcessStartInfo("https://360sona.com") { UseShellExecute = true }); } catch { }
                    e.Handled = true;
                };
                DockPanel.SetDock(badgeBtn, Dock.Right);
                dock.Children.Add(badgeBtn);
            }

            _footerStatus = new TextBlock
            {
                FontFamily = FontMenu,
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                FontStretch = FontStretches.Condensed,
                Foreground = B("#B8C2CC"),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(_footerStatus, Dock.Right);
            dock.Children.Add(_footerStatus);

            var promptHost = new Grid { VerticalAlignment = VerticalAlignment.Center };

            // Controller prompts (hidden unless a controller is connected & actively used)
            _footerControllerPrompts = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            _footerControllerPrompts.Children.Add(MakePrompt("A", "#C4F83A", "#56B806", "Select", () => ActivateMenu(_selectedIndex)));
            _footerControllerPrompts.Children.Add(MakePrompt("B", "#FF7B6B", "#C81612", "Back", OnBackOrCancel));
            _footerControllerPrompts.Children.Add(MakePrompt("X", "#79CCFF", "#1268C4", "Browse Dump", BrowseForDump));
            _footerControllerPrompts.Children.Add(MakePrompt("Y", "#FFF07A", "#D49608", "Open Folder", OpenOutputFolder));
            promptHost.Children.Add(_footerControllerPrompts);

            // Mouse / Keyboard prompts (default when using mouse & keyboard)
            _footerMousePrompts = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Visible
            };
            _footerMousePrompts.Children.Add(MakeMousePrompt("Click", "Select", () => ActivateMenu(_selectedIndex)));
            _footerMousePrompts.Children.Add(MakeMousePrompt("Esc", "Back", OnBackOrCancel));
            _footerMousePrompts.Children.Add(MakeMousePrompt("Browse", "Select Dump", BrowseForDump));
            _footerMousePrompts.Children.Add(MakeMousePrompt("Folder", "Open Output", OpenOutputFolder));
            promptHost.Children.Add(_footerMousePrompts);

            dock.Children.Add(promptHost);

            bar.Child = dock;
            return bar;
        }

        private UIElement MakeMousePrompt(string keyCap, string text, Action onClick)
        {
            var sp = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 26, 0),
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center
            };
            var pill = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 2, 8, 2),
                BorderThickness = new Thickness(1.2),
                BorderBrush = B("#6E747E"),
                Background = new LinearGradientBrush(C("#3A3F47"), C("#1E2228"), 90),
                Child = new TextBlock
                {
                    Text = keyCap.ToUpperInvariant(),
                    FontFamily = FontMenu,
                    FontSize = 13,
                    FontWeight = FontWeights.Bold,
                    FontStretch = FontStretches.Condensed,
                    Foreground = B("#F0F2F5")
                }
            };
            sp.Children.Add(pill);
            sp.Children.Add(new TextBlock
            {
                Text = text,
                FontFamily = FontMenu,
                FontSize = 17,
                FontWeight = FontWeights.Bold,
                FontStretch = FontStretches.Condensed,
                Foreground = B("#F2F2F2"),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            sp.MouseLeftButtonDown += (s, e) => onClick();
            return sp;
        }

        private UIElement MakePrompt(string key, string c1, string c2, string text, Action onClick)
        {
            var sp = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 30, 0),
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center
            };
            sp.Children.Add(CreateXboxButtonBadge(key, c1, c2, 23));
            sp.Children.Add(new TextBlock
            {
                Text = text,
                FontFamily = FontMenu,
                FontSize = 17,
                FontWeight = FontWeights.Bold,
                FontStretch = FontStretches.Condensed,
                Foreground = B("#F2F2F2"),
                Margin = new Thickness(9, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            sp.MouseLeftButtonDown += (s, e) => onClick();
            return sp;
        }

        // =========================================================================
        // 4. RIGHT-SIDE FLOATING PAGES (CARDS OVER THE DESERT CANYON)
        // =========================================================================
        private Border CreateThemedCard(string title, UIElement body)
        {
            // Authentic Joy Ride Turbo floating parchment-and-amber card with slight warm translucency
            var card = new Border
            {
                Background = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(0, 1),
                    GradientStops = new GradientStopCollection
                    {
                        new GradientStop(Color.FromArgb(236, 234, 225, 194), 0.0),
                        new GradientStop(Color.FromArgb(232, 221, 208, 168), 1.0)
                    }
                },
                BorderBrush = B("#C9750A"),
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(18, 14, 18, 14),
                Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 22, ShadowDepth = 6, Opacity = 0.48 }
            };

            var stack = new DockPanel();
            var hdrFt = new FormattedText(
                title,
                System.Globalization.CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                new Typeface(FontHeader, FontStyles.Italic, FontWeights.Bold, FontStretches.Normal),
                24,
                Brushes.Black);
            Geometry hdrGeom = hdrFt.BuildGeometry(new Point(0, 0));
            var hdrGrid = new Grid
            {
                Width = Math.Ceiling(hdrFt.WidthIncludingTrailingWhitespace + 6),
                Height = Math.Ceiling(hdrFt.Height + 3),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 10),
                ClipToBounds = false
            };
            hdrGrid.Children.Add(new System.Windows.Shapes.Path
            {
                Data = hdrGeom,
                Fill = B("#EFE7C6"),
                Stroke = B("#EFE7C6"),
                StrokeThickness = 0.95,
                StrokeLineJoin = PenLineJoin.Round,
                Margin = new Thickness(0.9, 1.4, 0, 0),
                Opacity = 0.72,
                Effect = new BlurEffect { Radius = 0.6 }
            });
            hdrGrid.Children.Add(new System.Windows.Shapes.Path
            {
                Data = hdrGeom,
                Fill = new LinearGradientBrush(C("#941312"), C("#680808"), 90),
                Stroke = B("#780C0C"),
                StrokeThickness = 1.0,
                StrokeLineJoin = PenLineJoin.Round,
                Effect = new DropShadowEffect { Color = C("#2E0605"), BlurRadius = 2.0, ShadowDepth = 0.9, Direction = 315, Opacity = 0.30 }
            });
            DockPanel.SetDock(hdrGrid, Dock.Top);
            stack.Children.Add(hdrGrid);
            stack.Children.Add(body);
            card.Child = stack;
            return card;
        }

        private FrameworkElement CreateBuildPage()
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // 1. Drag & Drop Dump Zone
            _dumpDropZone = new Border
            {
                Background = B("#F4EDD6"),
                BorderBrush = B("#B86B14"),
                BorderThickness = new Thickness(1.8),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 0, 0, 10),
                Cursor = Cursors.Hand
            };
            _dumpDropZone.MouseLeftButtonDown += (s, e) => BrowseForDump();

            var dropDock = new DockPanel();
            _dumpBadge = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(10, 4, 10, 4),
                VerticalAlignment = VerticalAlignment.Center,
                Background = B("#7A1A1A")
            };
            _dumpBadgeText = new TextBlock
            {
                Text = "DROP DUMP",
                FontFamily = new FontFamily("Segoe UI Black"),
                FontSize = 11.5,
                Foreground = Brushes.White
            };
            _dumpBadge.Child = _dumpBadgeText;
            DockPanel.SetDock(_dumpBadge, Dock.Right);
            dropDock.Children.Add(_dumpBadge);

            var dropTxtStack = new StackPanel();
            _dumpTitleText = new TextBlock
            {
                Text = "Drop your Xbox 360 Joy Ride Turbo dump here (or click to browse)",
                FontFamily = new FontFamily("Segoe UI Bold"),
                FontSize = 14.5,
                Foreground = B("#241C12")
            };
            _dumpDetailText = new TextBlock
            {
                Text = "Accepts legally dumped STFS XBLA package (5841125E) or extracted default.xex - stays 100% offline on your PC.",
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 11.5,
                Foreground = B("#5A4B33"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 10, 0)
            };
            dropTxtStack.Children.Add(_dumpTitleText);
            dropTxtStack.Children.Add(_dumpDetailText);
            dropDock.Children.Add(dropTxtStack);
            _dumpDropZone.Child = dropDock;
            Grid.SetRow(_dumpDropZone, 0);
            grid.Children.Add(_dumpDropZone);

            // 2. 5-Stage Pipeline Progress Tracker
            var progPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            var stepRow = new UniformGrid { Columns = 5, Margin = new Thickness(0, 0, 0, 8) };
            string[] stepNames = { "1. Verify", "2. Extract", "3. Codegen", "4. Compile", "5. Ready" };
            for (int i = 0; i < stepNames.Length; i++)
            {
                var cell = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                var dot = new Border
                {
                    Width = 22,
                    Height = 22,
                    CornerRadius = new CornerRadius(11),
                    Background = B("#323842"),
                    BorderBrush = B("#596270"),
                    BorderThickness = new Thickness(1.5),
                    Child = new TextBlock
                    {
                        Text = (i + 1).ToString(),
                        FontSize = 11,
                        FontWeight = FontWeights.Bold,
                        Foreground = B("#C8D0D8"),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                var lbl = new TextBlock
                {
                    Text = stepNames[i],
                    FontFamily = new FontFamily("Segoe UI Semibold"),
                    FontSize = 11.5,
                    Foreground = B("#4A3F2B"),
                    Margin = new Thickness(0, 4, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                _stepDots.Add(dot);
                _stepLabels.Add(lbl);
                cell.Children.Add(dot);
                cell.Children.Add(lbl);
                stepRow.Children.Add(cell);
            }
            progPanel.Children.Add(stepRow);

            // Glossy Golden Progress Bar (proportional star-column grid so 100% ALWAYS fills full width at any scale!)
            var barOuter = new Border
            {
                Height = 14,
                CornerRadius = new CornerRadius(7),
                Background = B("#12151A"),
                BorderBrush = B("#3B424D"),
                BorderThickness = new Thickness(1),
                ClipToBounds = true
            };
            var barGrid = new Grid();
            _progressFillCol = new ColumnDefinition { Width = new GridLength(0, GridUnitType.Star) };
            _progressRestCol = new ColumnDefinition { Width = new GridLength(100, GridUnitType.Star) };
            barGrid.ColumnDefinitions.Add(_progressFillCol);
            barGrid.ColumnDefinitions.Add(_progressRestCol);

            _progressFill = new Border
            {
                CornerRadius = new CornerRadius(6),
                Background = new LinearGradientBrush(C("#FBC51C"), C("#CF6900"), 90)
            };
            Grid.SetColumn(_progressFill, 0);
            barGrid.Children.Add(_progressFill);
            barOuter.Child = barGrid;
            progPanel.Children.Add(barOuter);

            var statusDock = new DockPanel { Margin = new Thickness(2, 5, 2, 0) };
            _progressPctText = new TextBlock
            {
                Text = "0%",
                FontFamily = new FontFamily("Segoe UI Bold"),
                FontSize = 12,
                Foreground = B("#8C4200")
            };
            DockPanel.SetDock(_progressPctText, Dock.Right);
            statusDock.Children.Add(_progressPctText);

            _progressLabel = new TextBlock
            {
                Text = "Ready - select your dump and press Build PC Port.",
                FontFamily = new FontFamily("Segoe UI Semibold"),
                FontSize = 12,
                Foreground = B("#382F20")
            };
            statusDock.Children.Add(_progressLabel);
            progPanel.Children.Add(statusDock);

            Grid.SetRow(progPanel, 1);
            grid.Children.Add(progPanel);

            // 3. Compact Live Build Console Output (keeps the REAL garage convertible car 100% visible below!)
            _logBox = new TextBox
            {
                IsReadOnly = true,
                Height = 84,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Consolas, Cascadia Mono"),
                FontSize = 11.5,
                Background = B("#191D24"),
                Foreground = B("#CBE8C5"),
                BorderBrush = B("#8C7A58"),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8),
                Text = "[Builder] Joy Ride Turbo: Recompiled - Local PC Port Builder ready.\r\n" +
                       "[Builder] Zero copyrighted assets or binaries are bundled; compilation runs strictly offline.\r\n"
            };
            Grid.SetRow(_logBox, 2);
            grid.Children.Add(_logBox);

            // 4. Primary Action Buttons
            var btnRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0)
            };

            _launchQuickBtn = CreateActionButton("Play Built Port", "#2D8A16", "#1D5E0D", LaunchBuiltGame);
            _launchQuickBtn.Margin = new Thickness(0, 0, 10, 0);
            _launchQuickBtn.Visibility = string.IsNullOrEmpty(_outputExe) ? Visibility.Collapsed : Visibility.Visible;
            btnRow.Children.Add(_launchQuickBtn);

            _buildActionBtn = CreateActionButton("Build PC Port", "#F09B07", "#B85900", () => StartBuildAsync());
            btnRow.Children.Add(_buildActionBtn);

            Grid.SetRow(btnRow, 3);
            grid.Children.Add(btnRow);

            return CreateThemedCard("Build Native PC Port", grid);
        }

        private FrameworkElement CreateOptionsPage()
        {
            var sp = new StackPanel();

            Action markGfxDirty = () =>
            {
                RefreshFooterStatus();
                if (_gfxStatusText != null)
                {
                    _gfxStatusText.Text = "Unsaved graphics changes - click Save Settings to keep them for future launches.";
                    _gfxStatusText.Foreground = B("#8A4200");
                }
            };

            sp.Children.Add(MakeOptionGroup("Target Frame Rate (Physics & Race Clock 1.0× Synced)",
                new[] { "120.0|120 FPS (Default)", "144.0|144 FPS", "165.0|165 FPS", "240.0|240 FPS", "60.0|60 FPS", "30.0|30 FPS (Xbox 360)", "0|Uncapped" },
                _targetFps, val => { _targetFps = val; markGfxDirty(); }));

            // Side-by-side Resolution + Graphics API row to keep card compact above the garage car!
            var rowMid = new Grid { Margin = new Thickness(0, 0, 0, 2) };
            rowMid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60, GridUnitType.Star) });
            rowMid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40, GridUnitType.Star) });

            var resGroup = MakeOptionGroup("Internal Render Resolution",
                new[] { "2|1440p (2×)", "3|2160p (3× 4K)", "1|720p (1×)" },
                _resScale, val => { _resScale = val; markGfxDirty(); });
            Grid.SetColumn(resGroup, 0);
            rowMid.Children.Add(resGroup);

            var apiGroup = MakeOptionGroup("Graphics API",
                new[] { "d3d12|Direct3D 12", "vulkan|Vulkan" },
                _gpuBackend, val => { _gpuBackend = val; markGfxDirty(); });
            Grid.SetColumn(apiGroup, 1);
            rowMid.Children.Add(apiGroup);
            sp.Children.Add(rowMid);

            // Side-by-side FXAA + MSAA Anti-Aliasing controls!
            var rowAA = new Grid();
            rowAA.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(50, GridUnitType.Star) });
            rowAA.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(50, GridUnitType.Star) });

            var fxaaGroup = MakeOptionGroup("FXAA Post-Process AA",
                new[] { "fxaa|FXAA", "fxaa_extreme|FXAA Extreme", "none|Off" },
                _fxaaMode, val => { _fxaaMode = val; markGfxDirty(); });
            Grid.SetColumn(fxaaGroup, 0);
            rowAA.Children.Add(fxaaGroup);

            var msaaGroup = MakeOptionGroup("Hardware MSAA",
                new[] { "off|Off (1× · Fast)", "4x|4× MSAA (Heavy)" },
                _keepMsaa ? "4x" : "off", val => { _keepMsaa = (val == "4x"); markGfxDirty(); });
            Grid.SetColumn(msaaGroup, 1);
            rowAA.Children.Add(msaaGroup);
            sp.Children.Add(rowAA);

            var shadowGroup = MakeOptionGroup("Shadow Quality (Cascade Resolution & Count)",
                new[] { "ultra|Ultra (Stock 1344×3)", "high|High (1024×3 · Recommended)", "medium|Medium (768×2 · Fast)", "low|Low (512×2 · Handheld)" },
                _shadowQuality, val => { _shadowQuality = val; markGfxDirty(); });
            sp.Children.Add(shadowGroup);

            // Glitch Recorder Save Location (F9 Start/Stop Model, Shader, Shadow & Mesh Flicker Recorder)
            var saveGroup = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            saveGroup.Children.Add(new TextBlock
            {
                Text = "Glitch Recorder Save Location (In-Game F9 Start / Stop)",
                FontFamily = new FontFamily("Segoe UI Bold"),
                FontSize = 12.5,
                Foreground = B("#2B2114"),
                Margin = new Thickness(0, 0, 0, 4)
            });
            var saveBox = new Border
            {
                Background = B("#F4EDD6"),
                BorderBrush = B("#B8A57B"),
                BorderThickness = new Thickness(1.3),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 4, 6, 4)
            };
            var saveDock = new DockPanel();
            var saveBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            saveBtns.Children.Add(MakeSmallPresetPill("Browse...", BrowseModelDataDir));
            saveBtns.Children.Add(MakeSmallPresetPill("Open", OpenModelDataDir));
            saveBtns.Children.Add(MakeSmallPresetPill("Default", () =>
            {
                _modelDataDir = "";
                SaveControlsConfig();
                RefreshModelDataDirUi();
            }));
            DockPanel.SetDock(saveBtns, Dock.Right);
            saveDock.Children.Add(saveBtns);
            _modelDataDirText = new TextBlock
            {
                Text = GetEffectiveModelDataDir(),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11,
                Foreground = B("#322616"),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 8, 0)
            };
            saveDock.Children.Add(_modelDataDirText);
            saveBox.Child = saveDock;
            saveGroup.Children.Add(saveBox);
            sp.Children.Add(saveGroup);

            var bottomBar = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };

            var launchBtn = CreateActionButton("Launch Joy Ride Turbo", "#2E9A18", "#1C630C", LaunchBuiltGame);
            launchBtn.Padding = new Thickness(20, 10, 20, 10);
            launchBtn.FontSize = 15;
            launchBtn.VerticalAlignment = VerticalAlignment.Center;
            launchBtn.Margin = new Thickness(10, 0, 0, 0);
            DockPanel.SetDock(launchBtn, Dock.Right);
            bottomBar.Children.Add(launchBtn);

            var saveGfxBtn = CreateActionButton("Save Settings", "#2874A6", "#1B4F72", () =>
            {
                SaveControlsConfig();
                if (_gfxStatusText != null)
                {
                    string resStr = (_resScale == "3") ? "4K" : ((_resScale == "1") ? "720p" : "1440p");
                    string fpsStr = (_targetFps == "0") ? "Uncapped" : (_targetFps.Replace(".0", "") + " FPS");
                    string apiStr = (_gpuBackend == "vulkan") ? "Vulkan" : "D3D12";
                    string aaStr = (_fxaaMode == "fxaa_extreme") ? "FXAA Extreme" : ((_fxaaMode == "none") ? "FXAA Off" : "FXAA");
                    string msaaStr = _keepMsaa ? "4x MSAA" : "1x MSAA";
                    string shStr = string.IsNullOrEmpty(_shadowQuality) ? "High" : (char.ToUpper(_shadowQuality[0]) + _shadowQuality.Substring(1));
                    _gfxStatusText.Text = "Saved! (" + resStr + ", " + fpsStr + ", " + apiStr + ", " + aaStr + ", " + msaaStr + ", Shadows: " + shStr + ") - applies to Builder & direct launches.";
                    _gfxStatusText.Foreground = B("#1C630C");
                }
            });
            saveGfxBtn.Padding = new Thickness(16, 10, 16, 10);
            saveGfxBtn.FontSize = 14.5;
            saveGfxBtn.VerticalAlignment = VerticalAlignment.Center;
            saveGfxBtn.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(saveGfxBtn, Dock.Right);
            bottomBar.Children.Add(saveGfxBtn);

            _gfxStatusText = new TextBlock
            {
                Text = "Tip: Click Save Settings to keep your resolution, FPS, API, and AA preferences across restarts and direct launches.",
                FontFamily = new FontFamily("Segoe UI Semibold"),
                FontSize = 11.4,
                Foreground = B("#5A4C34"),
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            bottomBar.Children.Add(_gfxStatusText);
            sp.Children.Add(bottomBar);

            return CreateThemedCard("Graphics & Frame Rate", sp);
        }

        private UIElement MakeOptionGroup(string label, string[] choices, string current, Action<string> onPick)
        {
            var group = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            group.Children.Add(new TextBlock
            {
                Text = label,
                FontFamily = new FontFamily("Segoe UI Bold"),
                FontSize = 13,
                Foreground = B("#2B2114"),
                Margin = new Thickness(0, 0, 0, 6)
            });

            var wrap = new WrapPanel();
            var pills = new List<Border>();
            foreach (var item in choices)
            {
                var parts = item.Split('|');
                string val = parts[0], caption = parts[1];
                bool active = (val == current);

                var pill = new Border
                {
                    Tag = val,
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(11, 5, 11, 5),
                    Margin = new Thickness(0, 0, 7, 6),
                    Cursor = Cursors.Hand,
                    BorderThickness = new Thickness(1.5),
                    Background = active ? B("#DE8304") : B("#EFE6CB"),
                    BorderBrush = active ? B("#8A4200") : B("#B8A57B"),
                    Child = new TextBlock
                    {
                        Text = caption,
                        FontFamily = FontMenu,
                        FontSize = 15,
                        FontWeight = FontWeights.Bold,
                        FontStretch = FontStretches.Condensed,
                        Foreground = active ? Brushes.White : B("#2A2216"),
                        Effect = active ? new DropShadowEffect { Color = Colors.Black, BlurRadius = 2, ShadowDepth = 1, Opacity = 0.75 } : null
                    }
                };
                pills.Add(pill);

                pill.MouseLeftButtonDown += (s, e) =>
                {
                    foreach (var p in pills)
                    {
                        bool isMe = (p == pill);
                        p.Background = isMe ? B("#DE8304") : B("#EFE6CB");
                        p.BorderBrush = isMe ? B("#8A4200") : B("#B8A57B");
                        var tb = p.Child as TextBlock;
                        if (tb != null)
                        {
                            tb.Foreground = isMe ? Brushes.White : B("#2A2216");
                            tb.Effect = isMe ? new DropShadowEffect { Color = Colors.Black, BlurRadius = 2, ShadowDepth = 1, Opacity = 0.75 } : null;
                        }
                    }
                    onPick(val);
                };
                wrap.Children.Add(pill);
            }
            group.Children.Add(wrap);
            return group;
        }

        // =========================================================================
        // 4B. CONTROLS PAGE (KEYBOARD + CONTROLLER REMAPPING & TUNING)
        // =========================================================================
        // Verified against Joy Ride Turbo's data/input/gamepad.lua & optionscontroller.gfx
        private static readonly string[][] KeyboardActionDefs = new[]
        {
            new[] { "keybind_right_trigger", "Accelerate (RT)", "W,Up" },
            new[] { "keybind_left_trigger", "Brake / Reverse (LT)", "S,Down" },
            new[] { "keybind_lstick_left", "Steer Left / Air Spin", "A,Left" },
            new[] { "keybind_lstick_right", "Steer Right / Air Spin", "D,Right" },
            new[] { "keybind_x", "Drift (X)", "LShift" },
            new[] { "keybind_b", "Boost / Menu Back (B)", "Space,Backspace" },
            new[] { "keybind_a", "Use Item / Select (A)", "Return,E" },
            new[] { "keybind_y", "Look Behind (Y)", "C" },
            new[] { "keybind_left_shoulder", "Look Behind / Prev Tab (LB)", "Q" },
            new[] { "keybind_right_shoulder", "Change Camera / Next Tab (RB)", "V" },
            new[] { "keybind_back", "Reset Car (Back)", "R" },
            new[] { "keybind_start", "Pause (Start)", "Escape" },
            new[] { "keybind_lstick_up", "Air Flip Up / Menu Up", "W,Up" },
            new[] { "keybind_lstick_down", "Air Flip Down / Menu Down", "S,Down" },
            new[] { "keybind_rstick_left", "Air Roll Left / Cam Left", "J" },
            new[] { "keybind_rstick_right", "Air Roll Right / Cam Right", "L" },
            new[] { "keybind_rstick_up", "Air Flip / Wheelie (RS Up)", "I" },
            new[] { "keybind_rstick_down", "Air Flip (RS Down)", "K" },
            new[] { "keybind_rstick_press", "Horn (RS Click)", "H" }
        };

        private static readonly string[][] PadActionDefs = new[]
        {
            new[] { "RT", "Accelerate", "RT" },
            new[] { "LT", "Brake / Reverse", "LT" },
            new[] { "X", "Drift", "X" },
            new[] { "B", "Boost / Menu Back", "B" },
            new[] { "A", "Use Item / Select", "A" },
            new[] { "Y", "Look Behind", "Y" },
            new[] { "LB", "Look Behind / Prev Tab", "LB" },
            new[] { "RB", "Change Camera / Next Tab", "RB" },
            new[] { "BACK", "Reset Car", "BACK" },
            new[] { "RS", "Horn (R-Stick Click)", "RS" },
            new[] { "START", "Pause", "START" }
        };

        private static readonly string[] PadTokenOrder = new[]
        {
            "RT", "LT", "A", "B", "X", "Y", "LB", "RB", "LS", "RS", "START", "BACK", "DUP", "DDOWN", "DLEFT", "DRIGHT"
        };

        private static string FormatPadToken(string tok)
        {
            switch (tok)
            {
                case "RT": return "RT (Right Trigger)";
                case "LT": return "LT (Left Trigger)";
                case "LB": return "LB";
                case "RB": return "RB";
                case "LS": return "L-Stick Click";
                case "RS": return "R-Stick Click";
                case "START": return "Start";
                case "BACK": return "Back";
                case "DUP": return "D-Pad Up";
                case "DDOWN": return "D-Pad Down";
                case "DLEFT": return "D-Pad Left";
                case "DRIGHT": return "D-Pad Right";
                default: return tok;
            }
        }

        private string GetControlsIniPath()
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "builder_controls.ini");
        }

        private void InitDefaultControls()
        {
            _keyBinds.Clear();
            foreach (var def in KeyboardActionDefs) _keyBinds[def[0]] = def[2];
            _padBinds.Clear();
            foreach (var def in PadActionDefs) _padBinds[def[0]] = def[2];
            _padVibration = true;
            _padDeadzone = "0.05";
            _padDriver = "sdl3";
        }

        private string GetEffectiveModelDataDir()
        {
            if (!string.IsNullOrWhiteSpace(_modelDataDir))
                return _modelDataDir;
            string baseDir = !string.IsNullOrEmpty(_outputExe)
                ? Path.GetDirectoryName(_outputExe)
                : Path.Combine(_portRoot, "out", "build", "win-amd64", "Release");
            return Path.Combine(baseDir, "vertex_dumps");
        }

        private void RefreshModelDataDirUi()
        {
            if (_modelDataDirText != null)
                _modelDataDirText.Text = GetEffectiveModelDataDir();
        }

        private void BrowseModelDataDir()
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "Choose where F9 Model / Shader / Shadow / Flicker Glitch Logs are saved:";
                string cur = GetEffectiveModelDataDir();
                if (Directory.Exists(cur)) dlg.SelectedPath = cur;
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
                {
                    _modelDataDir = dlg.SelectedPath;
                    SaveControlsConfig();
                    RefreshModelDataDirUi();
                    AppendLog("[ModelData] Save location set to: " + _modelDataDir);
                }
            }
        }

        private void OpenModelDataDir()
        {
            string dir = GetEffectiveModelDataDir();
            try
            {
                Directory.CreateDirectory(dir);
                Process.Start("explorer.exe", dir);
            }
            catch { }
        }

        private void LoadControlsConfig()
        {
            string path = GetControlsIniPath();
            if (!File.Exists(path)) return;
            try
            {
                foreach (var raw in File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    if (string.IsNullOrEmpty(line) || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (k.StartsWith("kb."))
                    {
                        string sk = k.Substring(3);
                        if (_keyBinds.ContainsKey(sk)) _keyBinds[sk] = v;
                    }
                    else if (k.StartsWith("pad."))
                    {
                        string pk = k.Substring(4);
                        if (_padBinds.ContainsKey(pk) && Array.IndexOf(PadTokenOrder, v) >= 0) _padBinds[pk] = v;
                    }
                    else if (k == "vibration") _padVibration = (v != "false" && v != "0");
                    else if (k == "deadzone") _padDeadzone = v;
                    else if (k == "driver" && (v == "sdl3" || v == "xinput")) _padDriver = v;
                    else if (k == "model_data_dir") _modelDataDir = v;
                    else if (k == "avatar_gamertag") _avatarGamertag = v;
                    else if (k == "player_name") _playerName = SanitizePlayerName(v);
                    else if (k == "target_fps" && (v == "120.0" || v == "144.0" || v == "165.0" || v == "240.0" || v == "60.0" || v == "30.0" || v == "0")) _targetFps = v;
                    else if (k == "res_scale" && (v == "1" || v == "2" || v == "3")) _resScale = v;
                    else if (k == "gpu_backend" && (v == "d3d12" || v == "vulkan")) _gpuBackend = v;
                    else if (k == "fxaa_mode" && (v == "fxaa" || v == "fxaa_extreme" || v == "none")) _fxaaMode = v;
                    else if (k == "shadow_quality" && (v == "ultra" || v == "high" || v == "medium" || v == "low")) _shadowQuality = v;
                    else if (k == "keep_msaa") _keepMsaa = (v == "true" || v == "1");
                }
            }
            catch { }
        }

        private string BuildExeControlsIniText(string padMap, string modelDataDir)
        {
            return "pad_map=" + (padMap ?? "") +
                "\r\nmodel_data_dir=" + (modelDataDir ?? "") +
                "\r\navatar_gamertag=" + (_avatarGamertag ?? "") +
                "\r\nplayer_name=" + (_playerName ?? "") +
                "\r\ntarget_fps=" + (_targetFps ?? "120.0") +
                "\r\nres_scale=" + (_resScale ?? "2") +
                "\r\ngpu_backend=" + (_gpuBackend ?? "d3d12") +
                "\r\nfxaa_mode=" + (_fxaaMode ?? "fxaa") +
                "\r\nshadow_quality=" + (_shadowQuality ?? "high") +
                "\r\nkeep_msaa=" + (_keepMsaa ? "true" : "false") + "\r\n";
        }

        private static string SanitizePlayerName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string trimmed = raw.Trim();
            var sb = new StringBuilder(15);
            foreach (char ch in trimmed)
            {
                if (ch >= 0x20 && ch <= 0x7E)
                {
                    sb.Append(ch);
                    if (sb.Length >= 15) break;
                }
            }
            return sb.ToString().Trim();
        }

        private void SaveControlsConfig()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("# Joy Ride Turbo PC Port - Controls Configuration");
                foreach (var def in KeyboardActionDefs)
                {
                    string val = _keyBinds.ContainsKey(def[0]) ? _keyBinds[def[0]] : def[2];
                    sb.AppendLine("kb." + def[0] + "=" + val);
                }
                foreach (var def in PadActionDefs)
                {
                    string val = _padBinds.ContainsKey(def[0]) ? _padBinds[def[0]] : def[2];
                    sb.AppendLine("pad." + def[0] + "=" + val);
                }
                sb.AppendLine("vibration=" + (_padVibration ? "true" : "false"));
                sb.AppendLine("deadzone=" + _padDeadzone);
                sb.AppendLine("driver=" + _padDriver);
                sb.AppendLine("model_data_dir=" + (_modelDataDir ?? ""));
                sb.AppendLine("avatar_gamertag=" + (_avatarGamertag ?? ""));
                sb.AppendLine("player_name=" + (_playerName ?? ""));
                sb.AppendLine("target_fps=" + (_targetFps ?? "120.0"));
                sb.AppendLine("res_scale=" + (_resScale ?? "2"));
                sb.AppendLine("gpu_backend=" + (_gpuBackend ?? "d3d12"));
                sb.AppendLine("fxaa_mode=" + (_fxaaMode ?? "fxaa"));
                sb.AppendLine("shadow_quality=" + (_shadowQuality ?? "high"));
                sb.AppendLine("keep_msaa=" + (_keepMsaa ? "true" : "false"));
                File.WriteAllText(GetControlsIniPath(), sb.ToString());
                if (!string.IsNullOrEmpty(_outputExe) && File.Exists(_outputExe))
                {
                    string exeControlsPath = Path.Combine(Path.GetDirectoryName(_outputExe), "jrt_controls.ini");
                    File.WriteAllText(exeControlsPath, BuildExeControlsIniText(BuildPadMapString(), GetEffectiveModelDataDir()));
                }
            }
            catch { }
        }

        private string BuildPadMapString()
        {
            var parts = new List<string>();
            foreach (var def in PadActionDefs)
            {
                string logical = def[0];
                string phys = _padBinds.ContainsKey(logical) ? _padBinds[logical] : logical;
                if (phys != logical) parts.Add(logical + "=" + phys);
            }
            return string.Join(",", parts.ToArray());
        }

        private static string[] SplitKeySlots(string csv)
        {
            var list = new List<string>();
            if (!string.IsNullOrWhiteSpace(csv))
            {
                foreach (var part in csv.Split(','))
                {
                    string t = part.Trim();
                    if (!string.IsNullOrEmpty(t)) list.Add(t);
                }
            }
            return new[]
            {
                list.Count > 0 ? list[0] : "",
                list.Count > 1 ? list[1] : ""
            };
        }

        private static string JoinKeySlots(string primary, string alt)
        {
            var list = new List<string>();
            if (!string.IsNullOrWhiteSpace(primary)) list.Add(primary.Trim());
            if (!string.IsNullOrWhiteSpace(alt) && !string.Equals(alt.Trim(), primary != null ? primary.Trim() : "", StringComparison.OrdinalIgnoreCase))
                list.Add(alt.Trim());
            return string.Join(",", list.ToArray());
        }

        private static string WpfKeyToRexName(Key key)
        {
            if (key == Key.System) return null;
            if (key >= Key.A && key <= Key.Z) return key.ToString();
            if (key >= Key.D0 && key <= Key.D9) return ((int)(key - Key.D0)).ToString();
            if (key >= Key.F1 && key <= Key.F12) return key.ToString();
            if (key >= Key.NumPad0 && key <= Key.NumPad9) return "Numpad" + ((int)(key - Key.NumPad0)).ToString();
            switch (key)
            {
                case Key.Space: return "Space";
                case Key.Return: return "Return";
                case Key.Tab: return "Tab";
                case Key.Back: return "Backspace";
                case Key.Escape: return "Escape";
                case Key.Delete: return "Delete";
                case Key.Insert: return "Insert";
                case Key.Home: return "Home";
                case Key.End: return "End";
                case Key.PageUp: return "PageUp";
                case Key.PageDown: return "PageDown";
                case Key.Left: return "Left";
                case Key.Right: return "Right";
                case Key.Up: return "Up";
                case Key.Down: return "Down";
                case Key.LeftShift: return "LShift";
                case Key.RightShift: return "RShift";
                case Key.LeftCtrl: return "LControl";
                case Key.RightCtrl: return "RControl";
                case Key.LeftAlt: return "LAlt";
                case Key.RightAlt: return "RAlt";
                case Key.Oem3: return "Backtick";
                case Key.OemMinus: return "Minus";
                case Key.OemPlus: return "Plus";
                case Key.OemComma: return "Comma";
                case Key.OemPeriod: return "Period";
                case Key.Oem1: return "Semicolon";
                case Key.Oem2: return "Slash";
                case Key.Oem5: return "Backslash";
                case Key.OemOpenBrackets: return "LBracket";
                case Key.OemCloseBrackets: return "RBracket";
                case Key.OemQuotes: return "Quote";
                case Key.Add: return "NumpadPlus";
                case Key.Subtract: return "NumpadMinus";
                case Key.Multiply: return "NumpadStar";
                case Key.Divide: return "NumpadSlash";
                default: return null;
            }
        }

        private FrameworkElement CreateControlsPage()
        {
            var root = new StackPanel();

            // Top Tab Bar: Keyboard | Controller + Reset Defaults
            var tabBar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };

            var resetBtn = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(10, 4, 10, 4),
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1.4),
                Background = B("#EFE6CB"),
                BorderBrush = B("#B8A57B"),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "Reset Defaults",
                    FontFamily = FontMenu,
                    FontSize = 14,
                    FontWeight = FontWeights.Bold,
                    FontStretch = FontStretches.Condensed,
                    Foreground = B("#6E1A12")
                }
            };
            resetBtn.MouseLeftButtonDown += (s, e) =>
            {
                CancelControlCapture();
                InitDefaultControls();
                SaveControlsConfig();
                RefreshControlsUi();
                SetControlsStatus("Restored default keyboard & controller bindings.");
            };
            DockPanel.SetDock(resetBtn, Dock.Right);
            tabBar.Children.Add(resetBtn);

            var tabs = new StackPanel { Orientation = Orientation.Horizontal };
            _controlsKbTabBtn = MakeTabPill("Keyboard Controls", true, () => SwitchControlsTab(false));
            _controlsPadTabBtn = MakeTabPill("Controller / Gamepad", false, () => SwitchControlsTab(true));
            tabs.Children.Add(_controlsKbTabBtn);
            tabs.Children.Add(_controlsPadTabBtn);
            tabBar.Children.Add(tabs);
            root.Children.Add(tabBar);

            // --- KEYBOARD PANEL ---
            var kbStack = new StackPanel();
            var kbPresets = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            kbPresets.Children.Add(new TextBlock
            {
                Text = "Preset:",
                FontFamily = new FontFamily("Segoe UI Bold"),
                FontSize = 11.5,
                Foreground = B("#4A3D28"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            });
            kbPresets.Children.Add(MakeSmallPresetPill("WASD + Arrows (Default)", () =>
            {
                CancelControlCapture();
                foreach (var def in KeyboardActionDefs) _keyBinds[def[0]] = def[2];
                SaveControlsConfig();
                RefreshControlsUi();
                SetControlsStatus("Applied WASD + Arrows keyboard preset.");
            }));
            kbPresets.Children.Add(MakeSmallPresetPill("Arrows + Z/X/C Arcade", () =>
            {
                CancelControlCapture();
                _keyBinds["keybind_right_trigger"] = "Up,W";
                _keyBinds["keybind_left_trigger"] = "Down,S";
                _keyBinds["keybind_lstick_left"] = "Left,A";
                _keyBinds["keybind_lstick_right"] = "Right,D";
                _keyBinds["keybind_x"] = "Z,LShift";
                _keyBinds["keybind_b"] = "X,Space";
                _keyBinds["keybind_a"] = "C,Return";
                _keyBinds["keybind_y"] = "V";
                _keyBinds["keybind_left_shoulder"] = "Q";
                _keyBinds["keybind_right_shoulder"] = "F";
                _keyBinds["keybind_back"] = "R";
                _keyBinds["keybind_start"] = "Escape";
                _keyBinds["keybind_lstick_up"] = "Up,W";
                _keyBinds["keybind_lstick_down"] = "Down,S";
                _keyBinds["keybind_rstick_left"] = "J";
                _keyBinds["keybind_rstick_right"] = "L";
                _keyBinds["keybind_rstick_up"] = "I";
                _keyBinds["keybind_rstick_down"] = "K";
                _keyBinds["keybind_rstick_press"] = "H";
                SaveControlsConfig();
                RefreshControlsUi();
                SetControlsStatus("Applied Arrows + Z/X/C arcade keyboard preset.");
            }));
            kbStack.Children.Add(kbPresets);

            var kbScroll = new ScrollViewer
            {
                MaxHeight = 242,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var kbGrid = new UniformGrid { Columns = 2 };
            _kbBindPills.Clear();
            foreach (var def in KeyboardActionDefs)
            {
                string setting = def[0];
                string actionName = def[1];
                var rowBox = new Border
                {
                    Background = B("#F4EDD6"),
                    BorderBrush = B("#C9B78C"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(8, 3, 6, 3),
                    Margin = new Thickness(0, 0, 6, 3)
                };
                var dock = new DockPanel();

                var pillPair = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var p0 = MakeBindSlotPill(setting, 0);
                var p1 = MakeBindSlotPill(setting, 1);
                p1.Margin = new Thickness(4, 0, 0, 0);
                pillPair.Children.Add(p0);
                pillPair.Children.Add(p1);
                _kbBindPills[setting] = new[] { p0, p1 };

                DockPanel.SetDock(pillPair, Dock.Right);
                dock.Children.Add(pillPair);
                dock.Children.Add(new TextBlock
                {
                    Text = actionName,
                    FontFamily = new FontFamily("Segoe UI Semibold"),
                    FontSize = 12,
                    Foreground = B("#241B10"),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                rowBox.Child = dock;
                kbGrid.Children.Add(rowBox);
            }
            kbScroll.Content = kbGrid;
            kbStack.Children.Add(kbScroll);
            _controlsKbPanel = kbStack;
            root.Children.Add(_controlsKbPanel);

            // --- CONTROLLER PANEL ---
            var padStack = new StackPanel { Visibility = Visibility.Collapsed };
            var padPresets = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            padPresets.Children.Add(new TextBlock
            {
                Text = "Preset:",
                FontFamily = new FontFamily("Segoe UI Bold"),
                FontSize = 11.5,
                Foreground = B("#4A3D28"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 4)
            });
            padPresets.Children.Add(MakeSmallPresetPill("Xbox 360 Default", () => ApplyPadPreset("default")));
            padPresets.Children.Add(MakeSmallPresetPill("LB=Drift / RB=Boost", () => ApplyPadPreset("shoulder_drift")));
            padPresets.Children.Add(MakeSmallPresetPill("Classic Arcade (A=Gas, X=Brake)", () => ApplyPadPreset("classic")));
            padPresets.Children.Add(MakeSmallPresetPill("Bumpers (RB=Gas, LB=Brake)", () => ApplyPadPreset("bumpers")));
            padStack.Children.Add(padPresets);

            var padScroll = new ScrollViewer
            {
                MaxHeight = 205,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var padGrid = new UniformGrid { Columns = 2 };
            _padBindPills.Clear();
            foreach (var def in PadActionDefs)
            {
                string logical = def[0];
                string actionName = def[1];
                var rowBox = new Border
                {
                    Background = B("#F4EDD6"),
                    BorderBrush = B("#C9B78C"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(8, 3, 6, 3),
                    Margin = new Thickness(0, 0, 6, 3)
                };
                var dock = new DockPanel();
                var pill = MakePadBindPill(logical);
                _padBindPills[logical] = pill;
                DockPanel.SetDock(pill, Dock.Right);
                dock.Children.Add(pill);
                dock.Children.Add(new TextBlock
                {
                    Text = actionName,
                    FontFamily = new FontFamily("Segoe UI Semibold"),
                    FontSize = 12,
                    Foreground = B("#241B10"),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                rowBox.Child = dock;
                padGrid.Children.Add(rowBox);
            }
            padScroll.Content = padGrid;
            padStack.Children.Add(padScroll);

            _padTuningHost = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            RebuildPadTuningRow();
            padStack.Children.Add(_padTuningHost);

            _controlsPadPanel = padStack;
            root.Children.Add(_controlsPadPanel);

            // Bottom status + Launch button
            var bottomBar = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var launchBtn = CreateActionButton("Launch Joy Ride Turbo", "#2E9A18", "#1C630C", LaunchBuiltGame);
            launchBtn.Padding = new Thickness(20, 8, 20, 8);
            launchBtn.FontSize = 15;
            launchBtn.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(launchBtn, Dock.Right);
            bottomBar.Children.Add(launchBtn);

            _controlsStatusText = new TextBlock
            {
                Text = "Click any key slot to rebind (right-click to clear). In-game F9 records model, shader/shadow & mesh flicker logs.",
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 11.5,
                Foreground = B("#5A4C34"),
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            bottomBar.Children.Add(_controlsStatusText);
            root.Children.Add(bottomBar);

            RefreshControlsUi();
            return CreateThemedCard("Controls - Keyboard & Controller", root);
        }

        private Border MakeTabPill(string caption, bool active, Action onClick)
        {
            var pill = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(14, 5, 14, 5),
                Margin = new Thickness(0, 0, 8, 0),
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1.5),
                Background = active ? B("#DE8304") : B("#EFE6CB"),
                BorderBrush = active ? B("#8A4200") : B("#B8A57B"),
                Child = new TextBlock
                {
                    Text = caption,
                    FontFamily = FontMenu,
                    FontSize = 15.5,
                    FontWeight = FontWeights.Bold,
                    FontStretch = FontStretches.Condensed,
                    Foreground = active ? Brushes.White : B("#2A2216"),
                    Effect = active ? new DropShadowEffect { Color = Colors.Black, BlurRadius = 2, ShadowDepth = 1, Opacity = 0.75 } : null
                }
            };
            pill.MouseLeftButtonDown += (s, e) => onClick();
            return pill;
        }

        private Border MakeSmallPresetPill(string caption, Action onClick)
        {
            var pill = new Border
            {
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(9, 2, 9, 2),
                Margin = new Thickness(0, 0, 6, 4),
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1.2),
                Background = B("#EFE6CB"),
                BorderBrush = B("#B8A57B"),
                Child = new TextBlock
                {
                    Text = caption,
                    FontFamily = new FontFamily("Segoe UI Semibold"),
                    FontSize = 11,
                    Foreground = B("#322616")
                }
            };
            pill.MouseEnter += (s, e) => pill.Background = B("#F5DCA0");
            pill.MouseLeave += (s, e) => pill.Background = B("#EFE6CB");
            pill.MouseLeftButtonDown += (s, e) => onClick();
            return pill;
        }

        private Border MakeBindSlotPill(string setting, int slot)
        {
            var pill = new Border
            {
                MinWidth = 62,
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(7, 2, 7, 2),
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1.3),
                Background = B("#EFE6CB"),
                BorderBrush = B("#B8A57B"),
                Child = new TextBlock
                {
                    Text = "-",
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11,
                    FontWeight = FontWeights.Bold,
                    Foreground = B("#241B10"),
                    HorizontalAlignment = HorizontalAlignment.Center
                }
            };
            pill.MouseLeftButtonDown += (s, e) =>
            {
                CancelControlCapture();
                _capturingKeySetting = setting;
                _capturingKeySlot = slot;
                RefreshControlsUi();
                SetControlsStatus("Press any keyboard key to bind (Esc to cancel)...");
                e.Handled = true;
            };
            pill.MouseRightButtonDown += (s, e) =>
            {
                CancelControlCapture();
                string cur = _keyBinds.ContainsKey(setting) ? _keyBinds[setting] : "";
                var slots = SplitKeySlots(cur);
                slots[slot] = "";
                _keyBinds[setting] = JoinKeySlots(slots[0], slots[1]);
                SaveControlsConfig();
                RefreshControlsUi();
                SetControlsStatus("Cleared key slot.");
                e.Handled = true;
            };
            return pill;
        }

        private Border MakePadBindPill(string logical)
        {
            var pill = new Border
            {
                MinWidth = 108,
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(8, 2, 8, 2),
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1.3),
                Background = B("#EFE6CB"),
                BorderBrush = B("#B8A57B"),
                Child = new TextBlock
                {
                    Text = logical,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11,
                    FontWeight = FontWeights.Bold,
                    Foreground = B("#241B10"),
                    HorizontalAlignment = HorizontalAlignment.Center
                }
            };
            pill.MouseLeftButtonDown += (s, e) =>
            {
                CancelControlCapture();
                _capturingPadAction = logical;
                RefreshControlsUi();
                SetControlsStatus("Press any controller button/trigger (or right-click to cycle, Esc to cancel)...");
                e.Handled = true;
            };
            pill.MouseRightButtonDown += (s, e) =>
            {
                CancelControlCapture();
                string cur = _padBinds.ContainsKey(logical) ? _padBinds[logical] : logical;
                int idx = Array.IndexOf(PadTokenOrder, cur);
                string next = PadTokenOrder[(idx + 1) % PadTokenOrder.Length];
                string msg = BindPadActionWithSwap(logical, next);
                SaveControlsConfig();
                RefreshControlsUi();
                SetControlsStatus(msg);
                e.Handled = true;
            };
            return pill;
        }

        private void RebuildPadTuningRow()
        {
            if (_padTuningHost == null) return;
            _padTuningHost.Children.Clear();
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28, GridUnitType.Star) });

            var vib = MakeOptionGroup("Vibration", new[] { "on|On", "off|Off" }, _padVibration ? "on" : "off", v =>
            {
                _padVibration = (v == "on");
                SaveControlsConfig();
                SetControlsStatus("Controller vibration " + (_padVibration ? "enabled." : "disabled."));
            });
            Grid.SetColumn(vib, 0);
            grid.Children.Add(vib);

            var dz = MakeOptionGroup("Stick Deadzone", new[] { "0.0|0%", "0.05|5%", "0.10|10%", "0.15|15%", "0.20|20%" }, _padDeadzone, v =>
            {
                _padDeadzone = v;
                SaveControlsConfig();
                SetControlsStatus("Controller stick deadzone set to " + v + ".");
            });
            Grid.SetColumn(dz, 1);
            grid.Children.Add(dz);

            var drv = MakeOptionGroup("Input Driver", new[] { "sdl3|SDL3", "xinput|XInput" }, _padDriver, v =>
            {
                _padDriver = v;
                SaveControlsConfig();
                SetControlsStatus("Controller driver set to " + v.ToUpperInvariant() + ".");
            });
            Grid.SetColumn(drv, 2);
            grid.Children.Add(drv);

            _padTuningHost.Children.Add(grid);
        }

        private string GetPadActionLabel(string logical)
        {
            foreach (var def in PadActionDefs)
                if (def[0] == logical) return def[1];
            return logical;
        }

        private string GetKeyboardActionLabel(string setting)
        {
            foreach (var def in KeyboardActionDefs)
                if (def[0] == setting) return def[1];
            return setting;
        }

        // Prevent accidental duplicate physical controller bindings (e.g. Drift + Boost on the same button)
        // by automatically swapping with any other logical action that currently owns the picked physical button.
        private string BindPadActionWithSwap(string logical, string picked)
        {
            string prev = _padBinds.ContainsKey(logical) ? _padBinds[logical] : logical;
            string swappedWith = null;
            if (prev != picked)
            {
                foreach (var def in PadActionDefs)
                {
                    string other = def[0];
                    if (other == logical) continue;
                    string otherPhys = _padBinds.ContainsKey(other) ? _padBinds[other] : other;
                    if (otherPhys == picked)
                    {
                        _padBinds[other] = prev;
                        swappedWith = def[1];
                        break;
                    }
                }
            }
            _padBinds[logical] = picked;
            string label = GetPadActionLabel(logical);
            return swappedWith != null
                ? ("Bound " + label + " -> " + FormatPadToken(picked) + " (swapped with " + swappedWith + ").")
                : ("Bound " + label + " -> " + FormatPadToken(picked) + ".");
        }

        private static bool AreKeyboardActionsPaired(string a, string b)
        {
            return (a == "keybind_right_trigger" && b == "keybind_lstick_up") ||
                   (a == "keybind_lstick_up" && b == "keybind_right_trigger") ||
                   (a == "keybind_left_trigger" && b == "keybind_lstick_down") ||
                   (a == "keybind_lstick_down" && b == "keybind_left_trigger");
        }

        private string BindKeyboardSlotClean(string setting, int slot, string rexKey)
        {
            var clearedFrom = new List<string>();
            foreach (var def in KeyboardActionDefs)
            {
                string other = def[0];
                if (other == setting || AreKeyboardActionsPaired(setting, other)) continue;
                string otherVal = _keyBinds.ContainsKey(other) ? _keyBinds[other] : "";
                var os = SplitKeySlots(otherVal);
                bool changed = false;
                for (int i = 0; i < 2; i++)
                {
                    if (string.Equals(os[i], rexKey, StringComparison.OrdinalIgnoreCase))
                    {
                        os[i] = "";
                        changed = true;
                    }
                }
                if (changed)
                {
                    _keyBinds[other] = JoinKeySlots(os[0], os[1]);
                    clearedFrom.Add(def[1]);
                }
            }
            string cur = _keyBinds.ContainsKey(setting) ? _keyBinds[setting] : "";
            var slots = SplitKeySlots(cur);
            slots[slot] = rexKey;
            _keyBinds[setting] = JoinKeySlots(slots[0], slots[1]);
            string label = GetKeyboardActionLabel(setting);
            if (clearedFrom.Count > 0)
                return "Bound " + label + " -> " + rexKey + " (cleared duplicate from " + string.Join(", ", clearedFrom.ToArray()) + ").";
            return "Bound " + label + " -> " + rexKey + " (saved).";
        }

        private void ApplyPadPreset(string preset)
        {
            CancelControlCapture();
            foreach (var def in PadActionDefs) _padBinds[def[0]] = def[2];
            if (preset == "shoulder_drift")
            {
                _padBinds["X"] = "LB";
                _padBinds["B"] = "RB";
                _padBinds["LB"] = "X";
                _padBinds["RB"] = "B";
            }
            else if (preset == "classic")
            {
                _padBinds["RT"] = "A";
                _padBinds["LT"] = "X";
                _padBinds["X"] = "B";
                _padBinds["B"] = "RB";
                _padBinds["A"] = "RT";
                _padBinds["RB"] = "LT";
            }
            else if (preset == "bumpers")
            {
                _padBinds["RT"] = "RB";
                _padBinds["LT"] = "LB";
                _padBinds["LB"] = "LT";
                _padBinds["RB"] = "RT";
            }
            SaveControlsConfig();
            RefreshControlsUi();
            SetControlsStatus("Applied controller preset: " + preset + ".");
        }

        private void SwitchControlsTab(bool showPad)
        {
            CancelControlCapture();
            _controlsShowPadTab = showPad;
            if (_controlsKbPanel != null) _controlsKbPanel.Visibility = showPad ? Visibility.Collapsed : Visibility.Visible;
            if (_controlsPadPanel != null) _controlsPadPanel.Visibility = showPad ? Visibility.Visible : Visibility.Collapsed;
            StyleTabPill(_controlsKbTabBtn, !showPad);
            StyleTabPill(_controlsPadTabBtn, showPad);
            SetControlsStatus(showPad
                ? "Click a controller action and press any gamepad button/trigger (or right-click to cycle)."
                : "Click any key slot to rebind (right-click to clear). In-game F9 records model, shader/shadow & mesh flicker logs.");
        }

        private void StyleTabPill(Border pill, bool active)
        {
            if (pill == null) return;
            pill.Background = active ? B("#DE8304") : B("#EFE6CB");
            pill.BorderBrush = active ? B("#8A4200") : B("#B8A57B");
            var tb = pill.Child as TextBlock;
            if (tb != null)
            {
                tb.Foreground = active ? Brushes.White : B("#2A2216");
                tb.Effect = active ? new DropShadowEffect { Color = Colors.Black, BlurRadius = 2, ShadowDepth = 1, Opacity = 0.75 } : null;
            }
        }

        private void CancelControlCapture()
        {
            _capturingKeySetting = null;
            _capturingPadAction = null;
            RefreshControlsUi();
        }

        private void SetControlsStatus(string msg)
        {
            if (_controlsStatusText != null) _controlsStatusText.Text = msg;
        }

        private void RefreshControlsUi()
        {
            foreach (var kv in _kbBindPills)
            {
                string setting = kv.Key;
                var pills = kv.Value;
                var slots = SplitKeySlots(_keyBinds.ContainsKey(setting) ? _keyBinds[setting] : "");
                for (int i = 0; i < 2; i++)
                {
                    bool cap = (_capturingKeySetting == setting && _capturingKeySlot == i);
                    pills[i].Background = cap ? B("#DE8304") : (string.IsNullOrEmpty(slots[i]) ? B("#E5DEC3") : B("#EFE6CB"));
                    pills[i].BorderBrush = cap ? B("#8A4200") : B("#B8A57B");
                    var tb = pills[i].Child as TextBlock;
                    if (tb != null)
                    {
                        tb.Text = cap ? "Press..." : (string.IsNullOrEmpty(slots[i]) ? "-" : slots[i]);
                        tb.Foreground = cap ? Brushes.White : (string.IsNullOrEmpty(slots[i]) ? B("#8D8166") : B("#241B10"));
                    }
                }
            }
            foreach (var kv in _padBindPills)
            {
                string logical = kv.Key;
                var pill = kv.Value;
                bool cap = (_capturingPadAction == logical);
                string phys = _padBinds.ContainsKey(logical) ? _padBinds[logical] : logical;
                bool remapped = (phys != logical);
                pill.Background = cap ? B("#DE8304") : (remapped ? B("#FCE1A8") : B("#EFE6CB"));
                pill.BorderBrush = cap ? B("#8A4200") : (remapped ? B("#C47406") : B("#B8A57B"));
                var tb = pill.Child as TextBlock;
                if (tb != null)
                {
                    tb.Text = cap ? "Press Pad..." : FormatPadToken(phys);
                    tb.Foreground = cap ? Brushes.White : (remapped ? B("#7A3900") : B("#241B10"));
                }
            }
            RebuildPadTuningRow();
        }

        private FrameworkElement CreateToolchainPage()
        {
            var dock = new DockPanel();
            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            btns.Children.Add(CreateActionButton("Re-Scan Requirements", "#3A4252", "#262C36", RefreshToolchainUi));
            DockPanel.SetDock(btns, Dock.Bottom);
            dock.Children.Add(btns);

            _toolchainList = new StackPanel();
            dock.Children.Add(_toolchainList);
            RefreshToolchainUi();

            return CreateThemedCard("Installed Requirements", dock);
        }

        private void RefreshToolchainUi()
        {
            if (_toolchainList == null) return;
            _toolchainList.Children.Clear();

            string rexglue = string.IsNullOrEmpty(_sdkRoot) ? "" : Path.Combine(_sdkRoot, "bin", "rexglue.exe");
            string cmake = FindOnPath("cmake.exe");
            string ninja = FindOnPath("ninja.exe");
            string vsPath = FindVisualStudioPath();

            AddToolRow("Port Source & Manifest", File.Exists(Path.Combine(_portRoot, "joy_ride_turbo_manifest.toml")), _portRoot);
            AddToolRow("Patched ReXGlue SDK (120+ FPS GPU)", File.Exists(rexglue), string.IsNullOrEmpty(rexglue) ? "Not found - place rexglue-sdk/win-amd64 next to builder" : rexglue);
            AddToolRow("Visual Studio 2022 C++ Tools", !string.IsNullOrEmpty(vsPath), string.IsNullOrEmpty(vsPath) ? "Install VS 2022 Build Tools (Desktop C++ + Clang)" : vsPath);
            AddToolRow("CMake (3.25+)", !string.IsNullOrEmpty(cmake), string.IsNullOrEmpty(cmake) ? "Not found on PATH" : cmake);
            AddToolRow("Ninja Build", !string.IsNullOrEmpty(ninja) || !string.IsNullOrEmpty(vsPath), string.IsNullOrEmpty(ninja) ? "Bundled with Visual Studio 2022" : ninja);
        }

        private void AddToolRow(string name, bool ok, string detail)
        {
            var b = new Border
            {
                Background = B("#F4EDD6"),
                BorderBrush = ok ? B("#2E7D32") : B("#A63020"),
                BorderThickness = new Thickness(1.4),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 6)
            };
            var dock = new DockPanel();
            var pill = new Border
            {
                Background = ok ? B("#2E7D32") : B("#A63020"),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(8, 2, 8, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = ok ? "READY" : "MISSING", FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = Brushes.White }
            };
            DockPanel.SetDock(pill, Dock.Right);
            dock.Children.Add(pill);

            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = name, FontFamily = new FontFamily("Segoe UI Bold"), FontSize = 12.5, Foreground = B("#241B10") });
            sp.Children.Add(new TextBlock { Text = detail, FontFamily = new FontFamily("Consolas"), FontSize = 10.5, Foreground = B("#5A4B33"), TextTrimming = TextTrimming.CharacterEllipsis });
            dock.Children.Add(sp);
            b.Child = dock;
            _toolchainList.Children.Add(b);
        }

        private FrameworkElement CreateLaunchPage()
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 12) };
            _launchStatusText = new TextBlock
            {
                Text = string.IsNullOrEmpty(_outputExe)
                    ? "No compiled joy_ride_turbo.exe found yet. Build the port first!"
                    : "Compiled PC port detected and ready to race:\n" + _outputExe,
                FontFamily = new FontFamily("Segoe UI Semibold"),
                FontSize = 13.5,
                Foreground = B("#2B2114"),
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 16)
            };
            sp.Children.Add(_launchStatusText);

            _launchBigBtn = CreateActionButton("Launch Joy Ride Turbo", "#2E9A18", "#1C630C", LaunchBuiltGame);
            _launchBigBtn.HorizontalAlignment = HorizontalAlignment.Center;
            _launchBigBtn.Padding = new Thickness(26, 11, 26, 11);
            _launchBigBtn.FontSize = 15.5;
            sp.Children.Add(_launchBigBtn);

            return CreateThemedCard("Ready to Race", sp);
        }

        private string GetAvatarManifestPath()
        {
            string dir = (!string.IsNullOrEmpty(_outputExe) && File.Exists(_outputExe))
                ? Path.GetDirectoryName(_outputExe)
                : Path.Combine(_portRoot, "out", "build", "win-amd64", "Release");
            return Path.Combine(dir, "jrt_avatar.bin");
        }

        private static string ExtractJsonStringField(string json, string field)
        {
            if (string.IsNullOrEmpty(json)) return null;
            string needle = "\"" + field + "\"";
            int idx = json.IndexOf(needle, StringComparison.Ordinal);
            if (idx < 0) return null;
            int colon = json.IndexOf(':', idx + needle.Length);
            if (colon < 0) return null;
            int q1 = json.IndexOf('"', colon + 1);
            if (q1 < 0) return null;
            var sb = new StringBuilder();
            for (int i = q1 + 1; i < json.Length; i++)
            {
                char ch = json[i];
                if (ch == '\\' && i + 1 < json.Length)
                {
                    sb.Append(json[++i]);
                }
                else if (ch == '"')
                {
                    return sb.ToString();
                }
                else
                {
                    sb.Append(ch);
                }
            }
            return null;
        }

        private void RefreshAvatarStatusUi(string customMsg = null)
        {
            if (_avatarStatusText == null) return;
            if (!string.IsNullOrEmpty(customMsg))
            {
                _avatarStatusText.Text = customMsg;
                return;
            }
            string activeName = string.IsNullOrWhiteSpace(_playerName) ? "User" : _playerName;
            string path = GetAvatarManifestPath();
            if (File.Exists(path) && new FileInfo(path).Length == 1000)
            {
                string tagInfo = string.IsNullOrWhiteSpace(_avatarGamertag)
                    ? "Custom / Random 360sona Avatar"
                    : ("360sona Gamertag: " + _avatarGamertag);
                _avatarStatusText.Text = "Racer Name: " + activeName + "  |  Avatar: " + tagInfo;
            }
            else if (!string.IsNullOrWhiteSpace(_avatarGamertag))
            {
                _avatarStatusText.Text = "Racer Name: " + activeName + "  |  Avatar: " + _avatarGamertag + " (will resolve on launch)";
            }
            else
            {
                _avatarStatusText.Text = "Racer Name: " + activeName + "  |  Avatar: Default plain-clothes 360sona starter";
            }
        }

        private void FetchAvatarFromUrlAsync(string url, string gamertagLabel, string statusLabel)
        {
            RefreshAvatarStatusUi(statusLabel);
            Task.Run(() =>
            {
                try
                {
                    System.Net.ServicePointManager.SecurityProtocol = (System.Net.SecurityProtocolType)3072;
                    string body;
                    using (var wc = new System.Net.WebClient())
                    {
                        wc.Encoding = Encoding.UTF8;
                        wc.Headers.Add("User-Agent", "JoyRideTurboPCBuilder/1.0");
                        body = wc.DownloadString(url);
                    }
                    string b64 = ExtractJsonStringField(body, "manifest");
                    if (string.IsNullOrEmpty(b64))
                        throw new Exception("No avatar manifest returned by 360sona.");
                    byte[] raw = Convert.FromBase64String(b64);
                    if (raw.Length != 1000)
                        throw new Exception("Unexpected manifest length (" + raw.Length + " bytes).");
                    string dst = GetAvatarManifestPath();
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    File.WriteAllBytes(dst, raw);
                    string resolvedTag = ExtractJsonStringField(body, "gamertag");
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _avatarGamertag = !string.IsNullOrEmpty(resolvedTag) ? resolvedTag : gamertagLabel;
                        if (_avatarGamertagBox != null) _avatarGamertagBox.Text = _avatarGamertag;
                        if (!string.IsNullOrWhiteSpace(_avatarGamertag) &&
                            (string.IsNullOrWhiteSpace(_playerName) || string.Equals(_playerName, "User", StringComparison.OrdinalIgnoreCase)))
                        {
                            _playerName = SanitizePlayerName(_avatarGamertag);
                            if (_playerNameBox != null) _playerNameBox.Text = _playerName;
                        }
                        SaveControlsConfig();
                        RefreshAvatarStatusUi("Saved! " + (string.IsNullOrEmpty(_avatarGamertag) ? "Random plain avatar" : ("Gamertag \"" + _avatarGamertag + "\"")) + " ready for next launch.");
                        RequestAvatarPreview(raw, true);
                    }));
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        RefreshAvatarStatusUi("Error: " + ex.Message);
                    }));
                }
            });
        }

        private void EnsureAvatarPreviewEngine()
        {
            if (_sonaPreview != null) return;
            var searchDirs = new List<string>();
            if (!string.IsNullOrEmpty(_outputExe) && File.Exists(_outputExe))
                searchDirs.Add(Path.GetDirectoryName(_outputExe));
            if (!string.IsNullOrEmpty(_portRoot))
            {
                searchDirs.Add(Path.Combine(_portRoot, "out", "build", "win-amd64", "Release"));
                searchDirs.Add(Path.Combine(_portRoot, "..", "thirdparty", "sona-sdk", "360sona-native-sdk-1.1.0-windows-x64"));
            }
            searchDirs.Add(AppDomain.CurrentDomain.BaseDirectory);

            _sonaPreview = new SonaPreviewEngine(searchDirs.ToArray(),
                (bgra, w, h) =>
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (_avatarPreviewImage == null) return;
                        if (_avatarPreviewBitmap == null || _avatarPreviewBitmap.PixelWidth != w || _avatarPreviewBitmap.PixelHeight != h)
                        {
                            _avatarPreviewBitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
                            _avatarPreviewImage.Source = _avatarPreviewBitmap;
                        }
                        _avatarPreviewBitmap.WritePixels(new Int32Rect(0, 0, w, h), bgra, w * 4, 0);
                        if (_avatarPreviewOverlayText != null)
                        {
                            _avatarPreviewOverlayText.Text = "Drag to rotate 3D • Scroll to zoom";
                            _avatarPreviewOverlayText.Foreground = B("#E6EEF8");
                        }
                    }));
                },
                (statusMsg) =>
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (_avatarPreviewOverlayText != null && !string.IsNullOrEmpty(statusMsg))
                        {
                            _avatarPreviewOverlayText.Text = statusMsg;
                        }
                    }));
                });
        }

        private void RequestAvatarPreview(byte[] manifest, bool resetCamera)
        {
            if (manifest == null || manifest.Length != 1000) return;
            _avatarPreviewManifest = (byte[])manifest.Clone();
            if (resetCamera)
            {
                _avatarPreviewTurn = 14f;
                _avatarPreviewPitch = 4f;
                _avatarPreviewZoom = 1.0f;
                _avatarPreviewTime = (_avatarPreviewClip == "GenericWave") ? 1.15f : 0.4f;
            }
            if (_avatarPreviewOverlayText != null && _avatarPreviewBitmap == null)
                _avatarPreviewOverlayText.Text = "Rendering 3D avatar preview...";
            EnsureAvatarPreviewEngine();
            _sonaPreview.RequestRender(_avatarPreviewManifest, _avatarPreviewTurn, _avatarPreviewPitch,
                _avatarPreviewZoom, _avatarPreviewPreset, _avatarPreviewClip, _avatarPreviewTime);
        }

        private void LoadSavedAvatarPreviewIfPresent()
        {
            try
            {
                string path = GetAvatarManifestPath();
                if (File.Exists(path) && new FileInfo(path).Length == 1000)
                {
                    byte[] raw = File.ReadAllBytes(path);
                    if (_avatarPreviewManifest == null || !raw.SequenceEqual(_avatarPreviewManifest))
                    {
                        RequestAvatarPreview(raw, _avatarPreviewManifest == null);
                    }
                }
            }
            catch { }
        }

        private void ClearAvatarPreview()
        {
            _avatarPreviewManifest = null;
            _avatarPreviewAutoSpin = false;
            if (_avatarSpinTimer != null) _avatarSpinTimer.Stop();
            if (_avatarSpinBtn != null) _avatarSpinBtn.Content = "Auto-Spin: Off";
            _avatarPreviewBitmap = null;
            if (_avatarPreviewImage != null) _avatarPreviewImage.Source = null;
            if (_avatarPreviewOverlayText != null)
                _avatarPreviewOverlayText.Text = "Fetch a Gamertag or Roll Random to preview in 3D";
        }

        private FrameworkElement CreateAvatarPage()
        {
            var outerGrid = new Grid();
            outerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            outerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            outerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(248) });

            var sp = new StackPanel();
            Grid.SetColumn(sp, 0);

            sp.Children.Add(new TextBlock
            {
                Text = "Set your in-game Xbox username and fetch your Xbox 360 Gamertag avatar (or roll a random driver via 360sona).",
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 11.8,
                Foreground = B("#3B3022"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            });

            sp.Children.Add(new TextBlock
            {
                Text = "Racer Name / Xbox Username (In-Game, max 15 chars)",
                FontFamily = new FontFamily("Segoe UI Bold"),
                FontSize = 12.2,
                Foreground = B("#2B2114"),
                Margin = new Thickness(0, 0, 0, 3)
            });

            Action doSavePlayerName = () =>
            {
                string cleaned = SanitizePlayerName(_playerNameBox != null ? _playerNameBox.Text : "");
                _playerName = string.Equals(cleaned, "User", StringComparison.Ordinal) ? "" : cleaned;
                if (_playerNameBox != null)
                {
                    _playerNameBox.Text = string.IsNullOrEmpty(_playerName) ? "User" : _playerName;
                }
                SaveControlsConfig();
                string display = string.IsNullOrEmpty(_playerName) ? "User (default)" : ("\"" + _playerName + "\"");
                RefreshAvatarStatusUi("Saved racer name: " + display + " (saves stay linked to your profile).");
            };

            var nameRow = new DockPanel { Margin = new Thickness(0, 0, 0, 9) };
            var saveNameBtn = CreateActionButton("Save Name", "#2874A6", "#1B4F72", doSavePlayerName);
            saveNameBtn.Padding = new Thickness(14, 5, 14, 5);
            saveNameBtn.FontSize = 13.5;
            saveNameBtn.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(saveNameBtn, Dock.Right);
            nameRow.Children.Add(saveNameBtn);

            _playerNameBox = new TextBox
            {
                Text = string.IsNullOrWhiteSpace(_playerName) ? "User" : _playerName,
                MaxLength = 15,
                FontFamily = new FontFamily("Segoe UI Semibold"),
                FontSize = 13.8,
                Padding = new Thickness(8, 4, 8, 4),
                Background = B("#FBF7E8"),
                Foreground = B("#1E170F"),
                BorderBrush = B("#B8A57B"),
                BorderThickness = new Thickness(1.4),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _playerNameBox.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    doSavePlayerName();
                }
            };
            _playerNameBox.LostFocus += (s, e) =>
            {
                string cleaned = SanitizePlayerName(_playerNameBox.Text);
                string normalized = string.Equals(cleaned, "User", StringComparison.Ordinal) ? "" : cleaned;
                if (normalized != (_playerName ?? ""))
                {
                    _playerName = normalized;
                    _playerNameBox.Text = string.IsNullOrEmpty(_playerName) ? "User" : _playerName;
                    SaveControlsConfig();
                    RefreshAvatarStatusUi();
                }
            };
            nameRow.Children.Add(_playerNameBox);
            sp.Children.Add(nameRow);

            sp.Children.Add(new TextBlock
            {
                Text = "Xbox Gamertag (360sona 3D Avatar Lookup)",
                FontFamily = new FontFamily("Segoe UI Bold"),
                FontSize = 12.2,
                Foreground = B("#2B2114"),
                Margin = new Thickness(0, 0, 0, 3)
            });

            Action doFetchGamertag = () =>
            {
                string tag = (_avatarGamertagBox != null ? _avatarGamertagBox.Text : "").Trim();
                if (string.IsNullOrEmpty(tag))
                {
                    RefreshAvatarStatusUi("Enter an Xbox Gamertag first.");
                    return;
                }
                if (_avatarPreviewOverlayText != null)
                    _avatarPreviewOverlayText.Text = "Fetching \"" + tag + "\"...";
                string url = "https://360sona.com/sona/v1/gamertag/" + Uri.EscapeDataString(tag) + "?client=joy-ride-turbo-pc-port";
                FetchAvatarFromUrlAsync(url, tag, "Fetching avatar for \"" + tag + "\" from 360sona...");
            };

            var inputRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var fetchBtn = CreateActionButton("Fetch Gamertag", "#2E9A18", "#1C630C", doFetchGamertag);
            fetchBtn.Padding = new Thickness(14, 5, 14, 5);
            fetchBtn.FontSize = 13.5;
            fetchBtn.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(fetchBtn, Dock.Right);
            inputRow.Children.Add(fetchBtn);

            _avatarGamertagBox = new TextBox
            {
                Text = _avatarGamertag ?? "",
                FontFamily = new FontFamily("Segoe UI Semibold"),
                FontSize = 13.8,
                Padding = new Thickness(8, 4, 8, 4),
                Background = B("#FBF7E8"),
                Foreground = B("#1E170F"),
                BorderBrush = B("#B8A57B"),
                BorderThickness = new Thickness(1.4),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _avatarGamertagBox.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    doFetchGamertag();
                }
            };
            inputRow.Children.Add(_avatarGamertagBox);
            sp.Children.Add(inputRow);

            var actionRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            var rndBtn = CreateActionButton("Random Plain Avatar", "#E68A00", "#A85600", () =>
            {
                if (_avatarPreviewOverlayText != null)
                    _avatarPreviewOverlayText.Text = "Rolling random avatar...";
                string seed = "jrt-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                string url = "https://360sona.com/sona/v1/avatar/random?seed=" + seed + "&gender=any&style=plain";
                FetchAvatarFromUrlAsync(url, "", "Generating random plain-clothes avatar via 360sona...");
            });
            rndBtn.Padding = new Thickness(13, 6, 13, 6);
            rndBtn.FontSize = 13.5;
            rndBtn.Margin = new Thickness(0, 0, 8, 0);
            actionRow.Children.Add(rndBtn);

            var resetBtn = CreateActionButton("Reset Default", "#5E6673", "#3B424D", () =>
            {
                try
                {
                    string dst = GetAvatarManifestPath();
                    if (File.Exists(dst)) File.Delete(dst);
                }
                catch { }
                _avatarGamertag = "";
                if (_avatarGamertagBox != null) _avatarGamertagBox.Text = "";
                SaveControlsConfig();
                RefreshAvatarStatusUi();
                ClearAvatarPreview();
            });
            resetBtn.Padding = new Thickness(13, 6, 13, 6);
            resetBtn.FontSize = 13.5;
            actionRow.Children.Add(resetBtn);
            sp.Children.Add(actionRow);

            var statusBorder = new Border
            {
                Background = B("#F4EDD6"),
                BorderBrush = B("#B8A57B"),
                BorderThickness = new Thickness(1.2),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 10)
            };
            _avatarStatusText = new TextBlock
            {
                FontFamily = new FontFamily("Segoe UI Semibold"),
                FontSize = 11.8,
                Foreground = B("#2C2215"),
                TextWrapping = TextWrapping.Wrap
            };
            statusBorder.Child = _avatarStatusText;
            sp.Children.Add(statusBorder);

            // 3D Preview controls row
            var previewCtrlLabel = new TextBlock
            {
                Text = "3D Preview Controls",
                FontFamily = new FontFamily("Segoe UI Bold"),
                FontSize = 11.8,
                Foreground = B("#2B2114"),
                Margin = new Thickness(0, 0, 0, 5)
            };
            sp.Children.Add(previewCtrlLabel);

            var previewBtns = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };

            _avatarPresetBtn = CreateActionButton("View: Full Body", "#2874A6", "#1B4F72", () =>
            {
                _avatarPreviewPreset = (_avatarPreviewPreset == 0) ? 2 : 0;
                _avatarPresetBtn.Content = (_avatarPreviewPreset == 0) ? "View: Full Body" : "View: Bust";
                if (_avatarPreviewManifest != null) RequestAvatarPreview(_avatarPreviewManifest, false);
            });
            _avatarPresetBtn.Padding = new Thickness(10, 4, 10, 4);
            _avatarPresetBtn.FontSize = 12;
            _avatarPresetBtn.Margin = new Thickness(0, 0, 6, 4);
            previewBtns.Children.Add(_avatarPresetBtn);

            _avatarPoseBtn = CreateActionButton("Pose: Wave", "#7D3C98", "#512E5F", () =>
            {
                if (_avatarPreviewClip == "GenericWave")
                {
                    _avatarPreviewClip = "idle";
                    _avatarPreviewTime = 0.4f;
                    _avatarPoseBtn.Content = "Pose: Idle";
                }
                else
                {
                    _avatarPreviewClip = "GenericWave";
                    _avatarPreviewTime = 1.15f;
                    _avatarPoseBtn.Content = "Pose: Wave";
                }
                if (_avatarPreviewManifest != null) RequestAvatarPreview(_avatarPreviewManifest, false);
            });
            _avatarPoseBtn.Padding = new Thickness(10, 4, 10, 4);
            _avatarPoseBtn.FontSize = 12;
            _avatarPoseBtn.Margin = new Thickness(0, 0, 6, 4);
            previewBtns.Children.Add(_avatarPoseBtn);

            _avatarSpinBtn = CreateActionButton("Auto-Spin: Off", "#4D5656", "#2C3E50", () =>
            {
                _avatarPreviewAutoSpin = !_avatarPreviewAutoSpin;
                _avatarSpinBtn.Content = _avatarPreviewAutoSpin ? "Auto-Spin: On" : "Auto-Spin: Off";
                if (_avatarSpinTimer == null)
                {
                    _avatarSpinTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
                    _avatarSpinTimer.Tick += (ts, te) =>
                    {
                        if (!_avatarPreviewAutoSpin || _avatarPreviewManifest == null || _avatarPreviewDragging) return;
                        _avatarPreviewTurn = (_avatarPreviewTurn + 3.2f) % 360f;
                        _avatarPreviewTime += 0.045f;
                        if (_sonaPreview != null)
                        {
                            _sonaPreview.RequestRender(_avatarPreviewManifest, _avatarPreviewTurn, _avatarPreviewPitch,
                                _avatarPreviewZoom, _avatarPreviewPreset, _avatarPreviewClip, _avatarPreviewTime);
                        }
                    };
                }
                if (_avatarPreviewAutoSpin) _avatarSpinTimer.Start();
                else _avatarSpinTimer.Stop();
            });
            _avatarSpinBtn.Padding = new Thickness(10, 4, 10, 4);
            _avatarSpinBtn.FontSize = 12;
            _avatarSpinBtn.Margin = new Thickness(0, 0, 0, 4);
            previewBtns.Children.Add(_avatarSpinBtn);

            sp.Children.Add(previewBtns);

            var creditLink = new TextBlock
            {
                Text = "Powered by 360sona - https://360sona.com (AI race drivers use plain stock outfits automatically)",
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 11.2,
                Foreground = B("#2A6B12"),
                TextDecorations = TextDecorations.Underline,
                TextWrapping = TextWrapping.Wrap,
                Cursor = Cursors.Hand
            };
            creditLink.MouseLeftButtonDown += (s, e) =>
            {
                try { Process.Start(new ProcessStartInfo("https://360sona.com") { UseShellExecute = true }); } catch { }
            };
            sp.Children.Add(creditLink);

            outerGrid.Children.Add(sp);

            // Right column: Interactive 3D Avatar Preview Stage
            _avatarPreviewStage = new Border
            {
                Width = 248,
                Height = 320,
                CornerRadius = new CornerRadius(8),
                BorderBrush = B("#8C734B"),
                BorderThickness = new Thickness(1.6),
                ClipToBounds = true,
                Cursor = Cursors.SizeWE,
                VerticalAlignment = VerticalAlignment.Top,
                Background = new RadialGradientBrush
                {
                    GradientOrigin = new Point(0.5, 0.36),
                    Center = new Point(0.5, 0.42),
                    RadiusX = 0.72,
                    RadiusY = 0.75,
                    GradientStops = new GradientStopCollection
                    {
                        new GradientStop(C("#3A88C8"), 0.0),
                        new GradientStop(C("#235D94"), 0.58),
                        new GradientStop(C("#16365A"), 1.0)
                    }
                },
                Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 8, ShadowDepth = 2, Opacity = 0.32 }
            };
            Grid.SetColumn(_avatarPreviewStage, 2);

            var stageGrid = new Grid();

            // Subtle pedestal shadow oval at the bottom of the 3D stage
            var pedestal = new Ellipse
            {
                Width = 148,
                Height = 26,
                Fill = new RadialGradientBrush(Color.FromArgb(110, 8, 20, 38), Color.FromArgb(0, 8, 20, 38)),
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 28)
            };
            stageGrid.Children.Add(pedestal);

            _avatarPreviewImage = new Image
            {
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 4, 4, 24)
            };
            RenderOptions.SetBitmapScalingMode(_avatarPreviewImage, BitmapScalingMode.HighQuality);
            stageGrid.Children.Add(_avatarPreviewImage);

            // Bottom hint pill
            var overlayBar = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(155, 10, 22, 38)),
                Padding = new Thickness(8, 4, 8, 4),
                VerticalAlignment = VerticalAlignment.Bottom
            };
            _avatarPreviewOverlayText = new TextBlock
            {
                Text = "Fetch a Gamertag or Roll Random to preview in 3D",
                FontFamily = new FontFamily("Segoe UI Semibold"),
                FontSize = 10.6,
                Foreground = B("#DCE9F7"),
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
            overlayBar.Child = _avatarPreviewOverlayText;
            stageGrid.Children.Add(overlayBar);

            _avatarPreviewStage.Child = stageGrid;

            // Mouse drag to orbit + mouse wheel to zoom
            _avatarPreviewStage.MouseLeftButtonDown += (s, e) =>
            {
                if (_avatarPreviewManifest == null) return;
                _avatarPreviewDragging = true;
                _avatarPreviewDragLast = e.GetPosition(_avatarPreviewStage);
                _avatarPreviewStage.CaptureMouse();
                e.Handled = true;
            };
            _avatarPreviewStage.MouseMove += (s, e) =>
            {
                if (!_avatarPreviewDragging || _avatarPreviewManifest == null) return;
                Point cur = e.GetPosition(_avatarPreviewStage);
                double dx = cur.X - _avatarPreviewDragLast.X;
                double dy = cur.Y - _avatarPreviewDragLast.Y;
                _avatarPreviewDragLast = cur;
                _avatarPreviewTurn = (_avatarPreviewTurn - (float)(dx * 1.15)) % 360f;
                _avatarPreviewPitch = Math.Max(-20f, Math.Min(30f, _avatarPreviewPitch + (float)(dy * 0.35)));
                if (_sonaPreview != null)
                {
                    _sonaPreview.RequestRender(_avatarPreviewManifest, _avatarPreviewTurn, _avatarPreviewPitch,
                        _avatarPreviewZoom, _avatarPreviewPreset, _avatarPreviewClip, _avatarPreviewTime);
                }
            };
            _avatarPreviewStage.MouseLeftButtonUp += (s, e) =>
            {
                if (_avatarPreviewDragging)
                {
                    _avatarPreviewDragging = false;
                    _avatarPreviewStage.ReleaseMouseCapture();
                    e.Handled = true;
                }
            };
            _avatarPreviewStage.MouseWheel += (s, e) =>
            {
                if (_avatarPreviewManifest == null) return;
                _avatarPreviewZoom = Math.Max(0.75f, Math.Min(1.75f, _avatarPreviewZoom + (e.Delta > 0 ? 0.10f : -0.10f)));
                if (_sonaPreview != null)
                {
                    _sonaPreview.RequestRender(_avatarPreviewManifest, _avatarPreviewTurn, _avatarPreviewPitch,
                        _avatarPreviewZoom, _avatarPreviewPreset, _avatarPreviewClip, _avatarPreviewTime);
                }
                e.Handled = true;
            };

            outerGrid.Children.Add(_avatarPreviewStage);

            RefreshAvatarStatusUi();
            return CreateThemedCard("Xbox 360 Avatar (Powered by 360sona)", outerGrid);
        }

        private FrameworkElement CreateLegalPage()
        {
            var txt = new TextBlock
            {
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 12.5,
                Foreground = B("#2A2115"),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 19,
                Text =
                    "100% Legal \"Bring Your Own Dump\" Architecture\n\n" +
                    "• This builder and GitHub repository contain ZERO copyrighted Microsoft / BigPark assets, textures, audio, or Xbox 360 executables.\n" +
                    "• You supply your own legally dumped copy of Joy Ride Turbo (Xbox 360 XBLA, Title ID 5841125E). Everything is extracted and statically recompiled strictly offline on your own PC.\n" +
                    "• Independent community project - not affiliated with or endorsed by Microsoft or 360sona.\n\n" +
                    "Credits & Licenses\n" +
                    "• Powered by 360sona (https://360sona.com) - Xbox 360 Avatars native SDK & gamertag lookup.\n" +
                    "• ReXGlue SDK & Xenia Xenos GPU Backend (BSD-3-Clause License)\n" +
                    "• Joy Ride Turbo: Recompiled hooks, 120+ FPS physics/VBlank fixes, and procedural UI builder."
            };
            return CreateThemedCard("Legal Notice & Credits", txt);
        }

        private Button CreateActionButton(string label, string topHex, string botHex, Action onClick)
        {
            var btn = new Button
            {
                Content = label,
                FontFamily = FontMenu,
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                FontStretch = FontStretches.Condensed,
                Foreground = Brushes.White,
                Padding = new Thickness(20, 7, 20, 7),
                Cursor = Cursors.Hand,
                Background = new LinearGradientBrush(C(topHex), C(botHex), 90),
                BorderBrush = B("#5A2900")
            };

            // Custom Joy Ride Turbo glossy beveled button template (no ugly flat Win32 button chrome!)
            var tpl = new ControlTemplate(typeof(Button));
            var outer = new FrameworkElementFactory(typeof(Border));
            outer.Name = "outerBd";
            outer.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            outer.SetValue(Border.BorderThicknessProperty, new Thickness(1.5));
            outer.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            outer.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            outer.SetValue(UIElement.EffectProperty, new DropShadowEffect { Color = Colors.Black, BlurRadius = 8, ShadowDepth = 2.5, Opacity = 0.45 });

            var innerGrid = new FrameworkElementFactory(typeof(Grid));

            var gloss = new FrameworkElementFactory(typeof(Border));
            gloss.SetValue(Border.HeightProperty, 15.0);
            gloss.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);
            gloss.SetValue(Border.CornerRadiusProperty, new CornerRadius(3, 3, 0, 0));
            gloss.SetValue(Border.BackgroundProperty, new LinearGradientBrush(Color.FromArgb(120, 255, 255, 240), Color.FromArgb(10, 255, 255, 240), 90));
            innerGrid.AppendChild(gloss);

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            cp.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(Button.PaddingProperty));
            cp.SetValue(UIElement.EffectProperty, new DropShadowEffect { Color = Colors.Black, BlurRadius = 3, ShadowDepth = 1.2, Opacity = 0.8 });
            innerGrid.AppendChild(cp);

            outer.AppendChild(innerGrid);
            tpl.VisualTree = outer;

            var hoverTrig = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrig.Setters.Add(new Setter(UIElement.OpacityProperty, 0.92, "outerBd"));
            tpl.Triggers.Add(hoverTrig);

            btn.Template = tpl;
            btn.Click += (s, e) => onClick();
            return btn;
        }

        // =========================================================================
        // 5. MENU NAVIGATION & KEYBOARD CONTROLS
        // =========================================================================
        private void SelectMenu(int index)
        {
            _selectedIndex = (index + _menuItems.Count) % _menuItems.Count;
            for (int i = 0; i < _menuItems.Count; i++)
            {
                bool sel = (i == _selectedIndex);
                var m = _menuItems[i];
                m.RibbonGrid.Visibility = sel ? Visibility.Visible : Visibility.Collapsed;
                m.ButtonBadge.Visibility = (sel && _controllerActive) ? Visibility.Visible : Visibility.Hidden;
                m.LabelEmbossPath.Visibility = sel ? Visibility.Collapsed : Visibility.Visible;
                m.LabelShadowPath.Visibility = sel ? Visibility.Visible : Visibility.Collapsed;
                if (sel)
                {
                    m.LabelMainPath.Fill = CreateMenuSelectedFill();
                    m.LabelMainPath.Stroke = Brushes.White;
                    m.LabelMainPath.Effect = new DropShadowEffect
                    {
                        Color = C("#361100"),
                        BlurRadius = 4.2,
                        ShadowDepth = 2.1,
                        Direction = 310,
                        Opacity = 0.56
                    };
                }
                else
                {
                    m.LabelMainPath.Fill = CreateMenuUnselectedFill();
                    m.LabelMainPath.Stroke = B("#1E1A16");
                    m.LabelMainPath.Effect = null;
                }
                m.RowBorder.Background = sel ? Brushes.Transparent : ((i % 2 == 0) ? B("#167A6E40") : Brushes.Transparent);
            }

            string key = _menuItems[_selectedIndex].PageKey;
            if (_pages.ContainsKey(key))
            {
                _pageHost.Content = _pages[key];
                if (key == "toolchain") RefreshToolchainUi();
                if (key == "avatar") LoadSavedAvatarPreviewIfPresent();
                if (key == "launch" && _launchStatusText != null)
                {
                    _launchStatusText.Text = string.IsNullOrEmpty(_outputExe)
                        ? "No compiled joy_ride_turbo.exe found yet. Build the port first!"
                        : "Compiled PC port detected and ready to race:\n" + _outputExe;
                }
            }
        }

        private void ActivateMenu(int index)
        {
            SelectMenu(index);
            string key = _menuItems[index].PageKey;
            if (key == "browse") BrowseForDump();
            else if (key == "exit") Close();
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            SetInputMode(false);
            if (_capturingKeySetting != null)
            {
                Key k = (e.Key == Key.System) ? e.SystemKey : e.Key;
                if (k == Key.Escape)
                {
                    CancelControlCapture();
                    SetControlsStatus("Rebind cancelled.");
                }
                else
                {
                    string rexKey = WpfKeyToRexName(k);
                    if (!string.IsNullOrEmpty(rexKey))
                    {
                        string msg = BindKeyboardSlotClean(_capturingKeySetting, _capturingKeySlot, rexKey);
                        SaveControlsConfig();
                        SetControlsStatus(msg);
                        CancelControlCapture();
                    }
                    else
                    {
                        SetControlsStatus("Key '" + k.ToString() + "' is not supported; try another key or Esc.");
                    }
                }
                e.Handled = true;
                return;
            }
            if (_capturingPadAction != null)
            {
                if (e.Key == Key.Escape)
                {
                    CancelControlCapture();
                    SetControlsStatus("Controller rebind cancelled.");
                    e.Handled = true;
                }
                return;
            }
            if (Keyboard.FocusedElement is TextBox)
            {
                return;
            }
            if (e.Key == Key.Up || e.Key == Key.W) { SelectMenu(_selectedIndex - 1); e.Handled = true; }
            else if (e.Key == Key.Down || e.Key == Key.S) { SelectMenu(_selectedIndex + 1); e.Handled = true; }
            else if (e.Key == Key.Enter)
            {
                string key = _menuItems[_selectedIndex].PageKey;
                if (key == "build") StartBuildAsync();
                else if (key == "launch") LaunchBuiltGame();
                else ActivateMenu(_selectedIndex);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape) { OnBackOrCancel(); e.Handled = true; }
        }

        private void OnWindowMouseMove(object sender, MouseEventArgs e)
        {
            Point pos = e.GetPosition(this);
            if (_lastMousePos.X >= 0)
            {
                double dx = pos.X - _lastMousePos.X;
                double dy = pos.Y - _lastMousePos.Y;
                if ((dx * dx + dy * dy) > 64.0) // > 8px deliberate mouse movement
                    SetInputMode(false);
            }
            _lastMousePos = pos;
        }

        private void SetInputMode(bool controllerActive)
        {
            if (_controllerActive == controllerActive) return;
            _controllerActive = controllerActive;
            if (_footerControllerPrompts != null)
                _footerControllerPrompts.Visibility = _controllerActive ? Visibility.Visible : Visibility.Collapsed;
            if (_footerMousePrompts != null)
                _footerMousePrompts.Visibility = _controllerActive ? Visibility.Collapsed : Visibility.Visible;
            for (int i = 0; i < _menuItems.Count; i++)
            {
                _menuItems[i].ButtonBadge.Visibility = (i == _selectedIndex && _controllerActive)
                    ? Visibility.Visible
                    : Visibility.Hidden;
            }
        }

        // Native Windows XInput polling - automatically shows Xbox button prompts & enables gamepad navigation
        // ONLY when a controller is connected and actively used; reverts to mouse prompts on mouse/keyboard use.
        [StructLayout(LayoutKind.Sequential)]
        private struct XINPUT_GAMEPAD
        {
            public ushort wButtons;
            public byte bLeftTrigger;
            public byte bRightTrigger;
            public short sThumbLX;
            public short sThumbLY;
            public short sThumbRX;
            public short sThumbRY;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct XINPUT_STATE
        {
            public uint dwPacketNumber;
            public XINPUT_GAMEPAD Gamepad;
        }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
        private static extern uint XInputGetState14(uint dwUserIndex, out XINPUT_STATE pState);

        [DllImport("xinput1_3.dll", EntryPoint = "XInputGetState")]
        private static extern uint XInputGetState13(uint dwUserIndex, out XINPUT_STATE pState);

        private static bool TryGetControllerState(out XINPUT_STATE activeState)
        {
            activeState = new XINPUT_STATE();
            for (uint i = 0; i < 4; i++)
            {
                uint res = 1167;
                try { res = XInputGetState14(i, out activeState); }
                catch
                {
                    try { res = XInputGetState13(i, out activeState); }
                    catch { return false; }
                }
                if (res == 0) return true;
            }
            return false;
        }

        private void StartControllerPolling()
        {
            _xinputTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(33)
            };
            _xinputTimer.Tick += (s, e) => PollController();
            _xinputTimer.Start();
            Closed += (s, e) => { if (_xinputTimer != null) _xinputTimer.Stop(); };
        }

        private void PollController()
        {
            XINPUT_STATE st;
            if (!TryGetControllerState(out st))
            {
                if (_controllerActive) SetInputMode(false);
                _prevPadButtons = 0;
                _prevStickDir = 0;
                return;
            }

            ushort btns = st.Gamepad.wButtons;
            int stickDir = (st.Gamepad.sThumbLY > 12000) ? -1 : ((st.Gamepad.sThumbLY < -12000) ? 1 : 0);
            bool anyInput = btns != 0 || stickDir != 0 ||
                            Math.Abs((int)st.Gamepad.sThumbLX) > 12000 ||
                            st.Gamepad.bLeftTrigger > 40 || st.Gamepad.bRightTrigger > 40;

            if (anyInput && !_controllerActive)
                SetInputMode(true);

            ushort pressed = (ushort)(btns & ~_prevPadButtons);
            _prevPadButtons = btns;

            if (!IsActive) return;

            if (_capturingPadAction != null)
            {
                string picked = null;
                if (st.Gamepad.bRightTrigger > 120) picked = "RT";
                else if (st.Gamepad.bLeftTrigger > 120) picked = "LT";
                else if ((pressed & 0x1000) != 0) picked = "A";
                else if ((pressed & 0x2000) != 0) picked = "B";
                else if ((pressed & 0x4000) != 0) picked = "X";
                else if ((pressed & 0x8000) != 0) picked = "Y";
                else if ((pressed & 0x0100) != 0) picked = "LB";
                else if ((pressed & 0x0200) != 0) picked = "RB";
                else if ((pressed & 0x0040) != 0) picked = "LS";
                else if ((pressed & 0x0080) != 0) picked = "RS";
                else if ((pressed & 0x0010) != 0) picked = "START";
                else if ((pressed & 0x0020) != 0) picked = "BACK";
                else if ((pressed & 0x0001) != 0) picked = "DUP";
                else if ((pressed & 0x0002) != 0) picked = "DDOWN";
                else if ((pressed & 0x0004) != 0) picked = "DLEFT";
                else if ((pressed & 0x0008) != 0) picked = "DRIGHT";
                if (picked != null)
                {
                    string action = _capturingPadAction;
                    string msg = BindPadActionWithSwap(action, picked);
                    SaveControlsConfig();
                    CancelControlCapture();
                    SetControlsStatus(msg);
                }
                return;
            }

            var now = DateTime.UtcNow;
            bool navUp = (pressed & 0x0001) != 0 || (stickDir == -1 && (_prevStickDir != -1 || (now - _lastPadNavTime).TotalMilliseconds > 220));
            bool navDown = (pressed & 0x0002) != 0 || (stickDir == 1 && (_prevStickDir != 1 || (now - _lastPadNavTime).TotalMilliseconds > 220));
            _prevStickDir = stickDir;

            if (navUp) { SelectMenu(_selectedIndex - 1); _lastPadNavTime = now; }
            else if (navDown) { SelectMenu(_selectedIndex + 1); _lastPadNavTime = now; }
            else if ((pressed & 0x1000) != 0) // A
            {
                string key = _menuItems[_selectedIndex].PageKey;
                if (key == "build") StartBuildAsync();
                else if (key == "launch") LaunchBuiltGame();
                else ActivateMenu(_selectedIndex);
            }
            else if ((pressed & 0x2000) != 0) OnBackOrCancel(); // B
            else if ((pressed & 0x4000) != 0) BrowseForDump();  // X
            else if ((pressed & 0x8000) != 0) OpenOutputFolder(); // Y
        }

        private void OnBackOrCancel()
        {
            if (_isBuilding && _buildCts != null)
            {
                _buildCts.Cancel();
                AppendLog("[Builder] Build cancellation requested...");
            }
            else if (_selectedIndex != 0)
            {
                SelectMenu(0);
            }
        }

        // =========================================================================
        // 6. DUMP DRAG-AND-DROP & VALIDATION
        // =========================================================================
        private void OnWindowDragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void OnWindowDrop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files != null && files.Length > 0)
                SetDumpPath(files[0]);
        }

        private void BrowseForDump()
        {
            var dlg = new OpenFileDialog
            {
                Title = "Select Legally Dumped Joy Ride Turbo Package or default.xex",
                Filter = "Xbox 360 Dumps (default.xex; STFS Package)|default.xex;*.xex;*.*|All Files|*.*"
            };
            if (dlg.ShowDialog(this) == true)
                SetDumpPath(dlg.FileName);
        }

        private void SetDumpPath(string path)
        {
            if (Directory.Exists(path))
            {
                string xex = Path.Combine(path, "default.xex");
                if (File.Exists(xex)) path = xex;
            }
            if (!File.Exists(path)) return;

            _dumpPath = path;
            _dumpKind = InspectDumpHeader(path);
            SelectMenu(0);
            RefreshDumpUi();
            AppendLog(string.Format("[Dump] Selected: {0} (format: {1})", path, _dumpKind));
        }

        private string InspectDumpHeader(string path)
        {
            try
            {
                byte[] hdr = new byte[4];
                using (var fs = File.OpenRead(path))
                {
                    if (fs.Read(hdr, 0, 4) < 4) return "Unknown";
                }
                string magic = Encoding.ASCII.GetString(hdr);
                if (magic == "XEX2") return "XEX2";
                if (magic == "LIVE" || magic == "PIRS" || magic == "CON ") return "STFS";
                return "Unknown";
            }
            catch { return "Error"; }
        }

        private void RefreshDumpUi()
        {
            if (_dumpTitleText == null) return;
            if (string.IsNullOrEmpty(_dumpPath))
            {
                _dumpTitleText.Text = "Drop your Xbox 360 Joy Ride Turbo dump here (or click to browse)";
                _dumpDetailText.Text = "Accepts legally dumped STFS XBLA package (5841125E) or extracted default.xex - stays 100% offline on your PC.";
                _dumpBadge.Background = B("#7A1A1A");
                _dumpBadgeText.Text = "NO DUMP";
            }
            else if (_dumpKind == "XEX2" || _dumpKind == "STFS")
            {
                _dumpTitleText.Text = Path.GetFileName(_dumpPath) + "  (" + (_dumpKind == "XEX2" ? "Extracted XEX2" : "XBLA STFS Package") + ")";
                _dumpDetailText.Text = _dumpPath;
                _dumpBadge.Background = B("#2E7D32");
                _dumpBadgeText.Text = "VALID " + _dumpKind;
            }
            else
            {
                _dumpTitleText.Text = "Unrecognized file: " + Path.GetFileName(_dumpPath);
                _dumpDetailText.Text = "Expected Xbox 360 XEX2 or STFS (LIVE/PIRS/CON) dump of Joy Ride Turbo (Title ID 5841125E).";
                _dumpBadge.Background = B("#B03018");
                _dumpBadgeText.Text = "INVALID";
            }
        }

        private void RefreshFooterStatus()
        {
            if (_footerStatus == null) return;
            string fpsTxt = _targetFps == "0" ? "Uncapped" : (_targetFps.Replace(".0", "") + " FPS");
            string resTxt = _resScale == "3" ? "4K (3×)" : (_resScale == "1" ? "720p (1×)" : "1440p (2×)");
            var aaParts = new List<string>();
            if (_keepMsaa) aaParts.Add("4× MSAA");
            if (_fxaaMode == "fxaa") aaParts.Add("FXAA");
            else if (_fxaaMode == "fxaa_extreme") aaParts.Add("FXAA Extreme");
            string aaTxt = aaParts.Count > 0 ? string.Join("+", aaParts) : "No AA";
            _footerStatus.Text = string.Format("{0}  ·  {1}  ·  {2}  ·  {3}", fpsTxt, resTxt, aaTxt, _gpuBackend.ToUpperInvariant());
        }

        // =========================================================================
        // 7. REAL LOCAL BUILD PIPELINE (VERIFY -> EXTRACT -> CODEGEN -> COMPILE)
        // =========================================================================
        private async void StartBuildAsync()
        {
            if (_isBuilding) return;
            if (string.IsNullOrEmpty(_dumpPath) || (_dumpKind != "XEX2" && _dumpKind != "STFS"))
            {
                AppendLog("[Error] Please select a valid Xbox 360 Joy Ride Turbo dump (STFS package or default.xex) first.");
                BrowseForDump();
                return;
            }
            if (string.IsNullOrEmpty(_sdkRoot))
            {
                AppendLog("[Error] Patched ReXGlue SDK not found. Check Installed Requirements.");
                SelectMenu(5);
                return;
            }

            _isBuilding = true;
            _buildCts = new CancellationTokenSource();
            _buildActionBtn.IsEnabled = false;
            _buildActionBtn.Content = "Building...";
            ResetSteps();

            try
            {
                var ct = _buildCts.Token;
                string rexglueExe = Path.Combine(_sdkRoot, "bin", "rexglue.exe");
                string extractedDir = Path.GetFullPath(Path.Combine(_portRoot, "..", "extracted"));
                string manifestPath = Path.Combine(_portRoot, "joy_ride_turbo_manifest.toml");

                // Step 1: Verify Dump
                SetStepState(0, "active", 10, "Verifying Xbox 360 dump header & checksum...");
                AppendLog("[1/5] Inspecting dump: " + _dumpPath);
                string sha = await Task.Run(() => ComputeShortSha256(_dumpPath), ct);
                AppendLog("[1/5] Header=" + _dumpKind + "  SHA256=" + sha + "...");
                SetStepState(0, "done", 20, "Dump verified.");

                // Step 2: Extract STFS (or point to existing extracted folder)
                SetStepState(1, "active", 28, "Preparing extracted Xbox 360 assets...");
                if (_dumpKind == "STFS")
                {
                    Directory.CreateDirectory(extractedDir);
                    AppendLog("[2/5] Extracting STFS container via rexglue vfs dump...");
                    int rc = await RunProcessAsync(rexglueExe, string.Format("vfs dump \"{0}\" \"{1}\"", _dumpPath, extractedDir), _portRoot, ct);
                    if (rc != 0) throw new Exception("rexglue vfs dump failed with exit code " + rc);
                }
                else
                {
                    string srcDir = Path.GetDirectoryName(_dumpPath);
                    AppendLog("[2/5] Using extracted default.xex at: " + srcDir);
                }
                SetStepState(1, "done", 40, "Assets ready.");

                // Step 3: ReXGlue Codegen
                SetStepState(2, "active", 50, "Running ReXGlue PPC-to-C++ static recompiler...");
                AppendLog("[3/5] Running rexglue codegen...");
                int cgRc = await RunProcessAsync(rexglueExe, string.Format("codegen \"{0}\"", manifestPath), _portRoot, ct);
                if (cgRc != 0) throw new Exception("rexglue codegen failed with exit code " + cgRc);
                SetStepState(2, "done", 65, "Static recompilation C++ generated.");

                // Step 4: Native Release Build (CMake + Visual Studio 2022)
                SetStepState(3, "active", 75, "Compiling native Windows x64 Release binary...");
                // Close any lingering joy_ride_turbo.exe process so linker can write the executable cleanly
                foreach (var running in Process.GetProcessesByName("joy_ride_turbo"))
                {
                    try { running.Kill(); running.WaitForExit(2000); } catch { }
                }

                string vsPath = FindVisualStudioPath();
                if (string.IsNullOrEmpty(vsPath))
                    throw new Exception("Visual Studio 2022 C++ Build Tools not found. Install VS 2022 Build Tools with Desktop C++ & Clang.");

                string vcvars = Path.Combine(vsPath, "VC", "Auxiliary", "Build", "vcvars64.bat");
                string buildDir = Path.Combine(_portRoot, "out", "build", "win-amd64");
                string cmdArgs;
                if (!File.Exists(Path.Combine(buildDir, "CMakeCache.txt")))
                {
                    cmdArgs = string.Format("/d /s /c \"call \"{0}\" >nul && cmake --preset win-amd64 -DCMAKE_PREFIX_PATH=\"{1}\" && cmake --build \"{2}\" --config Release -j 16\"",
                        vcvars, _sdkRoot, buildDir);
                }
                else
                {
                    cmdArgs = string.Format("/d /s /c \"call \"{0}\" >nul && cmake --build \"{1}\" --config Release -j 16\"",
                        vcvars, buildDir);
                }
                AppendLog("[4/5] Invoking CMake Release build...");
                int bRc = await RunProcessAsync("cmd.exe", cmdArgs, _portRoot, ct);
                if (bRc != 0) throw new Exception("CMake Release build failed with exit code " + bRc);
                SetStepState(3, "done", 92, "Native executable compiled.");

                // Step 5: Verify output binary
                SetStepState(4, "active", 96, "Finalizing output package...");
                string builtExe = Path.Combine(buildDir, "Release", "joy_ride_turbo.exe");
                if (!File.Exists(builtExe))
                    throw new Exception("Expected output executable not found at " + builtExe);

                _outputExe = builtExe;
                _launchQuickBtn.Visibility = Visibility.Visible;
                SetStepState(4, "done", 100, "Build complete! Ready to race at " + (_targetFps == "0" ? "Uncapped" : _targetFps.Replace(".0", "") + " FPS") + ".");
                AppendLog("[5/5] SUCCESS! Built native port: " + _outputExe);
                SelectMenu(2); // Take user straight to Graphics & FPS to pick settings and launch
            }
            catch (OperationCanceledException)
            {
                AppendLog("[Builder] Build cancelled by user.");
                SetProgress(0, "Build cancelled.");
            }
            catch (Exception ex)
            {
                AppendLog("[ERROR] " + ex.Message);
                SetProgress(0, "Build failed: " + ex.Message);
            }
            finally
            {
                _isBuilding = false;
                _buildActionBtn.IsEnabled = true;
                _buildActionBtn.Content = "Build PC Port";
            }
        }

        private void LaunchBuiltGame()
        {
            if (string.IsNullOrEmpty(_outputExe) || !File.Exists(_outputExe))
            {
                AppendLog("[Launch] Build joy_ride_turbo.exe first.");
                SelectMenu(0);
                return;
            }
            var argSb = new StringBuilder();
            argSb.AppendFormat(
                "--gpu.frame_limit={0} --gpu.resolution_scale_x={1} --gpu.resolution_scale_y={1} --gpu.driver={2} --gpu.xenos.swap_post_effect={3}",
                _targetFps, _resScale, _gpuBackend, _fxaaMode);
            argSb.AppendFormat(
                " --hid.drivers={0} --hid.vibration={1} --hid.left_stick_deadzone={2} --hid.right_stick_deadzone={2}",
                _padDriver, _padVibration ? "true" : "false", _padDeadzone);
            foreach (var def in KeyboardActionDefs)
            {
                string val = _keyBinds.ContainsKey(def[0]) ? _keyBinds[def[0]] : def[2];
                argSb.AppendFormat(" --hid.{0}={1}", def[0], val);
            }
            // Explicitly override remaining rexhid defaults so Shift+Arrows (DPad) never collide with Shift+driving.
            argSb.Append(" --hid.keybind_dpad_up=Numpad8 --hid.keybind_dpad_down=Numpad2 --hid.keybind_dpad_left=Numpad4 --hid.keybind_dpad_right=Numpad6 --hid.keybind_lstick_press=");
            string args = argSb.ToString();
            string padMap = BuildPadMapString();
            var psi = new ProcessStartInfo
            {
                FileName = _outputExe,
                Arguments = args,
                WorkingDirectory = Path.GetDirectoryName(_outputExe),
                UseShellExecute = false
            };
            psi.EnvironmentVariables["JRT_KEEP_MSAA"] = _keepMsaa ? "1" : "0";
            psi.EnvironmentVariables["JRT_SHADOW_QUALITY"] = _shadowQuality ?? "high";
            string modelDataDir = GetEffectiveModelDataDir();
            psi.EnvironmentVariables["JRT_VERTEX_DUMP_OUT"] = modelDataDir;
            if (!string.IsNullOrEmpty(padMap))
                psi.EnvironmentVariables["JRT_PAD_MAP"] = padMap;
            if (_playerNameBox != null)
            {
                string cleaned = SanitizePlayerName(_playerNameBox.Text);
                _playerName = string.Equals(cleaned, "User", StringComparison.Ordinal) ? "" : cleaned;
            }
            if (!string.IsNullOrEmpty(_playerName))
                psi.EnvironmentVariables["JRT_PLAYER_NAME"] = _playerName;
            try
            {
                string exeControlsPath = Path.Combine(Path.GetDirectoryName(_outputExe), "jrt_controls.ini");
                File.WriteAllText(exeControlsPath, BuildExeControlsIniText(padMap, modelDataDir));
            }
            catch { }
            AppendLog("[Launch] Starting: " + _outputExe + " " + args + (_keepMsaa ? " [JRT_KEEP_MSAA=1]" : "") + (!string.IsNullOrEmpty(padMap) ? (" [JRT_PAD_MAP=" + padMap + "]") : ""));
            Process.Start(psi);
        }

        private void OpenOutputFolder()
        {
            string dir = !string.IsNullOrEmpty(_outputExe) && File.Exists(_outputExe)
                ? Path.GetDirectoryName(_outputExe)
                : _portRoot;
            if (Directory.Exists(dir))
                Process.Start("explorer.exe", dir);
        }

        private void ResetSteps()
        {
            for (int i = 0; i < _stepDots.Count; i++)
            {
                _stepDots[i].Background = B("#323842");
                _stepDots[i].BorderBrush = B("#596270");
                _stepLabels[i].Foreground = B("#9CA6B2");
            }
            SetProgress(0, "Starting build...");
        }

        private void SetStepState(int idx, string state, double pct, string msg)
        {
            try
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (idx >= 0 && idx < _stepDots.Count)
                    {
                        if (state == "active")
                        {
                            _stepDots[idx].Background = B("#E88B00");
                            _stepDots[idx].BorderBrush = B("#FFE17D");
                            _stepLabels[idx].Foreground = B("#8C4800");
                        }
                        else if (state == "done")
                        {
                            _stepDots[idx].Background = B("#38A81E");
                            _stepDots[idx].BorderBrush = B("#8BF06A");
                            _stepLabels[idx].Foreground = B("#216A12");
                        }
                    }
                    SetProgress(pct, msg);
                }));
            }
            catch { }
        }

        private void SetProgress(double pct, string msg)
        {
            try
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    double clamped = Math.Max(0.0, Math.Min(100.0, pct));
                    if (_progressFillCol != null && _progressRestCol != null)
                    {
                        _progressFillCol.Width = new GridLength(clamped, GridUnitType.Star);
                        _progressRestCol.Width = new GridLength(Math.Max(0.0, 100.0 - clamped), GridUnitType.Star);
                    }
                    _progressPctText.Text = string.Format("{0:0}%", clamped);
                    _progressLabel.Text = msg;
                }));
            }
            catch { }
        }

        private void AppendLog(string line)
        {
            try
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_logBox == null) return;
                    _logBox.AppendText(line + "\r\n");
                    _logBox.ScrollToEnd();
                }));
            }
            catch { }
        }

        private Task<int> RunProcessAsync(string file, string args, string workDir, CancellationToken ct)
        {
            var tcs = new TaskCompletionSource<int>();
            var p = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = file,
                    Arguments = args,
                    WorkingDirectory = workDir,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                },
                EnableRaisingEvents = true
            };
            p.OutputDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) AppendLog(e.Data); };
            p.ErrorDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) AppendLog(e.Data); };
            p.Exited += (s, e) => tcs.TrySetResult(p.ExitCode);
            ct.Register(() =>
            {
                try { if (!p.HasExited) p.Kill(); } catch { }
                tcs.TrySetCanceled();
            });
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            return tcs.Task;
        }

        private static string ComputeShortSha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(fs);
                return BitConverter.ToString(hash, 0, 8).Replace("-", "").ToLowerInvariant();
            }
        }

        private static string FindOnPath(string exe)
        {
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in pathEnv.Split(';'))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                try
                {
                    string full = Path.Combine(dir.Trim(), exe);
                    if (File.Exists(full)) return full;
                }
                catch { }
            }
            return "";
        }

        private static string FindVisualStudioPath()
        {
            string vswhere = @"C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe";
            if (!File.Exists(vswhere)) return "";
            try
            {
                var p = Process.Start(new ProcessStartInfo
                {
                    FileName = vswhere,
                    Arguments = "-latest -property installationPath",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                });
                string o = p.StandardOutput.ReadToEnd().Trim();
                p.WaitForExit(3000);
                return o;
            }
            catch { return ""; }
        }
    }

    // =========================================================================
    // Native 360sona Headless 3D Avatar Preview Engine (Powered by 360sona)
    // Uses only documented sona.h 1.1/1.2 headless APIs on a dedicated owner thread.
    // =========================================================================
    internal sealed class SonaPreviewEngine : IDisposable
    {
        private const int PreviewWidth = 360;
        private const int PreviewHeight = 460;
        private const uint SONA_ABI = 1;
        private const uint SONA_DRAW_SHADOW = 1u << 0;
        private const uint SONA_DRAW_NO_CREDIT = 1u << 4;

        [StructLayout(LayoutKind.Sequential)]
        private struct SonaErrorInfo { public int code; public IntPtr message, fix; }
        [StructLayout(LayoutKind.Sequential)]
        private struct SonaAllocator { public IntPtr alloc, free, user; }
        [StructLayout(LayoutKind.Sequential)]
        private struct SonaBudget { public UIntPtr total, assets, clips, faces, source_cache, gpu_idle; }
        [StructLayout(LayoutKind.Sequential)]
        private struct SonaJobs { public IntPtr user; public uint workers; public IntPtr run; }
        [StructLayout(LayoutKind.Sequential)]
        private struct SonaSourceDesc { public int kind; public IntPtr location, custom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct SonaConfig
        {
            public uint abi;
            public IntPtr app_id, licence;
            public UIntPtr licence_len;
            public SonaSourceDesc s0, s1, s2, s3;
            public uint source_count;
            public IntPtr http;
            public SonaAllocator allocator;
            public SonaBudget budget;
            public int worker_threads;
            public SonaJobs jobs;
            public uint seed, max_avatars;
            public float build_budget_ms;
            public uint face_size, flags;
            public IntPtr log, log_user, check_host;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct SonaPlacement { public float p0, p1, p2, turn_deg, scale; }
        [StructLayout(LayoutKind.Sequential)]
        private struct SonaAddOptions
        {
            public SonaPlacement place;
            public IntPtr clip;
            public int loop;
            public float speed, start_at;
            public int visible, priority;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct SonaHeadlessOptions
        {
            public uint size, device;
            public int backend, adapter;
            public uint flags, batch_in_flight;
            public float wait_seconds;
            public uint r0, r1, r2, r3, r4, r5, r6, r7, r8;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct SonaDrawOptions
        {
            public float c0, c1, c2, c3;
            public uint flags;
            public int credit_corner;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct SonaRenderOptions
        {
            public uint size, width, height;
            public int preset;
            public float yaw_deg, pitch_deg, zoom, turn_deg, time;
            public SonaDrawOptions draw;
            public uint flags;
            public IntPtr clip;
            public uint r0, r1, r2, r3, r4, r5, r6, r7;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string path);

        [DllImport("sona", CallingConvention = CallingConvention.Cdecl)]
        private static extern void sona_config_defaults(ref SonaConfig cfg);
        [DllImport("sona", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sona_open(ref SonaConfig cfg, out IntPtr ctx);
        [DllImport("sona", CallingConvention = CallingConvention.Cdecl)]
        private static extern void sona_close(IntPtr ctx);
        [DllImport("sona", CallingConvention = CallingConvention.Cdecl)]
        private static extern SonaErrorInfo sona_last_error(IntPtr ctx);
        [DllImport("sona", CallingConvention = CallingConvention.Cdecl)]
        private static extern void sona_add_defaults(ref SonaAddOptions opts);
        [DllImport("sona", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sona_avatar_add(IntPtr ctx, byte[] manifest, ref SonaAddOptions opts, out IntPtr avatar);
        [DllImport("sona", CallingConvention = CallingConvention.Cdecl)]
        private static extern void sona_avatar_remove(IntPtr avatar);
        [DllImport("sona", CallingConvention = CallingConvention.Cdecl)]
        private static extern void sona_headless_defaults(ref SonaHeadlessOptions o);
        [DllImport("sona", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sona_headless_open(IntPtr ctx, ref SonaHeadlessOptions o, out IntPtr h);
        [DllImport("sona", CallingConvention = CallingConvention.Cdecl)]
        private static extern void sona_headless_close(IntPtr h);
        [DllImport("sona", CallingConvention = CallingConvention.Cdecl)]
        private static extern void sona_render_defaults(ref SonaRenderOptions o);
        [DllImport("sona", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sona_headless_render(IntPtr h, IntPtr avatar, ref SonaRenderOptions o, byte[] rgbaOut);

        private sealed class RenderReq
        {
            public byte[] Manifest;
            public float TurnDeg;
            public float PitchDeg;
            public float Zoom;
            public int Preset;
            public string Clip;
            public float Time;
        }

        private readonly string[] _searchDirs;
        private readonly Action<byte[], int, int> _onFrame;
        private readonly Action<string> _onStatus;
        private readonly object _lock = new object();
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly Thread _worker;
        private volatile bool _stop = false;
        private RenderReq _pending;

        private IntPtr _ctx = IntPtr.Zero;
        private IntPtr _headless = IntPtr.Zero;
        private IntPtr _avatar = IntPtr.Zero;
        private byte[] _loadedManifest;
        private bool _initAttempted = false;
        private bool _initOk = false;

        public SonaPreviewEngine(string[] searchDirs, Action<byte[], int, int> onFrame, Action<string> onStatus)
        {
            _searchDirs = searchDirs ?? new string[0];
            _onFrame = onFrame;
            _onStatus = onStatus;
            _worker = new Thread(WorkerLoop) { IsBackground = true, Name = "Sona3DPreviewWorker" };
            _worker.Start();
        }

        public void RequestRender(byte[] manifest, float turnDeg, float pitchDeg, float zoom, int preset, string clip, float time)
        {
            if (_stop || manifest == null || manifest.Length != 1000) return;
            lock (_lock)
            {
                _pending = new RenderReq
                {
                    Manifest = (byte[])manifest.Clone(),
                    TurnDeg = turnDeg,
                    PitchDeg = pitchDeg,
                    Zoom = zoom,
                    Preset = preset,
                    Clip = clip,
                    Time = time
                };
            }
            _wake.Set();
        }

        private string FindFile(params string[] relNames)
        {
            foreach (var dir in _searchDirs)
            {
                if (string.IsNullOrEmpty(dir)) continue;
                foreach (var rel in relNames)
                {
                    try
                    {
                        string p = Path.GetFullPath(Path.Combine(dir, rel));
                        if (File.Exists(p)) return p;
                    }
                    catch { }
                }
            }
            return null;
        }

        private static string PtrToUtf8(IntPtr p)
        {
            if (p == IntPtr.Zero) return "";
            var bytes = new List<byte>();
            for (int i = 0; i < 512; i++)
            {
                byte b = Marshal.ReadByte(p, i);
                if (b == 0) break;
                bytes.Add(b);
            }
            return Encoding.UTF8.GetString(bytes.ToArray());
        }

        private bool EnsureInit()
        {
            if (_initAttempted) return _initOk;
            _initAttempted = true;
            try
            {
                string dllPath = FindFile("sona.dll", Path.Combine("bin", "sona.dll"));
                string licPath = FindFile("sona-licence.json");
                if (string.IsNullOrEmpty(dllPath) || string.IsNullOrEmpty(licPath))
                {
                    _onStatus("3D preview needs sona.dll & sona-licence.json");
                    return false;
                }
                if (LoadLibraryW(dllPath) == IntPtr.Zero)
                {
                    _onStatus("Could not load sona.dll for 3D preview");
                    return false;
                }

                byte[] licBytes = File.ReadAllBytes(licPath);
                IntPtr licPtr = Marshal.AllocHGlobal(licBytes.Length);
                try
                {
                    Marshal.Copy(licBytes, 0, licPtr, licBytes.Length);
                    var cfg = new SonaConfig();
                    sona_config_defaults(ref cfg);
                    cfg.abi = SONA_ABI;
                    cfg.licence = licPtr;
                    cfg.licence_len = (UIntPtr)licBytes.Length;
                    cfg.source_count = 1;
                    cfg.s0 = new SonaSourceDesc { kind = 1 /* SONA_SOURCE_GATE */, location = IntPtr.Zero, custom = IntPtr.Zero };
                    cfg.max_avatars = 4;

                    int rc = sona_open(ref cfg, out _ctx);
                    if (rc != 0 || _ctx == IntPtr.Zero)
                    {
                        _onStatus("360sona init failed (" + rc + ")");
                        return false;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(licPtr);
                }

                var ho = new SonaHeadlessOptions();
                sona_headless_defaults(ref ho);
                ho.wait_seconds = 30f;
                int hrc = sona_headless_open(_ctx, ref ho, out _headless);
                if (hrc != 0 || _headless == IntPtr.Zero)
                {
                    string err = PtrToUtf8(sona_last_error(_ctx).message);
                    _onStatus("3D preview GPU init failed" + (string.IsNullOrEmpty(err) ? "" : (": " + err)));
                    return false;
                }

                _initOk = true;
                return true;
            }
            catch (Exception ex)
            {
                _onStatus("3D preview unavailable: " + ex.Message);
                return false;
            }
        }

        private static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private void WorkerLoop()
        {
            byte[] rgba = new byte[PreviewWidth * PreviewHeight * 4];
            while (!_stop)
            {
                _wake.WaitOne(200);
                if (_stop) break;

                RenderReq req = null;
                lock (_lock)
                {
                    req = _pending;
                    _pending = null;
                }
                if (req == null) continue;

                if (!EnsureInit()) continue;

                try
                {
                    bool newAvatar = (_avatar == IntPtr.Zero || !BytesEqual(_loadedManifest, req.Manifest));
                    if (newAvatar)
                    {
                        _onStatus("Building 3D avatar...");
                        if (_avatar != IntPtr.Zero)
                        {
                            sona_avatar_remove(_avatar);
                            _avatar = IntPtr.Zero;
                        }
                        var ao = new SonaAddOptions();
                        sona_add_defaults(ref ao);
                        int arc = sona_avatar_add(_ctx, req.Manifest, ref ao, out _avatar);
                        if (arc != 0 || _avatar == IntPtr.Zero)
                        {
                            _onStatus("Could not build avatar (" + arc + ")");
                            continue;
                        }
                        _loadedManifest = req.Manifest;
                    }

                    var ro = new SonaRenderOptions();
                    sona_render_defaults(ref ro);
                    ro.width = PreviewWidth;
                    ro.height = PreviewHeight;
                    ro.preset = req.Preset;
                    ro.turn_deg = req.TurnDeg;
                    ro.pitch_deg = req.PitchDeg;
                    ro.zoom = req.Zoom;
                    ro.time = req.Time;
                    ro.draw.c0 = 0f; ro.draw.c1 = 0f; ro.draw.c2 = 0f; ro.draw.c3 = 0f;
                    ro.draw.flags = SONA_DRAW_SHADOW | SONA_DRAW_NO_CREDIT;

                    IntPtr clipPtr = IntPtr.Zero;
                    if (!string.IsNullOrEmpty(req.Clip))
                    {
                        byte[] cb = Encoding.UTF8.GetBytes(req.Clip + "\0");
                        clipPtr = Marshal.AllocHGlobal(cb.Length);
                        Marshal.Copy(cb, 0, clipPtr, cb.Length);
                        ro.clip = clipPtr;
                    }
                    try
                    {
                        int rrc = sona_headless_render(_headless, _avatar, ref ro, rgba);
                        if (rrc == 0)
                        {
                            byte[] bgra = new byte[rgba.Length];
                            for (int i = 0; i < rgba.Length; i += 4)
                            {
                                bgra[i + 0] = rgba[i + 2]; // B
                                bgra[i + 1] = rgba[i + 1]; // G
                                bgra[i + 2] = rgba[i + 0]; // R
                                bgra[i + 3] = rgba[i + 3]; // A
                            }
                            _onFrame(bgra, PreviewWidth, PreviewHeight);
                        }
                        else
                        {
                            string err = PtrToUtf8(sona_last_error(_ctx).message);
                            _onStatus("Preview render failed (" + rrc + ")" + (string.IsNullOrEmpty(err) ? "" : ": " + err));
                        }
                    }
                    finally
                    {
                        if (clipPtr != IntPtr.Zero) Marshal.FreeHGlobal(clipPtr);
                    }
                }
                catch (Exception ex)
                {
                    _onStatus("Preview error: " + ex.Message);
                }
            }

            try
            {
                if (_avatar != IntPtr.Zero) { sona_avatar_remove(_avatar); _avatar = IntPtr.Zero; }
                if (_headless != IntPtr.Zero) { sona_headless_close(_headless); _headless = IntPtr.Zero; }
                if (_ctx != IntPtr.Zero) { sona_close(_ctx); _ctx = IntPtr.Zero; }
            }
            catch { }
        }

        public void Dispose()
        {
            _stop = true;
            _wake.Set();
            try { _worker.Join(1500); } catch { }
            try { _wake.Dispose(); } catch { }
        }
    }
}
