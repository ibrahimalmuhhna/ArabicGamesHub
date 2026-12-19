using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace ArabicGamesHub
{
    public class GameFileEntry
    {
        public string RelPath { get; set; }
        public long Size { get; set; }
        public string Sha256 { get; set; }
    }

    public enum InstallState
    {
        MissingGameDir,
        AvailableOnline,
        NotInstalled,
        UpdateAvailable,
        PartialOrOutdated,
        Installed
    }

    public class GamePack
    {
        public string Id { get; set; }
        public string NameAr { get; set; }
        public string NameEn { get; set; }
        public string Version { get; set; }
        public string Engine { get; set; }
        public string SteamAppId { get; set; }
        public string DefaultPath { get; set; }
        public string LaunchExe { get; set; }
        public bool SteamDirect { get; set; }
        public string SteamLaunchHint { get; set; }
        public string SummaryAr { get; set; }
        public string PayloadZip { get; set; }
        public long PayloadZipBytes { get; set; }
        public string PayloadZipSha256 { get; set; }
        public string PayloadUrl { get; set; }
        public string CoverUrl { get; set; }
        public string PackUrl { get; set; }
        public bool HasLocalPayload { get; set; }
        public bool HasRemoteUpdate { get; set; }
        public string CoverFile { get; set; }
        public string PackFolder { get; set; }
        public long TotalBytes { get; set; }
        public List<GameFileEntry> Files { get; set; }

        public string ResolvedGameDir { get; set; }
        public InstallState State { get; set; }
        public string StateLabel { get; set; }

        public GamePack()
        {
            Files = new List<GameFileEntry>();
        }
    }

    public class AppState
    {
        public Dictionary<string, string> CustomPaths { get; set; }
        public AppState() { CustomPaths = new Dictionary<string, string>(); }
    }

    public class InstallReceipt
    {
        public string PackId { get; set; }
        public string GameDir { get; set; }
        public string InstalledAt { get; set; }
        public string Version { get; set; }
        public List<string> DeployedFiles { get; set; }
        public List<string> BackedUpFiles { get; set; }
        public InstallReceipt()
        {
            DeployedFiles = new List<string>();
            BackedUpFiles = new List<string>();
        }
    }

    public static class Theme
    {
        public static SolidColorBrush BgMain = BrushHex("#0D1117");
        public static SolidColorBrush BgPanel = BrushHex("#161B22");
        public static SolidColorBrush BgCard = BrushHex("#1C222B");
        public static SolidColorBrush BgInput = BrushHex("#0B0E14");
        public static SolidColorBrush BorderSubtle = BrushHex("#30363D");
        public static SolidColorBrush TextPrimary = BrushHex("#F0F6FC");
        public static SolidColorBrush TextMuted = BrushHex("#8B949E");
        public static SolidColorBrush AccentGold = BrushHex("#E3B341");
        public static SolidColorBrush AccentGoldDark = BrushHex("#9E6A03");
        public static SolidColorBrush AccentGreen = BrushHex("#238636");
        public static SolidColorBrush AccentGreenBright = BrushHex("#3FB950");
        public static SolidColorBrush AccentRed = BrushHex("#B62324");
        public static SolidColorBrush AccentBlue = BrushHex("#1F6FEB");

        public static SolidColorBrush BrushHex(string hex)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }
    }

    public class MainWindow : Window
    {
        private readonly string _hubRoot;
        private readonly string _packsDir;
        private readonly string _backupsDir;
        private readonly string _statePath;
        private readonly string _configPath;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 };

        // Replaced automatically by tools/publish_github.py once GitHub repository is published
        private const string EmbeddedCatalogUrl = "https://raw.githubusercontent.com/ibrahimalmuhhna/ArabicGamesHub/main/catalog.json";
        private string _catalogUrl = "";
        private bool _autoSyncOnStartup = true;
        private volatile bool _suppressWatcher;

        private AppState _appState = new AppState();
        private readonly List<GamePack> _allPacks = new List<GamePack>();
        private GamePack _selectedPack;
        private bool _isBusy;

        private FileSystemWatcher _watcher;
        private DispatcherTimer _debounceTimer;

        // UI controls
        private TextBox _searchBox;
        private ListBox _gamesList;
        private Grid _detailHost;
        private TextBlock _emptyHint;

        private Image _heroCover;
        private TextBlock _lblTitleAr;
        private TextBlock _lblTitleEn;
        private TextBlock _lblMeta;
        private Border _badgeStatus;
        private TextBlock _lblStatusText;
        private TextBox _txtGameDir;
        private TextBlock _txtSummary;
        private Border _steamHintBox;
        private TextBlock _lblSteamHint;
        private Button _btnCopySteamArgs;

        private Button _btnInstall;
        private Button _btnUninstall;
        private Button _btnVerify;
        private Button _btnLaunchSteam;
        private Button _btnLaunchExe;
        private Button _btnOpenDir;
        private Button _btnBrowseDir;
        private Button _btnAutoDetect;
        private Button _btnRefresh;
        private Button _btnAddCustom;

        private ProgressBar _progressBar;
        private TextBlock _lblProgress;
        private TextBox _logBox;

        public MainWindow()
        {
            _hubRoot = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
            _packsDir = Path.Combine(_hubRoot, "packs");
            _backupsDir = Path.Combine(_hubRoot, "backups");
            _statePath = Path.Combine(_hubRoot, "state.json");
            _configPath = Path.Combine(_hubRoot, "hub_config.json");

            Directory.CreateDirectory(_packsDir);
            Directory.CreateDirectory(_backupsDir);

            LoadHubConfig();
            LoadAppState();
            InitWindowChrome();
            BuildUi();
            SetupWatcher();
            ReloadAllPacks(null);
            if (_autoSyncOnStartup && !string.IsNullOrEmpty(_catalogUrl))
            {
                SyncRemoteCatalogAsync(false);
            }
        }

        private void LoadHubConfig()
        {
            _catalogUrl = EmbeddedCatalogUrl;
            _autoSyncOnStartup = true;
            try
            {
                if (File.Exists(_configPath))
                {
                    var cfg = _json.Deserialize<Dictionary<string, object>>(File.ReadAllText(_configPath, Encoding.UTF8));
                    if (cfg != null)
                    {
                        string cu = GetStr(cfg, "catalog_url", "");
                        if (string.IsNullOrEmpty(cu))
                        {
                            string repo = GetStr(cfg, "github_repo", "").Trim().Trim('/');
                            string br = GetStr(cfg, "branch", "main").Trim();
                            if (string.IsNullOrEmpty(br)) br = "main";
                            if (!string.IsNullOrEmpty(repo))
                            {
                                cu = string.Format("https://raw.githubusercontent.com/{0}/{1}/catalog.json", repo, br);
                            }
                        }
                        if (!string.IsNullOrEmpty(cu)) _catalogUrl = cu;
                        _autoSyncOnStartup = GetBool(cfg, "auto_sync_on_startup", true);
                    }
                }
            }
            catch { }
        }

        private void InitWindowChrome()
        {
            Title = "مُثبّت التعريبات العربية — Arabic Games Hub";
            Width = 1160;
            Height = 780;
            MinWidth = 960;
            MinHeight = 660;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FlowDirection = FlowDirection.LeftToRight;
            Background = Theme.BgMain;
            Foreground = Theme.TextPrimary;
            FontFamily = new FontFamily("Segoe UI, Tahoma");
            try
            {
                string ico = Path.Combine(_hubRoot, "src", "app.ico");
                if (File.Exists(ico)) Icon = BitmapFrame.Create(new Uri(ico, UriKind.Absolute));
            }
            catch { }
        }

        private void BuildUi()
        {
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(72) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(110) });

            // 1. Header Bar
            var header = new Border
            {
                Background = Theme.BgPanel,
                BorderBrush = Theme.BorderSubtle,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(20, 10, 20, 10)
            };
            var hGrid = new Grid();
            hGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var rightControls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _btnRefresh = MakeButton("تحديث ومزامنة", Theme.AccentBlue, Theme.TextPrimary, 126, 34);
            _btnRefresh.Margin = new Thickness(0, 0, 8, 0);
            _btnRefresh.Click += delegate
            {
                LoadHubConfig();
                ReloadAllPacks(_selectedPack != null ? _selectedPack.Id : null);
                if (!string.IsNullOrEmpty(_catalogUrl)) SyncRemoteCatalogAsync(true);
                else AppendLog("تم تحديث القائمة المحلية (لم يُربط مستودع GitHub بعد في hub_config.json).");
            };

            _btnAddCustom = MakeButton("+ إضافة تعريب يدوياً", Theme.BgCard, Theme.TextPrimary, 148, 34);
            _btnAddCustom.Margin = new Thickness(0, 0, 10, 0);
            _btnAddCustom.Click += delegate { OpenManualAddDialog(); };

            _searchBox = new TextBox
            {
                Width = 220,
                Height = 34,
                Background = Theme.BgInput,
                Foreground = Theme.TextPrimary,
                BorderBrush = Theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 6, 10, 6),
                FontSize = 13,
                FlowDirection = FlowDirection.RightToLeft,
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = "ابحث باسم اللعبة بالعربي أو الإنجليزي"
            };
            _searchBox.TextChanged += delegate { RefreshFilteredList(); };

            rightControls.Children.Add(_btnRefresh);
            rightControls.Children.Add(_btnAddCustom);
            rightControls.Children.Add(_searchBox);
            rightControls.Children.Add(new TextBlock { Text = "بحث:", FlowDirection = FlowDirection.RightToLeft, VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.TextMuted, Margin = new Thickness(8, 0, 0, 0) });
            Grid.SetColumn(rightControls, 0);
            hGrid.Children.Add(rightControls);

            var brandStack = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.RightToLeft, Margin = new Thickness(0, 0, 12, 0) };
            titleStack.Children.Add(new TextBlock
            {
                Text = "مدير ومُثبّت تعريب الألعاب",
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Foreground = Theme.TextPrimary
            });
            titleStack.Children.Add(new TextBlock
            {
                Text = "تثبيت بنقرة واحدة • نسخ احتياطي واستعادة • تسجيل تلقائي للألعاب الجديدة",
                FontSize = 12,
                Foreground = Theme.TextMuted
            });
            var iconBadge = new Border
            {
                Width = 42,
                Height = 42,
                CornerRadius = new CornerRadius(10),
                Background = Theme.AccentGold,
                Child = new TextBlock
                {
                    Text = "ع",
                    FontSize = 22,
                    FontWeight = FontWeights.Bold,
                    Foreground = Theme.BgMain,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            brandStack.Children.Add(titleStack);
            brandStack.Children.Add(iconBadge);
            Grid.SetColumn(brandStack, 1);
            hGrid.Children.Add(brandStack);

            header.Child = hGrid;
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            // 2. Main Split Body (Detail on Left Col 0, Sidebar on Right Col 2)
            var body = new Grid { Margin = new Thickness(14) };
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(330) });

            // Sidebar Container (Right side)
            var leftCard = new Border
            {
                Background = Theme.BgPanel,
                BorderBrush = Theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10)
            };
            var leftGrid = new Grid();
            leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            leftGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var listHdr = new TextBlock
            {
                Text = "الألعاب المسجّلة",
                FlowDirection = FlowDirection.RightToLeft,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.TextMuted,
                Margin = new Thickness(6, 2, 6, 10)
            };
            Grid.SetRow(listHdr, 0);
            leftGrid.Children.Add(listHdr);

            _gamesList = new ListBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                SelectionMode = SelectionMode.Single
            };
            var lbiStyle = new Style(typeof(ListBoxItem));
            var lbiTpl = new ControlTemplate(typeof(ListBoxItem));
            var lbiCp = new FrameworkElementFactory(typeof(ContentPresenter));
            lbiTpl.VisualTree = lbiCp;
            lbiStyle.Setters.Add(new Setter(Control.TemplateProperty, lbiTpl));
            lbiStyle.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 0, 0, 6)));
            _gamesList.ItemContainerStyle = lbiStyle;
            ScrollViewer.SetHorizontalScrollBarVisibility(_gamesList, ScrollBarVisibility.Disabled);
            _gamesList.SelectionChanged += delegate
            {
                var item = _gamesList.SelectedItem as ListBoxItem;
                if (item != null && item.Tag is GamePack)
                {
                    SelectPack((GamePack)item.Tag);
                }
            };
            Grid.SetRow(_gamesList, 1);
            leftGrid.Children.Add(_gamesList);
            leftCard.Child = leftGrid;
            Grid.SetColumn(leftCard, 2);
            body.Children.Add(leftCard);

            // Detail Container (Left main area)
            var rightCard = new Border
            {
                Background = Theme.BgPanel,
                BorderBrush = Theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                ClipToBounds = true
            };
            var rightWrapper = new Grid();
            _emptyHint = new TextBlock
            {
                Text = "اختر لعبة من القائمة لعرض تفاصيل التعريب وتثبيته.",
                FlowDirection = FlowDirection.RightToLeft,
                FontSize = 16,
                Foreground = Theme.TextMuted,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _detailHost = BuildDetailPanel();
            _detailHost.Visibility = Visibility.Collapsed;
            rightWrapper.Children.Add(_emptyHint);
            rightWrapper.Children.Add(_detailHost);
            rightCard.Child = rightWrapper;
            Grid.SetColumn(rightCard, 0);
            body.Children.Add(rightCard);

            Grid.SetRow(body, 1);
            root.Children.Add(body);

            // 3. Footer Progress & Log
            var footer = new Border
            {
                Background = Theme.BgPanel,
                BorderBrush = Theme.BorderSubtle,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(20, 8, 20, 10)
            };
            var fGrid = new Grid();
            fGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
            fGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var progGrid = new Grid();
            progGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
            progGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _progressBar = new ProgressBar
            {
                Height = 14,
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                Background = Theme.BgInput,
                Foreground = Theme.AccentGold,
                BorderBrush = Theme.BorderSubtle,
                VerticalAlignment = VerticalAlignment.Center
            };
            _lblProgress = new TextBlock
            {
                Text = "جاهز.",
                FlowDirection = FlowDirection.RightToLeft,
                FontSize = 12,
                Foreground = Theme.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(14, 0, 0, 0)
            };
            Grid.SetColumn(_progressBar, 0);
            Grid.SetColumn(_lblProgress, 1);
            progGrid.Children.Add(_progressBar);
            progGrid.Children.Add(_lblProgress);
            Grid.SetRow(progGrid, 0);
            fGrid.Children.Add(progGrid);

            _logBox = new TextBox
            {
                IsReadOnly = true,
                Background = Theme.BgInput,
                Foreground = Theme.TextMuted,
                BorderBrush = Theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                FontSize = 11.5,
                FlowDirection = FlowDirection.RightToLeft,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0),
                Padding = new Thickness(8, 4, 8, 4)
            };
            Grid.SetRow(_logBox, 1);
            fGrid.Children.Add(_logBox);

            footer.Child = fGrid;
            Grid.SetRow(footer, 2);
            root.Children.Add(footer);

            Content = root;
        }

        private Grid BuildDetailPanel()
        {
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var g = new Grid();
            var stack = new StackPanel();

            // Hero Banner (compact height so all 5 action buttons stay visible on one row)
            var hero = new Grid { Height = 165, Background = Theme.BgCard, ClipToBounds = true };
            _heroCover = new Image
            {
                Stretch = Stretch.UniformToFill,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Opacity = 0.85
            };
            var vignette = new Border
            {
                Background = new LinearGradientBrush(
                    Color.FromArgb(40, 13, 17, 23),
                    Color.FromArgb(245, 22, 27, 34),
                    new Point(0, 0),
                    new Point(0, 1))
            };
            var heroInfo = new Grid { Margin = new Thickness(20, 12, 20, 14), VerticalAlignment = VerticalAlignment.Bottom };
            heroInfo.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            heroInfo.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _badgeStatus = new Border
            {
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(14, 6, 14, 6),
                VerticalAlignment = VerticalAlignment.Bottom
            };
            _lblStatusText = new TextBlock { FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Brushes.White };
            _badgeStatus.Child = _lblStatusText;
            Grid.SetColumn(_badgeStatus, 0);
            heroInfo.Children.Add(_badgeStatus);

            var titles = new StackPanel { FlowDirection = FlowDirection.RightToLeft };
            _lblTitleAr = new TextBlock { FontSize = 23, FontWeight = FontWeights.Bold, Foreground = Theme.TextPrimary };
            _lblTitleEn = new TextBlock { FontSize = 12.5, Foreground = Theme.TextMuted, Margin = new Thickness(0, 1, 0, 4), FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left };
            _lblMeta = new TextBlock { FontSize = 12, Foreground = Theme.AccentGold };
            titles.Children.Add(_lblTitleAr);
            titles.Children.Add(_lblTitleEn);
            titles.Children.Add(_lblMeta);
            Grid.SetColumn(titles, 1);
            heroInfo.Children.Add(titles);

            hero.Children.Add(_heroCover);
            hero.Children.Add(vignette);
            hero.Children.Add(heroInfo);
            stack.Children.Add(hero);

            // Content body
            var body = new StackPanel { Margin = new Thickness(20, 14, 20, 16) };

            // Path Box
            body.Children.Add(new TextBlock { Text = "مسار مجلد اللعبة:", FlowDirection = FlowDirection.RightToLeft, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Theme.TextPrimary, Margin = new Thickness(0, 0, 0, 5) });
            var pathRow = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var pathBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 0) };
            _btnOpenDir = MakeButton("فتح المجلد", Theme.BgCard, Theme.TextPrimary, 88, 34);
            _btnOpenDir.Margin = new Thickness(0, 0, 6, 0);
            _btnOpenDir.Click += delegate { OpenSelectedGameDir(); };

            _btnAutoDetect = MakeButton("كشف Steam", Theme.BgCard, Theme.AccentGold, 92, 34);
            _btnAutoDetect.Margin = new Thickness(0, 0, 6, 0);
            _btnAutoDetect.Click += delegate { AutoDetectSelectedPath(); };

            _btnBrowseDir = MakeButton("تغيير المسار...", Theme.BgCard, Theme.TextPrimary, 102, 34);
            _btnBrowseDir.Click += delegate { BrowseGameDir(); };

            pathBtns.Children.Add(_btnOpenDir);
            pathBtns.Children.Add(_btnAutoDetect);
            pathBtns.Children.Add(_btnBrowseDir);
            Grid.SetColumn(pathBtns, 0);
            pathRow.Children.Add(pathBtns);

            _txtGameDir = new TextBox
            {
                Height = 34,
                Background = Theme.BgInput,
                Foreground = Theme.TextPrimary,
                BorderBrush = Theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 5, 10, 5),
                FontSize = 12.5,
                FlowDirection = FlowDirection.LeftToRight,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _txtGameDir.LostFocus += delegate { SaveCustomPathFromBox(); };
            Grid.SetColumn(_txtGameDir, 1);
            pathRow.Children.Add(_txtGameDir);
            body.Children.Add(pathRow);

            // Summary card
            var sumCard = new Border
            {
                Background = Theme.BgCard,
                BorderBrush = Theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12),
                Margin = new Thickness(0, 0, 0, 12)
            };
            var sumStack = new StackPanel { FlowDirection = FlowDirection.RightToLeft };
            sumStack.Children.Add(new TextBlock { Text = "تفاصيل التعريب والمحتوى", FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Theme.AccentGold, Margin = new Thickness(0, 0, 0, 4) });
            _txtSummary = new TextBlock { FontSize = 12.5, Foreground = Theme.TextPrimary, TextWrapping = TextWrapping.Wrap, LineHeight = 19 };
            sumStack.Children.Add(_txtSummary);
            sumCard.Child = sumStack;
            body.Children.Add(sumCard);

            // Steam Launch Notice Box
            _steamHintBox = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12),
                Margin = new Thickness(0, 0, 0, 14)
            };
            var hintGrid = new Grid();
            hintGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hintGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _btnCopySteamArgs = MakeButton("نسخ أمر Steam", Theme.AccentGoldDark, Theme.TextPrimary, 124, 32);
            _btnCopySteamArgs.Margin = new Thickness(0, 0, 10, 0);
            _btnCopySteamArgs.Click += delegate { CopySteamLaunchHint(); };
            Grid.SetColumn(_btnCopySteamArgs, 0);
            hintGrid.Children.Add(_btnCopySteamArgs);

            _lblSteamHint = new TextBlock { FontSize = 12.5, Foreground = Theme.TextPrimary, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.RightToLeft };
            Grid.SetColumn(_lblSteamHint, 1);
            hintGrid.Children.Add(_lblSteamHint);
            _steamHintBox.Child = hintGrid;
            body.Children.Add(_steamHintBox);

            // Action Buttons (Right-aligned single crisp row)
            var actions = new WrapPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.RightToLeft };
            _btnInstall = MakeButton("تثبيت / تحديث التعريب", Theme.AccentGreen, Brushes.White, 162, 40);
            _btnInstall.FontWeight = FontWeights.Bold;
            _btnInstall.Margin = new Thickness(0, 0, 8, 6);
            _btnInstall.Click += delegate { RunInstallSelected(); };

            _btnUninstall = MakeButton("إزالة التعريب واستعادة الأصل", Theme.AccentRed, Brushes.White, 178, 40);
            _btnUninstall.Margin = new Thickness(0, 0, 8, 6);
            _btnUninstall.Click += delegate { RunUninstallSelected(); };

            _btnVerify = MakeButton("تحقق من السلامة", Theme.BgCard, Theme.TextPrimary, 114, 40);
            _btnVerify.Margin = new Thickness(0, 0, 8, 6);
            _btnVerify.Click += delegate { RunVerifySelected(); };

            _btnLaunchSteam = MakeButton("تشغيل من Steam", Theme.AccentBlue, Brushes.White, 126, 40);
            _btnLaunchSteam.Margin = new Thickness(0, 0, 8, 6);
            _btnLaunchSteam.Click += delegate { LaunchSteamGame(); };

            _btnLaunchExe = MakeButton("تشغيل مباشر", Theme.AccentGold, Theme.BgMain, 112, 40);
            _btnLaunchExe.FontWeight = FontWeights.Bold;
            _btnLaunchExe.Margin = new Thickness(0, 0, 0, 6);
            _btnLaunchExe.Click += delegate { LaunchDirectExe(); };

            actions.Children.Add(_btnInstall);
            actions.Children.Add(_btnUninstall);
            actions.Children.Add(_btnVerify);
            actions.Children.Add(_btnLaunchSteam);
            actions.Children.Add(_btnLaunchExe);
            body.Children.Add(actions);

            stack.Children.Add(body);
            scroll.Content = stack;
            g.Children.Add(scroll);
            return g;
        }

        private Button MakeButton(string text, Brush bg, Brush fg, double w, double h)
        {
            var b = new Button
            {
                Content = text,
                Width = w,
                Height = h,
                Background = bg,
                Foreground = fg,
                BorderBrush = Theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                FontSize = 13,
                Cursor = Cursors.Hand
            };
            var tpl = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            tpl.VisualTree = border;
            b.Template = tpl;
            return b;
        }

        private void SetupWatcher()
        {
            _debounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            _debounceTimer.Tick += delegate
            {
                _debounceTimer.Stop();
                if (!_isBusy)
                {
                    string keepId = _selectedPack != null ? _selectedPack.Id : null;
                    ReloadAllPacks(keepId);
                    AppendLog("تم رصد حزمة تعريب جديدة أو محدثة تلقائياً في المجلد.");
                }
            };

            _watcher = new FileSystemWatcher(_packsDir)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite
            };
            FileSystemEventHandler onFs = delegate
            {
                if (_suppressWatcher) return;
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    _debounceTimer.Stop();
                    _debounceTimer.Start();
                }));
            };
            RenamedEventHandler onRen = delegate
            {
                if (_suppressWatcher) return;
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    _debounceTimer.Stop();
                    _debounceTimer.Start();
                }));
            };
            _watcher.Created += onFs;
            _watcher.Changed += onFs;
            _watcher.Deleted += onFs;
            _watcher.Renamed += onRen;
            _watcher.EnableRaisingEvents = true;
        }

        private void LoadAppState()
        {
            try
            {
                if (File.Exists(_statePath))
                {
                    var loaded = _json.Deserialize<AppState>(File.ReadAllText(_statePath, Encoding.UTF8));
                    if (loaded != null && loaded.CustomPaths != null)
                    {
                        _appState = loaded;
                    }
                }
            }
            catch
            {
                _appState = new AppState();
            }
        }

        private void SaveAppState()
        {
            try
            {
                File.WriteAllText(_statePath, _json.Serialize(_appState), new UTF8Encoding(false));
            }
            catch { }
        }

        private static string GetStr(Dictionary<string, object> d, string k, string def = "")
        {
            object v;
            if (d != null && d.TryGetValue(k, out v) && v != null) return v.ToString();
            return def;
        }

        private static long GetLong(Dictionary<string, object> d, string k, long def = 0)
        {
            object v;
            if (d != null && d.TryGetValue(k, out v) && v != null)
            {
                long r;
                if (long.TryParse(v.ToString(), out r)) return r;
            }
            return def;
        }

        private static bool GetBool(Dictionary<string, object> d, string k, bool def = false)
        {
            object v;
            if (d != null && d.TryGetValue(k, out v) && v != null)
            {
                bool b;
                if (bool.TryParse(v.ToString(), out b)) return b;
            }
            return def;
        }

        private void ReloadAllPacks(string selectId)
        {
            _allPacks.Clear();
            if (!Directory.Exists(_packsDir)) Directory.CreateDirectory(_packsDir);

            foreach (string dir in Directory.GetDirectories(_packsDir).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                string pj = Path.Combine(dir, "pack.json");
                if (!File.Exists(pj)) continue;
                try
                {
                    var raw = _json.Deserialize<Dictionary<string, object>>(File.ReadAllText(pj, Encoding.UTF8));
                    if (raw == null) continue;
                    var pack = new GamePack
                    {
                        Id = GetStr(raw, "id", Path.GetFileName(dir)),
                        NameAr = GetStr(raw, "name_ar", Path.GetFileName(dir)),
                        NameEn = GetStr(raw, "name_en", Path.GetFileName(dir)),
                        Version = GetStr(raw, "version", "1.0.0"),
                        Engine = GetStr(raw, "engine", ""),
                        SteamAppId = GetStr(raw, "steam_appid", ""),
                        DefaultPath = GetStr(raw, "default_path", ""),
                        LaunchExe = GetStr(raw, "launch_exe", ""),
                        SteamDirect = GetBool(raw, "steam_direct", false),
                        SteamLaunchHint = GetStr(raw, "steam_launch_hint", ""),
                        SummaryAr = GetStr(raw, "summary_ar", ""),
                        PayloadZip = GetStr(raw, "payload_zip", "payload.zip"),
                        PayloadZipBytes = GetLong(raw, "payload_zip_bytes", 0),
                        PayloadZipSha256 = GetStr(raw, "payload_zip_sha256", ""),
                        PayloadUrl = GetStr(raw, "payload_url", ""),
                        CoverUrl = GetStr(raw, "cover_url", ""),
                        PackUrl = GetStr(raw, "pack_url", ""),
                        CoverFile = GetStr(raw, "cover", ""),
                        TotalBytes = GetLong(raw, "total_bytes", 0),
                        PackFolder = dir
                    };
                    string zp = Path.Combine(dir, pack.PayloadZip);
                    pack.HasLocalPayload = File.Exists(zp);
                    if (pack.HasLocalPayload && !string.IsNullOrEmpty(pack.PayloadZipSha256))
                    {
                        var zfi = new FileInfo(zp);
                        if (pack.PayloadZipBytes > 0 && zfi.Length != pack.PayloadZipBytes)
                        {
                            pack.HasRemoteUpdate = !string.IsNullOrEmpty(pack.PayloadUrl);
                        }
                    }

                    object filesObj;
                    if (raw.TryGetValue("files", out filesObj) && filesObj is ArrayList)
                    {
                        foreach (object itemObj in (ArrayList)filesObj)
                        {
                            var fd = itemObj as Dictionary<string, object>;
                            if (fd == null) continue;
                            pack.Files.Add(new GameFileEntry
                            {
                                RelPath = GetStr(fd, "rel"),
                                Size = GetLong(fd, "size"),
                                Sha256 = GetStr(fd, "sha256")
                            });
                        }
                    }

                    pack.ResolvedGameDir = ResolveGameDir(pack);
                    EvaluatePackState(pack, false);
                    _allPacks.Add(pack);
                }
                catch (Exception ex)
                {
                    AppendLog(string.Format("تحذير: تعذّر قراءة الحزمة {0}: {1}", Path.GetFileName(dir), ex.Message));
                }
            }

            SyncRegistryJson();
            RefreshFilteredList(selectId);
        }

        private void SyncRegistryJson()
        {
            try
            {
                var games = new List<Dictionary<string, object>>();
                foreach (var p in _allPacks)
                {
                    var d = new Dictionary<string, object>();
                    d["id"] = p.Id;
                    d["name_ar"] = p.NameAr;
                    d["name_en"] = p.NameEn;
                    d["version"] = p.Version;
                    d["steam_appid"] = p.SteamAppId;
                    d["pack_dir"] = Path.GetFileName(p.PackFolder);
                    d["total_files"] = p.Files.Count;
                    d["total_bytes"] = p.TotalBytes;
                    games.Add(d);
                }
                var reg = new Dictionary<string, object>();
                reg["hub_version"] = "1.0";
                reg["updated_at"] = DateTime.Now.ToString("o");
                reg["games"] = games;
                File.WriteAllText(Path.Combine(_hubRoot, "registry.json"), _json.Serialize(reg), new UTF8Encoding(false));
            }
            catch { }
        }

        private string ResolveGameDir(GamePack pack)
        {
            string saved;
            if (_appState.CustomPaths.TryGetValue(pack.Id, out saved) && !string.IsNullOrEmpty(saved) && Directory.Exists(saved))
            {
                return saved;
            }
            if (!string.IsNullOrEmpty(pack.SteamAppId))
            {
                string steamFound = FindSteamGamePath(pack.SteamAppId);
                if (!string.IsNullOrEmpty(steamFound) && Directory.Exists(steamFound))
                {
                    return steamFound;
                }
            }
            if (!string.IsNullOrEmpty(pack.DefaultPath) && Directory.Exists(pack.DefaultPath))
            {
                return pack.DefaultPath;
            }
            return pack.DefaultPath ?? "";
        }

        private static List<string> GetSteamLibraryFolders()
        {
            var libs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string steamRoot = null;
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                {
                    if (key != null)
                    {
                        object v = key.GetValue("SteamPath");
                        if (v != null) steamRoot = v.ToString().Replace('/', '\\');
                    }
                }
            }
            catch { }
            if (string.IsNullOrEmpty(steamRoot) && Directory.Exists(@"C:\Program Files (x86)\Steam"))
            {
                steamRoot = @"C:\Program Files (x86)\Steam";
            }
            if (!string.IsNullOrEmpty(steamRoot))
            {
                libs.Add(steamRoot);
                string vdf = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
                if (File.Exists(vdf))
                {
                    string txt = File.ReadAllText(vdf, Encoding.UTF8);
                    var rx = new Regex("\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
                    foreach (Match m in rx.Matches(txt))
                    {
                        string p = m.Groups[1].Value.Replace(@"\\", @"\");
                        if (Directory.Exists(p)) libs.Add(p);
                    }
                }
            }
            return libs.ToList();
        }

        private static string FindSteamGamePath(string appId)
        {
            if (string.IsNullOrEmpty(appId)) return null;
            foreach (string lib in GetSteamLibraryFolders())
            {
                string acf = Path.Combine(lib, "steamapps", "appmanifest_" + appId + ".acf");
                if (!File.Exists(acf)) continue;
                try
                {
                    string txt = File.ReadAllText(acf, Encoding.UTF8);
                    var m = Regex.Match(txt, "\"installdir\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
                    if (m.Success)
                    {
                        string candidate = Path.Combine(lib, "steamapps", "common", m.Groups[1].Value);
                        if (Directory.Exists(candidate)) return candidate;
                    }
                }
                catch { }
            }
            return null;
        }

        private static bool IsSafeHttpUrl(string url)
        {
            Uri u;
            if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
            if (string.Equals(u.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(u.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && u.IsLoopback) return true;
            return false;
        }

        private void SyncRemoteCatalogAsync(bool interactive)
        {
            string url = _catalogUrl;
            if (!IsSafeHttpUrl(url)) return;
            if (interactive) AppendLog("جاري التحقق من التحديثات السحابية...");

            Task.Run(delegate
            {
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.Method = "GET";
                    req.Timeout = 12000;
                    req.ReadWriteTimeout = 12000;
                    req.UserAgent = "ArabicGamesHub/1.1";
                    req.Headers["Cache-Control"] = "no-cache";

                    string body;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        body = sr.ReadToEnd();
                    }

                    var cat = _json.Deserialize<Dictionary<string, object>>(body);
                    object gamesObj;
                    if (cat == null || !cat.TryGetValue("games", out gamesObj) || !(gamesObj is ArrayList))
                    {
                        if (interactive) AppendLog("لم يعثر الخادم على قائمة ألعاب صالحة.");
                        return;
                    }

                    _suppressWatcher = true;
                    int newCount = 0, updCount = 0;
                    var pendingCovers = new List<string[]>();
                    try
                    {
                        foreach (object itemObj in (ArrayList)gamesObj)
                        {
                            var gdict = itemObj as Dictionary<string, object>;
                            if (gdict == null) continue;
                            string id = GetStr(gdict, "id", "").Trim();
                            if (string.IsNullOrEmpty(id) || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;

                            string pDir = Path.Combine(_packsDir, id);
                            Directory.CreateDirectory(pDir);
                            string pjPath = Path.Combine(pDir, "pack.json");

                            string remoteSha = GetStr(gdict, "payload_zip_sha256", "");
                            string remoteUrl = GetStr(gdict, "payload_url", "");
                            string coverUrl = GetStr(gdict, "cover_url", "");
                            string coverName = GetStr(gdict, "cover", "");
                            string localZip = Path.Combine(pDir, GetStr(gdict, "payload_zip", "payload.zip"));

                            bool isNew = !File.Exists(pjPath);
                            bool zipDiffers = false;
                            if (File.Exists(localZip) && !string.IsNullOrEmpty(remoteSha))
                            {
                                if (!string.Equals(ComputeSha256(localZip), remoteSha, StringComparison.OrdinalIgnoreCase))
                                {
                                    zipDiffers = true;
                                }
                            }

                            if (!string.IsNullOrEmpty(coverName) && IsSafeHttpUrl(coverUrl))
                            {
                                string localCover = Path.Combine(pDir, Path.GetFileName(coverName));
                                long covLen = File.Exists(localCover) ? new FileInfo(localCover).Length : 0;
                                if (covLen == 0 || isNew || zipDiffers)
                                {
                                    pendingCovers.Add(new[] { id, coverUrl, localCover });
                                }
                            }

                            // Preserve existing default_path if locally present unless missing
                            File.WriteAllText(pjPath, _json.Serialize(gdict), new UTF8Encoding(false));
                            if (isNew) newCount++;
                            else if (zipDiffers) updCount++;
                        }
                    }
                    finally
                    {
                        _suppressWatcher = false;
                    }

                    Dispatcher.Invoke(new Action(delegate
                    {
                        string keep = _selectedPack != null ? _selectedPack.Id : null;
                        ReloadAllPacks(keep);
                        foreach (var pk in _allPacks)
                        {
                            string zp = Path.Combine(pk.PackFolder, pk.PayloadZip ?? "payload.zip");
                            if (!File.Exists(zp)) pk.HasLocalPayload = false;
                            else if (!string.IsNullOrEmpty(pk.PayloadZipSha256) && !string.IsNullOrEmpty(pk.PayloadUrl))
                            {
                                if (!string.Equals(ComputeSha256(zp), pk.PayloadZipSha256, StringComparison.OrdinalIgnoreCase))
                                {
                                    pk.HasRemoteUpdate = true;
                                }
                            }
                            EvaluatePackState(pk, false);
                        }
                        string curSel = _selectedPack != null ? _selectedPack.Id : keep;
                        RefreshFilteredList(curSel);
                        if (_selectedPack != null) SelectPack(_selectedPack);

                        if (newCount > 0 || updCount > 0 || interactive)
                        {
                            AppendLog(string.Format("اكتملت المزامنة السحابية: ألعاب جديدة={0}، تحديثات متاحة={1}، إجمالي={2}.", newCount, updCount, _allPacks.Count));
                        }
                    }));

                    if (pendingCovers.Count > 0)
                    {
                        foreach (var covItem in pendingCovers)
                        {
                            string covId = covItem[0];
                            string covUrl = covItem[1];
                            string covDest = covItem[2];
                            Task.Run(delegate
                            {
                                string covTmp = covDest + ".part." + Guid.NewGuid().ToString("N");
                                bool updated = false;
                                try
                                {
                                    var creq = (HttpWebRequest)WebRequest.Create(covUrl);
                                    creq.Method = "GET";
                                    creq.Timeout = 20000;
                                    creq.ReadWriteTimeout = 30000;
                                    creq.UserAgent = "ArabicGamesHub/1.1";
                                    using (var cresp = (HttpWebResponse)creq.GetResponse())
                                    using (var cs = cresp.GetResponseStream())
                                    using (var fs = new FileStream(covTmp, FileMode.Create, FileAccess.Write, FileShare.None))
                                    {
                                        cs.CopyTo(fs);
                                    }
                                    if (File.Exists(covTmp) && new FileInfo(covTmp).Length > 0)
                                    {
                                        _suppressWatcher = true;
                                        try
                                        {
                                            File.Copy(covTmp, covDest, true);
                                            updated = true;
                                        }
                                        finally { _suppressWatcher = false; }
                                    }
                                }
                                catch { }
                                finally
                                {
                                    try { if (File.Exists(covTmp)) File.Delete(covTmp); } catch { }
                                }
                                if (updated)
                                {
                                    try
                                    {
                                        Dispatcher.BeginInvoke(new Action(delegate
                                        {
                                            string curSel = _selectedPack != null ? _selectedPack.Id : null;
                                            RefreshFilteredList(curSel);
                                            if (_selectedPack != null && string.Equals(_selectedPack.Id, covId, StringComparison.OrdinalIgnoreCase))
                                            {
                                                SelectPack(_selectedPack);
                                            }
                                        }));
                                    }
                                    catch { }
                                }
                            });
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (interactive) AppendLog("تعذّر الاتصال بخادم التحديثات (يعمل بالوضع المحلي): " + ex.Message);
                }
            });
        }

        private void EvaluatePackState(GamePack pack, bool deepHash)
        {
            if (string.IsNullOrEmpty(pack.ResolvedGameDir) || !Directory.Exists(pack.ResolvedGameDir))
            {
                pack.State = InstallState.MissingGameDir;
                pack.StateLabel = "مجلد اللعبة مفقود";
                return;
            }
            if (!pack.HasLocalPayload && !string.IsNullOrEmpty(pack.PayloadUrl))
            {
                // Still check if files are already deployed in game folder!
                int deployedMatch = 0;
                foreach (var fe in pack.Files)
                {
                    string fp = Path.Combine(pack.ResolvedGameDir, fe.RelPath);
                    if (File.Exists(fp) && new FileInfo(fp).Length == fe.Size) deployedMatch++;
                }
                if (pack.Files.Count > 0 && deployedMatch == pack.Files.Count)
                {
                    pack.State = InstallState.Installed;
                    pack.StateLabel = "مثبّت ومُفعّل";
                    return;
                }
                pack.State = InstallState.AvailableOnline;
                pack.StateLabel = "متاح للتحميل";
                return;
            }
            if (pack.HasRemoteUpdate)
            {
                pack.State = InstallState.UpdateAvailable;
                pack.StateLabel = "تحديث أونلاين";
                return;
            }
            if (pack.Files.Count == 0)
            {
                pack.State = InstallState.NotInstalled;
                pack.StateLabel = "غير مثبّت";
                return;
            }
            int matched = 0;
            int present = 0;
            foreach (var fe in pack.Files)
            {
                string fp = Path.Combine(pack.ResolvedGameDir, fe.RelPath);
                if (!File.Exists(fp)) continue;
                present++;
                var fi = new FileInfo(fp);
                if (fi.Length == fe.Size)
                {
                    if (!deepHash || string.IsNullOrEmpty(fe.Sha256) || string.Equals(ComputeSha256(fp), fe.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        matched++;
                    }
                }
            }
            if (matched == pack.Files.Count)
            {
                pack.State = InstallState.Installed;
                pack.StateLabel = "مثبّت ومُفعّل";
            }
            else if (present > 0)
            {
                pack.State = InstallState.PartialOrOutdated;
                pack.StateLabel = "يحتاج تحديث";
            }
            else
            {
                pack.State = InstallState.NotInstalled;
                pack.StateLabel = "غير مثبّت";
            }
        }

        private void RefreshFilteredList(string preferId = null)
        {
            string q = (_searchBox != null ? _searchBox.Text : "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(preferId) && _selectedPack != null) preferId = _selectedPack.Id;

            _gamesList.Items.Clear();
            ListBoxItem toSelect = null;

            foreach (var p in _allPacks)
            {
                if (!string.IsNullOrEmpty(q))
                {
                    bool hit = (p.NameAr ?? "").ToLowerInvariant().Contains(q)
                            || (p.NameEn ?? "").ToLowerInvariant().Contains(q)
                            || (p.Id ?? "").ToLowerInvariant().Contains(q);
                    if (!hit) continue;
                }

                var card = BuildSidebarCard(p);
                var lbi = new ListBoxItem
                {
                    Content = card,
                    Tag = p,
                    Padding = new Thickness(4),
                    Margin = new Thickness(0, 0, 0, 6),
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0)
                };
                _gamesList.Items.Add(lbi);
                if (preferId != null && p.Id == preferId) toSelect = lbi;
            }

            if (toSelect == null && _gamesList.Items.Count > 0) toSelect = (ListBoxItem)_gamesList.Items[0];
            if (toSelect != null)
            {
                _gamesList.SelectedItem = toSelect;
            }
            else
            {
                _selectedPack = null;
                _detailHost.Visibility = Visibility.Collapsed;
                _emptyHint.Visibility = Visibility.Visible;
            }
        }

        private UIElement BuildSidebarCard(GamePack p)
        {
            var outer = new Border
            {
                Background = Theme.BgCard,
                BorderBrush = (_selectedPack != null && _selectedPack.Id == p.Id) ? Theme.AccentGold : Theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8)
            };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.RightToLeft, Margin = new Thickness(0, 0, 10, 0) };
            info.Children.Add(new TextBlock { Text = p.NameAr, FontSize = 13.5, FontWeight = FontWeights.Bold, Foreground = Theme.TextPrimary, TextTrimming = TextTrimming.CharacterEllipsis });
            info.Children.Add(new TextBlock { Text = p.NameEn, FontSize = 11, Foreground = Theme.TextMuted, TextTrimming = TextTrimming.CharacterEllipsis, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left });

            var pill = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 1, 7, 2),
                Margin = new Thickness(0, 4, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = StatusBrush(p.State)
            };
            pill.Child = new TextBlock { Text = p.StateLabel, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
            info.Children.Add(pill);

            Grid.SetColumn(info, 0);
            g.Children.Add(info);

            var thumbBorder = new Border
            {
                Width = 68,
                Height = 46,
                CornerRadius = new CornerRadius(5),
                Background = Theme.BgInput,
                ClipToBounds = true
            };
            var bmp = LoadBitmapSafe(Path.Combine(p.PackFolder, p.CoverFile ?? ""));
            if (bmp != null)
            {
                thumbBorder.Child = new Image { Source = bmp, Stretch = Stretch.UniformToFill };
            }
            else
            {
                thumbBorder.Child = new TextBlock
                {
                    Text = p.NameAr.Length > 0 ? p.NameAr.Substring(0, 1) : "?",
                    FontSize = 18,
                    FontWeight = FontWeights.Bold,
                    Foreground = Theme.AccentGold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }
            Grid.SetColumn(thumbBorder, 1);
            g.Children.Add(thumbBorder);

            outer.Child = g;
            return outer;
        }

        private static Brush StatusBrush(InstallState st)
        {
            switch (st)
            {
                case InstallState.Installed: return Theme.AccentGreen;
                case InstallState.AvailableOnline: return Theme.AccentBlue;
                case InstallState.UpdateAvailable:
                case InstallState.PartialOrOutdated: return Theme.AccentGoldDark;
                case InstallState.MissingGameDir: return Theme.AccentRed;
                default: return Theme.BorderSubtle;
            }
        }

        private void SelectPack(GamePack pack)
        {
            _selectedPack = pack;
            if (pack == null) return;

            _emptyHint.Visibility = Visibility.Collapsed;
            _detailHost.Visibility = Visibility.Visible;

            EvaluatePackState(pack, false);

            _lblTitleAr.Text = pack.NameAr;
            _lblTitleEn.Text = pack.NameEn;
            double mb = pack.TotalBytes / (1024.0 * 1024.0);
            _lblMeta.Text = string.Format("الإصدار {0}  •  {1}  •  {2} ملف ({3:0.0} MB)", pack.Version, pack.Engine, pack.Files.Count, mb);
            _badgeStatus.Background = StatusBrush(pack.State);
            _lblStatusText.Text = pack.StateLabel;

            _txtGameDir.Text = pack.ResolvedGameDir ?? "";
            _txtSummary.Text = string.IsNullOrEmpty(pack.SummaryAr) ? "حزمة تعريب مسجلة." : pack.SummaryAr;

            var cov = LoadBitmapSafe(Path.Combine(pack.PackFolder, pack.CoverFile ?? ""));
            _heroCover.Source = cov;

            if (pack.SteamDirect)
            {
                _steamHintBox.Visibility = Visibility.Visible;
                _steamHintBox.Background = Theme.BrushHex("#132A1E");
                _steamHintBox.BorderBrush = Theme.AccentGreen;
                _lblSteamHint.Text = "التشغيل المباشر من Steam: مدعوم بالكامل! اضغط Play في Steam أو زر التشغيل هنا وسيعمل التعريب تلقائياً.";
                _btnCopySteamArgs.Visibility = Visibility.Collapsed;
            }
            else if (!string.IsNullOrEmpty(pack.SteamLaunchHint))
            {
                _steamHintBox.Visibility = Visibility.Visible;
                _steamHintBox.Background = Theme.BrushHex("#2A2111");
                _steamHintBox.BorderBrush = Theme.AccentGoldDark;
                string resolvedHint = pack.SteamLaunchHint.Replace("{DIR}", pack.ResolvedGameDir ?? "");
                _lblSteamHint.Text = resolvedHint;
                _btnCopySteamArgs.Visibility = string.IsNullOrEmpty(pack.LaunchExe) ? Visibility.Collapsed : Visibility.Visible;
            }
            else
            {
                _steamHintBox.Visibility = Visibility.Collapsed;
            }

            _btnLaunchSteam.IsEnabled = !string.IsNullOrEmpty(pack.SteamAppId);
            _btnLaunchExe.IsEnabled = !string.IsNullOrEmpty(pack.LaunchExe) && Directory.Exists(pack.ResolvedGameDir ?? "");
            RefreshActionButtonsEnabled();

            // Update sidebar highlight borders
            foreach (object obj in _gamesList.Items)
            {
                var lbi = obj as ListBoxItem;
                if (lbi != null && lbi.Tag is GamePack)
                {
                    lbi.Content = BuildSidebarCard((GamePack)lbi.Tag);
                }
            }
        }

        private void RefreshActionButtonsEnabled()
        {
            bool busy = _isBusy;
            bool hasPack = _selectedPack != null;
            bool needDownload = hasPack && (!_selectedPack.HasLocalPayload || _selectedPack.HasRemoteUpdate) && IsSafeHttpUrl(_selectedPack.PayloadUrl);
            _btnInstall.Content = needDownload ? "تحميل وتثبيت التعريب" : "تثبيت / تحديث التعريب";
            _btnInstall.IsEnabled = !busy && hasPack && Directory.Exists(_selectedPack.ResolvedGameDir ?? "") && (_selectedPack.HasLocalPayload || IsSafeHttpUrl(_selectedPack.PayloadUrl));
            _btnUninstall.IsEnabled = !busy && hasPack && Directory.Exists(_selectedPack.ResolvedGameDir ?? "")
                && (_selectedPack.State == InstallState.Installed || _selectedPack.State == InstallState.PartialOrOutdated || File.Exists(GetReceiptPath(_selectedPack.Id)));
            _btnVerify.IsEnabled = !busy && hasPack;
            _btnRefresh.IsEnabled = !busy;
            _btnAddCustom.IsEnabled = !busy;
            _btnBrowseDir.IsEnabled = !busy && hasPack;
            _btnAutoDetect.IsEnabled = !busy && hasPack;
        }

        private void SaveCustomPathFromBox()
        {
            if (_selectedPack == null) return;
            string p = _txtGameDir.Text.Trim();
            if (!string.IsNullOrEmpty(p) && Directory.Exists(p))
            {
                _selectedPack.ResolvedGameDir = p;
                _appState.CustomPaths[_selectedPack.Id] = p;
                SaveAppState();
                SelectPack(_selectedPack);
            }
        }

        private void BrowseGameDir()
        {
            if (_selectedPack == null) return;
            using (var dlg = new WinForms.FolderBrowserDialog())
            {
                dlg.Description = "اختر المجلد الرئيسي للعبة: " + _selectedPack.NameEn;
                if (!string.IsNullOrEmpty(_selectedPack.ResolvedGameDir) && Directory.Exists(_selectedPack.ResolvedGameDir))
                {
                    dlg.SelectedPath = _selectedPack.ResolvedGameDir;
                }
                if (dlg.ShowDialog() == WinForms.DialogResult.OK)
                {
                    _txtGameDir.Text = dlg.SelectedPath;
                    SaveCustomPathFromBox();
                    AppendLog(string.Format("تم تحديث مسار {0} إلى: {1}", _selectedPack.NameAr, dlg.SelectedPath));
                }
            }
        }

        private void AutoDetectSelectedPath()
        {
            if (_selectedPack == null) return;
            string found = FindSteamGamePath(_selectedPack.SteamAppId);
            if (!string.IsNullOrEmpty(found))
            {
                _txtGameDir.Text = found;
                SaveCustomPathFromBox();
                AppendLog("تم العثور على مجلد اللعبة تلقائياً في Steam: " + found);
            }
            else if (!string.IsNullOrEmpty(_selectedPack.DefaultPath) && Directory.Exists(_selectedPack.DefaultPath))
            {
                _txtGameDir.Text = _selectedPack.DefaultPath;
                SaveCustomPathFromBox();
                AppendLog("تمت استعادة المسار الافتراضي: " + _selectedPack.DefaultPath);
            }
            else
            {
                MessageBox.Show("لم يتم العثور على مجلد اللعبة في مكتبات Steam الحالية. يمكنك تحديده يدوياً عبر زر (تغيير المسار...).", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void OpenSelectedGameDir()
        {
            if (_selectedPack == null) return;
            string dir = _selectedPack.ResolvedGameDir;
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            else
            {
                MessageBox.Show("مجلد اللعبة غير موجود حالياً: " + dir, "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void CopySteamLaunchHint()
        {
            if (_selectedPack == null) return;
            string exeFull = Path.Combine(_selectedPack.ResolvedGameDir ?? "", _selectedPack.LaunchExe ?? "");
            string cmd = string.Format("\"{0}\" %command%", exeFull);
            try { Clipboard.SetDataObject(cmd, true); } catch { }
            AppendLog("تم نسخ خيار التشغيل إلى الحافظة: " + cmd);
            MessageBox.Show(
                "تم نسخ الأمر التالي إلى الحافظة:\n\n" + cmd +
                "\n\nفي Steam: كليك يمين على اللعبة -> Properties -> General -> Launch Options ثم الصق الأمر.",
                "تم النسخ بنجاح", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void LaunchSteamGame()
        {
            if (_selectedPack == null || string.IsNullOrEmpty(_selectedPack.SteamAppId)) return;
            AppendLog("تشغيل عبر Steam AppID: " + _selectedPack.SteamAppId);
            Process.Start(new ProcessStartInfo("steam://rungameid/" + _selectedPack.SteamAppId) { UseShellExecute = true });
        }

        private void LaunchDirectExe()
        {
            if (_selectedPack == null) return;
            string exe = Path.Combine(_selectedPack.ResolvedGameDir ?? "", _selectedPack.LaunchExe ?? "");
            if (!File.Exists(exe))
            {
                MessageBox.Show("الملف التنفيذي غير موجود:\n" + exe, "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            AppendLog("تشغيل مباشر: " + exe);
            Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = true });
        }

        private string GetReceiptPath(string packId)
        {
            return Path.Combine(_backupsDir, packId, "install_receipt.json");
        }

        private void RunVerifySelected()
        {
            if (_selectedPack == null) return;
            var pack = _selectedPack;
            _isBusy = true;
            RefreshActionButtonsEnabled();
            _progressBar.Value = 0;
            _lblProgress.Text = "جاري فحص سلامة ملفات التعريب (SHA-256)...";

            Task.Run(delegate
            {
                int ok = 0, missing = 0, mismatch = 0;
                int total = Math.Max(1, pack.Files.Count);
                for (int i = 0; i < pack.Files.Count; i++)
                {
                    var fe = pack.Files[i];
                    string dst = Path.Combine(pack.ResolvedGameDir ?? "", fe.RelPath);
                    if (!File.Exists(dst)) missing++;
                    else
                    {
                        var fi = new FileInfo(dst);
                        if (fi.Length != fe.Size) mismatch++;
                        else if (!string.IsNullOrEmpty(fe.Sha256) && !string.Equals(ComputeSha256(dst), fe.Sha256, StringComparison.OrdinalIgnoreCase)) mismatch++;
                        else ok++;
                    }
                    int pct = (int)(((i + 1) * 100.0) / total);
                    Dispatcher.BeginInvoke(new Action(delegate { _progressBar.Value = pct; }));
                }
                Dispatcher.Invoke(new Action(delegate
                {
                    _isBusy = false;
                    EvaluatePackState(pack, false);
                    SelectPack(pack);
                    _lblProgress.Text = string.Format("انتهى الفحص: سليم {0} | ناقص {1} | مختلف {2}", ok, missing, mismatch);
                    AppendLog(string.Format("[فحص {0}] سليم={1}, ناقص={2}, مختلف={3}", pack.NameEn, ok, missing, mismatch));
                }));
            });
        }

        private void RunInstallSelected()
        {
            if (_selectedPack == null) return;
            var pack = _selectedPack;
            string gameDir = pack.ResolvedGameDir;
            string zipPath = Path.Combine(pack.PackFolder, pack.PayloadZip ?? "payload.zip");
            if (!Directory.Exists(gameDir))
            {
                MessageBox.Show("مجلد اللعبة غير موجود.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            bool needDownload = (!File.Exists(zipPath) || pack.HasRemoteUpdate) && IsSafeHttpUrl(pack.PayloadUrl);
            if (!needDownload && !File.Exists(zipPath))
            {
                MessageBox.Show("ملف الحزمة payload.zip مفقود ولا يوجد رابط تحميل:\n" + zipPath, "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            _isBusy = true;
            RefreshActionButtonsEnabled();
            _progressBar.Value = 0;
            _lblProgress.Text = needDownload ? ("جاري تحميل حزمة " + pack.NameAr + "...") : ("جاري تثبيت تعريب " + pack.NameAr + "...");

            Task.Run(delegate
            {
                try
                {
                    if (needDownload)
                    {
                        _suppressWatcher = true;
                        try
                        {
                            string partPath = zipPath + ".part";
                            var req = (HttpWebRequest)WebRequest.Create(pack.PayloadUrl);
                            req.Method = "GET";
                            req.Timeout = 20000;
                            req.ReadWriteTimeout = 30000;
                            req.AllowAutoRedirect = true;
                            req.UserAgent = "ArabicGamesHub/1.1";

                            using (var resp = (HttpWebResponse)req.GetResponse())
                            using (var netStream = resp.GetResponseStream())
                            using (var fs = File.Create(partPath))
                            {
                                long totalLen = resp.ContentLength > 0 ? resp.ContentLength : pack.PayloadZipBytes;
                                byte[] buf = new byte[65536];
                                long readTotal = 0;
                                int n;
                                DateTime lastUi = DateTime.MinValue;
                                while ((n = netStream.Read(buf, 0, buf.Length)) > 0)
                                {
                                    fs.Write(buf, 0, n);
                                    readTotal += n;
                                    if ((DateTime.Now - lastUi).TotalMilliseconds >= 120)
                                    {
                                        lastUi = DateTime.Now;
                                        double dlMb = readTotal / (1024.0 * 1024.0);
                                        double totMb = totalLen > 0 ? totalLen / (1024.0 * 1024.0) : 0;
                                        int pct = totalLen > 0 ? (int)Math.Min(100.0, (readTotal * 100.0) / totalLen) : 0;
                                        string dmsg = totMb > 0
                                            ? string.Format("جاري التحميل: {0:0.0} / {1:0.0} MB ({2}%)", dlMb, totMb, pct)
                                            : string.Format("جاري التحميل: {0:0.0} MB...", dlMb);
                                        Dispatcher.BeginInvoke(new Action(delegate
                                        {
                                            _progressBar.Value = pct;
                                            _lblProgress.Text = dmsg;
                                        }));
                                    }
                                }
                            }

                            if (!string.IsNullOrEmpty(pack.PayloadZipSha256))
                            {
                                Dispatcher.BeginInvoke(new Action(delegate { _lblProgress.Text = "جاري التحقق من بصمة SHA-256 للحزمة المحمّلة..."; }));
                                string actualHash = ComputeSha256(partPath);
                                if (!string.Equals(actualHash, pack.PayloadZipSha256, StringComparison.OrdinalIgnoreCase))
                                {
                                    File.Delete(partPath);
                                    throw new InvalidOperationException("فشل التحقق من سلامة الملف المحمّل (SHA-256 mismatch).");
                                }
                            }

                            if (File.Exists(zipPath)) File.Delete(zipPath);
                            File.Move(partPath, zipPath);
                            pack.HasLocalPayload = true;
                            pack.HasRemoteUpdate = false;
                            AppendLog(string.Format("[تحميل] تم تحميل الحزمة بنجاح وتوثيق بصمتها: {0}", pack.NameEn));
                        }
                        finally
                        {
                            _suppressWatcher = false;
                        }
                    }

                    string backupDir = Path.Combine(_backupsDir, pack.Id);
                    string vanillaDir = Path.Combine(backupDir, "vanilla");
                    Directory.CreateDirectory(vanillaDir);
                    string receiptPath = GetReceiptPath(pack.Id);

                    var existingDeployed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var backedUpSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (File.Exists(receiptPath))
                    {
                        var oldRec = _json.Deserialize<InstallReceipt>(File.ReadAllText(receiptPath, Encoding.UTF8));
                        if (oldRec != null)
                        {
                            foreach (var x in oldRec.DeployedFiles) existingDeployed.Add(x);
                            foreach (var x in oldRec.BackedUpFiles) backedUpSet.Add(x);
                        }
                    }

                    var deployed = new List<string>();
                    string rootFull = Path.GetFullPath(gameDir).TrimEnd('\\') + "\\";

                    using (var archive = ZipFile.OpenRead(zipPath))
                    {
                        int total = Math.Max(1, archive.Entries.Count);
                        int done = 0;
                        foreach (var entry in archive.Entries)
                        {
                            done++;
                            if (string.IsNullOrEmpty(entry.Name)) continue; // folder entry
                            string relWin = entry.FullName.Replace('/', '\\').TrimStart('\\');
                            bool isDelta = relWin.EndsWith(".adp", StringComparison.OrdinalIgnoreCase);
                            string targetRel = isDelta ? relWin.Substring(0, relWin.Length - 4) : relWin;
                            string destPath = Path.GetFullPath(Path.Combine(gameDir, targetRel));
                            if (!destPath.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                            {
                                throw new InvalidOperationException("مسار غير آمن داخل الأرشيف: " + entry.FullName);
                            }

                            Directory.CreateDirectory(Path.GetDirectoryName(destPath));

                            var matchFe = pack.Files.FirstOrDefault(f => string.Equals(f.RelPath, targetRel, StringComparison.OrdinalIgnoreCase));
                            bool alreadyPatched = false;
                            if (File.Exists(destPath) && matchFe != null && new FileInfo(destPath).Length == matchFe.Size &&
                                (string.IsNullOrEmpty(matchFe.Sha256) || string.Equals(ComputeSha256(destPath), matchFe.Sha256, StringComparison.OrdinalIgnoreCase)))
                            {
                                alreadyPatched = true;
                            }

                            if (isDelta)
                            {
                                if (!alreadyPatched)
                                {
                                    ApplyAdpDeltaEntry(entry, targetRel, destPath, vanillaDir, backedUpSet, pack.NameAr);
                                }
                            }
                            else
                            {
                                // Backup original file only if it existed before our receipt tracked it
                                if (File.Exists(destPath) && !existingDeployed.Contains(targetRel) && !backedUpSet.Contains(targetRel))
                                {
                                    if (!alreadyPatched)
                                    {
                                        string bakFile = Path.Combine(vanillaDir, targetRel);
                                        Directory.CreateDirectory(Path.GetDirectoryName(bakFile));
                                        File.Copy(destPath, bakFile, true);
                                        backedUpSet.Add(targetRel);
                                    }
                                }
                                entry.ExtractToFile(destPath, true);
                            }
                            deployed.Add(targetRel);

                            int pct = (int)((done * 100.0) / total);
                            string msg = string.Format("جاري التثبيت ({0}/{1}): {2}", done, total, targetRel);
                            Dispatcher.BeginInvoke(new Action(delegate
                            {
                                _progressBar.Value = pct;
                                _lblProgress.Text = msg;
                            }));
                        }
                    }

                    var rec = new InstallReceipt
                    {
                        PackId = pack.Id,
                        GameDir = gameDir,
                        InstalledAt = DateTime.Now.ToString("o"),
                        Version = pack.Version,
                        DeployedFiles = deployed.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                        BackedUpFiles = backedUpSet.ToList()
                    };
                    File.WriteAllText(receiptPath, _json.Serialize(rec), new UTF8Encoding(false));

                    Dispatcher.Invoke(new Action(delegate
                    {
                        _isBusy = false;
                        EvaluatePackState(pack, false);
                        SelectPack(pack);
                        _progressBar.Value = 100;
                        _lblProgress.Text = string.Format("تم تثبيت تعريب {0} بنجاح ({1} ملف).", pack.NameAr, rec.DeployedFiles.Count);
                        AppendLog(string.Format("[تثبيت] اكتمل تثبيت {0}: {1} ملف (نسخ احتياطي: {2}).", pack.NameEn, rec.DeployedFiles.Count, rec.BackedUpFiles.Count));
                    }));
                }
                catch (Exception ex)
                {
                    Dispatcher.Invoke(new Action(delegate
                    {
                        _isBusy = false;
                        RefreshActionButtonsEnabled();
                        _lblProgress.Text = "فشل التثبيت: " + ex.Message;
                        AppendLog("[خطأ تثبيت] " + ex.Message);
                        MessageBox.Show("حدث خطأ أثناء التثبيت:\n" + ex.Message, "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    }));
                }
            });
        }

        private void RunUninstallSelected()
        {
            if (_selectedPack == null) return;
            var pack = _selectedPack;
            string gameDir = pack.ResolvedGameDir;
            var confirm = MessageBox.Show(
                string.Format("هل تريد إزالة ملفات تعريب «{0}» واستعادة أي ملفات أصلية محفوظة؟", pack.NameAr),
                "تأكيد الإزالة", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            _isBusy = true;
            RefreshActionButtonsEnabled();
            _progressBar.Value = 0;
            _lblProgress.Text = "جاري إزالة ملفات التعريب...";

            Task.Run(delegate
            {
                try
                {
                    string receiptPath = GetReceiptPath(pack.Id);
                    string vanillaDir = Path.Combine(_backupsDir, pack.Id, "vanilla");
                    var filesToRemove = new List<string>();
                    var backedUp = new List<string>();

                    if (File.Exists(receiptPath))
                    {
                        var rec = _json.Deserialize<InstallReceipt>(File.ReadAllText(receiptPath, Encoding.UTF8));
                        if (rec != null)
                        {
                            filesToRemove.AddRange(rec.DeployedFiles);
                            backedUp.AddRange(rec.BackedUpFiles);
                        }
                    }
                    else
                    {
                        filesToRemove.AddRange(pack.Files.Select(f => f.RelPath));
                    }

                    int total = Math.Max(1, filesToRemove.Count);
                    int removed = 0;
                    var touchedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var backedSet = new HashSet<string>(backedUp, StringComparer.OrdinalIgnoreCase);

                    for (int i = 0; i < filesToRemove.Count; i++)
                    {
                        string rel = filesToRemove[i];
                        string fp = Path.Combine(gameDir, rel);
                        string bakChk = Path.Combine(vanillaDir, rel);
                        if (File.Exists(fp) && !(backedSet.Contains(rel) && File.Exists(bakChk)))
                        {
                            File.Delete(fp);
                            removed++;
                            touchedDirs.Add(Path.GetDirectoryName(fp));
                        }
                        int pct = (int)(((i + 1) * 100.0) / total);
                        Dispatcher.BeginInvoke(new Action(delegate { _progressBar.Value = pct; }));
                    }

                    // Restore vanilla backups if any
                    int restored = 0;
                    foreach (string rel in backedUp)
                    {
                        string bak = Path.Combine(vanillaDir, rel);
                        string dst = Path.Combine(gameDir, rel);
                        if (File.Exists(bak))
                        {
                            Dispatcher.BeginInvoke(new Action(delegate { _lblProgress.Text = "جاري استعادة الملف الأصلي: " + rel; }));
                            Directory.CreateDirectory(Path.GetDirectoryName(dst));
                            File.Copy(bak, dst, true);
                            restored++;
                        }
                    }

                    // Prune empty subfolders created strictly by removed files inside gameDir
                    string rootFull = Path.GetFullPath(gameDir).TrimEnd('\\');
                    foreach (string d in touchedDirs.OrderByDescending(x => x.Length))
                    {
                        string cur = d;
                        while (!string.IsNullOrEmpty(cur) && cur.Length > rootFull.Length)
                        {
                            try
                            {
                                if (Directory.Exists(cur) && !Directory.EnumerateFileSystemEntries(cur).Any())
                                {
                                    Directory.Delete(cur);
                                    cur = Path.GetDirectoryName(cur);
                                }
                                else break;
                            }
                            catch { break; }
                        }
                    }

                    if (File.Exists(receiptPath)) File.Delete(receiptPath);

                    Dispatcher.Invoke(new Action(delegate
                    {
                        _isBusy = false;
                        EvaluatePackState(pack, false);
                        SelectPack(pack);
                        _progressBar.Value = 100;
                        _lblProgress.Text = string.Format("تمت إزالة التعريب ({0} ملف) واستعادة {1} ملف أصلي.", removed, restored);
                        AppendLog(string.Format("[إزالة] تمت إزالة {0} ملف من {1} (استعادة أصلية: {2}).", removed, pack.NameEn, restored));
                    }));
                }
                catch (Exception ex)
                {
                    Dispatcher.Invoke(new Action(delegate
                    {
                        _isBusy = false;
                        RefreshActionButtonsEnabled();
                        _lblProgress.Text = "خطأ أثناء الإزالة: " + ex.Message;
                        AppendLog("[خطأ إزالة] " + ex.Message);
                        MessageBox.Show("حدث خطأ أثناء الإزالة (تأكد أن اللعبة مغلقة):\n" + ex.Message, "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    }));
                }
            });
        }

        private void OpenManualAddDialog()
        {
            var dlg = new Window
            {
                Title = "إضافة تعريب لعبة يدوياً",
                Width = 540,
                Height = 520,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                FlowDirection = FlowDirection.LeftToRight,
                Background = Theme.BgPanel,
                Foreground = Theme.TextPrimary,
                ResizeMode = ResizeMode.NoResize
            };
            var sp = new StackPanel { Margin = new Thickness(20), FlowDirection = FlowDirection.RightToLeft };

            TextBox txtNameAr = AddField(sp, "اسم اللعبة بالعربي:", "");
            TextBox txtNameEn = AddField(sp, "اسم اللعبة بالإنجليزي:", "");
            TextBox txtAppId = AddField(sp, "معرّف Steam (اختياري، مثال 2680010):", "");
            TextBox txtExe = AddField(sp, "الملف التنفيذي (اختياري، مثال Game.exe):", "");
            TextBox txtSummary = AddField(sp, "وصف مختصر للتعريب:", "تعريب مضاف يدوياً عبر البرنامج.");

            sp.Children.Add(new TextBlock { Text = "مصدر ملفات التعريب (مجلد يحاكي هيكل اللعبة أو ملف ZIP):", FontSize = 12, Foreground = Theme.TextMuted, Margin = new Thickness(0, 6, 0, 4) });
            var srcRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            srcRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            srcRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var txtSrc = new TextBox { Height = 32, Background = Theme.BgInput, Foreground = Theme.TextPrimary, BorderBrush = Theme.BorderSubtle, FlowDirection = FlowDirection.LeftToRight, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 0, 6, 0) };
            Grid.SetColumn(txtSrc, 0);
            srcRow.Children.Add(txtSrc);
            var btnsSrc = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 0) };
            var bFolder = MakeButton("مجلد", Theme.BgCard, Theme.TextPrimary, 56, 32);
            bFolder.Margin = new Thickness(0, 0, 4, 0);
            bFolder.Click += delegate
            {
                using (var fb = new WinForms.FolderBrowserDialog()) { if (fb.ShowDialog() == WinForms.DialogResult.OK) txtSrc.Text = fb.SelectedPath; }
            };
            var bZip = MakeButton("ZIP", Theme.BgCard, Theme.TextPrimary, 50, 32);
            bZip.Click += delegate
            {
                var ofd = new OpenFileDialog { Filter = "ZIP Archives (*.zip)|*.zip" };
                if (ofd.ShowDialog() == true) txtSrc.Text = ofd.FileName;
            };
            btnsSrc.Children.Add(bFolder);
            btnsSrc.Children.Add(bZip);
            Grid.SetColumn(btnsSrc, 1);
            srcRow.Children.Add(btnsSrc);
            sp.Children.Add(srcRow);

            sp.Children.Add(new TextBlock { Text = "المسار الافتراضي لمجلد اللعبة:", FontSize = 12, Foreground = Theme.TextMuted, Margin = new Thickness(0, 2, 0, 4) });
            var dstRow = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            dstRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            dstRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var txtDst = new TextBox { Height = 32, Background = Theme.BgInput, Foreground = Theme.TextPrimary, BorderBrush = Theme.BorderSubtle, FlowDirection = FlowDirection.LeftToRight, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 0, 6, 0) };
            Grid.SetColumn(txtDst, 0);
            dstRow.Children.Add(txtDst);
            var bDst = MakeButton("استعراض", Theme.BgCard, Theme.TextPrimary, 72, 32);
            bDst.Margin = new Thickness(6, 0, 0, 0);
            bDst.Click += delegate
            {
                using (var fb = new WinForms.FolderBrowserDialog()) { if (fb.ShowDialog() == WinForms.DialogResult.OK) txtDst.Text = fb.SelectedPath; }
            };
            Grid.SetColumn(bDst, 1);
            dstRow.Children.Add(bDst);
            sp.Children.Add(dstRow);

            var btnSave = MakeButton("حفظ وتسجيل اللعبة", Theme.AccentGreen, Brushes.White, 170, 38);
            btnSave.HorizontalAlignment = HorizontalAlignment.Left;
            btnSave.Click += delegate
            {
                string nEn = txtNameEn.Text.Trim();
                string nAr = txtNameAr.Text.Trim();
                string src = txtSrc.Text.Trim();
                string dst = txtDst.Text.Trim();
                if (string.IsNullOrEmpty(nEn) || string.IsNullOrEmpty(src))
                {
                    MessageBox.Show("أدخل اسم اللعبة بالإنجليزي ومصدر الملفات.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (string.IsNullOrEmpty(nAr)) nAr = nEn;
                string slug = Regex.Replace(nEn.ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
                if (string.IsNullOrEmpty(slug)) slug = "custom-" + DateTime.Now.ToString("yyyyMMddHHmmss");

                string pDir = Path.Combine(_packsDir, slug);
                Directory.CreateDirectory(pDir);
                string zipOut = Path.Combine(pDir, "payload.zip");

                if (File.Exists(src) && src.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(src, zipOut, true);
                }
                else if (Directory.Exists(src))
                {
                    if (File.Exists(zipOut)) File.Delete(zipOut);
                    ZipFile.CreateFromDirectory(src, zipOut, CompressionLevel.Optimal, false);
                }
                else
                {
                    MessageBox.Show("مسار المصدر غير صالح.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                var filesMeta = new List<Dictionary<string, object>>();
                long totalBytes = 0;
                using (var zf = ZipFile.OpenRead(zipOut))
                {
                    foreach (var ent in zf.Entries)
                    {
                        if (string.IsNullOrEmpty(ent.Name)) continue;
                        totalBytes += ent.Length;
                        var fd = new Dictionary<string, object>();
                        fd["rel"] = ent.FullName.Replace('/', '\\');
                        fd["size"] = ent.Length;
                        fd["sha256"] = "";
                        filesMeta.Add(fd);
                    }
                }

                var packObj = new Dictionary<string, object>();
                packObj["id"] = slug;
                packObj["name_ar"] = nAr;
                packObj["name_en"] = nEn;
                packObj["version"] = "1.0.0";
                packObj["engine"] = "Custom";
                packObj["steam_appid"] = txtAppId.Text.Trim();
                packObj["default_path"] = dst;
                packObj["launch_exe"] = txtExe.Text.Trim();
                packObj["steam_direct"] = !string.IsNullOrEmpty(txtAppId.Text.Trim());
                packObj["steam_launch_hint"] = "";
                packObj["summary_ar"] = txtSummary.Text.Trim();
                packObj["payload_zip"] = "payload.zip";
                packObj["payload_zip_bytes"] = new FileInfo(zipOut).Length;
                packObj["cover"] = "";
                packObj["added_at"] = DateTime.Now.ToString("o");
                packObj["total_files"] = filesMeta.Count;
                packObj["total_bytes"] = totalBytes;
                packObj["files"] = filesMeta;
                File.WriteAllText(Path.Combine(pDir, "pack.json"), _json.Serialize(packObj), new UTF8Encoding(false));

                dlg.Close();
                ReloadAllPacks(slug);
                AppendLog("تم تسجيل الحزمة يدوياً: " + nEn);
            };
            sp.Children.Add(btnSave);
            dlg.Content = sp;
            dlg.ShowDialog();
        }

        private TextBox AddField(StackPanel sp, string label, string def)
        {
            sp.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = Theme.TextMuted, Margin = new Thickness(0, 2, 0, 3) });
            var tb = new TextBox
            {
                Text = def,
                Height = 32,
                Background = Theme.BgInput,
                Foreground = Theme.TextPrimary,
                BorderBrush = Theme.BorderSubtle,
                Padding = new Thickness(8, 0, 8, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 8)
            };
            sp.Children.Add(tb);
            return tb;
        }

        private void AppendLog(string msg)
        {
            string line = string.Format("[{0:HH:mm:ss}] {1}", DateTime.Now, msg);
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(delegate { AppendLog(msg); }));
                return;
            }
            if (!string.IsNullOrEmpty(_logBox.Text)) _logBox.AppendText(Environment.NewLine);
            _logBox.AppendText(line);
            _logBox.ScrollToEnd();
        }

        private static BitmapImage LoadBitmapSafe(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            try
            {
                if (new FileInfo(path).Length <= 0) return null;
                byte[] bytes = File.ReadAllBytes(path);
                var ms = new MemoryStream(bytes);
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.StreamSource = ms;
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch { return null; }
        }

        private void ApplyAdpDeltaEntry(ZipArchiveEntry entry, string targetRel, string destPath, string vanillaDir, HashSet<string> backedUpSet, string packName)
        {
            using (var zs = entry.Open())
            using (var br = new BinaryReader(zs))
            {
                byte[] magic = br.ReadBytes(4);
                if (magic.Length != 4 || magic[0] != (byte)'A' || magic[1] != (byte)'D' || magic[2] != (byte)'P' || magic[3] != (byte)'1')
                {
                    throw new InvalidDataException("صيغة حزمة دلتا غير صالحة: " + targetRel);
                }
                long origSize = (long)br.ReadUInt64();
                string origSha = BytesToHex(br.ReadBytes(32));
                long newSize = (long)br.ReadUInt64();
                string newSha = BytesToHex(br.ReadBytes(32));
                uint opCount = br.ReadUInt32();

                if (File.Exists(destPath) && new FileInfo(destPath).Length == newSize &&
                    string.Equals(ComputeSha256(destPath), newSha, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                string bakFile = Path.Combine(vanillaDir, targetRel);
                string vanillaSource = null;
                if (File.Exists(bakFile) && new FileInfo(bakFile).Length == origSize &&
                    string.Equals(ComputeSha256(bakFile), origSha, StringComparison.OrdinalIgnoreCase))
                {
                    vanillaSource = bakFile;
                }
                else if (File.Exists(destPath) && new FileInfo(destPath).Length == origSize &&
                    string.Equals(ComputeSha256(destPath), origSha, StringComparison.OrdinalIgnoreCase))
                {
                    Dispatcher.BeginInvoke(new Action(delegate { _lblProgress.Text = "جاري أخذ نسخة أصلية: " + targetRel; }));
                    Directory.CreateDirectory(Path.GetDirectoryName(bakFile));
                    File.Copy(destPath, bakFile, true);
                    backedUpSet.Add(targetRel);
                    vanillaSource = bakFile;
                }

                if (string.IsNullOrEmpty(vanillaSource))
                {
                    throw new InvalidOperationException("ملف اللعبة الأصلي غير مطابق (" + targetRel + "). يُرجى استعادة الملفات الأصلية عبر التحقق من اللعبة في Steam أولاً.");
                }

                string tmpOut = destPath + ".adp.tmp";
                if (File.Exists(tmpOut)) File.Delete(tmpOut);

                byte[] buf = new byte[1048576];
                long written = 0;
                DateTime lastUi = DateTime.MinValue;
                try
                {
                    using (var srcFs = new FileStream(vanillaSource, FileMode.Open, FileAccess.Read, FileShare.Read, 1048576))
                    using (var dstFs = new FileStream(tmpOut, FileMode.Create, FileAccess.Write, FileShare.None, 1048576))
                    using (var sha = SHA256.Create())
                    {
                        for (uint opIdx = 0; opIdx < opCount; opIdx++)
                        {
                            int op = zs.ReadByte();
                            if (op < 0) throw new EndOfStreamException("انتهى تدفق دلتا قبل الأوان: " + targetRel);
                            long rem;
                            bool fromOrig;
                            if (op == 0)
                            {
                                long srcOff = (long)br.ReadUInt64();
                                rem = (long)br.ReadUInt64();
                                srcFs.Seek(srcOff, SeekOrigin.Begin);
                                fromOrig = true;
                            }
                            else if (op == 1)
                            {
                                rem = (long)br.ReadUInt64();
                                fromOrig = false;
                            }
                            else
                            {
                                throw new InvalidDataException("أمر دلتا غير معروف (" + op + ") في: " + targetRel);
                            }

                            while (rem > 0)
                            {
                                int want = (int)Math.Min(buf.Length, rem);
                                int n = fromOrig ? srcFs.Read(buf, 0, want) : zs.Read(buf, 0, want);
                                if (n <= 0) throw new EndOfStreamException("فشلت قراءة البيانات أثناء تركيب: " + targetRel);
                                dstFs.Write(buf, 0, n);
                                sha.TransformBlock(buf, 0, n, null, 0);
                                rem -= n;
                                written += n;

                                if ((DateTime.Now - lastUi).TotalMilliseconds >= 150)
                                {
                                    lastUi = DateTime.Now;
                                    int p = newSize > 0 ? (int)Math.Min(100.0, (written * 100.0) / newSize) : 0;
                                    Dispatcher.BeginInvoke(new Action(delegate
                                    {
                                        _progressBar.Value = p;
                                        _lblProgress.Text = string.Format("جاري تركيب {0}: {1} ({2}%)", packName, targetRel, p);
                                    }));
                                }
                            }
                        }
                        sha.TransformFinalBlock(new byte[0], 0, 0);
                        string actualSha = BytesToHex(sha.Hash);
                        if (written != newSize || !string.Equals(actualSha, newSha, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new InvalidDataException("فشل التحقق من SHA-256 بعد إعادة بناء: " + targetRel);
                        }
                    }

                    if (File.Exists(destPath)) File.Delete(destPath);
                    File.Move(tmpOut, destPath);
                }
                catch
                {
                    try { if (File.Exists(tmpOut)) File.Delete(tmpOut); } catch { }
                    throw;
                }
            }
        }

        private static string BytesToHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++) sb.Append(bytes[i].ToString("x2"));
            return sb.ToString();
        }

        private static string ComputeSha256(string filePath)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(filePath))
            {
                byte[] hash = sha.ComputeHash(fs);
                var sb = new StringBuilder(64);
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
    }

    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
            ServicePointManager.DefaultConnectionLimit = 16;
            var app = new Application();
            app.Run(new MainWindow());
        }
    }
}
