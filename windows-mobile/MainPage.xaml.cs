using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using RedViewW10M.Models;
using RedViewW10M.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.Core;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.Foundation.Metadata;
using Windows.UI.Notifications;
using Windows.Data.Xml.Dom;
using Windows.System;
using Windows.System.Display;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Core;
using Windows.Graphics.Display;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Shapes;

namespace RedViewW10M
{
    public sealed partial class MainPage : Page
    {
        private readonly LocalStoreService _store = new LocalStoreService();
        private readonly RedGifsApiService _api = new RedGifsApiService();

        private ThemePalette _palette = ThemeService.GetPalette("AMOLED Crimson");
        private string _activePivot = "ForYou"; // ForYou, Following, Niches, Creators, Saved, History, Settings, Search
        private string _contextMode = "None";   // None, Search, Creator, Niche
        private string _searchScope = "CLIPS";  // CLIPS, CREATORS, NICHES
        private CancellationTokenSource _suggestCts;
        private List<string> _officialTrendingTags = new List<string>();
        private static readonly string[] PivotOrder = new string[] { "ForYou", "Following", "Images", "Search", "Niches", "Creators", "Saved", "History", "Settings" };
        private string _creatorMediaTab = "g"; // g, i, collections
        private string _creatorCollectionId = "";
        private string _creatorCollectionName = "";
        private string _creatorTagFilter = "";
        private string _nichesSortOrder = "subscribers"; // subscribers, posts, alphabetical_asc
        private string _creatorsSortOrder = "trending"; // trending, views
        private bool _creatorsVerifiedOnly = false;
        private string _searchMediaType = "g"; // g, i, all
        private bool _isManualLandscape = false;
        private List<GifItem> _imgViewerItems = new List<GifItem>();
        private int _imgViewerIndex = 0;
        private string _contextValue = "";
        private string _contextTitle = "";

        // RedGIFs quick filters
        private bool _filterAudioOnly = false;
        private string _filterOrientation = "ALL"; // ALL, VERT, HORIZ
        private bool _filterVerifiedOnly = false;
        private string _filterDuration = "ANY"; // ANY, SHORT, MED, LONG
        private int _nichesPage = 1;
        private int _creatorsPage = 1;
        private bool _isLoadingPlayerMore = false;

        private List<GifItem> _rawItems = new List<GifItem>();
        private List<GifItem> _currentItems = new List<GifItem>();
        private int _currentPage = 1;
        private bool _isLoadingFeed = false;
        private int _feedLoadSeq = 0;
        private CancellationTokenSource _feedLoadCts;
        private bool _isInitialized = false;
        private bool _suppressToggleEvents = false;
        private readonly DisplayRequest _displayRequest = new DisplayRequest();
        private bool _displayRequestActive = false;

        // Metro App Lock state
        private string _appLockMode = "Unlock"; // Unlock, SetNew, ConfirmNew, VerifyChange, VerifyDisable
        private string _pinEntry = "";
        private string _pinFirstEntry = "";
        private DateTimeOffset? _lastBackgroundUtc = null;
        private bool _suppressNextDeactivateLock = false;
        private string _activeLockMethod = "PIN"; // PIN or Pattern
        private List<int> _patternPoints = new List<int>();
        private string _patternFirstEntry = "";
        private bool _isDrawingPattern = false;
        private Point _patternCurrentPointer = new Point(0, 0);
        private Border[] _patternNodeBoxes = new Border[9];
        private Border[] _patternNodeCores = new Border[9];

        // Player state
        private List<GifItem> _playerItems = new List<GifItem>();
        private int _playerIndex = -1;
        private bool _isPlayerOpen = false;
        private bool _isPaused = false;
        private bool _isMuted = false;
        private bool _isUpdatingSlider = false;
        private bool _playerChromeVisible = true;
        private CancellationTokenSource _videoLoadCts;
        private CancellationTokenSource _prefetchCts;
        private IRandomAccessStream _activeMediaStream;
        private string _activePlaybackQuality = "Auto";
        private bool _hasTriedSdFallback = false;
        private bool _hasTriedDirectCacheFallback = false;
        private int _watchSaveCounter = 0;
        private double _playbackRate = 1.0;
        private DispatcherTimer _playerTimer;
        private DispatcherTimer _toastTimer;
        private DispatcherTimer _heartFlashTimer;

        private static readonly string[] SortOrders = new string[] { "trending", "best", "latest", "top7", "top28" };
        private static readonly string[] LayoutModes = new string[] { "Staggered", "Grid", "List", "Fullscreen" };
        private static readonly string[] QualityModes = new string[] { "Auto", "HD", "SD" };
        private static readonly string[] OrientModes = new string[] { "ALL", "VERT", "HORIZ" };
        private static readonly string[] DurationModes = new string[] { "ANY", "SHORT", "MED", "LONG" };

        private static readonly FontFamily Mdl2Font = new FontFamily("Segoe MDL2 Assets");

        public MainPage()
        {
            this.InitializeComponent();
            this.Loaded += MainPage_Loaded;
            this.Unloaded += MainPage_Unloaded;
            this.SizeChanged += MainPage_SizeChanged;
            Application.Current.Suspending += App_Suspending;
            Application.Current.Resuming += App_Resuming;

            _playerTimer = new DispatcherTimer();
            _playerTimer.Interval = TimeSpan.FromMilliseconds(350);
            _playerTimer.Tick += PlayerTimer_Tick;

            _toastTimer = new DispatcherTimer();
            _toastTimer.Interval = TimeSpan.FromSeconds(2.5);
            _toastTimer.Tick += (s, e) =>
            {
                _toastTimer.Stop();
                ToastBorder.Visibility = Visibility.Collapsed;
            };

            _heartFlashTimer = new DispatcherTimer();
            _heartFlashTimer.Interval = TimeSpan.FromMilliseconds(650);
            _heartFlashTimer.Tick += (s, e) =>
            {
                _heartFlashTimer.Stop();
                PlayerHeartFlash.Visibility = Visibility.Collapsed;
            };
        }

        private async void MainPage_Loaded(object sender, RoutedEventArgs e)
        {
            if (_isInitialized) return;
            _isInitialized = true;
            try
            {
                DisplayInformation di = DisplayInformation.GetForCurrentView();
                DisplayInformation.AutoRotationPreferences = DisplayOrientations.None;
                di.OrientationChanged += (s2, e2) =>
                {
                    var t = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                    {
                        ApplyOrientationLayout();
                        if (_isInitialized && (IsFeedPivot(_activePivot) || _contextMode != "None") && !_isPlayerOpen && _currentItems.Count > 0)
                            RenderFeedItems();
                    });
                };
            }
            catch { }
            ApplyOrientationLayout();
            var tSb = UpdateStatusBarAsync(false);
            UpdateLiveTile();

            SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
            try
            {
                Window.Current.Activated += CurrentWindow_Activated;
                Window.Current.VisibilityChanged += CurrentWindow_VisibilityChanged;
            }
            catch { }
            AcquireDisplayKeepAlive();

            var tokenWarmupTask = _api.EnsureTokenAsync();
            await _store.LoadAsync();
            _api.ApiBaseUrl = _store.Data.Settings.ApiBaseUrl;
            _api.CacheLimitMb = _store.Data.Settings.CacheLimitMb;
            _isMuted = _store.Data.Settings.StartMuted;

            string defFeed = _store.Data.Settings.DefaultFeed;
            if (defFeed == "Subscriptions") _activePivot = "Following";
            else if (defFeed == "Favorites") _activePivot = "Saved";
            else _activePivot = "ForYou";

            ApplyTheme(_store.Data.Settings.Theme);
            UpdateTopControlsUI();
            UpdateQuickFilterUI();
            BuildSettingsUI();
            UpdateAppLockDrawerButton();
            InitPatternGridVisuals();
            SyncScreenCapturePolicy();
            if (IsAppLockActive())
            {
                OpenAppLock("Unlock");
            }
            await SwitchPivotAsync(_activePivot, true);
        }

        private void AcquireDisplayKeepAlive()
        {
            if (_displayRequestActive) return;
            try
            {
                _displayRequest.RequestActive();
                _displayRequestActive = true;
            }
            catch { }
        }

        private void ReleaseDisplayKeepAlive()
        {
            if (!_displayRequestActive) return;
            try
            {
                _displayRequest.RequestRelease();
                _displayRequestActive = false;
            }
            catch { }
        }

        private void MainPage_Unloaded(object sender, RoutedEventArgs e)
        {
            ReleaseDisplayKeepAlive();
        }

        private void App_Suspending(object sender, Windows.ApplicationModel.SuspendingEventArgs e)
        {
            ReleaseDisplayKeepAlive();
            HandleAppBackgrounded(true);
        }

        private void App_Resuming(object sender, object e)
        {
            AcquireDisplayKeepAlive();
            HandleAppForegrounded();
        }

        private void CurrentWindow_Activated(object sender, WindowActivatedEventArgs e)
        {
            if (!_isInitialized) return;
            if (e.WindowActivationState == CoreWindowActivationState.Deactivated)
            {
                HandleAppBackgrounded(false);
            }
            else
            {
                HandleAppForegrounded();
            }
        }

        private void CurrentWindow_VisibilityChanged(object sender, VisibilityChangedEventArgs e)
        {
            if (!_isInitialized) return;
            if (!e.Visible)
            {
                HandleAppBackgrounded(true);
            }
            else
            {
                HandleAppForegrounded();
            }
        }

        private void SyncScreenCapturePolicy()
        {
            try
            {
                AppSettings s = _store.Data.Settings;
                bool protect = (s != null && s.PrivacyShieldEnabled) || IsAppLockActive();
                ApplicationView.GetForCurrentView().IsScreenCaptureEnabled = !protect;
            }
            catch { }
        }

        private void HandleAppBackgrounded(bool isFullSuspend)
        {
            if (!_isInitialized) return;
            if (_suppressNextDeactivateLock) return;

            AppSettings s = _store.Data.Settings;
            bool lockActive = IsAppLockActive();
            SyncScreenCapturePolicy();

            if (s.PrivacyShieldEnabled || lockActive)
            {
                try
                {
                    if (_isPlayerOpen)
                    {
                        PlayerMedia.Pause();
                        _isPaused = true;
                        PlayerMedia.Visibility = Visibility.Collapsed;
                        FullscreenOverlay.Visibility = Visibility.Collapsed;
                    }
                    MainContentHost.Visibility = Visibility.Collapsed;
                }
                catch { }
                PrivacyShieldOverlay.Visibility = Visibility.Visible;
                try { PrivacyShieldOverlay.UpdateLayout(); } catch { }
            }

            if (lockActive)
            {
                if (_lastBackgroundUtc == null) _lastBackgroundUtc = DateTimeOffset.UtcNow;
                if (s.AppLockTiming == "Immediate")
                {
                    OpenAppLock("Unlock");
                }
            }
            if (isFullSuspend && _watchSaveCounter > 0)
            {
                _watchSaveCounter = 0;
                var t = _store.SaveAsync();
            }
        }

        private void HandleAppForegrounded()
        {
            if (!_isInitialized) return;
            _suppressNextDeactivateLock = false;
            try
            {
                MainContentHost.Visibility = Visibility.Visible;
                if (_isPlayerOpen)
                {
                    FullscreenOverlay.Visibility = Visibility.Visible;
                    PlayerMedia.Visibility = Visibility.Visible;
                }
            }
            catch { }
            PrivacyShieldOverlay.Visibility = Visibility.Collapsed;
            SyncScreenCapturePolicy();

            AppSettings s = _store.Data.Settings;
            bool lockActive = IsAppLockActive();
            if (!lockActive)
            {
                _lastBackgroundUtc = null;
                return;
            }

            if (AppLockOverlay.Visibility == Visibility.Visible)
            {
                _lastBackgroundUtc = null;
                return;
            }

            double awaySec = _lastBackgroundUtc.HasValue
                ? (DateTimeOffset.UtcNow - _lastBackgroundUtc.Value).TotalSeconds
                : 0;
            _lastBackgroundUtc = null;

            string timing = s.AppLockTiming ?? "Immediate";
            if (timing == "Immediate" ||
                (timing == "1m" && awaySec >= 60) ||
                (timing == "5m" && awaySec >= 300))
            {
                OpenAppLock("Unlock");
            }
        }

        private void MainPage_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            ApplyOrientationLayout();
            if (_isInitialized && (IsFeedPivot(_activePivot) || _contextMode != "None") && !_isPlayerOpen && _currentItems.Count > 0)
            {
                RenderFeedItems();
            }
        }

        private bool IsLandscapeView()
        {
            double w = Window.Current != null ? Window.Current.Bounds.Width : this.ActualWidth;
            double h = Window.Current != null ? Window.Current.Bounds.Height : this.ActualHeight;
            return w > h + 20;
        }

        private void ApplyOrientationLayout()
        {
            try
            {
                bool landscape = IsLandscapeView();
                double pivotFont = landscape ? 22.0 : 36.0;
                TextBlock[] pivots = new TextBlock[]
                {
                    PivotForYouTxt, PivotFollowingTxt, PivotImagesTxt, PivotSearchTxt,
                    PivotNichesTxt, PivotCreatorsTxt, PivotSavedTxt, PivotHistoryTxt, PivotSettingsTxt
                };
                foreach (TextBlock tb in pivots)
                {
                    if (tb != null) tb.FontSize = pivotFont;
                }
                if (BrandBarGrid != null)
                {
                    BrandBarGrid.Margin = landscape ? new Thickness(8, 2, 10, 0) : new Thickness(8, 6, 10, 0);
                }
                if (PlayerRightRail != null)
                {
                    PlayerRightRail.Orientation = landscape ? Orientation.Horizontal : Orientation.Vertical;
                    PlayerRightRail.Margin = landscape ? new Thickness(0, 0, 8, 62) : new Thickness(0, 0, 8, 124);
                }
                if (PlayerRightColA != null)
                {
                    PlayerRightColA.Margin = landscape ? new Thickness(0, 0, 6, 0) : new Thickness(0);
                }
                if (TopRotateIcon != null)
                {
                    TopRotateIcon.Foreground = (_isManualLandscape || landscape)
                        ? _palette.AccentBrush
                        : new SolidColorBrush(Color.FromArgb(255, 180, 180, 194));
                }
            }
            catch { }
        }

        private void ToggleOrientation_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (IsLandscapeView() || _isManualLandscape)
                {
                    _isManualLandscape = false;
                    DisplayInformation.AutoRotationPreferences = DisplayOrientations.None;
                    ShowToast("Auto-rotate enabled");
                }
                else
                {
                    _isManualLandscape = true;
                    DisplayInformation.AutoRotationPreferences = DisplayOrientations.Landscape | DisplayOrientations.LandscapeFlipped;
                    ShowToast("Locked Horizontal — tap again for Auto-Rotate");
                }
                ApplyOrientationLayout();
            }
            catch
            {
                ShowToast("Rotate device for horizontal mode");
            }
        }


        private async Task UpdateStatusBarAsync(bool hideForFullscreen)
        {
            try
            {
                if (ApiInformation.IsTypePresent("Windows.UI.ViewManagement.StatusBar"))
                {
                    Type sbType = Type.GetType("Windows.UI.ViewManagement.StatusBar, Windows, ContentType=WindowsRuntime");
                    if (sbType == null) return;
                    MethodInfo getView = sbType.GetRuntimeMethod("GetForCurrentView", new Type[0]);
                    if (getView == null) return;
                    object sb = getView.Invoke(null, null);
                    if (sb == null) return;
                    if (hideForFullscreen)
                    {
                        MethodInfo hideM = sbType.GetRuntimeMethod("HideAsync", new Type[0]);
                        if (hideM != null)
                        {
                            IAsyncAction act = hideM.Invoke(sb, null) as IAsyncAction;
                            if (act != null) await act;
                        }
                    }
                    else
                    {
                        PropertyInfo bgProp = sbType.GetRuntimeProperty("BackgroundColor");
                        PropertyInfo opProp = sbType.GetRuntimeProperty("BackgroundOpacity");
                        PropertyInfo fgProp = sbType.GetRuntimeProperty("ForegroundColor");
                        if (bgProp != null) bgProp.SetValue(sb, Colors.Black);
                        if (opProp != null) opProp.SetValue(sb, 1.0);
                        if (fgProp != null) fgProp.SetValue(sb, Colors.White);
                        MethodInfo showM = sbType.GetRuntimeMethod("ShowAsync", new Type[0]);
                        if (showM != null)
                        {
                            IAsyncAction act = showM.Invoke(sb, null) as IAsyncAction;
                            if (act != null) await act;
                        }
                    }
                }
            }
            catch { }
        }

        private void UpdateLiveTile()
        {
            try
            {
                TileUpdater updater = TileUpdateManager.CreateTileUpdaterForApplication();
                updater.Clear();
                if (_store == null || _store.Data == null || _store.Data.Settings == null || _store.Data.Settings.PrivacyShieldEnabled)
                    return;

                int savedCount = _store.Data.Favorites != null ? _store.Data.Favorites.Count : 0;
                int followCount = _store.Data.Subscriptions != null ? _store.Data.Subscriptions.Count : 0;
                string xmlStr = "<tile><visual>"
                    + "<binding template='TileMedium' branding='name'>"
                    + "<text hint-style='title'>" + savedCount + "</text>"
                    + "<text hint-style='captionSubtle'>SAVED CLIPS</text>"
                    + "<text hint-style='captionSubtle'>" + followCount + " FOLLOWING</text>"
                    + "</binding>"
                    + "<binding template='TileWide' branding='name'>"
                    + "<text hint-style='subtitle'>REDVIEW METRO</text>"
                    + "<text hint-style='captionSubtle'>" + savedCount + " Saved  •  " + followCount + " Following</text>"
                    + "</binding>"
                    + "</visual></tile>";
                XmlDocument doc = new XmlDocument();
                doc.LoadXml(xmlStr);
                updater.Update(new TileNotification(doc));
            }
            catch { }
        }

        private static bool IsFeedPivot(string p)
        {
            return p == "ForYou" || p == "Following" || p == "Images" || p == "Saved";
        }

        private void OnBackRequested(object sender, BackRequestedEventArgs e)
        {
            if (AppLockOverlay.Visibility == Visibility.Visible)
            {
                if (_appLockMode != "Unlock")
                {
                    CloseAppLock();
                }
                e.Handled = true;
                return;
            }
            if (ImageGalleryOverlay.Visibility == Visibility.Visible)
            {
                CloseImgViewer();
                e.Handled = true;
                return;
            }
            if (SortMenuOverlay.Visibility == Visibility.Visible)
            {
                SortMenuOverlay.Visibility = Visibility.Collapsed;
                e.Handled = true;
                return;
            }
            if (HamburgerDrawerOverlay.Visibility == Visibility.Visible)
            {
                HamburgerDrawerOverlay.Visibility = Visibility.Collapsed;
                e.Handled = true;
                return;
            }
            if (CommandDrawerPanel.Visibility == Visibility.Visible)
            {
                CommandDrawerPanel.Visibility = Visibility.Collapsed;
                e.Handled = true;
                return;
            }
            if (TagsSheetOverlay.Visibility == Visibility.Visible)
            {
                TagsSheetOverlay.Visibility = Visibility.Collapsed;
                e.Handled = true;
                return;
            }
            if (_isPlayerOpen)
            {
                ClosePlayer();
                e.Handled = true;
                return;
            }
            if (_contextMode != "None")
            {
                var t = ExitContextAndReloadAsync();
                e.Handled = true;
                return;
            }
            if (_activePivot != "ForYou")
            {
                var t = SwitchPivotAsync("ForYou", true);
                e.Handled = true;
                return;
            }
        }

        // ==================== METRO THEME ====================
        private void ApplyTheme(string themeName)
        {
            _palette = ThemeService.GetPalette(themeName);
            this.RequestedTheme = _palette.IsLight ? ElementTheme.Light : ElementTheme.Dark;
            this.Background = _palette.BackgroundBrush;
            RootGrid.Background = _palette.BackgroundBrush;
            TopBarBorder.Background = _palette.BackgroundBrush;
            TopBarBorder.BorderBrush = _palette.BorderBrush;
            BottomNavBorder.Background = _palette.SurfaceBrush;
            BottomNavBorder.BorderBrush = _palette.BorderBrush;
            BrandWordmarkTxt.Foreground = _palette.AccentBrush;
            if (BrandMarkBorder != null) BrandMarkBorder.BorderBrush = _palette.AccentBrush;
            if (PlayerSimilarBorder != null) PlayerSimilarBorder.BorderBrush = _palette.AccentBrush;
            if (ImgViewerGalleryBadgeTxt != null) ImgViewerGalleryBadgeTxt.Foreground = _palette.AccentBrush;
            UpdateContextSubTabHighlights();
            UpdateCreatorMediaTabHighlights();
            BrandWordmarkSubTxt.Foreground = _palette.TextPrimaryBrush;
            SortCycleIcon.Foreground = _palette.AccentBrush;
            SortCycleTxt.Foreground = _palette.TextSecondaryBrush;
            LayoutCycleIcon.Foreground = _palette.TextPrimaryBrush;
            LayoutCycleTxt.Foreground = _palette.TextSecondaryBrush;
            RefreshFeedIcon.Foreground = _palette.TextPrimaryBrush;
            RefreshFeedTxt.Foreground = _palette.TextSecondaryBrush;
            MoreDrawerIcon.Foreground = _palette.TextPrimaryBrush;
            LoadMoreBorder.Background = _palette.SurfaceBrush;
            LoadMoreBorder.BorderBrush = _palette.BorderBrush;
            LoadMoreTxt.Foreground = _palette.TextPrimaryBrush;
            CreatorBannerCard.Background = _palette.SurfaceBrush;
            CreatorBannerCard.BorderBrush = _palette.BorderBrush;
            CreatorBannerNameTxt.Foreground = _palette.TextPrimaryBrush;
            CreatorBannerBioTxt.Foreground = _palette.TextSecondaryBrush;
            CreatorStatFollowers.Foreground = _palette.TextPrimaryBrush;
            CreatorStatClips.Foreground = _palette.TextPrimaryBrush;
            CreatorStatViews.Foreground = _palette.TextPrimaryBrush;
            ExploreSearchBtnBorder.Background = _palette.AccentBrush;
            ContextTitleTxt.Foreground = _palette.TextPrimaryBrush;
            ContextSubTxt.Foreground = _palette.TextSecondaryBrush;
            FeedStateTitleTxt.Foreground = _palette.TextPrimaryBrush;
            FeedStateSubTxt.Foreground = _palette.TextSecondaryBrush;
            FeedProgressRing.Foreground = _palette.AccentBrush;
            NichesProgressRing.Foreground = _palette.AccentBrush;
            CreatorsProgressRing.Foreground = _palette.AccentBrush;
            PlayerProgressRing.Foreground = _palette.AccentBrush;
            ToastBorder.Background = _palette.AccentBrush;
            AppLockOverlay.Background = _palette.BackgroundBrush;
            PrivacyShieldOverlay.Background = _palette.BackgroundBrush;
            PinDot0.Background = _palette.AccentBrush;
            PinDot1.Background = _palette.AccentBrush;
            PinDot2.Background = _palette.AccentBrush;
            PinDot3.Background = _palette.AccentBrush;

            UpdatePivotHighlights();
            UpdateBottomNavHighlights();
            UpdateQuickFilterUI();
            if ((IsFeedPivot(_activePivot) || _contextMode != "None") && _currentItems.Count > 0) RenderFeedItems();
            if (_activePivot == "History") RenderHistory();
            if (_activePivot == "Settings") BuildSettingsUI();
        }

        private void ShowToast(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return;
            ToastTxt.Text = msg.ToUpperInvariant();
            ToastBorder.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        // ==================== METRO PIVOT & COMMAND BAR ====================
        private async Task SwitchPivotAsync(string pivot, bool reloadFeed)
        {
            CommandDrawerPanel.Visibility = Visibility.Collapsed;
            _activePivot = pivot;
            if (!IsFeedPivot(pivot))
            {
                _contextMode = "None";
                _contextValue = "";
            }

            bool showFeed = IsFeedPivot(pivot) || _contextMode != "None";
            FeedViewContainer.Visibility = showFeed ? Visibility.Visible : Visibility.Collapsed;
            SearchViewContainer.Visibility = pivot == "Search" ? Visibility.Visible : Visibility.Collapsed;
            NichesViewContainer.Visibility = pivot == "Niches" ? Visibility.Visible : Visibility.Collapsed;
            CreatorsViewContainer.Visibility = pivot == "Creators" ? Visibility.Visible : Visibility.Collapsed;
            HistoryViewContainer.Visibility = pivot == "History" ? Visibility.Visible : Visibility.Collapsed;
            SettingsViewContainer.Visibility = pivot == "Settings" ? Visibility.Visible : Visibility.Collapsed;

            PivotStripScroll.Visibility = _contextMode == "None" ? Visibility.Visible : Visibility.Collapsed;
            ContextHeader.Visibility = _contextMode != "None" ? Visibility.Visible : Visibility.Collapsed;
            CreatorBannerCard.Visibility = _contextMode == "Creator" ? Visibility.Visible : Visibility.Collapsed;
            NicheBannerCard.Visibility = _contextMode == "Niche" ? Visibility.Visible : Visibility.Collapsed;
            TagStripScroll.Visibility = showFeed ? Visibility.Visible : Visibility.Collapsed;

            UpdatePivotHighlights();
            UpdateBottomNavHighlights();
            UpdateTopControlsUI();

            ScrollActivePivotIntoView(pivot);

            if (pivot == "Search")
            {
                RenderRecentSearches();
                if (_officialTrendingTags.Count == 0)
                {
                    var tTags = LoadTrendingTagsAsync(false);
                }
            }
            else if (pivot == "Niches")
            {
                if (NichesListPanel.Children.Count == 0) await LoadNichesAsync();
            }
            else if (pivot == "Creators")
            {
                if (CreatorsListPanel.Children.Count == 0) await LoadCreatorsAsync();
            }
            else if (pivot == "History")
            {
                RenderHistory();
            }
            else if (pivot == "Settings")
            {
                BuildSettingsUI();
            }
            else if (reloadFeed)
            {
                await LoadFeedAsync(true);
            }
        }

        private void ScrollActivePivotIntoView(string pivot)
        {
            try
            {
                int idx = Array.IndexOf(PivotOrder, pivot);
                if (idx >= 0 && PivotStripScroll != null)
                {
                    double targetX = Math.Max(0, idx * 105.0 - 12.0);
                    PivotStripScroll.ChangeView(targetX, null, null, false);
                }
            }
            catch { }
        }

        private async void MainContentHost_ManipulationCompleted(object sender, ManipulationCompletedRoutedEventArgs e)
        {
            if (_isPlayerOpen || _contextMode != "None" || AppLockOverlay.Visibility == Visibility.Visible) return;
            double dx = e.Cumulative.Translation.X;
            double dy = e.Cumulative.Translation.Y;
            if (Math.Abs(dx) < 68 || Math.Abs(dx) < Math.Abs(dy) * 1.45) return;

            int idx = Array.IndexOf(PivotOrder, _activePivot);
            if (idx < 0) return;
            int nextIdx = dx < 0 ? (idx + 1) : (idx - 1);
            if (nextIdx < 0 || nextIdx >= PivotOrder.Length) return;
            string nextPivot = PivotOrder[nextIdx];
            bool reload = IsFeedPivot(nextPivot);
            await SwitchPivotAsync(nextPivot, reload);
        }

        private void UpdatePivotHighlights()
        {
            SetPivotItem(PivotForYouTxt, PivotForYouBar, _activePivot == "ForYou");
            SetPivotItem(PivotFollowingTxt, PivotFollowingBar, _activePivot == "Following");
            SetPivotItem(PivotImagesTxt, PivotImagesBar, _activePivot == "Images");
            SetPivotItem(PivotSearchTxt, PivotSearchBar, _activePivot == "Search");
            SetPivotItem(PivotNichesTxt, PivotNichesBar, _activePivot == "Niches");
            SetPivotItem(PivotCreatorsTxt, PivotCreatorsBar, _activePivot == "Creators");
            SetPivotItem(PivotSavedTxt, PivotSavedBar, _activePivot == "Saved");
            SetPivotItem(PivotHistoryTxt, PivotHistoryBar, _activePivot == "History");
            SetPivotItem(PivotSettingsTxt, PivotSettingsBar, _activePivot == "Settings");
        }

        private void SetPivotItem(TextBlock txt, Border bar, bool active)
        {
            txt.Foreground = active ? _palette.TextPrimaryBrush : _palette.TextSecondaryBrush;
            txt.FontWeight = active ? Windows.UI.Text.FontWeights.Light : Windows.UI.Text.FontWeights.ExtraLight;
            bar.Background = active ? _palette.AccentBrush : new SolidColorBrush(Colors.Transparent);
        }

        private void UpdateBottomNavHighlights()
        {
            bool noContext = _contextMode == "None";
            bool searchActive = _contextMode == "Search" || (noContext && _activePivot == "Search");
            NavSearchIcon.Foreground = searchActive ? _palette.AccentBrush : _palette.TextPrimaryBrush;
            NavSearchTxt.Foreground = searchActive ? _palette.TextPrimaryBrush : _palette.TextSecondaryBrush;
            NavSearchLine.Background = searchActive ? _palette.AccentBrush : new SolidColorBrush(Colors.Transparent);

            SetDrawerItem(DrawerForYouTxt, DrawerForYouBar, noContext && _activePivot == "ForYou");
            SetDrawerItem(DrawerFollowingTxt, DrawerFollowingBar, noContext && _activePivot == "Following");
            SetDrawerItem(DrawerImagesTxt, DrawerImagesBar, noContext && _activePivot == "Images");
            SetDrawerItem(DrawerNichesTxt, DrawerNichesBar, _contextMode == "Niche" || (noContext && _activePivot == "Niches"));
            SetDrawerItem(DrawerCreatorsTxt, DrawerCreatorsBar, _contextMode == "Creator" || (noContext && _activePivot == "Creators"));
            SetDrawerItem(DrawerSavedTxt, DrawerSavedBar, noContext && _activePivot == "Saved");
            SetDrawerItem(DrawerHistoryTxt, DrawerHistoryBar, noContext && _activePivot == "History");
            SetDrawerItem(DrawerSettingsTxt, DrawerSettingsBar, noContext && _activePivot == "Settings");
        }

        private void SetDrawerItem(TextBlock txt, Border bar, bool active)
        {
            txt.Foreground = active ? _palette.TextPrimaryBrush : _palette.TextSecondaryBrush;
            bar.Background = active ? _palette.AccentBrush : new SolidColorBrush(Colors.Transparent);
        }

        private void CommandDrawerToggle_Click(object sender, RoutedEventArgs e)
        {
            CommandDrawerPanel.Visibility = CommandDrawerPanel.Visibility == Visibility.Visible
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        private void UpdateTopControlsUI()
        {
            AppSettings s = _store.Data.Settings;
            string layoutLabel = s.LayoutMode == "Staggered" ? "masonry" : (s.LayoutMode == "Fullscreen" ? "feed" : s.LayoutMode.ToLowerInvariant());
            if (s.LayoutMode == "Grid" || s.LayoutMode == "Staggered")
                layoutLabel += " " + s.GridColumns + "c";
            LayoutCycleTxt.Text = layoutLabel;

            string sortLbl = (_contextMode == "None" && _activePivot == "Saved")
                ? (s.RandomizeFavorites ? "SHUFFLE" : "SAVED")
                : FormatSortLabel(s.SortOrder);
            SortCycleTxt.Text = sortLbl.ToLowerInvariant();
            if (SortFilterTxt != null) SortFilterTxt.Text = sortLbl;
            if (SortFilterBorder != null) SortFilterBorder.Background = _palette.AccentBrush;
        }

        private void UpdateQuickFilterUI()
        {
            SolidColorBrush transparent = new SolidColorBrush(Colors.Transparent);
            SolidColorBrush white = new SolidColorBrush(Colors.White);

            AudioFilterBorder.Background = _filterAudioOnly ? _palette.AccentBrush : transparent;
            AudioFilterBorder.BorderBrush = _filterAudioOnly ? _palette.AccentBrush : transparent;
            AudioFilterTxt.Foreground = _filterAudioOnly ? white : _palette.TextSecondaryBrush;
            AudioFilterTxt.Text = _filterAudioOnly ? "SOUND ON" : "SOUND";

            bool orientActive = _filterOrientation != "ALL";
            OrientFilterBorder.Background = orientActive ? _palette.AccentBrush : transparent;
            OrientFilterBorder.BorderBrush = orientActive ? _palette.AccentBrush : transparent;
            OrientFilterTxt.Foreground = orientActive ? white : _palette.TextSecondaryBrush;
            OrientFilterTxt.Text = _filterOrientation;

            VerifiedFilterBorder.Background = _filterVerifiedOnly ? _palette.AccentBrush : transparent;
            VerifiedFilterBorder.BorderBrush = _filterVerifiedOnly ? _palette.AccentBrush : transparent;
            VerifiedFilterTxt.Foreground = _filterVerifiedOnly ? white : _palette.TextSecondaryBrush;
            VerifiedFilterTxt.Text = _filterVerifiedOnly ? "VERIFIED ON" : "VERIFIED";

            bool durActive = _filterDuration != "ANY";
            DurationFilterBorder.Background = durActive ? _palette.AccentBrush : transparent;
            DurationFilterBorder.BorderBrush = durActive ? _palette.AccentBrush : transparent;
            DurationFilterTxt.Foreground = durActive ? white : _palette.TextSecondaryBrush;
            DurationFilterTxt.Text = _filterDuration == "SHORT" ? "<15S" : (_filterDuration == "MED" ? "15-60S" : (_filterDuration == "LONG" ? "60S+" : "ANY LEN"));
        }

        private static string FormatSortLabel(string order)
        {
            switch ((order ?? "").ToLowerInvariant())
            {
                case "latest": return "LATEST";
                case "top7": return "TOP 7D";
                case "top28": return "TOP 28D";
                case "top":
                case "best": return "TOP ALL";
                default: return "TRENDING";
            }
        }

        private async void PivotForYou_Click(object sender, RoutedEventArgs e) { _contextMode = "None"; await SwitchPivotAsync("ForYou", true); }
        private async void PivotFollowing_Click(object sender, RoutedEventArgs e) { _contextMode = "None"; await SwitchPivotAsync("Following", true); }
        private async void PivotImages_Click(object sender, RoutedEventArgs e) { _contextMode = "None"; await SwitchPivotAsync("Images", true); }
        private async void PivotSearch_Click(object sender, RoutedEventArgs e) { await SwitchPivotAsync("Search", false); }
        private async void PivotNiches_Click(object sender, RoutedEventArgs e) { await SwitchPivotAsync("Niches", false); }
        private async void PivotCreators_Click(object sender, RoutedEventArgs e) { await SwitchPivotAsync("Creators", false); }
        private async void PivotSaved_Click(object sender, RoutedEventArgs e) { _contextMode = "None"; await SwitchPivotAsync("Saved", true); }
        private async void PivotHistory_Click(object sender, RoutedEventArgs e) { await SwitchPivotAsync("History", false); }
        private async void PivotSettings_Click(object sender, RoutedEventArgs e) { await SwitchPivotAsync("Settings", false); }

        private async void NavForYou_Click(object sender, RoutedEventArgs e) { _contextMode = "None"; await SwitchPivotAsync("ForYou", true); }
        private async void NavSearch_Click(object sender, RoutedEventArgs e) { await SwitchPivotAsync("Search", false); }
        private async void NavNiches_Click(object sender, RoutedEventArgs e) { await SwitchPivotAsync("Niches", false); }
        private async void NavCreators_Click(object sender, RoutedEventArgs e) { await SwitchPivotAsync("Creators", false); }
        private async void NavSaved_Click(object sender, RoutedEventArgs e) { _contextMode = "None"; await SwitchPivotAsync("Saved", true); }

        private void ToggleAudioOnly_Click(object sender, RoutedEventArgs e)
        {
            _filterAudioOnly = !_filterAudioOnly;
            UpdateQuickFilterUI();
            ApplyClientFiltersAndRender();
        }

        private void CycleOrientation_Click(object sender, RoutedEventArgs e)
        {
            int idx = Array.IndexOf(OrientModes, _filterOrientation);
            _filterOrientation = OrientModes[(idx + 1) % OrientModes.Length];
            UpdateQuickFilterUI();
            ApplyClientFiltersAndRender();
        }

        private void ToggleVerifiedOnly_Click(object sender, RoutedEventArgs e)
        {
            _filterVerifiedOnly = !_filterVerifiedOnly;
            UpdateQuickFilterUI();
            ApplyClientFiltersAndRender();
        }

        private void CycleDuration_Click(object sender, RoutedEventArgs e)
        {
            int idx = Array.IndexOf(DurationModes, _filterDuration);
            _filterDuration = DurationModes[(idx + 1) % DurationModes.Length];
            UpdateQuickFilterUI();
            ApplyClientFiltersAndRender();
        }

        private void FeedScrollViewer_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
        {
            if (e.IsIntermediate || _isLoadingFeed || _isPlayerOpen) return;
            if (LoadMoreBtn.Visibility != Visibility.Visible) return;
            if (FeedScrollViewer.ScrollableHeight > 200 &&
                FeedScrollViewer.VerticalOffset >= FeedScrollViewer.ScrollableHeight - 180)
            {
                var t = LoadFeedAsync(false);
            }
        }

        private async void LayoutCycle_Click(object sender, RoutedEventArgs e)
        {
            AppSettings s = _store.Data.Settings;
            int idx = Array.IndexOf(LayoutModes, s.LayoutMode);
            s.LayoutMode = LayoutModes[(idx + 1) % LayoutModes.Length];
            UpdateTopControlsUI();
            await _store.SaveAsync();

            if (s.LayoutMode == "Fullscreen" && _currentItems.Count > 0)
            {
                OpenPlayer(_currentItems, 0);
            }
            else if (IsFeedPivot(_activePivot) || _contextMode != "None")
            {
                RenderFeedItems();
            }
        }

        private async void SortCycle_Click(object sender, RoutedEventArgs e)
        {
            AppSettings s = _store.Data.Settings;
            if (_contextMode == "None" && _activePivot == "Saved")
            {
                s.RandomizeFavorites = !s.RandomizeFavorites;
                UpdateTopControlsUI();
                await _store.SaveAsync();
                await LoadFeedAsync(true);
                return;
            }

            CommandDrawerPanel.Visibility = Visibility.Collapsed;
            HamburgerDrawerOverlay.Visibility = Visibility.Collapsed;
            SortMenuOverlay.Visibility = SortMenuOverlay.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        }

        private void SortMenuBackdrop_Tapped(object sender, TappedRoutedEventArgs e)
        {
            SortMenuOverlay.Visibility = Visibility.Collapsed;
        }

        private async void SortMenuPick_Click(object sender, RoutedEventArgs e)
        {
            SortMenuOverlay.Visibility = Visibility.Collapsed;
            Button btn = sender as Button;
            string next = btn != null ? (btn.Tag as string) : "trending";
            if (string.IsNullOrEmpty(next)) next = "trending";
            _store.Data.Settings.SortOrder = next;
            await _store.SaveAsync();
            UpdateTopControlsUI();
            UpdateContextSubTabHighlights();
            ShowToast("Sort: " + FormatSortLabel(next));
            if (IsFeedPivot(_activePivot) || _contextMode != "None")
            {
                await LoadFeedAsync(true);
            }
        }

        private void HamburgerMenu_Click(object sender, RoutedEventArgs e)
        {
            CommandDrawerPanel.Visibility = Visibility.Collapsed;
            SortMenuOverlay.Visibility = Visibility.Collapsed;
            HamburgerDrawerOverlay.Visibility = HamburgerDrawerOverlay.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        }

        private void HamburgerClose_Click(object sender, RoutedEventArgs e)
        {
            HamburgerDrawerOverlay.Visibility = Visibility.Collapsed;
        }

        private void HamburgerBackdrop_Tapped(object sender, TappedRoutedEventArgs e)
        {
            HamburgerDrawerOverlay.Visibility = Visibility.Collapsed;
        }

        private async void HamNavFeed_Click(object sender, RoutedEventArgs e)
        {
            HamburgerDrawerOverlay.Visibility = Visibility.Collapsed;
            Button btn = sender as Button;
            string raw = btn != null ? (btn.Tag as string) : "ForYou|trending";
            string[] parts = (raw ?? "ForYou|trending").Split('|');
            string pivot = parts.Length > 0 ? parts[0] : "ForYou";
            string sort = parts.Length > 1 ? parts[1] : "trending";
            _contextMode = "None";
            _store.Data.Settings.SortOrder = sort;
            await _store.SaveAsync();
            UpdateTopControlsUI();
            await SwitchPivotAsync(pivot, true);
        }

        private async void HamNavPivot_Click(object sender, RoutedEventArgs e)
        {
            HamburgerDrawerOverlay.Visibility = Visibility.Collapsed;
            Button btn = sender as Button;
            string pivot = btn != null ? (btn.Tag as string) : "ForYou";
            if (string.IsNullOrEmpty(pivot)) pivot = "ForYou";
            if (pivot == "ForYou" || pivot == "Following" || pivot == "Saved") _contextMode = "None";
            bool reload = pivot == "ForYou" || pivot == "Following" || pivot == "Saved";
            await SwitchPivotAsync(pivot, reload);
        }

        private async void ContextSubTab_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            string sort = btn != null ? (btn.Tag as string) : "trending";
            if (string.IsNullOrEmpty(sort)) sort = "trending";
            _store.Data.Settings.SortOrder = sort;
            await _store.SaveAsync();
            UpdateTopControlsUI();
            UpdateContextSubTabHighlights();
            await LoadFeedAsync(true);
        }

        private void UpdateContextSubTabHighlights()
        {
            string ord = (_store.Data.Settings.SortOrder ?? "trending").ToLowerInvariant();
            bool isLatest = ord == "latest" || ord == "new";
            bool isOldest = ord == "oldest" || ord == "old";
            bool isTop = ord == "best" || ord == "top" || ord == "top7" || ord == "top28";
            bool isTrending = !isLatest && !isTop && !isOldest;

            SolidColorBrush accent = _palette.AccentBrush;
            SolidColorBrush trans = new SolidColorBrush(Colors.Transparent);
            SolidColorBrush activeTxt = new SolidColorBrush(Colors.White);
            SolidColorBrush dimTxt = new SolidColorBrush(Color.FromArgb(255, 122, 122, 134));

            CreatorTabLatestBar.BorderBrush = isLatest ? accent : trans;
            CreatorTabLatestTxt.Foreground = isLatest ? activeTxt : dimTxt;
            CreatorTabTrendingBar.BorderBrush = isTrending ? accent : trans;
            CreatorTabTrendingTxt.Foreground = isTrending ? activeTxt : dimTxt;
            CreatorTabTopBar.BorderBrush = isTop ? accent : trans;
            CreatorTabTopTxt.Foreground = isTop ? activeTxt : dimTxt;
            CreatorTabOldestBar.BorderBrush = isOldest ? accent : trans;
            CreatorTabOldestTxt.Foreground = isOldest ? activeTxt : dimTxt;

            bool isHot = ord == "hot";
            bool isNicheTrending = !isLatest && !isTop && !isHot;
            NicheTabTrendingBar.BorderBrush = isNicheTrending ? accent : trans;
            NicheTabTrendingTxt.Foreground = isNicheTrending ? activeTxt : dimTxt;
            NicheTabHotBar.BorderBrush = isHot ? accent : trans;
            NicheTabHotTxt.Foreground = isHot ? activeTxt : dimTxt;
            NicheTabTopBar.BorderBrush = isTop ? accent : trans;
            NicheTabTopTxt.Foreground = isTop ? activeTxt : dimTxt;
            NicheTabLatestBar.BorderBrush = isLatest ? accent : trans;
            NicheTabLatestTxt.Foreground = isLatest ? activeTxt : dimTxt;
            NicheTabOldestBar.BorderBrush = isOldest ? accent : trans;
            NicheTabOldestTxt.Foreground = isOldest ? activeTxt : dimTxt;
        }

        private void UpdateCreatorMediaTabHighlights()
        {
            SolidColorBrush accent = _palette.AccentBrush;
            SolidColorBrush trans = new SolidColorBrush(Colors.Transparent);
            SolidColorBrush activeTxt = new SolidColorBrush(Colors.White);
            SolidColorBrush dimTxt = new SolidColorBrush(Color.FromArgb(255, 122, 122, 134));

            bool isGifs = _creatorMediaTab == "g";
            bool isImgs = _creatorMediaTab == "i";
            bool isCols = _creatorMediaTab == "collections";

            CreatorMediaGifsBar.BorderBrush = isGifs ? accent : trans;
            CreatorMediaGifsTxt.Foreground = isGifs ? activeTxt : dimTxt;
            CreatorMediaImagesBar.BorderBrush = isImgs ? accent : trans;
            CreatorMediaImagesTxt.Foreground = isImgs ? activeTxt : dimTxt;
            CreatorMediaColsBar.BorderBrush = isCols ? accent : trans;
            CreatorMediaColsTxt.Foreground = isCols ? activeTxt : dimTxt;

            CreatorSortTabsRow.Visibility = isCols ? Visibility.Collapsed : Visibility.Visible;
            CreatorCollectionsPanel.Visibility = isCols ? Visibility.Visible : Visibility.Collapsed;
            FeedItemsHost.Visibility = isCols ? Visibility.Collapsed : Visibility.Visible;
            if (isCols) LoadMoreBtn.Visibility = Visibility.Collapsed;
        }

        private async void CreatorMediaTab_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            string tab = btn != null ? (btn.Tag as string) : "g";
            if (string.IsNullOrEmpty(tab)) tab = "g";
            _creatorMediaTab = tab;
            _creatorCollectionId = "";
            _creatorCollectionName = "";
            _creatorTagFilter = "";
            UpdateCreatorMediaTabHighlights();

            if (tab == "collections")
            {
                await LoadCreatorCollectionsUIAsync(_contextValue);
            }
            else
            {
                await LoadFeedAsync(true);
            }
        }

        private async Task LoadCreatorCollectionsUIAsync(string userName)
        {
            CreatorCollectionsPanel.Children.Clear();
            CreatorCollectionsPanel.Children.Add(new TextBlock
            {
                Text = "LOADING COLLECTIONS...",
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 140, 140, 152)),
                Margin = new Thickness(0, 6, 0, 6)
            });

            List<CollectionItem> cols = await _api.GetCreatorCollectionsAsync(userName);
            CreatorCollectionsPanel.Children.Clear();

            if (cols.Count == 0)
            {
                CreatorCollectionsPanel.Children.Add(new TextBlock
                {
                    Text = "No public collections for @" + userName,
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 140, 140, 152)),
                    Margin = new Thickness(0, 6, 0, 6)
                });
                return;
            }

            foreach (CollectionItem col in cols)
            {
                CollectionItem captured = col;
                Button b = new Button
                {
                    Background = new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(0),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Margin = new Thickness(0, 0, 0, 6)
                };
                Border card = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(255, 18, 18, 22)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(255, 38, 38, 48)),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(10, 8, 10, 8)
                };
                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                StackPanel sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = captured.FolderName, FontSize = 13, FontWeight = Windows.UI.Text.FontWeights.SemiBold, Foreground = new SolidColorBrush(Colors.White) });
                sp.Children.Add(new TextBlock { Text = captured.GifsCount + " ITEMS", FontSize = 9, Foreground = _palette.AccentBrush, Margin = new Thickness(0, 2, 0, 0) });
                Grid.SetColumn(sp, 0);
                g.Children.Add(sp);
                TextBlock chevron = new TextBlock { Text = "\uE76C", FontFamily = Mdl2Font, FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(255, 160, 160, 174)), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(chevron, 1);
                g.Children.Add(chevron);
                card.Child = g;
                b.Content = card;
                b.Click += async (s2, e2) =>
                {
                    _creatorCollectionId = captured.FolderId;
                    _creatorCollectionName = captured.FolderName;
                    _creatorMediaTab = "g";
                    CreatorCollectionsPanel.Visibility = Visibility.Collapsed;
                    FeedItemsHost.Visibility = Visibility.Visible;
                    ContextTitleTxt.Text = captured.FolderName;
                    ContextSubTxt.Text = "COLLECTION BY @" + captured.UserName;
                    await LoadFeedAsync(true);
                };
                CreatorCollectionsPanel.Children.Add(b);
            }
        }

        private void RenderCreatorTagCloud(List<GifItem> items)
        {
            CreatorTagCloudPanel.Children.Clear();
            if (_contextMode != "Creator" || items == null || items.Count == 0)
            {
                CreatorTagCloudScroll.Visibility = Visibility.Collapsed;
                return;
            }
            Dictionary<string, int> freq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (GifItem g in items)
            {
                if (g.Tags == null) continue;
                foreach (string t in g.Tags)
                {
                    if (string.IsNullOrWhiteSpace(t)) continue;
                    string k = t.Trim();
                    freq[k] = freq.ContainsKey(k) ? freq[k] + 1 : 1;
                }
            }
            List<string> topTags = freq.OrderByDescending(kv => kv.Value).Take(14).Select(kv => kv.Key).ToList();
            if (topTags.Count == 0)
            {
                CreatorTagCloudScroll.Visibility = Visibility.Collapsed;
                return;
            }

            if (!string.IsNullOrEmpty(_creatorTagFilter))
            {
                Button clr = new Button { Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0), Padding = new Thickness(0), Margin = new Thickness(0, 0, 6, 0) };
                clr.Content = new Border
                {
                    Background = _palette.AccentBrush,
                    Padding = new Thickness(8, 3, 8, 3),
                    Child = new TextBlock { Text = "CLEAR #" + _creatorTagFilter.ToUpperInvariant(), FontSize = 9, FontWeight = Windows.UI.Text.FontWeights.Bold, Foreground = new SolidColorBrush(Colors.White) }
                };
                clr.Click += (s, e) => { _creatorTagFilter = ""; ApplyClientFiltersAndRender(); RenderCreatorTagCloud(_rawItems); };
                CreatorTagCloudPanel.Children.Add(clr);
            }

            foreach (string tag in topTags)
            {
                string captured = tag;
                bool active = string.Equals(_creatorTagFilter, captured, StringComparison.OrdinalIgnoreCase);
                Button b = new Button { Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0), Padding = new Thickness(0), Margin = new Thickness(0, 0, 6, 0) };
                b.Content = new Border
                {
                    Background = active ? _palette.AccentBrush : new SolidColorBrush(Color.FromArgb(255, 22, 22, 28)),
                    BorderBrush = active ? _palette.AccentBrush : new SolidColorBrush(Color.FromArgb(255, 42, 42, 54)),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(8, 3, 8, 3),
                    Child = new TextBlock { Text = "#" + captured.ToUpperInvariant(), FontSize = 9, FontWeight = active ? Windows.UI.Text.FontWeights.Bold : Windows.UI.Text.FontWeights.SemiBold, Foreground = new SolidColorBrush(Colors.White) }
                };
                b.Click += (s, e) =>
                {
                    _creatorTagFilter = active ? "" : captured;
                    ApplyClientFiltersAndRender();
                    RenderCreatorTagCloud(_rawItems);
                };
                CreatorTagCloudPanel.Children.Add(b);
            }
            CreatorTagCloudScroll.Visibility = Visibility.Visible;
        }

        private async void SearchMediaType_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            string mt = btn != null ? (btn.Tag as string) : "g";
            if (string.IsNullOrEmpty(mt)) mt = "g";
            _searchMediaType = mt;
            SolidColorBrush accent = _palette.AccentBrush;
            SolidColorBrush darkBg = new SolidColorBrush(Color.FromArgb(255, 18, 18, 22));
            SolidColorBrush darkBorder = new SolidColorBrush(Color.FromArgb(255, 42, 42, 52));
            SolidColorBrush white = new SolidColorBrush(Colors.White);
            SolidColorBrush dim = new SolidColorBrush(Color.FromArgb(255, 180, 180, 194));

            SearchTypeGifsBorder.Background = mt == "g" ? accent : darkBg;
            SearchTypeGifsBorder.BorderBrush = mt == "g" ? accent : darkBorder;
            SearchTypeGifsTxt.Foreground = mt == "g" ? white : dim;

            SearchTypeImagesBorder.Background = mt == "i" ? accent : darkBg;
            SearchTypeImagesBorder.BorderBrush = mt == "i" ? accent : darkBorder;
            SearchTypeImagesTxt.Foreground = mt == "i" ? white : dim;

            SearchTypeAllBorder.Background = mt == "all" ? accent : darkBg;
            SearchTypeAllBorder.BorderBrush = mt == "all" ? accent : darkBorder;
            SearchTypeAllTxt.Foreground = mt == "all" ? white : dim;

            await Task.CompletedTask;
        }

        private async void NichesSort_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            string ord = btn != null ? (btn.Tag as string) : "subscribers";
            if (string.IsNullOrEmpty(ord)) ord = "subscribers";
            _nichesSortOrder = ord;
            SolidColorBrush accent = _palette.AccentBrush;
            SolidColorBrush trans = new SolidColorBrush(Colors.Transparent);
            SolidColorBrush white = new SolidColorBrush(Colors.White);
            SolidColorBrush dim = new SolidColorBrush(Color.FromArgb(255, 122, 122, 134));

            NichesSortPopBar.BorderBrush = ord == "subscribers" ? accent : trans;
            NichesSortPopTxt.Foreground = ord == "subscribers" ? white : dim;
            NichesSortPostsBar.BorderBrush = ord == "posts" ? accent : trans;
            NichesSortPostsTxt.Foreground = ord == "posts" ? white : dim;
            NichesSortAZBar.BorderBrush = ord == "alphabetical_asc" ? accent : trans;
            NichesSortAZTxt.Foreground = ord == "alphabetical_asc" ? white : dim;

            await LoadNichesAsync(true);
        }

        private async void CreatorsSort_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            string ord = btn != null ? (btn.Tag as string) : "trending";
            if (string.IsNullOrEmpty(ord)) ord = "trending";
            _creatorsSortOrder = ord;
            SolidColorBrush accent = _palette.AccentBrush;
            SolidColorBrush trans = new SolidColorBrush(Colors.Transparent);
            SolidColorBrush white = new SolidColorBrush(Colors.White);
            SolidColorBrush dim = new SolidColorBrush(Color.FromArgb(255, 122, 122, 134));

            CreatorsSortTrendBar.BorderBrush = ord == "trending" ? accent : trans;
            CreatorsSortTrendTxt.Foreground = ord == "trending" ? white : dim;
            CreatorsSortViewsBar.BorderBrush = ord == "views" ? accent : trans;
            CreatorsSortViewsTxt.Foreground = ord == "views" ? white : dim;

            await LoadCreatorsAsync(true);
        }

        private async void CreatorsVerifiedToggle_Click(object sender, RoutedEventArgs e)
        {
            _creatorsVerifiedOnly = !_creatorsVerifiedOnly;
            CreatorsVerifiedBorder.Background = _creatorsVerifiedOnly
                ? _palette.AccentBrush
                : new SolidColorBrush(Color.FromArgb(255, 18, 18, 22));
            CreatorsVerifiedBorder.BorderBrush = _creatorsVerifiedOnly
                ? _palette.AccentBrush
                : new SolidColorBrush(Color.FromArgb(255, 42, 42, 52));
            CreatorsVerifiedTxt.Foreground = _creatorsVerifiedOnly
                ? new SolidColorBrush(Colors.White)
                : new SolidColorBrush(Color.FromArgb(255, 180, 180, 194));
            await LoadCreatorsAsync(true);
        }

        private void PlayerCycleSpeed_Click(object sender, RoutedEventArgs e)
        {
            double[] speeds = new double[] { 1.0, 1.5, 2.0, 0.5 };
            int idx = 0;
            for (int i = 0; i < speeds.Length; i++)
            {
                if (Math.Abs(speeds[i] - _playbackRate) < 0.05) { idx = i; break; }
            }
            _playbackRate = speeds[(idx + 1) % speeds.Length];
            PlayerSpeedTxt.Text = _playbackRate.ToString("0.0") + "x";
            try { PlayerMedia.PlaybackRate = _playbackRate; } catch { }
            ShowToast("Speed: " + PlayerSpeedTxt.Text);
        }

        private async void RefreshFeed_Click(object sender, RoutedEventArgs e)
        {
            if (_activePivot == "Niches") await LoadNichesAsync();
            else if (_activePivot == "Creators") await LoadCreatorsAsync();
            else await LoadFeedAsync(true);
        }

        private async void LoadMore_Click(object sender, RoutedEventArgs e)
        {
            await LoadFeedAsync(false);
        }

        private async void ClearHistory_Click(object sender, RoutedEventArgs e)
        {
            _store.Data.WatchHistory.Clear();
            await _store.SaveAsync();
            RenderHistory();
            ShowToast("Watch history cleared");
        }

        // ==================== TRENDING TAG STRIP ====================
        private void RebuildTrendingTagStrip()
        {
            TagStripPanel.Children.Clear();
            if (_rawItems.Count == 0) return;

            Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (GifItem g in _rawItems)
            {
                if (g.Tags == null) continue;
                foreach (string t in g.Tags)
                {
                    if (string.IsNullOrWhiteSpace(t)) continue;
                    string clean = t.Trim();
                    if (counts.ContainsKey(clean)) counts[clean]++;
                    else counts[clean] = 1;
                }
            }

            List<string> topTags = counts.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).Take(14).ToList();
            if (_contextMode == "Search")
            {
                TagStripPanel.Children.Add(MakeTagStripTile("ALL", true, async () => await ExitContextAndReloadAsync()));
            }
            foreach (string tag in topTags)
            {
                string captured = tag;
                bool active = _contextMode == "Search" && string.Equals(_contextValue, tag, StringComparison.OrdinalIgnoreCase);
                TagStripPanel.Children.Add(MakeTagStripTile("#" + tag, active, async () => await OpenSearchAsync(captured)));
            }
        }

        private UIElement BuildTagTileContent(string label, bool active)
        {
            string upper = (label ?? string.Empty).ToUpperInvariant();
            if (upper.StartsWith("#") && upper.Length > 1)
            {
                StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(new TextBlock
                {
                    Text = "#",
                    FontSize = 10,
                    FontWeight = Windows.UI.Text.FontWeights.Bold,
                    Foreground = active ? new SolidColorBrush(Colors.White) : _palette.AccentBrush,
                    Margin = new Thickness(0, 0, 1, 0)
                });
                sp.Children.Add(new TextBlock
                {
                    Text = upper.Substring(1),
                    FontSize = 10,
                    FontWeight = active ? Windows.UI.Text.FontWeights.Bold : Windows.UI.Text.FontWeights.SemiBold,
                    Foreground = active ? new SolidColorBrush(Colors.White) : _palette.TextPrimaryBrush
                });
                return sp;
            }
            return new TextBlock
            {
                Text = upper,
                FontSize = 10,
                FontWeight = active ? Windows.UI.Text.FontWeights.Bold : Windows.UI.Text.FontWeights.SemiBold,
                Foreground = active ? new SolidColorBrush(Colors.White) : _palette.TextPrimaryBrush
            };
        }

        private Button MakeTagStripTile(string label, bool active, Action onClick)
        {
            Button btn = new Button
            {
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 5, 0),
                Content = new Border
                {
                    Background = active ? _palette.AccentBrush : new SolidColorBrush(Colors.Transparent),
                    BorderBrush = active ? _palette.AccentBrush : new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(0, 0, 0, 2),
                    Padding = new Thickness(6, 3, 6, 3),
                    Child = BuildTagTileContent(label, active)
                }
            };
            btn.Click += (s, e) => onClick();
            return btn;
        }

        // ==================== CONTEXT DRILL-DOWN ====================
        private async Task OpenSearchAsync(string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return;
            string clean = query.Trim();
            while (clean.StartsWith("#")) clean = clean.Substring(1).Trim();
            if (string.IsNullOrWhiteSpace(clean)) return;

            if (_isPlayerOpen) ClosePlayer();
            TagsSheetOverlay.Visibility = Visibility.Collapsed;
            CommandDrawerPanel.Visibility = Visibility.Collapsed;
            SearchSuggestSection.Visibility = Visibility.Collapsed;

            _store.RecordSearch(clean);
            await _store.SaveAsync();

            if (clean.StartsWith("@") && clean.Length > 1)
            {
                await OpenCreatorAsync(clean.Substring(1));
                return;
            }

            ExploreSearchBox.Text = clean;
            _contextMode = "Search";
            _contextValue = clean;
            _contextTitle = "#" + clean;
            ContextTitleTxt.Text = _contextTitle;
            ContextSubTxt.Text = "TAG SEARCH  •  " + FormatSortLabel(_store.Data.Settings.SortOrder);
            ContextActionBtn.Visibility = Visibility.Collapsed;

            await SwitchPivotAsync("ForYou", false);
            await LoadFeedAsync(true);
        }

        private async Task OpenCreatorAsync(string userName)
        {
            if (string.IsNullOrWhiteSpace(userName)) return;
            _creatorMediaTab = "g";
            _creatorCollectionId = "";
            _creatorCollectionName = "";
            _creatorTagFilter = "";
            UpdateCreatorMediaTabHighlights();
            if (_isPlayerOpen) ClosePlayer();

            _contextMode = "Creator";
            _contextValue = userName.Trim();
            _contextTitle = "@" + _contextValue;
            ContextTitleTxt.Text = _contextTitle;
            ContextSubTxt.Text = "CREATOR PROFILE";
            ContextActionBtn.Visibility = Visibility.Visible;
            UpdateContextFollowButton();
            UpdateContextSubTabHighlights();

            CreatorBannerNameTxt.Text = "@" + _contextValue;
            CreatorBannerBioTxt.Text = "Loading profile...";
            CreatorBannerVerifiedIcon.Visibility = Visibility.Collapsed;
            CreatorStatFollowers.Text = "-";
            CreatorStatClips.Text = "-";
            CreatorStatViews.Text = "-";
            SetAvatarBox(CreatorBannerAvatar, "", _contextValue, 22);

            await SwitchPivotAsync("ForYou", false);

            var profileTask = _api.GetCreatorProfileAsync(_contextValue);
            var feedTask = LoadFeedAsync(true);
            await Task.WhenAll(profileTask, feedTask);

            CreatorProfile p = profileTask.Result;
            if (p != null && _contextMode == "Creator" && string.Equals(_contextValue, userName.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                CreatorBannerNameTxt.Text = "@" + p.UserName;
                CreatorBannerVerifiedIcon.Visibility = p.Verified ? Visibility.Visible : Visibility.Collapsed;
                CreatorBannerBioTxt.Text = string.IsNullOrWhiteSpace(p.Description) ? "RedGIFs Creator" : p.Description;
                CreatorStatFollowers.Text = GifItem.FormatCount(p.Followers);
                CreatorStatClips.Text = GifItem.FormatCount(p.GifsCount);
                CreatorStatViews.Text = GifItem.FormatCount(p.Views);
                SetAvatarBox(CreatorBannerAvatar, p.ProfileImageUrl, p.UserName, 22);
                ContextSubTxt.Text = GifItem.FormatCount(p.Followers) + " FOLLOWERS  •  " + GifItem.FormatCount(p.GifsCount) + " CLIPS";
            }
        }

        private void SetAvatarBox(Border box, string url, string fallbackName, double fontSize)
        {
            if (!string.IsNullOrEmpty(url))
            {
                try
                {
                    Image img = new Image { Stretch = Stretch.UniformToFill };
                    img.Source = new BitmapImage { DecodePixelWidth = 120, UriSource = new Uri(url) };
                    box.Child = img;
                    return;
                }
                catch
                {
                }
            }
            string initial = !string.IsNullOrEmpty(fallbackName) ? fallbackName.Substring(0, 1).ToUpperInvariant() : "R";
            box.Child = new TextBlock
            {
                Text = initial,
                FontSize = fontSize,
                FontWeight = Windows.UI.Text.FontWeights.Bold,
                Foreground = new SolidColorBrush(Colors.White),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private async Task OpenNicheAsync(NicheItem niche)
        {
            if (niche == null || string.IsNullOrEmpty(niche.Id)) return;
            if (_isPlayerOpen) ClosePlayer();
            TagsSheetOverlay.Visibility = Visibility.Collapsed;
            CommandDrawerPanel.Visibility = Visibility.Collapsed;
            _contextMode = "Niche";
            _contextValue = niche.Id;
            _contextTitle = niche.Name;
            ContextTitleTxt.Text = niche.Name;
            ContextSubTxt.Text = GifItem.FormatCount(niche.Subscribers) + " MEMBERS  •  " + GifItem.FormatCount(niche.GifsCount) + " CLIPS";
            ContextActionBtn.Visibility = Visibility.Collapsed;
            NicheBannerNameTxt.Text = niche.Name;
            NicheBannerStatsTxt.Text = GifItem.FormatCount(niche.Subscribers) + " MEMBERS  •  " + GifItem.FormatCount(niche.GifsCount) + " CLIPS";
            NicheBannerDescTxt.Text = string.IsNullOrWhiteSpace(niche.Description) ? "RedGIFs Niche Community" : niche.Description;
            SetAvatarBox(NicheBannerThumb, niche.ThumbnailUrl, niche.Name, 20);
            UpdateContextSubTabHighlights();

            await SwitchPivotAsync("ForYou", false);
            await LoadFeedAsync(true);
        }

        private void UpdateContextFollowButton()
        {
            bool sub = _store.IsSubscribed(_contextValue);
            ContextActionTxt.Text = sub ? "FOLLOWING" : "FOLLOW";
            ContextActionBorder.Background = sub ? _palette.SurfaceAltBrush : _palette.AccentBrush;
        }

        private async void ContextAction_Click(object sender, RoutedEventArgs e)
        {
            if (_contextMode == "Creator" && !string.IsNullOrEmpty(_contextValue))
            {
                bool sub = _store.ToggleSubscription(_contextValue);
                await _store.SaveAsync();
                UpdateContextFollowButton();
                ShowToast(sub ? ("Followed @" + _contextValue) : ("Unfollowed @" + _contextValue));
            }
        }

        private async void ContextBack_Click(object sender, RoutedEventArgs e)
        {
            if (_contextMode == "Creator" && !string.IsNullOrEmpty(_creatorCollectionId))
            {
                _creatorCollectionId = "";
                _creatorCollectionName = "";
                _creatorMediaTab = "collections";
                ContextTitleTxt.Text = "@" + _contextValue;
                ContextSubTxt.Text = "CREATOR PROFILE";
                UpdateCreatorMediaTabHighlights();
                await LoadCreatorCollectionsUIAsync(_contextValue);
                return;
            }
            await ExitContextAndReloadAsync();
        }

        private async Task ExitContextAndReloadAsync()
        {
            _contextMode = "None";
            _contextValue = "";
            await SwitchPivotAsync(_activePivot, true);
        }

        // ==================== FEED LOADING & CLIENT FILTERS ====================
        private async Task LoadFeedAsync(bool reset)
        {
            if (!reset && _isLoadingFeed) return;

            int mySeq;
            CancellationToken ct;
            if (reset)
            {
                if (_feedLoadCts != null)
                {
                    try { _feedLoadCts.Cancel(); } catch { }
                    try { _feedLoadCts.Dispose(); } catch { }
                }
                _feedLoadCts = new CancellationTokenSource();
                ct = _feedLoadCts.Token;
                mySeq = ++_feedLoadSeq;
                _isLoadingFeed = true;

                _currentPage = 1;
                _rawItems.Clear();
                _currentItems.Clear();
                FeedItemsHost.Children.Clear();
                TagStripPanel.Children.Clear();
                FeedCountTxt.Text = "";
                LoadMoreBtn.Visibility = Visibility.Collapsed;
                try { FeedScrollViewer.ChangeView(0, 0, null, true); } catch { }
                SetFeedState(true, "LOADING CLIPS...", "Connecting to redgifs.com", false);
            }
            else
            {
                if (_feedLoadCts == null || _feedLoadCts.IsCancellationRequested)
                    _feedLoadCts = new CancellationTokenSource();
                ct = _feedLoadCts.Token;
                mySeq = _feedLoadSeq;
                _isLoadingFeed = true;

                _currentPage++;
                LoadMoreTxt.Text = "LOADING MORE...";
            }

            try
            {
                List<GifItem> fetched = new List<GifItem>();
                string order = _store.Data.Settings.SortOrder;

                bool needsNet = !(_contextMode == "None" && _activePivot == "Saved");
                if (needsNet && !IsInternetAvailable())
                {
                    if (reset) SetFeedState(false, "YOU ARE OFFLINE", "Reconnect to load live feeds, or swipe to SAVED / HISTORY to browse offline.", true);
                    else { LoadMoreTxt.Text = "LOAD MORE CLIPS"; ShowToast("Offline — cannot load more."); }
                    _isLoadingFeed = false;
                    return;
                }

                if (_contextMode == "Search")
                {
                    fetched = await _api.SearchGifsWithTypeAsync(_contextValue, order, _searchMediaType, _currentPage, 30, ct);
                    if (!string.IsNullOrWhiteSpace(_api.LastResolvedTagQuery))
                    {
                        string mtLabel = _searchMediaType == "i" ? "IMAGES" : (_searchMediaType == "all" ? "ALL" : "VIDEOS");
                        ContextTitleTxt.Text = "#" + _api.LastResolvedTagQuery;
                        ContextSubTxt.Text = mtLabel + "  •  " + FormatSortLabel(order);
                    }
                }
                else if (_contextMode == "Creator")
                {
                    if (!string.IsNullOrEmpty(_creatorCollectionId))
                        fetched = await _api.GetCollectionGifsAsync(_contextValue, _creatorCollectionId, _currentPage, 30);
                    else
                        fetched = await _api.GetCreatorMediaAsync(_contextValue, order, _creatorMediaTab, _currentPage, 30);
                }
                else if (_contextMode == "Niche")
                    fetched = await _api.GetNicheGifsAsync(_contextValue, order, _currentPage, 30);
                else if (_activePivot == "Images")
                    fetched = await _api.GetImagesFeedAsync(order, _currentPage, 30, ct);
                else if (_activePivot == "Saved")
                {
                    fetched = new List<GifItem>(_store.Data.Favorites);
                    if (_store.Data.Settings.RandomizeFavorites && fetched.Count > 1)
                    {
                        Random rng = new Random();
                        for (int i = fetched.Count - 1; i > 0; i--)
                        {
                            int j = rng.Next(i + 1);
                            GifItem tmp = fetched[i];
                            fetched[i] = fetched[j];
                            fetched[j] = tmp;
                        }
                    }
                }
                else if (_activePivot == "Following")
                {
                    if (_store.Data.Subscriptions.Count == 0)
                    {
                        SetFeedState(false, "NO FOLLOWED CREATORS", "Open the Creators tab or any clip and tap FOLLOW to populate this feed.", false);
                        FeedCountTxt.Text = "0";
                        _isLoadingFeed = false;
                        return;
                    }
                    fetched = await _api.GetSubscriptionsFeedAsync(_store.Data.Subscriptions, order, _currentPage);
                }
                else
                {
                    fetched = await _api.GetGlobalFeedAsync(order, _currentPage, 30, ct);
                }

                if (mySeq != _feedLoadSeq || ct.IsCancellationRequested) return;

                if (_contextMode != "Creator" && _activePivot != "Saved")
                {
                    fetched = _store.FilterExcluded(fetched);
                }

                HashSet<string> existingIds = new HashSet<string>(_rawItems.Select(x => x.Id), StringComparer.OrdinalIgnoreCase);
                foreach (GifItem item in fetched)
                {
                    if (!string.IsNullOrEmpty(item.Id) && !existingIds.Contains(item.Id))
                    {
                        existingIds.Add(item.Id);
                        _rawItems.Add(item);
                    }
                }

                RebuildTrendingTagStrip();
                ApplyClientFiltersAndRender();

                bool canLoadMore = !(_contextMode == "None" && _activePivot == "Saved") && fetched.Count >= 10 && _currentPage < 100;
                LoadMoreBtn.Visibility = (canLoadMore && _currentItems.Count > 0) ? Visibility.Visible : Visibility.Collapsed;
                LoadMoreTxt.Text = "LOAD MORE CLIPS";

                if (reset && _store.Data.Settings.LayoutMode == "Fullscreen" && _currentItems.Count > 0 && !_isPlayerOpen)
                {
                    OpenPlayer(_currentItems, 0);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (mySeq != _feedLoadSeq) return;
                if (reset)
                    SetFeedState(false, "COULD NOT LOAD FEED", ex.Message, true);
                else
                {
                    LoadMoreTxt.Text = "LOAD MORE CLIPS";
                    ShowToast("Load more failed: " + ex.Message);
                }
            }
            finally
            {
                if (mySeq == _feedLoadSeq)
                    _isLoadingFeed = false;
            }
        }

        private void ApplyClientFiltersAndRender()
        {
            _currentItems = new List<GifItem>();
            if (_contextMode == "Creator")
            {
                RenderCreatorTagCloud(_rawItems);
            }
            foreach (GifItem g in _rawItems)
            {
                if (_contextMode == "Creator" && !string.IsNullOrEmpty(_creatorTagFilter))
                {
                    bool hasTag = g.Tags != null && g.Tags.Any(t => string.Equals(t, _creatorTagFilter, StringComparison.OrdinalIgnoreCase));
                    if (!hasTag) continue;
                }
                if (_filterAudioOnly && !g.HasAudio) continue;
                if (_filterVerifiedOnly && !g.Verified) continue;
                if (_filterOrientation == "VERT" && g.Width > g.Height) continue;
                if (_filterOrientation == "HORIZ" && g.Height > g.Width) continue;
                if (_filterDuration == "SHORT" && g.Duration >= 15.0) continue;
                if (_filterDuration == "MED" && (g.Duration < 15.0 || g.Duration > 60.0)) continue;
                if (_filterDuration == "LONG" && g.Duration <= 60.0) continue;
                _currentItems.Add(g);
            }

            FeedCountTxt.Text = _currentItems.Count.ToString();

            if (_currentItems.Count == 0)
            {
                string emptyTitle = _activePivot == "Saved" ? "NO SAVED CLIPS YET" : "NO MATCHING CLIPS";
                string emptySub = (_filterAudioOnly || _filterOrientation != "ALL")
                    ? "Try clearing the SOUND or orientation filter above."
                    : (_activePivot == "Saved" ? "Double-tap any video or tap the heart icon to save clips locally." : "Tap Refresh or switch sort order.");
                SetFeedState(false, emptyTitle, emptySub, _activePivot != "Saved");
                FeedItemsHost.Children.Clear();
            }
            else
            {
                FeedStatePanel.Visibility = Visibility.Collapsed;
                FeedProgressRing.IsActive = false;
                RenderFeedItems();
            }
        }

        private void SetFeedState(bool loading, string title, string sub, bool showRetry)
        {
            FeedStatePanel.Visibility = Visibility.Visible;
            FeedProgressRing.IsActive = loading;
            FeedProgressRing.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
            FeedStateTitleTxt.Text = title ?? "";
            FeedStateSubTxt.Text = sub ?? "";
            FeedRetryBtn.Visibility = showRetry ? Visibility.Visible : Visibility.Collapsed;
        }

        // ==================== PURE METRO TILE RENDERING ====================
        private void RenderFeedItems()
        {
            FeedItemsHost.Children.Clear();
            if (_currentItems.Count == 0) return;

            AppSettings s = _store.Data.Settings;
            string mode = s.LayoutMode == "Fullscreen" ? "Staggered" : s.LayoutMode;
            double availWidth = Window.Current != null ? Window.Current.Bounds.Width - 6 : 354;
            if (availWidth < 260) availWidth = 354;

            if (mode == "List")
            {
                StackPanel stack = new StackPanel { Margin = new Thickness(4, 2, 4, 0) };
                for (int i = 0; i < _currentItems.Count; i++)
                {
                    stack.Children.Add(BuildMetroListCard(_currentItems[i], i, availWidth - 8));
                }
                FeedItemsHost.Children.Add(stack);
                return;
            }

            int cols = s.GridColumns;
            if (cols < 2 || cols > 4) cols = 2;
            if (IsLandscapeView() && cols < 4)
            {
                cols = cols == 2 ? 4 : Math.Min(4, cols + 1);
            }
            bool staggered = (mode == "Staggered");

            Grid colGrid = new Grid();
            StackPanel[] colPanels = new StackPanel[cols];
            double[] colHeights = new double[cols];
            double colWidth = (availWidth - ((cols - 1) * 3)) / cols;

            for (int c = 0; c < cols; c++)
            {
                colGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                StackPanel sp = new StackPanel();
                sp.Margin = new Thickness(c == 0 ? 0 : 1.5, 0, c == cols - 1 ? 0 : 1.5, 0);
                Grid.SetColumn(sp, c);
                colGrid.Children.Add(sp);
                colPanels[c] = sp;
                colHeights[c] = 0;
            }

            for (int i = 0; i < _currentItems.Count; i++)
            {
                GifItem item = _currentItems[i];
                int targetCol = 0;
                if (staggered)
                {
                    double minH = colHeights[0];
                    for (int c = 1; c < cols; c++)
                    {
                        if (colHeights[c] < minH)
                        {
                            minH = colHeights[c];
                            targetCol = c;
                        }
                    }
                }
                else
                {
                    targetCol = i % cols;
                }

                double tileImgHeight = staggered
                    ? Math.Max(115, Math.Min(325, colWidth / item.AspectRatio))
                    : Math.Max(125, colWidth * 1.3);

                colPanels[targetCol].Children.Add(BuildMetroTile(item, i, tileImgHeight));
                colHeights[targetCol] += tileImgHeight + 3;
            }

            FeedItemsHost.Children.Add(colGrid);
        }

        private UIElement BuildMetroTile(GifItem item, int index, double imgHeight)
        {
            Border tile = new Border
            {
                Background = _palette.SurfaceBrush,
                Margin = new Thickness(0, 0, 0, 3),
                Height = imgHeight
            };

            Grid mediaBox = new Grid { Background = _palette.SurfaceAltBrush };

            if (!string.IsNullOrEmpty(item.GridThumbUrl))
            {
                Image img = new Image { Stretch = Stretch.UniformToFill };
                img.Source = new BitmapImage { DecodePixelWidth = 240, UriSource = new Uri(item.GridThumbUrl) };
                mediaBox.Children.Add(img);
            }

            // Top-left Audio glyph badge (1:1 RedGIFs thumbnail indicator)
            if (item.HasAudio)
            {
                Border audioBadge = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)),
                    Width = 22,
                    Height = 20,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(4),
                    Child = new TextBlock
                    {
                        Text = "\uE767",
                        FontFamily = Mdl2Font,
                        FontSize = 10,
                        Foreground = new SolidColorBrush(Colors.White),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                mediaBox.Children.Add(audioBadge);
            }

            // Top-right Saved heart badge
            if (_store.IsFavorite(item.Id))
            {
                Border favTag = new Border
                {
                    Background = _palette.AccentBrush,
                    Width = 22,
                    Height = 20,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(4),
                    Child = new TextBlock
                    {
                        Text = "\uEB52",
                        FontFamily = Mdl2Font,
                        FontSize = 10,
                        Foreground = new SolidColorBrush(Colors.White),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                mediaBox.Children.Add(favTag);
            }

            // Bottom RedGIFs x Metro smooth gradient scrim: @creator | duration
            LinearGradientBrush scrimBrush = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0),
                EndPoint = new Point(0.5, 1)
            };
            scrimBrush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, 0, 0, 0), Offset = 0.0 });
            scrimBrush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(150, 0, 0, 0), Offset = 0.55 });
            scrimBrush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(225, 0, 0, 0), Offset = 1.0 });

            Border scrim = new Border
            {
                Background = scrimBrush,
                VerticalAlignment = VerticalAlignment.Bottom,
                Padding = new Thickness(6, 14, 6, 5)
            };
            Grid scrimGrid = new Grid();
            scrimGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            scrimGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock userTxt = new TextBlock
            {
                Text = "@" + (string.IsNullOrEmpty(item.UserName) ? "redgifs" : item.UserName),
                FontSize = 10,
                FontWeight = Windows.UI.Text.FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Colors.White),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(userTxt, 0);
            scrimGrid.Children.Add(userTxt);

            TextBlock durTxt = new TextBlock
            {
                Text = !string.IsNullOrEmpty(item.GalleryId) ? "GALLERY" : (item.IsImage ? "IMG" : item.DurationText),
                FontSize = 9,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 220, 220, 228)),
                Margin = new Thickness(4, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(durTxt, 1);
            scrimGrid.Children.Add(durTxt);

            scrim.Child = scrimGrid;
            mediaBox.Children.Add(scrim);

            Button tapBtn = new Button
            {
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            int capturedIndex = index;
            tapBtn.Click += (s, e) => OpenPlayer(_currentItems, capturedIndex);
            mediaBox.Children.Add(tapBtn);

            tile.Child = mediaBox;
            return tile;
        }

        private UIElement BuildMetroListCard(GifItem item, int index, double width)
        {
            Border card = new Border
            {
                Background = _palette.SurfaceBrush,
                BorderBrush = _palette.BorderBrush,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 0, 10)
            };

            StackPanel sp = new StackPanel();

            // Header: Avatar + @creator + Verified + Follow/Fav
            Grid header = new Grid { Margin = new Thickness(10, 8, 10, 8) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel leftUser = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Border av = new Border { Width = 28, Height = 28, Background = _palette.AccentBrush, Margin = new Thickness(0, 0, 8, 0) };
            SetAvatarBox(av, item.AvatarUrl, item.UserName, 12);
            leftUser.Children.Add(av);
            leftUser.Children.Add(new TextBlock
            {
                Text = "@" + item.UserName,
                FontSize = 13,
                FontWeight = Windows.UI.Text.FontWeights.SemiBold,
                Foreground = _palette.TextPrimaryBrush,
                VerticalAlignment = VerticalAlignment.Center
            });
            if (item.Verified)
            {
                leftUser.Children.Add(new TextBlock
                {
                    Text = "\uE73E",
                    FontFamily = Mdl2Font,
                    FontSize = 11,
                    Foreground = _palette.AccentBrush,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(5, 0, 0, 0)
                });
            }

            Button creatorBtn = new Button
            {
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Left,
                Content = leftUser
            };
            string capturedUser = item.UserName;
            creatorBtn.Click += async (s, e) => await OpenCreatorAsync(capturedUser);
            Grid.SetColumn(creatorBtn, 0);
            header.Children.Add(creatorBtn);

            bool isFav = _store.IsFavorite(item.Id);
            TextBlock favGlyph = new TextBlock
            {
                Text = isFav ? "\uEB52" : "\uEB51",
                FontFamily = Mdl2Font,
                FontSize = 14,
                Foreground = isFav ? new SolidColorBrush(Colors.White) : _palette.TextPrimaryBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Border favBox = new Border
            {
                Background = isFav ? _palette.AccentBrush : _palette.SurfaceAltBrush,
                Width = 34,
                Height = 28,
                Child = favGlyph
            };
            Button favBtn = new Button
            {
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Content = favBox
            };
            GifItem capturedItem = item;
            favBtn.Click += async (s, e) =>
            {
                bool nowFav = _store.ToggleFavorite(capturedItem);
                await _store.SaveAsync();
                favBox.Background = nowFav ? _palette.AccentBrush : _palette.SurfaceAltBrush;
                favGlyph.Text = nowFav ? "\uEB52" : "\uEB51";
                favGlyph.Foreground = nowFav ? new SolidColorBrush(Colors.White) : _palette.TextPrimaryBrush;
            };
            Grid.SetColumn(favBtn, 1);
            header.Children.Add(favBtn);
            sp.Children.Add(header);

            // Media Poster
            double imgH = Math.Max(180, Math.Min(360, width / item.AspectRatio));
            Grid mediaBox = new Grid { Height = imgH, Background = new SolidColorBrush(Colors.Black) };
            if (!string.IsNullOrEmpty(item.BestThumbUrl))
            {
                Image img = new Image { Stretch = Stretch.Uniform };
                img.Source = new BitmapImage { DecodePixelWidth = 480, UriSource = new Uri(item.BestThumbUrl) };
                mediaBox.Children.Add(img);
            }

            Border playBox = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(200, 229, 45, 63)),
                Width = 50,
                Height = 42,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = "\uE768", FontFamily = Mdl2Font, FontSize = 18, Foreground = new SolidColorBrush(Colors.White), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            mediaBox.Children.Add(playBox);

            StackPanel durRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (item.HasAudio)
            {
                durRow.Children.Add(new TextBlock { Text = "\uE767", FontFamily = Mdl2Font, FontSize = 10, Foreground = new SolidColorBrush(Colors.White), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
            }
            durRow.Children.Add(new TextBlock { Text = !string.IsNullOrEmpty(item.GalleryId) ? "GALLERY" : (item.IsImage ? "IMG" : item.DurationText), FontSize = 10, Foreground = new SolidColorBrush(Colors.White), VerticalAlignment = VerticalAlignment.Center });

            Border durBadge = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(200, 0, 0, 0)),
                Padding = new Thickness(6, 3, 6, 3),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(6),
                Child = durRow
            };
            mediaBox.Children.Add(durBadge);

            Button playBtn = new Button
            {
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            int capturedIndex = index;
            playBtn.Click += (s, e) => OpenPlayer(_currentItems, capturedIndex);
            mediaBox.Children.Add(playBtn);
            sp.Children.Add(mediaBox);

            // Footer stats + tags
            StackPanel info = new StackPanel { Margin = new Thickness(10, 8, 10, 8) };
            StackPanel statsRow = new StackPanel { Orientation = Orientation.Horizontal };
            statsRow.Children.Add(new TextBlock { Text = "\uEB52", FontFamily = Mdl2Font, FontSize = 11, Foreground = _palette.AccentBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
            statsRow.Children.Add(new TextBlock { Text = GifItem.FormatCount(item.Likes), FontSize = 11, Foreground = _palette.TextSecondaryBrush, Margin = new Thickness(0, 0, 14, 0) });
            statsRow.Children.Add(new TextBlock { Text = "\uE7B3", FontFamily = Mdl2Font, FontSize = 11, Foreground = _palette.TextSecondaryBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
            statsRow.Children.Add(new TextBlock { Text = GifItem.FormatCount(item.Views), FontSize = 11, Foreground = _palette.TextSecondaryBrush });
            info.Children.Add(statsRow);

            if (item.Tags != null && item.Tags.Count > 0)
            {
                StackPanel tagRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 7, 0, 0) };
                int maxTags = Math.Min(4, item.Tags.Count);
                for (int t = 0; t < maxTags; t++)
                {
                    string tag = item.Tags[t];
                    Button tb = new Button
                    {
                        Background = new SolidColorBrush(Colors.Transparent),
                        BorderThickness = new Thickness(0),
                        Padding = new Thickness(0),
                        Margin = new Thickness(0, 0, 5, 0),
                        Content = new Border
                        {
                            Background = _palette.SurfaceAltBrush,
                            BorderBrush = _palette.BorderBrush,
                            BorderThickness = new Thickness(1),
                            Padding = new Thickness(7, 3, 7, 3),
                            Child = new TextBlock { Text = "#" + tag, FontSize = 10, Foreground = _palette.TextPrimaryBrush }
                        }
                    };
                    string capturedTag = tag;
                    tb.Click += async (s, e) => await OpenSearchAsync(capturedTag);
                    tagRow.Children.Add(tb);
                }
                info.Children.Add(tagRow);
            }

            sp.Children.Add(info);
            card.Child = sp;
            return card;
        }

        // ==================== 1:1 REDGIFS FULLSCREEN VERTICAL SWIPE PLAYER ====================
        private void OpenPlayer(List<GifItem> sourceList, int startIndex)
        {
            if (sourceList == null || sourceList.Count == 0) return;
            int safeIdx = Math.Max(0, Math.Min(startIndex, sourceList.Count - 1));
            if (sourceList[safeIdx].IsImage || !string.IsNullOrEmpty(sourceList[safeIdx].GalleryId))
            {
                var tImg = OpenImgViewerAsync(sourceList[safeIdx]);
                return;
            }
            _playerItems = new List<GifItem>(sourceList);
            if (startIndex < 0) startIndex = 0;
            if (startIndex >= _playerItems.Count) startIndex = _playerItems.Count - 1;

            AcquireDisplayKeepAlive();
            _isPlayerOpen = true;
            _playerChromeVisible = true;
            PlayerTopBar.Visibility = Visibility.Visible;
            PlayerRightRail.Visibility = Visibility.Visible;
            PlayerBottomBar.Visibility = Visibility.Visible;
            FullscreenOverlay.Visibility = Visibility.Visible;
            ApplyOrientationLayout();
            var tSbHide = UpdateStatusBarAsync(true);

            var t = PlayIndexAsync(startIndex);
        }

        private void ReleaseActiveMedia()
        {
            try
            {
                PlayerMedia.Stop();
                PlayerMedia.Source = null;
            }
            catch
            {
            }
            if (_activeMediaStream != null)
            {
                try { _activeMediaStream.Dispose(); } catch { }
                _activeMediaStream = null;
            }
            _api.ActiveCacheFileName = null;
        }

        private void CancelPrefetch()
        {
            if (_prefetchCts != null)
            {
                try { _prefetchCts.Cancel(); } catch { }
                try { _prefetchCts.Dispose(); } catch { }
                _prefetchCts = null;
            }
        }

        private void ClosePlayer()
        {
            CancelVideoLoad();
            CancelPrefetch();
            _playerTimer.Stop();
            ReleaseActiveMedia();
            _isPlayerOpen = false;
            FullscreenOverlay.Visibility = Visibility.Collapsed;
            var tSbShow = UpdateStatusBarAsync(false);
            TagsSheetOverlay.Visibility = Visibility.Collapsed;

            if (_store.Data.Settings.LayoutMode == "Fullscreen")
            {
                _store.Data.Settings.LayoutMode = "Staggered";
                UpdateTopControlsUI();
                RenderFeedItems();
            }
        }

        private void CancelVideoLoad()
        {
            if (_videoLoadCts != null)
            {
                try { _videoLoadCts.Cancel(); } catch { }
                try { _videoLoadCts.Dispose(); } catch { }
                _videoLoadCts = null;
            }
        }

        private async Task PlayIndexAsync(int index, string overrideQuality = null)
        {
            if (index < 0 || index >= _playerItems.Count) return;
            _playerIndex = index;
            GifItem item = _playerItems[_playerIndex];

            CancelVideoLoad();
            CancelPrefetch();
            _videoLoadCts = new CancellationTokenSource();
            CancellationToken ct = _videoLoadCts.Token;

            _activePlaybackQuality = string.IsNullOrEmpty(overrideQuality) ? _store.Data.Settings.VideoQuality : overrideQuality;
            _hasTriedSdFallback = string.Equals(_activePlaybackQuality, "SD", StringComparison.OrdinalIgnoreCase);
            _hasTriedDirectCacheFallback = false;

            _playerTimer.Stop();
            _isPaused = false;
            PlayerPlayPauseIcon.Text = "\uE769";
            PlayerSeekSlider.Value = 0;
            PlayerTimeTxt.Text = "0:00 / " + item.DurationText;

            ReleaseActiveMedia();

            PlayerCounterTxt.Text = (_playerIndex + 1) + " / " + _playerItems.Count;
            PlayerQualityTxt.Text = _activePlaybackQuality.ToUpperInvariant();
            PlayerCreatorTxt.Text = "@" + (string.IsNullOrEmpty(item.UserName) ? "unknown" : item.UserName);
            PlayerVerifiedIcon.Visibility = item.Verified ? Visibility.Visible : Visibility.Collapsed;
            SetAvatarBox(PlayerCreatorAvatar, item.AvatarUrl, item.UserName, 12);
            PlayerLikesCountTxt.Text = GifItem.FormatCount(item.Likes);
            PlayerViewsCountTxt.Text = GifItem.FormatCount(item.Views);
            UpdatePlayerActionButtons(item);

            // Populate optional clip caption (1 line, RedGIFs philosophy)
            string caption = (item.Description ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
            if (!string.IsNullOrEmpty(caption))
            {
                PlayerDescTxt.Text = caption;
                PlayerDescTxt.Visibility = Visibility.Visible;
            }
            else
            {
                PlayerDescTxt.Text = string.Empty;
                PlayerDescTxt.Visibility = Visibility.Collapsed;
            }

            // Populate inline clickable tags right in the bottom player bar (crimson # + Metro tile)
            PlayerInlineTagsPanel.Children.Clear();
            if (item.Tags != null)
            {
                int maxInline = Math.Min(6, item.Tags.Count);
                for (int t = 0; t < maxInline; t++)
                {
                    string tag = item.Tags[t];
                    StackPanel tagRow = new StackPanel { Orientation = Orientation.Horizontal };
                    tagRow.Children.Add(new TextBlock
                    {
                        Text = "#",
                        FontSize = 10,
                        FontWeight = Windows.UI.Text.FontWeights.Bold,
                        Foreground = _palette.AccentBrush,
                        Margin = new Thickness(0, 0, 1, 0)
                    });
                    tagRow.Children.Add(new TextBlock
                    {
                        Text = tag,
                        FontSize = 10,
                        Foreground = new SolidColorBrush(Colors.White)
                    });
                    Button tb = new Button
                    {
                        Background = new SolidColorBrush(Colors.Transparent),
                        BorderThickness = new Thickness(0),
                        Padding = new Thickness(0),
                        Margin = new Thickness(0, 0, 5, 0),
                        Content = new Border
                        {
                            Background = new SolidColorBrush(Color.FromArgb(145, 10, 10, 14)),
                            BorderBrush = new SolidColorBrush(Color.FromArgb(150, 214, 26, 51)),
                            BorderThickness = new Thickness(1),
                            Padding = new Thickness(7, 2, 7, 2),
                            Child = tagRow
                        }
                    };
                    string capturedTag = tag;
                    tb.Click += async (s, e) =>
                    {
                        ClosePlayer();
                        await OpenSearchAsync(capturedTag);
                    };
                    PlayerInlineTagsPanel.Children.Add(tb);
                }
            }

            if (!string.IsNullOrEmpty(item.BestThumbUrl))
            {
                try
                {
                    PlayerPosterImage.Source = new BitmapImage(new Uri(item.BestThumbUrl));
                    PlayerPosterImage.Visibility = Visibility.Visible;
                }
                catch
                {
                    PlayerPosterImage.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                PlayerPosterImage.Visibility = Visibility.Collapsed;
            }

            PlayerLoadingPanel.Visibility = Visibility.Visible;
            PlayerProgressRing.IsActive = true;
            PlayerRetryBtn.Visibility = Visibility.Collapsed;
            PlayerStatusTxt.Text = "LOADING " + _activePlaybackQuality.ToUpperInvariant() + " CLIP...";

            _store.RecordWatch(item);
            _watchSaveCounter++;
            if (_watchSaveCounter >= 5)
            {
                _watchSaveCounter = 0;
                var saveTask = _store.SaveAsync();
            }

            try
            {
                _api.ActiveCacheFileName = _api.GetCacheFileName(item.Id, _activePlaybackQuality);
                StorageFile cachedFile = await _api.TryGetCachedVideoAsync(item, _activePlaybackQuality);
                if (ct.IsCancellationRequested || !_isPlayerOpen) return;

                if (cachedFile != null)
                {
                    IRandomAccessStream stream = await cachedFile.OpenAsync(FileAccessMode.Read);
                    if (ct.IsCancellationRequested || !_isPlayerOpen)
                    {
                        stream.Dispose();
                        return;
                    }
                    ReleaseActiveMedia();
                    _activeMediaStream = stream;
                    _api.ActiveCacheFileName = cachedFile.Name;
                    PlayerMedia.IsMuted = _isMuted;
                    PlayerMedia.IsLooping = !_store.Data.Settings.AutoScroll;
                    PlayerMedia.SetSource(_activeMediaStream, "video/mp4");
                    PlayerMedia.Play();
                }
                else
                {
                    string directUrl = _api.ResolveVideoUrl(item, _activePlaybackQuality);
                    if (string.IsNullOrEmpty(directUrl))
                    {
                        GifItem refreshed = await _api.GetGifByIdAsync(item.Id);
                        if (ct.IsCancellationRequested || !_isPlayerOpen) return;
                        if (refreshed != null)
                        {
                            item.SdUrl = refreshed.SdUrl;
                            item.HdUrl = refreshed.HdUrl;
                            directUrl = _api.ResolveVideoUrl(item, _activePlaybackQuality);
                        }
                    }

                    if (string.IsNullOrEmpty(directUrl))
                    {
                        PlayerProgressRing.IsActive = false;
                        PlayerStatusTxt.Text = "VIDEO STREAM UNAVAILABLE";
                        return;
                    }

                    ReleaseActiveMedia();
                    PlayerMedia.IsMuted = _isMuted;
                    PlayerMedia.IsLooping = !_store.Data.Settings.AutoScroll;
                    PlayerMedia.Source = new Uri(directUrl);
                    PlayerMedia.Play();
                }

                if (_playerIndex >= _playerItems.Count - 3)
                {
                    var moreTask = LoadMoreForPlayerAsync();
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!ct.IsCancellationRequested && _isPlayerOpen)
                {
                    PlayerProgressRing.IsActive = false;
                    PlayerStatusTxt.Text = ex.Message;
                }
            }
        }

        private void UpdatePlayerActionButtons(GifItem item)
        {
            bool fav = _store.IsFavorite(item.Id);
            PlayerFavBorder.Background = fav ? _palette.AccentBrush : new SolidColorBrush(Color.FromArgb(170, 0, 0, 0));
            PlayerFavIcon.Text = fav ? "\uEB52" : "\uEB51";

            bool sub = _store.IsSubscribed(item.UserName);
            PlayerFollowBorder.Background = sub ? _palette.SurfaceAltBrush : _palette.AccentBrush;
            PlayerFollowTxt.Text = sub ? "FOLLOWING" : "FOLLOW";

            PlayerMuteIcon.Text = _isMuted ? "\uE74F" : "\uE767";
            PlayerMuteBorder.Opacity = item.HasAudio ? 1.0 : 0.45;

            bool autoScroll = _store.Data.Settings.AutoScroll;
            PlayerLoopTxt.Text = autoScroll ? "AUTO" : "LOOP";
            PlayerLoopBorder.Background = autoScroll ? _palette.AccentBrush : new SolidColorBrush(Color.FromArgb(170, 0, 0, 0));
        }

        private async Task LoadMoreForPlayerAsync()
        {
            if (_isLoadingPlayerMore || _isLoadingFeed || !_isPlayerOpen) return;
            if (_contextMode == "None" && (_activePivot == "Saved" || _activePivot == "History")) return;
            if (_currentPage >= 100) return;

            _isLoadingPlayerMore = true;
            try
            {
                int beforeCount = _currentItems.Count;
                await LoadFeedAsync(false);
                if (_isPlayerOpen && _currentItems.Count > beforeCount)
                {
                    HashSet<string> existing = new HashSet<string>(_playerItems.Select(x => x.Id), StringComparer.OrdinalIgnoreCase);
                    for (int i = beforeCount; i < _currentItems.Count; i++)
                    {
                        GifItem added = _currentItems[i];
                        if (!existing.Contains(added.Id))
                        {
                            existing.Add(added.Id);
                            _playerItems.Add(added);
                        }
                    }
                    PlayerCounterTxt.Text = (_playerIndex + 1) + " / " + _playerItems.Count;
                }
            }
            catch { }
            finally
            {
                _isLoadingPlayerMore = false;
            }
        }

        private void PlayerMedia_MediaOpened(object sender, RoutedEventArgs e)
        {
            PlayerLoadingPanel.Visibility = Visibility.Collapsed;
            PlayerProgressRing.IsActive = false;
            PlayerPosterImage.Visibility = Visibility.Collapsed;
            try { PlayerMedia.PlaybackRate = _playbackRate; } catch { }
            _playerTimer.Start();
            StartSmartNextShortPreload();
        }

        private void StartSmartNextShortPreload()
        {
            CancelPrefetch();
            if (!_isPlayerOpen || _playerIndex + 1 >= _playerItems.Count) return;

            GifItem nextItem = _playerItems[_playerIndex + 1];
            if (nextItem == null || string.IsNullOrEmpty(nextItem.Id)) return;

            string quality = string.IsNullOrEmpty(_activePlaybackQuality)
                ? _store.Data.Settings.VideoQuality
                : _activePlaybackQuality;

            _prefetchCts = new CancellationTokenSource();
            CancellationToken pCt = _prefetchCts.Token;

            var preloadTask = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(600, pCt);
                    if (pCt.IsCancellationRequested) return;
                    await _api.DownloadVideoToCacheAsync(nextItem, quality, pCt);
                }
                catch { }
            });
        }

        private async void PlayerMedia_MediaEnded(object sender, RoutedEventArgs e)
        {
            if (!_isPlayerOpen) return;
            if (_store.Data.Settings.AutoScroll)
            {
                if (_playerIndex + 1 < _playerItems.Count)
                    await PlayIndexAsync(_playerIndex + 1);
                else
                {
                    PlayerMedia.Position = TimeSpan.Zero;
                    PlayerMedia.Play();
                }
            }
            else
            {
                PlayerMedia.Position = TimeSpan.Zero;
                PlayerMedia.Play();
            }
        }

        private async void PlayerMedia_MediaFailed(object sender, ExceptionRoutedEventArgs e)
        {
            if (!_isPlayerOpen || _playerIndex < 0 || _playerIndex >= _playerItems.Count) return;

            GifItem item = _playerItems[_playerIndex];
            string failedQuality = _activePlaybackQuality;
            ReleaseActiveMedia();
            await _api.DeleteCachedVideoAsync(item.Id, failedQuality);

            if (!_hasTriedDirectCacheFallback)
            {
                _hasTriedDirectCacheFallback = true;
                try
                {
                    PlayerLoadingPanel.Visibility = Visibility.Visible;
                    PlayerProgressRing.IsActive = true;
                    PlayerStatusTxt.Text = "BUFFERING CLIP...";
                    _videoLoadCts = new CancellationTokenSource();
                    StorageFile file = await _api.DownloadVideoToCacheAsync(item, failedQuality, _videoLoadCts.Token);
                    if (file != null && _isPlayerOpen)
                    {
                        IRandomAccessStream stream = await file.OpenAsync(FileAccessMode.Read);
                        if (_isPlayerOpen)
                        {
                            ReleaseActiveMedia();
                            _activeMediaStream = stream;
                            _api.ActiveCacheFileName = file.Name;
                            PlayerMedia.IsMuted = _isMuted;
                            PlayerMedia.IsLooping = !_store.Data.Settings.AutoScroll;
                            PlayerMedia.SetSource(_activeMediaStream, "video/mp4");
                            PlayerMedia.Play();
                            return;
                        }
                        stream.Dispose();
                    }
                }
                catch { }
            }

            // Automatic RedView-style SD fallback if HD/Auto fails to decode on Lumia hardware
            if (!_hasTriedSdFallback && !string.IsNullOrEmpty(item.SdUrl))
            {
                _hasTriedSdFallback = true;
                PlayerLoadingPanel.Visibility = Visibility.Visible;
                PlayerProgressRing.IsActive = true;
                PlayerStatusTxt.Text = "RETRYING IN SD...";
                await PlayIndexAsync(_playerIndex, "SD");
                return;
            }

            PlayerLoadingPanel.Visibility = Visibility.Visible;
            PlayerProgressRing.IsActive = false;
            PlayerRetryBtn.Visibility = Visibility.Visible;
            string detail = (e != null && !string.IsNullOrEmpty(e.ErrorMessage)) ? e.ErrorMessage : "";
            PlayerStatusTxt.Text = string.IsNullOrEmpty(detail) ? "PLAYBACK FAILED" : ("PLAYBACK FAILED (" + detail + ")");
        }

        private void PlayerTimer_Tick(object sender, object e)
        {
            if (!_isPlayerOpen || PlayerMedia.NaturalDuration.HasTimeSpan == false) return;
            TimeSpan total = PlayerMedia.NaturalDuration.TimeSpan;
            TimeSpan pos = PlayerMedia.Position;
            if (total.TotalSeconds > 0.1)
            {
                _isUpdatingSlider = true;
                PlayerSeekSlider.Value = (pos.TotalSeconds / total.TotalSeconds) * 100.0;
                _isUpdatingSlider = false;
                PlayerTimeTxt.Text = FormatTime(pos) + " / " + FormatTime(total);
            }
        }

        private static string FormatTime(TimeSpan ts)
        {
            int totalSec = (int)ts.TotalSeconds;
            if (totalSec < 0) totalSec = 0;
            return (totalSec / 60).ToString() + ":" + (totalSec % 60).ToString("D2");
        }

        private void PlayerSeekSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (_isUpdatingSlider || !_isPlayerOpen || !PlayerMedia.NaturalDuration.HasTimeSpan) return;
            double total = PlayerMedia.NaturalDuration.TimeSpan.TotalSeconds;
            if (total > 0.1)
            {
                PlayerMedia.Position = TimeSpan.FromSeconds((e.NewValue / 100.0) * total);
            }
        }

        private void Player_ManipulationCompleted(object sender, ManipulationCompletedRoutedEventArgs e)
        {
            if (!_isPlayerOpen || TagsSheetOverlay.Visibility == Visibility.Visible) return;
            double dx = e.Cumulative.Translation.X;
            double dy = e.Cumulative.Translation.Y;
            bool horizDominant = Math.Abs(dx) > Math.Abs(dy) * 1.2;
            if ((horizDominant && dx < -65) || (!horizDominant && dy < -65))
            {
                if (_playerIndex + 1 < _playerItems.Count)
                {
                    var t = PlayIndexAsync(_playerIndex + 1);
                }
            }
            else if ((horizDominant && dx > 65) || (!horizDominant && dy > 65))
            {
                if (_playerIndex > 0)
                {
                    var t = PlayIndexAsync(_playerIndex - 1);
                }
            }
        }

        private void PlayerSurface_Tapped(object sender, TappedRoutedEventArgs e)
        {
            _playerChromeVisible = !_playerChromeVisible;
            Visibility v = _playerChromeVisible ? Visibility.Visible : Visibility.Collapsed;
            PlayerTopBar.Visibility = v;
            PlayerRightRail.Visibility = v;
            PlayerBottomBar.Visibility = v;
        }

        private async void PlayerSurface_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            if (_playerIndex < 0 || _playerIndex >= _playerItems.Count) return;
            GifItem item = _playerItems[_playerIndex];
            if (!_store.IsFavorite(item.Id))
            {
                _store.ToggleFavorite(item);
                await _store.SaveAsync();
                UpdatePlayerActionButtons(item);
            }
            PlayerHeartFlash.Visibility = Visibility.Visible;
            _heartFlashTimer.Stop();
            _heartFlashTimer.Start();
        }

        private void ClosePlayer_Click(object sender, RoutedEventArgs e) { ClosePlayer(); }

        private void PlayerPlayPause_Click(object sender, RoutedEventArgs e)
        {
            if (_isPaused)
            {
                PlayerMedia.Play();
                _isPaused = false;
                PlayerPlayPauseIcon.Text = "\uE769";
            }
            else
            {
                PlayerMedia.Pause();
                _isPaused = true;
                PlayerPlayPauseIcon.Text = "\uE768";
            }
        }

        private void PlayerMute_Click(object sender, RoutedEventArgs e)
        {
            _isMuted = !_isMuted;
            PlayerMedia.IsMuted = _isMuted;
            PlayerMuteIcon.Text = _isMuted ? "\uE74F" : "\uE767";
        }

        private async void PlayerPrev_Click(object sender, RoutedEventArgs e)
        {
            if (_playerIndex > 0) await PlayIndexAsync(_playerIndex - 1);
            else ShowToast("First clip");
        }

        private async void PlayerNext_Click(object sender, RoutedEventArgs e)
        {
            if (_playerIndex + 1 < _playerItems.Count) await PlayIndexAsync(_playerIndex + 1);
            else ShowToast("End of loaded clips");
        }

        private async void PlayerFav_Click(object sender, RoutedEventArgs e)
        {
            if (_playerIndex < 0 || _playerIndex >= _playerItems.Count) return;
            GifItem item = _playerItems[_playerIndex];
            bool fav = _store.ToggleFavorite(item);
            await _store.SaveAsync();
            UpdatePlayerActionButtons(item);
            ShowToast(fav ? "Saved to Favorites" : "Removed from Favorites");
        }

        private async void PlayerFollow_Click(object sender, RoutedEventArgs e)
        {
            if (_playerIndex < 0 || _playerIndex >= _playerItems.Count) return;
            GifItem item = _playerItems[_playerIndex];
            if (string.IsNullOrEmpty(item.UserName)) return;
            bool sub = _store.ToggleSubscription(item.UserName);
            await _store.SaveAsync();
            UpdatePlayerActionButtons(item);
            ShowToast(sub ? ("Followed @" + item.UserName) : ("Unfollowed @" + item.UserName));
        }

        private async void PlayerCreator_Click(object sender, RoutedEventArgs e)
        {
            if (_playerIndex < 0 || _playerIndex >= _playerItems.Count) return;
            string user = _playerItems[_playerIndex].UserName;
            if (!string.IsNullOrEmpty(user))
            {
                await OpenCreatorAsync(user);
            }
        }

        private async void PlayerCycleQuality_Click(object sender, RoutedEventArgs e)
        {
            AppSettings s = _store.Data.Settings;
            int idx = Array.IndexOf(QualityModes, s.VideoQuality);
            s.VideoQuality = QualityModes[(idx + 1) % QualityModes.Length];
            PlayerQualityTxt.Text = s.VideoQuality.ToUpperInvariant();
            await _store.SaveAsync();
            ShowToast("Quality: " + s.VideoQuality);
            await PlayIndexAsync(_playerIndex);
        }

        private async void PlayerRetry_Click(object sender, RoutedEventArgs e)
        {
            if (_playerIndex < 0 || _playerIndex >= _playerItems.Count) return;
            await PlayIndexAsync(_playerIndex);
        }

        private async void PlayerToggleAutoScroll_Click(object sender, RoutedEventArgs e)
        {
            _store.Data.Settings.AutoScroll = !_store.Data.Settings.AutoScroll;
            await _store.SaveAsync();
            PlayerMedia.IsLooping = !_store.Data.Settings.AutoScroll;
            if (_playerIndex >= 0 && _playerIndex < _playerItems.Count)
                UpdatePlayerActionButtons(_playerItems[_playerIndex]);
            ShowToast(_store.Data.Settings.AutoScroll ? "Auto-scroll ON" : "Loop current clip ON");
        }

        private void PlayerCopyLink_Click(object sender, RoutedEventArgs e)
        {
            if (_playerIndex < 0 || _playerIndex >= _playerItems.Count) return;
            try
            {
                DataPackage dp = new DataPackage();
                dp.SetText(_playerItems[_playerIndex].WebUrl);
                Clipboard.SetContent(dp);
                ShowToast("Link copied to clipboard");
            }
            catch
            {
                ShowToast("Could not copy link");
            }
        }

        private async void PlayerOpenWeb_Click(object sender, RoutedEventArgs e)
        {
            if (_playerIndex < 0 || _playerIndex >= _playerItems.Count) return;
            try
            {
                await Launcher.LaunchUriAsync(new Uri(_playerItems[_playerIndex].WebUrl));
            }
            catch
            {
            }
        }

        // ==================== TAGS & FILTER SHEET ====================
        private void OpenTagsSheet_Click(object sender, RoutedEventArgs e)
        {
            if (_playerIndex < 0 || _playerIndex >= _playerItems.Count) return;
            GifItem item = _playerItems[_playerIndex];
            TagsSheetList.Children.Clear();
            ExcludeCreatorBtnTxt.Text = "EXCLUDE CREATOR @" + (item.UserName ?? "").ToUpperInvariant();

            if (item.Tags == null || item.Tags.Count == 0)
            {
                TagsSheetList.Children.Add(new TextBlock { Text = "No tags listed on this clip.", FontSize = 12, Foreground = _palette.TextSecondaryBrush });
            }
            else
            {
                foreach (string tag in item.Tags)
                {
                    Grid row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    Button searchTagBtn = new Button
                    {
                        Background = new SolidColorBrush(Colors.Transparent),
                        BorderThickness = new Thickness(0),
                        Padding = new Thickness(0),
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Left,
                        Content = new Border
                        {
                            Background = _palette.SurfaceAltBrush,
                            BorderBrush = _palette.BorderBrush,
                            BorderThickness = new Thickness(1),
                            Padding = new Thickness(10, 8, 10, 8),
                            Child = new TextBlock { Text = "#" + tag, FontSize = 12, Foreground = new SolidColorBrush(Colors.White) }
                        }
                    };
                    string capturedTag = tag;
                    searchTagBtn.Click += async (s, ev) =>
                    {
                        TagsSheetOverlay.Visibility = Visibility.Collapsed;
                        ClosePlayer();
                        await OpenSearchAsync(capturedTag);
                    };
                    Grid.SetColumn(searchTagBtn, 0);
                    row.Children.Add(searchTagBtn);

                    Button blockTagBtn = new Button
                    {
                        Background = new SolidColorBrush(Colors.Transparent),
                        BorderThickness = new Thickness(0),
                        Padding = new Thickness(0),
                        Margin = new Thickness(6, 0, 0, 0),
                        Content = new Border
                        {
                            Background = new SolidColorBrush(Color.FromArgb(255, 58, 18, 22)),
                            BorderBrush = _palette.AccentBrush,
                            BorderThickness = new Thickness(1),
                            Padding = new Thickness(10, 8, 10, 8),
                            Child = new TextBlock { Text = "EXCLUDE", FontSize = 10, FontWeight = Windows.UI.Text.FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromArgb(255, 255, 138, 149)) }
                        }
                    };
                    blockTagBtn.Click += async (s, ev) =>
                    {
                        _store.AddExcludedTag(capturedTag);
                        await _store.SaveAsync();
                        ShowToast("Excluded #" + capturedTag);
                    };
                    Grid.SetColumn(blockTagBtn, 1);
                    row.Children.Add(blockTagBtn);

                    TagsSheetList.Children.Add(row);
                }
            }
            TagsSheetOverlay.Visibility = Visibility.Visible;
        }

        private void CloseTagsSheet_Click(object sender, RoutedEventArgs e)
        {
            TagsSheetOverlay.Visibility = Visibility.Collapsed;
        }


        private async void PlayerSimilar_Click(object sender, RoutedEventArgs e)
        {
            if (_playerIndex < 0 || _playerIndex >= _playerItems.Count) return;
            GifItem item = _playerItems[_playerIndex];
            string query = (item.Tags != null && item.Tags.Count > 0)
                ? string.Join(",", item.Tags.Take(2))
                : item.UserName;
            if (string.IsNullOrWhiteSpace(query))
            {
                ShowToast("No tags found for similar clips.");
                return;
            }
            ClosePlayer();
            _searchMediaType = "g";
            await OpenSearchAsync(query);
            ShowToast("Similar to #" + query);
        }

        // ==================== FULLSCREEN PINCH-ZOOM IMAGE & GALLERY VIEWER ====================
        private async Task OpenImgViewerAsync(GifItem item)
        {
            if (item == null) return;
            _imgViewerItems = new List<GifItem> { item };
            _imgViewerIndex = 0;
            ImageGalleryOverlay.Visibility = Visibility.Visible;
            var tSbImgHide = UpdateStatusBarAsync(true);
            RenderImgViewerCurrent();

            if (!string.IsNullOrEmpty(item.GalleryId))
            {
                ImgViewerProgress.IsActive = true;
                try
                {
                    List<GifItem> gal = await _api.GetGalleryAsync(item.GalleryId);
                    if (gal != null && gal.Count > 0)
                    {
                        _imgViewerItems = gal;
                        _imgViewerIndex = 0;
                        RenderImgViewerCurrent();
                    }
                }
                catch { }
                finally
                {
                    ImgViewerProgress.IsActive = false;
                }
            }
        }

        private void RenderImgViewerCurrent()
        {
            if (_imgViewerItems == null || _imgViewerItems.Count == 0) return;
            if (_imgViewerIndex < 0) _imgViewerIndex = 0;
            if (_imgViewerIndex >= _imgViewerItems.Count) _imgViewerIndex = _imgViewerItems.Count - 1;
            GifItem cur = _imgViewerItems[_imgViewerIndex];

            ImgViewerCounterTxt.Text = (_imgViewerIndex + 1) + " / " + _imgViewerItems.Count;
            ImgViewerCreatorTxt.Text = string.IsNullOrEmpty(cur.UserName) ? "@creator" : ("@" + cur.UserName);
            ImgViewerDescTxt.Text = cur.Description ?? "";
            ImgViewerDescTxt.Visibility = string.IsNullOrWhiteSpace(cur.Description) ? Visibility.Collapsed : Visibility.Visible;
            ImgViewerGalleryBadgeTxt.Text = _imgViewerItems.Count > 1 ? ("GALLERY (" + _imgViewerItems.Count + ")") : "IMAGE";

            ImgViewerPrevBtn.Visibility = _imgViewerIndex > 0 ? Visibility.Visible : Visibility.Collapsed;
            ImgViewerNextBtn.Visibility = _imgViewerIndex + 1 < _imgViewerItems.Count ? Visibility.Visible : Visibility.Collapsed;

            bool fav = _store.IsFavorite(cur.Id);
            ImgViewerFavIcon.Text = fav ? "\uEB52" : "\uEB51";
            ImgViewerFavIcon.Foreground = fav ? _palette.AccentBrush : new SolidColorBrush(Colors.White);

            string url = !string.IsNullOrEmpty(cur.HdUrl) ? cur.HdUrl : (!string.IsNullOrEmpty(cur.PosterUrl) ? cur.PosterUrl : cur.ThumbnailUrl);
            try
            {
                ImgViewerScroll.ChangeView(0, 0, 1.0f, true);
                if (!string.IsNullOrEmpty(url))
                {
                    ImgViewerImage.Source = new BitmapImage(new Uri(url));
                }
            }
            catch { }
        }

        private void CloseImgViewer()
        {
            ImageGalleryOverlay.Visibility = Visibility.Collapsed;
            ImgViewerImage.Source = null;
            var tSbImgShow = UpdateStatusBarAsync(false);
        }

        private void CloseImgViewer_Click(object sender, RoutedEventArgs e) { CloseImgViewer(); }

        private void ImgViewerPrev_Click(object sender, RoutedEventArgs e)
        {
            if (_imgViewerIndex > 0)
            {
                _imgViewerIndex--;
                RenderImgViewerCurrent();
            }
        }

        private void ImgViewerNext_Click(object sender, RoutedEventArgs e)
        {
            if (_imgViewerIndex + 1 < _imgViewerItems.Count)
            {
                _imgViewerIndex++;
                RenderImgViewerCurrent();
            }
        }

        private async void ImgViewerFav_Click(object sender, RoutedEventArgs e)
        {
            if (_imgViewerIndex < 0 || _imgViewerIndex >= _imgViewerItems.Count) return;
            GifItem cur = _imgViewerItems[_imgViewerIndex];
            bool added = _store.ToggleFavorite(cur);
            await _store.SaveAsync();
            RenderImgViewerCurrent();
            ShowToast(added ? "Saved image" : "Removed from saved");
        }

        private async void ImgViewerCreator_Click(object sender, RoutedEventArgs e)
        {
            if (_imgViewerIndex < 0 || _imgViewerIndex >= _imgViewerItems.Count) return;
            string u = _imgViewerItems[_imgViewerIndex].UserName;
            if (string.IsNullOrWhiteSpace(u)) return;
            CloseImgViewer();
            await OpenCreatorAsync(u);
        }


        private async void PlayerSaveVideo_Click(object sender, RoutedEventArgs e)
        {
            if (_playerIndex < 0 || _playerIndex >= _playerItems.Count) return;
            GifItem item = _playerItems[_playerIndex];
            string url = !string.IsNullOrEmpty(item.HdUrl) ? item.HdUrl : item.SdUrl;
            if (string.IsNullOrEmpty(url))
            {
                ShowToast("No downloadable video URL.");
                return;
            }
            try
            {
                FileSavePicker picker = new FileSavePicker();
                picker.SuggestedStartLocation = PickerLocationId.VideosLibrary;
                string safeUser = string.IsNullOrEmpty(item.UserName) ? "redview" : item.UserName;
                picker.SuggestedFileName = safeUser + "_" + item.Id;
                picker.FileTypeChoices.Add("MP4 Video", new List<string> { ".mp4" });
                StorageFile dest = await picker.PickSaveFileAsync();
                if (dest == null) return;

                ShowToast("Downloading video...");
                StorageFile cached = await _api.TryGetCachedVideoAsync(item, _store.Data.Settings.VideoQuality);
                if (cached != null)
                {
                    await cached.CopyAndReplaceAsync(dest);
                    ShowToast("Saved " + dest.Name);
                    return;
                }
                using (System.Net.Http.HttpClient hc = new System.Net.Http.HttpClient())
                {
                    hc.DefaultRequestHeaders.TryAddWithoutValidation("Referer", "https://www.redgifs.com/");
                    byte[] bytes = await hc.GetByteArrayAsync(url);
                    await FileIO.WriteBytesAsync(dest, bytes);
                }
                ShowToast("Saved " + dest.Name);
            }
            catch (Exception ex)
            {
                ShowToast("Save failed: " + ex.Message);
            }
        }

        private void ImgViewer_ManipulationCompleted(object sender, ManipulationCompletedRoutedEventArgs e)
        {
            if (ImageGalleryOverlay.Visibility != Visibility.Visible) return;
            if (ImgViewerScroll != null && ImgViewerScroll.ZoomFactor > 1.08f) return;
            double dx = e.Cumulative.Translation.X;
            if (dx < -55 && _imgViewerIndex + 1 < _imgViewerItems.Count)
            {
                _imgViewerIndex++;
                RenderImgViewerCurrent();
            }
            else if (dx > 55 && _imgViewerIndex > 0)
            {
                _imgViewerIndex--;
                RenderImgViewerCurrent();
            }
        }

        private async void ImgViewerSave_Click(object sender, RoutedEventArgs e)
        {
            if (_imgViewerIndex < 0 || _imgViewerIndex >= _imgViewerItems.Count) return;
            GifItem cur = _imgViewerItems[_imgViewerIndex];
            string url = !string.IsNullOrEmpty(cur.HdUrl) ? cur.HdUrl : (!string.IsNullOrEmpty(cur.PosterUrl) ? cur.PosterUrl : cur.ThumbnailUrl);
            if (string.IsNullOrEmpty(url)) { ShowToast("No image URL."); return; }
            try
            {
                FileSavePicker picker = new FileSavePicker();
                picker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;
                string safeUser = string.IsNullOrEmpty(cur.UserName) ? "redview" : cur.UserName;
                picker.SuggestedFileName = safeUser + "_" + cur.Id;
                picker.FileTypeChoices.Add("JPEG Image", new List<string> { ".jpg" });
                StorageFile dest = await picker.PickSaveFileAsync();
                if (dest == null) return;
                ShowToast("Saving image...");
                using (System.Net.Http.HttpClient hc = new System.Net.Http.HttpClient())
                {
                    hc.DefaultRequestHeaders.TryAddWithoutValidation("Referer", "https://www.redgifs.com/");
                    byte[] bytes = await hc.GetByteArrayAsync(url);
                    await FileIO.WriteBytesAsync(dest, bytes);
                }
                ShowToast("Saved " + dest.Name);
            }
            catch (Exception ex)
            {
                ShowToast("Save failed: " + ex.Message);
            }
        }

        private async void ImgViewerOpenWeb_Click(object sender, RoutedEventArgs e)
        {
            if (_imgViewerIndex < 0 || _imgViewerIndex >= _imgViewerItems.Count) return;
            try
            {
                await Windows.System.Launcher.LaunchUriAsync(new Uri(_imgViewerItems[_imgViewerIndex].WebUrl));
            }
            catch { }
        }

        private async void ExcludeCurrentCreator_Click(object sender, RoutedEventArgs e)
        {
            if (_playerIndex < 0 || _playerIndex >= _playerItems.Count) return;
            string user = _playerItems[_playerIndex].UserName;
            if (!string.IsNullOrEmpty(user))
            {
                _store.AddExcludedCreator(user);
                await _store.SaveAsync();
                TagsSheetOverlay.Visibility = Visibility.Collapsed;
                ShowToast("Excluded @" + user);
            }
        }

        private static bool IsInternetAvailable()
        {
            try
            {
                var profile = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
                if (profile == null) return false;
                var lvl = profile.GetNetworkConnectivityLevel();
                return lvl == Windows.Networking.Connectivity.NetworkConnectivityLevel.InternetAccess
                    || lvl == Windows.Networking.Connectivity.NetworkConnectivityLevel.ConstrainedInternetAccess;
            }
            catch { return true; }
        }

        // ==================== SEARCH ====================
        private async void ExploreSearch_Click(object sender, RoutedEventArgs e)
        {
            await ExecuteScopedSearchAsync(ExploreSearchBox.Text);
        }

        private async void ExploreSearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter)
            {
                await ExecuteScopedSearchAsync(ExploreSearchBox.Text);
            }
        }

        private async void ExploreSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string q = (ExploreSearchBox.Text ?? "").Trim().TrimStart('#').Trim();
            if (_suggestCts != null)
            {
                try { _suggestCts.Cancel(); } catch { }
                try { _suggestCts.Dispose(); } catch { }
            }
            if (q.Length < 2 || q.StartsWith("@") || _searchScope != "CLIPS")
            {
                SearchSuggestSection.Visibility = Visibility.Collapsed;
                SearchSuggestPanel.Children.Clear();
                return;
            }

            _suggestCts = new CancellationTokenSource();
            CancellationToken ct = _suggestCts.Token;
            try
            {
                await Task.Delay(320, ct);
                if (ct.IsCancellationRequested || !IsInternetAvailable()) return;
                List<string> suggestions = await _api.GetTagSuggestionsAsync(q, ct);
                if (ct.IsCancellationRequested) return;
                SearchSuggestPanel.Children.Clear();
                if (suggestions.Count == 0)
                {
                    SearchSuggestSection.Visibility = Visibility.Collapsed;
                    return;
                }
                SearchSuggestSection.Visibility = Visibility.Visible;
                StackPanel row = null;
                int cap = Math.Min(suggestions.Count, 12);
                for (int i = 0; i < cap; i++)
                {
                    if (i % 3 == 0)
                    {
                        row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
                        SearchSuggestPanel.Children.Add(row);
                    }
                    string capTag = suggestions[i];
                    row.Children.Add(MakeTagStripTile("#" + capTag, false, async () => await OpenSearchAsync(capTag)));
                }
            }
            catch { }
        }

        private void UpdateSearchScopeUI()
        {
            SolidColorBrush transparent = new SolidColorBrush(Colors.Transparent);
            SearchScopeClipsBar.BorderBrush = _searchScope == "CLIPS" ? _palette.AccentBrush : transparent;
            SearchScopeClipsTxt.Foreground = _searchScope == "CLIPS" ? _palette.TextPrimaryBrush : _palette.TextSecondaryBrush;
            SearchScopeCreatorsBar.BorderBrush = _searchScope == "CREATORS" ? _palette.AccentBrush : transparent;
            SearchScopeCreatorsTxt.Foreground = _searchScope == "CREATORS" ? _palette.TextPrimaryBrush : _palette.TextSecondaryBrush;
            SearchScopeNichesBar.BorderBrush = _searchScope == "NICHES" ? _palette.AccentBrush : transparent;
            SearchScopeNichesTxt.Foreground = _searchScope == "NICHES" ? _palette.TextPrimaryBrush : _palette.TextSecondaryBrush;
        }

        private async void SearchScopeClips_Click(object sender, RoutedEventArgs e)
        {
            _searchScope = "CLIPS";
            UpdateSearchScopeUI();
            SearchInlineResultsPanel.Children.Clear();
            if (!string.IsNullOrWhiteSpace(ExploreSearchBox.Text)) await ExecuteScopedSearchAsync(ExploreSearchBox.Text);
        }

        private async void SearchScopeCreators_Click(object sender, RoutedEventArgs e)
        {
            _searchScope = "CREATORS";
            UpdateSearchScopeUI();
            SearchSuggestSection.Visibility = Visibility.Collapsed;
            if (!string.IsNullOrWhiteSpace(ExploreSearchBox.Text)) await ExecuteScopedSearchAsync(ExploreSearchBox.Text);
        }

        private async void SearchScopeNiches_Click(object sender, RoutedEventArgs e)
        {
            _searchScope = "NICHES";
            UpdateSearchScopeUI();
            SearchSuggestSection.Visibility = Visibility.Collapsed;
            if (!string.IsNullOrWhiteSpace(ExploreSearchBox.Text)) await ExecuteScopedSearchAsync(ExploreSearchBox.Text);
        }

        private async Task ExecuteScopedSearchAsync(string query)
        {
            string clean = (query ?? "").Trim();
            if (string.IsNullOrWhiteSpace(clean)) return;

            if (_searchScope == "CLIPS" || clean.StartsWith("@"))
            {
                await OpenSearchAsync(clean);
                return;
            }

            if (!IsInternetAvailable())
            {
                ShowToast("Offline — reconnect to search.");
                return;
            }

            _store.RecordSearch(clean);
            await _store.SaveAsync();
            SearchInlineResultsPanel.Children.Clear();
            SearchInlineProgress.Visibility = Visibility.Visible;
            SearchInlineProgress.IsActive = true;

            try
            {
                if (_searchScope == "CREATORS")
                {
                    List<CreatorProfile> creators = await _api.SearchCreatorsAsync(clean, 1, 24);
                    if (creators.Count == 0)
                    {
                        SearchInlineResultsPanel.Children.Add(new TextBlock { Text = "No creators matched '" + clean + "'.", FontSize = 12, Foreground = _palette.TextSecondaryBrush, Margin = new Thickness(0, 6, 0, 6) });
                    }
                    else
                    {
                        foreach (CreatorProfile p in creators)
                        {
                            CreatorProfile capP = p;
                            Border card = new Border { Background = _palette.SurfaceBrush, BorderBrush = _palette.AccentBrush, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 6) };
                            StackPanel sp = new StackPanel();
                            sp.Children.Add(new TextBlock { Text = "@" + capP.UserName + (capP.Verified ? "  ✓" : ""), FontSize = 14, FontWeight = Windows.UI.Text.FontWeights.SemiBold, Foreground = _palette.TextPrimaryBrush });
                            sp.Children.Add(new TextBlock { Text = GifItem.FormatCount(capP.Followers) + " followers  •  " + GifItem.FormatCount(capP.GifsCount) + " clips", FontSize = 11, Foreground = _palette.TextSecondaryBrush });
                            Button b = new Button { Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0), Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = sp };
                            b.Click += async (s, args) => await OpenCreatorAsync(capP.UserName);
                            card.Child = b;
                            SearchInlineResultsPanel.Children.Add(card);
                        }
                    }
                }
                else if (_searchScope == "NICHES")
                {
                    List<NicheItem> niches = await _api.SearchNichesAsync(clean, 1, 24);
                    if (niches.Count == 0)
                    {
                        SearchInlineResultsPanel.Children.Add(new TextBlock { Text = "No niches matched '" + clean + "'.", FontSize = 12, Foreground = _palette.TextSecondaryBrush, Margin = new Thickness(0, 6, 0, 6) });
                    }
                    else
                    {
                        foreach (NicheItem n in niches)
                        {
                            NicheItem capN = n;
                            Border card = new Border { Background = _palette.SurfaceBrush, BorderBrush = _palette.AccentBrush, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 6) };
                            StackPanel sp = new StackPanel();
                            sp.Children.Add(new TextBlock { Text = capN.Name, FontSize = 14, FontWeight = Windows.UI.Text.FontWeights.SemiBold, Foreground = _palette.TextPrimaryBrush });
                            sp.Children.Add(new TextBlock { Text = GifItem.FormatCount(capN.Subscribers) + " members  •  " + GifItem.FormatCount(capN.GifsCount) + " clips", FontSize = 11, Foreground = _palette.TextSecondaryBrush });
                            Button b = new Button { Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0), Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = sp };
                            b.Click += async (s, args) => await OpenNicheAsync(capN);
                            card.Child = b;
                            SearchInlineResultsPanel.Children.Add(card);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                ShowToast("Search error: " + ex.Message);
            }
            finally
            {
                SearchInlineProgress.IsActive = false;
                SearchInlineProgress.Visibility = Visibility.Collapsed;
            }
        }

        private async void RefreshTrendingTags_Click(object sender, RoutedEventArgs e)
        {
            await LoadTrendingTagsAsync(true);
        }

        private async Task LoadTrendingTagsAsync(bool showToast)
        {
            if (!IsInternetAvailable()) return;
            try
            {
                List<string> live = await _api.GetTrendingTagsAsync();
                if (live.Count > 0)
                {
                    _officialTrendingTags = live;
                    RenderPopularTags();
                    if (showToast) ShowToast("Loaded " + live.Count + " trending tags");
                }
            }
            catch { }
        }

        private async void ClearSearchHistory_Click(object sender, RoutedEventArgs e)
        {
            _store.Data.SearchHistory.Clear();
            await _store.SaveAsync();
            RenderRecentSearches();
            ShowToast("Search history cleared");
        }

        private void RenderRecentSearches()
        {
            RecentSearchesPanel.Children.Clear();
            List<string> hist = _store.Data.SearchHistory;
            RecentSearchesHeader.Visibility = hist.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (hist.Count == 0)
            {
                RenderPopularTags();
                return;
            }

            int show = Math.Min(hist.Count, 12);
            for (int i = 0; i < show; i++)
            {
                string q = hist[i];
                Button btn = new Button
                {
                    Background = new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(0),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Margin = new Thickness(0, 0, 0, 6),
                    Content = new Border
                    {
                        Background = _palette.SurfaceBrush,
                        BorderBrush = _palette.BorderBrush,
                        BorderThickness = new Thickness(1),
                        Padding = new Thickness(12, 8, 12, 8),
                        Child = new TextBlock { Text = q, FontSize = 13, Foreground = _palette.TextPrimaryBrush }
                    }
                };
                string captured = q;
                btn.Click += async (s, e) => await OpenSearchAsync(captured);
                RecentSearchesPanel.Children.Add(btn);
            }
            RenderPopularTags();
        }

        private void RenderPopularTags()
        {
            PopularTagsPanel.Children.Clear();
            List<string> tags = new List<string>();
            if (_officialTrendingTags.Count > 0)
            {
                tags.AddRange(_officialTrendingTags.Take(24));
            }
            else if (_rawItems.Count > 0)
            {
                Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (GifItem g in _rawItems)
                {
                    if (g.Tags == null) continue;
                    foreach (string t in g.Tags)
                    {
                        if (string.IsNullOrWhiteSpace(t)) continue;
                        string k = t.Trim();
                        counts[k] = counts.ContainsKey(k) ? counts[k] + 1 : 1;
                    }
                }
                tags.AddRange(counts.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).Take(12));
            }
            if (tags.Count < 8)
            {
                string[] defaults = new string[] { "amateur", "vertical", "sound", "verified", "trending", "hd", "solo", "dance", "pov", "cosplay" };
                foreach (string d in defaults)
                {
                    if (!tags.Contains(d, StringComparer.OrdinalIgnoreCase)) tags.Add(d);
                }
            }

            StackPanel row = null;
            for (int i = 0; i < tags.Count; i++)
            {
                if (i % 3 == 0)
                {
                    row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
                    PopularTagsPanel.Children.Add(row);
                }
                string captured = tags[i];
                Button b = MakeTagStripTile("#" + captured, false, async () => await OpenSearchAsync(captured));
                row.Children.Add(b);
            }
        }

        // ==================== NICHES DIRECTORY ====================
        private async void RefreshNiches_Click(object sender, RoutedEventArgs e)
        {
            await LoadNichesAsync(true);
        }

        private async void LoadMoreNiches_Click(object sender, RoutedEventArgs e)
        {
            await LoadNichesAsync(false);
        }

        private async Task LoadNichesAsync(bool reset = true)
        {
            if (reset)
            {
                _nichesPage = 1;
                NichesListPanel.Children.Clear();
                LoadMoreNichesBtn.Visibility = Visibility.Collapsed;
                NichesProgressRing.Visibility = Visibility.Visible;
                NichesProgressRing.IsActive = true;
            }
            else
            {
                _nichesPage++;
                LoadMoreNichesTxt.Text = "LOADING...";
            }
            try
            {
                List<NicheItem> niches = await _api.GetNichesSortedAsync(_nichesSortOrder, _nichesPage, 30);
                LoadMoreNichesBtn.Visibility = (niches.Count >= 15 && _nichesPage < 20) ? Visibility.Visible : Visibility.Collapsed;
                LoadMoreNichesTxt.Text = "LOAD MORE NICHES";
                NichesProgressRing.IsActive = false;
                NichesProgressRing.Visibility = Visibility.Collapsed;

                foreach (NicheItem n in niches)
                {
                    Border card = new Border
                    {
                        Background = _palette.SurfaceBrush,
                        BorderBrush = _palette.BorderBrush,
                        BorderThickness = new Thickness(1),
                        Padding = new Thickness(8),
                        Margin = new Thickness(0, 0, 0, 6)
                    };

                    Grid g = new Grid();
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                    Border thumb = new Border { Width = 56, Height = 56, Background = _palette.SurfaceAltBrush };
                    if (!string.IsNullOrEmpty(n.ThumbnailUrl))
                    {
                        Image img = new Image { Stretch = Stretch.UniformToFill };
                        img.Source = new BitmapImage { DecodePixelWidth = 120, UriSource = new Uri(n.ThumbnailUrl) };
                        thumb.Child = img;
                    }
                    Grid.SetColumn(thumb, 0);
                    g.Children.Add(thumb);

                    StackPanel sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                    sp.Children.Add(new TextBlock
                    {
                        Text = n.Name,
                        FontSize = 14,
                        FontWeight = Windows.UI.Text.FontWeights.SemiBold,
                        Foreground = _palette.TextPrimaryBrush
                    });
                    sp.Children.Add(new TextBlock
                    {
                        Text = GifItem.FormatCount(n.Subscribers) + " MEMBERS  •  " + GifItem.FormatCount(n.GifsCount) + " CLIPS",
                        FontSize = 10,
                        Foreground = _palette.TextSecondaryBrush,
                        Margin = new Thickness(0, 3, 0, 0)
                    });
                    Grid.SetColumn(sp, 1);
                    g.Children.Add(sp);

                    card.Child = g;

                    Button tap = new Button
                    {
                        Background = new SolidColorBrush(Colors.Transparent),
                        BorderThickness = new Thickness(0),
                        Padding = new Thickness(0),
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Stretch,
                        Content = card
                    };
                    NicheItem captured = n;
                    tap.Click += async (s, e) => await OpenNicheAsync(captured);
                    NichesListPanel.Children.Add(tap);
                }
            }
            catch (Exception ex)
            {
                NichesProgressRing.IsActive = false;
                NichesProgressRing.Visibility = Visibility.Collapsed;
                NichesListPanel.Children.Add(new TextBlock
                {
                    Text = "Could not load niches: " + ex.Message,
                    FontSize = 12,
                    Foreground = _palette.TextSecondaryBrush,
                    TextWrapping = TextWrapping.Wrap
                });
            }
        }

        // ==================== CREATORS DIRECTORY ====================
        private async void RefreshCreators_Click(object sender, RoutedEventArgs e)
        {
            await LoadCreatorsAsync(true);
        }

        private async void LoadMoreCreators_Click(object sender, RoutedEventArgs e)
        {
            await LoadCreatorsAsync(false);
        }

        private async Task LoadCreatorsAsync(bool reset = true)
        {
            if (reset)
            {
                _creatorsPage = 1;
                CreatorsListPanel.Children.Clear();
                LoadMoreCreatorsBtn.Visibility = Visibility.Collapsed;
                CreatorsProgressRing.Visibility = Visibility.Visible;
                CreatorsProgressRing.IsActive = true;
            }
            else
            {
                _creatorsPage++;
                LoadMoreCreatorsTxt.Text = "LOADING...";
            }
            try
            {
                List<CreatorProfile> creators = await _api.GetCreatorsSortedAsync(_creatorsSortOrder, _creatorsVerifiedOnly, _creatorsPage, 30);
                LoadMoreCreatorsBtn.Visibility = (creators.Count >= 10 && _creatorsPage < 20) ? Visibility.Visible : Visibility.Collapsed;
                LoadMoreCreatorsTxt.Text = "LOAD MORE CREATORS";
                CreatorsProgressRing.IsActive = false;
                CreatorsProgressRing.Visibility = Visibility.Collapsed;

                foreach (CreatorProfile c in creators)
                {
                    Border card = new Border
                    {
                        Background = _palette.SurfaceBrush,
                        BorderBrush = _palette.BorderBrush,
                        BorderThickness = new Thickness(1),
                        Padding = new Thickness(8),
                        Margin = new Thickness(0, 0, 0, 6)
                    };

                    Grid g = new Grid();
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    Border avatar = new Border { Width = 50, Height = 50, Background = _palette.AccentBrush };
                    SetAvatarBox(avatar, c.ProfileImageUrl, c.UserName, 18);
                    Grid.SetColumn(avatar, 0);
                    g.Children.Add(avatar);

                    StackPanel info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) };
                    StackPanel nameRow = new StackPanel { Orientation = Orientation.Horizontal };
                    nameRow.Children.Add(new TextBlock
                    {
                        Text = "@" + c.UserName,
                        FontSize = 14,
                        FontWeight = Windows.UI.Text.FontWeights.SemiBold,
                        Foreground = _palette.TextPrimaryBrush,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    if (c.Verified)
                    {
                        nameRow.Children.Add(new TextBlock
                        {
                            Text = "\uE73E",
                            FontFamily = Mdl2Font,
                            FontSize = 11,
                            Foreground = _palette.AccentBrush,
                            VerticalAlignment = VerticalAlignment.Center,
                            Margin = new Thickness(5, 0, 0, 0)
                        });
                    }
                    info.Children.Add(nameRow);
                    info.Children.Add(new TextBlock
                    {
                        Text = GifItem.FormatCount(c.Followers) + " FOLLOWERS  •  " + GifItem.FormatCount(c.Views) + " VIEWS",
                        FontSize = 10,
                        Foreground = _palette.TextSecondaryBrush,
                        Margin = new Thickness(0, 3, 0, 0)
                    });

                    Button openProfileBtn = new Button
                    {
                        Background = new SolidColorBrush(Colors.Transparent),
                        BorderThickness = new Thickness(0),
                        Padding = new Thickness(0),
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Left,
                        Content = info
                    };
                    string capturedUser = c.UserName;
                    openProfileBtn.Click += async (s, e) => await OpenCreatorAsync(capturedUser);
                    Grid.SetColumn(openProfileBtn, 1);
                    g.Children.Add(openProfileBtn);

                    bool isSub = _store.IsSubscribed(c.UserName);
                    Border followBox = new Border
                    {
                        Background = isSub ? _palette.SurfaceAltBrush : _palette.AccentBrush,
                        Padding = new Thickness(10, 6, 10, 6),
                        Child = new TextBlock { Text = isSub ? "FOLLOWING" : "FOLLOW", FontSize = 10, FontWeight = Windows.UI.Text.FontWeights.Bold, Foreground = new SolidColorBrush(Colors.White) }
                    };
                    Button followBtn = new Button
                    {
                        Background = new SolidColorBrush(Colors.Transparent),
                        BorderThickness = new Thickness(0),
                        Padding = new Thickness(0),
                        VerticalAlignment = VerticalAlignment.Center,
                        Content = followBox
                    };
                    followBtn.Click += async (s, e) =>
                    {
                        bool nowSub = _store.ToggleSubscription(capturedUser);
                        await _store.SaveAsync();
                        followBox.Background = nowSub ? _palette.SurfaceAltBrush : _palette.AccentBrush;
                        ((TextBlock)followBox.Child).Text = nowSub ? "FOLLOWING" : "FOLLOW";
                    };
                    Grid.SetColumn(followBtn, 2);
                    g.Children.Add(followBtn);

                    card.Child = g;
                    CreatorsListPanel.Children.Add(card);
                }
            }
            catch (Exception ex)
            {
                CreatorsProgressRing.IsActive = false;
                CreatorsProgressRing.Visibility = Visibility.Collapsed;
                CreatorsListPanel.Children.Add(new TextBlock
                {
                    Text = "Could not load creators: " + ex.Message,
                    FontSize = 12,
                    Foreground = _palette.TextSecondaryBrush,
                    TextWrapping = TextWrapping.Wrap
                });
            }
        }

        // ==================== WATCH HISTORY ====================
        private void RenderHistory()
        {
            HistoryListPanel.Children.Clear();
            List<GifItem> hist = _store.Data.WatchHistory;
            HistoryEmptyTxt.Visibility = hist.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (hist.Count == 0) return;

            for (int i = 0; i < hist.Count; i++)
            {
                GifItem item = hist[i];
                int capturedIdx = i;

                Border card = new Border
                {
                    Background = _palette.SurfaceBrush,
                    BorderBrush = _palette.BorderBrush,
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(8),
                    Margin = new Thickness(0, 0, 0, 6)
                };

                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(74) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                Border thumbBox = new Border { Width = 70, Height = 70, Background = _palette.SurfaceAltBrush };
                if (!string.IsNullOrEmpty(item.BestThumbUrl))
                {
                    Image img = new Image { Stretch = Stretch.UniformToFill };
                    img.Source = new BitmapImage { DecodePixelWidth = 160, UriSource = new Uri(item.BestThumbUrl) };
                    thumbBox.Child = img;
                }
                Grid.SetColumn(thumbBox, 0);
                g.Children.Add(thumbBox);

                StackPanel meta = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                meta.Children.Add(new TextBlock
                {
                    Text = "@" + (string.IsNullOrEmpty(item.UserName) ? "unknown" : item.UserName),
                    FontSize = 13,
                    FontWeight = Windows.UI.Text.FontWeights.Bold,
                    Foreground = _palette.TextPrimaryBrush
                });
                meta.Children.Add(new TextBlock
                {
                    Text = item.DurationText + "  •  " + GifItem.FormatCount(item.Likes) + " LIKES  •  " + GifItem.FormatCount(item.Views) + " VIEWS",
                    FontSize = 10,
                    Foreground = _palette.TextSecondaryBrush,
                    Margin = new Thickness(0, 2, 0, 0)
                });
                if (item.Tags != null && item.Tags.Count > 0)
                {
                    meta.Children.Add(new TextBlock
                    {
                        Text = string.Join("  ", item.Tags.Take(3).Select(t => "#" + t)),
                        FontSize = 10,
                        Foreground = _palette.AccentBrush,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        Margin = new Thickness(0, 3, 0, 0)
                    });
                }
                Grid.SetColumn(meta, 1);
                g.Children.Add(meta);

                card.Child = g;

                Button tap = new Button
                {
                    Background = new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(0),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Content = card
                };
                tap.Click += (s, e) => OpenPlayer(_store.Data.WatchHistory, capturedIdx);
                HistoryListPanel.Children.Add(tap);
            }
        }

        // ==================== SETTINGS ====================
        private void BuildSettingsUI()
        {
            AppSettings s = _store.Data.Settings;
            _suppressToggleEvents = true;
            AutoScrollToggle.IsOn = s.AutoScroll;
            StartMutedToggle.IsOn = s.StartMuted;
            RandomizeFavsToggle.IsOn = s.RandomizeFavorites;
            PrivacyShieldToggle.IsOn = s.PrivacyShieldEnabled;
            ApiUrlBox.Text = s.ApiBaseUrl;
            RefreshCacheSizeLabelAsync();
            _suppressToggleEvents = false;

            ThemeButtonsPanel.Children.Clear();
            StackPanel row1 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            StackPanel row2 = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < ThemeService.AllThemes.Length; i++)
            {
                string tName = ThemeService.AllThemes[i];
                Button b = MakeMetroOptionTile(tName, s.Theme == tName, async () =>
                {
                    _store.Data.Settings.Theme = tName;
                    await _store.SaveAsync();
                    ApplyTheme(tName);
                });
                if (i < 4) row1.Children.Add(b);
                else row2.Children.Add(b);
            }
            ThemeButtonsPanel.Children.Add(row1);
            ThemeButtonsPanel.Children.Add(row2);

            BuildAppLockSettingsButtons();

            DefaultFeedPanel.Children.Clear();
            string[] feeds = new string[] { "Global", "Subscriptions", "Favorites" };
            string[] feedLabels = new string[] { "For You", "Following", "Saved" };
            for (int i = 0; i < feeds.Length; i++)
            {
                string captured = feeds[i];
                DefaultFeedPanel.Children.Add(MakeMetroOptionTile(feedLabels[i], s.DefaultFeed == captured, async () =>
                {
                    _store.Data.Settings.DefaultFeed = captured;
                    await _store.SaveAsync();
                    BuildSettingsUI();
                }));
            }

            LayoutOptionsPanel.Children.Clear();
            foreach (string l in LayoutModes)
            {
                string captured = l;
                string label = l == "Staggered" ? "Masonry" : (l == "Fullscreen" ? "Feed" : l);
                LayoutOptionsPanel.Children.Add(MakeMetroOptionTile(label, s.LayoutMode == l, async () =>
                {
                    _store.Data.Settings.LayoutMode = captured;
                    await _store.SaveAsync();
                    UpdateTopControlsUI();
                    BuildSettingsUI();
                }));
            }

            ColumnsOptionsPanel.Children.Clear();
            int[] cols = new int[] { 2, 3, 4 };
            foreach (int c in cols)
            {
                int captured = c;
                ColumnsOptionsPanel.Children.Add(MakeMetroOptionTile(c + " Cols", s.GridColumns == c, async () =>
                {
                    _store.Data.Settings.GridColumns = captured;
                    await _store.SaveAsync();
                    UpdateTopControlsUI();
                    BuildSettingsUI();
                }));
            }

            QualityOptionsPanel.Children.Clear();
            foreach (string q in QualityModes)
            {
                string captured = q;
                QualityOptionsPanel.Children.Add(MakeMetroOptionTile(q, s.VideoQuality == q, async () =>
                {
                    _store.Data.Settings.VideoQuality = captured;
                    await _store.SaveAsync();
                    BuildSettingsUI();
                }));
            }

            ExcludedTagsPanel.Children.Clear();
            if (_store.Data.ExcludedTags.Count == 0)
            {
                ExcludedTagsPanel.Children.Add(new TextBlock { Text = "None. Tap the Tags icon in the player to exclude any tag.", FontSize = 12, Foreground = _palette.TextSecondaryBrush });
            }
            else
            {
                foreach (string t in _store.Data.ExcludedTags)
                {
                    string captured = t;
                    ExcludedTagsPanel.Children.Add(MakeRemovableChip("#" + t, async () =>
                    {
                        _store.RemoveExcludedTag(captured);
                        await _store.SaveAsync();
                        BuildSettingsUI();
                    }));
                }
            }

            ExcludedCreatorsPanel.Children.Clear();
            if (_store.Data.ExcludedCreators.Count == 0)
            {
                ExcludedCreatorsPanel.Children.Add(new TextBlock { Text = "None. Tap the Tags icon in the player to exclude a creator.", FontSize = 12, Foreground = _palette.TextSecondaryBrush });
            }
            else
            {
                foreach (string c in _store.Data.ExcludedCreators)
                {
                    string captured = c;
                    ExcludedCreatorsPanel.Children.Add(MakeRemovableChip("@" + c, async () =>
                    {
                        _store.RemoveExcludedCreator(captured);
                        await _store.SaveAsync();
                        BuildSettingsUI();
                    }));
                }
            }
        }

        private Button MakeMetroOptionTile(string label, bool active, Action onClick)
        {
            Button btn = new Button
            {
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 6, 0),
                Content = new Border
                {
                    Background = active ? _palette.AccentBrush : _palette.SurfaceBrush,
                    BorderBrush = active ? _palette.AccentBrush : _palette.BorderBrush,
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(10, 6, 10, 6),
                    Child = new TextBlock
                    {
                        Text = label.ToUpperInvariant(),
                        FontSize = 11,
                        FontWeight = active ? Windows.UI.Text.FontWeights.Bold : Windows.UI.Text.FontWeights.SemiBold,
                        Foreground = active ? new SolidColorBrush(Colors.White) : _palette.TextPrimaryBrush
                    }
                }
            };
            btn.Click += (s, e) => onClick();
            return btn;
        }

        private UIElement MakeRemovableChip(string label, Action onRemove)
        {
            Grid row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Border box = new Border
            {
                Background = _palette.SurfaceBrush,
                BorderBrush = _palette.BorderBrush,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 6, 10, 6),
                Child = new TextBlock { Text = label, FontSize = 12, Foreground = _palette.TextPrimaryBrush }
            };
            Grid.SetColumn(box, 0);
            row.Children.Add(box);

            Button rm = new Button
            {
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Margin = new Thickness(6, 0, 0, 0),
                Content = new Border
                {
                    Background = _palette.SurfaceAltBrush,
                    BorderBrush = _palette.BorderBrush,
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(10, 6, 10, 6),
                    Child = new TextBlock { Text = "REMOVE", FontSize = 10, FontWeight = Windows.UI.Text.FontWeights.Bold, Foreground = _palette.AccentBrush }
                }
            };
            rm.Click += (s, e) => onRemove();
            Grid.SetColumn(rm, 1);
            row.Children.Add(rm);
            return row;
        }

        private async void SettingsToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressToggleEvents || !_isInitialized) return;
            _store.Data.Settings.AutoScroll = AutoScrollToggle.IsOn;
            _store.Data.Settings.StartMuted = StartMutedToggle.IsOn;
            _store.Data.Settings.RandomizeFavorites = RandomizeFavsToggle.IsOn;
            _store.Data.Settings.PrivacyShieldEnabled = PrivacyShieldToggle.IsOn;
            SyncScreenCapturePolicy();
            _isMuted = StartMutedToggle.IsOn;
            await _store.SaveAsync();
            UpdateTopControlsUI();
        }

        private async void ExportData_Click(object sender, RoutedEventArgs e)
        {
            _suppressNextDeactivateLock = true;
            string msg = await _store.ExportToFileAsync();
            _suppressNextDeactivateLock = false;
            SettingsStatusTxt.Text = msg;
            ShowToast(msg);
        }

        private async void ImportData_Click(object sender, RoutedEventArgs e)
        {
            _suppressNextDeactivateLock = true;
            string msg = await _store.ImportFromFileAsync();
            _suppressNextDeactivateLock = false;
            SettingsStatusTxt.Text = msg;
            ApplyTheme(_store.Data.Settings.Theme);
            UpdateTopControlsUI();
            BuildSettingsUI();
            ShowToast(msg);
        }

        private async void RefreshCacheSizeLabelAsync()
        {
            long bytes = await _api.GetVideoCacheSizeBytesAsync();
            double mb = bytes / (1024.0 * 1024.0);
            ClearCacheTxt.Text = "CLEAR VIDEO CACHE (" + mb.ToString("0.0") + " MB)";
        }

        private async void ClearCache_Click(object sender, RoutedEventArgs e)
        {
            long freed = await _api.ClearVideoCacheAsync();
            double mb = freed / (1024.0 * 1024.0);
            string msg = "Cleared " + mb.ToString("0.0") + " MB of cached video";
            SettingsStatusTxt.Text = msg;
            ClearCacheTxt.Text = "CLEAR VIDEO CACHE (0.0 MB)";
            ShowToast(msg);
        }

        private async void SaveApiUrl_Click(object sender, RoutedEventArgs e)
        {
            string url = (ApiUrlBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(url)) url = "https://api.redgifs.com/v2";
            _store.Data.Settings.ApiBaseUrl = url;
            _api.ApiBaseUrl = url;
            await _store.SaveAsync();
            SettingsStatusTxt.Text = "API URL saved: " + url;
            ShowToast("API URL updated");
        }

        // ==================== METRO PIN & PATTERN APP LOCK ====================
        private bool HasPinConfigured()
        {
            return !string.IsNullOrEmpty(_store.Data.Settings.AppLockPinHash);
        }

        private bool HasPatternConfigured()
        {
            return !string.IsNullOrEmpty(_store.Data.Settings.AppLockPatternHash);
        }

        private bool IsAppLockActive()
        {
            return _store.Data.Settings.AppLockEnabled && (HasPinConfigured() || HasPatternConfigured());
        }

        private static string HashSecret(string raw)
        {
            try
            {
                HashAlgorithmProvider alg = HashAlgorithmProvider.OpenAlgorithm(HashAlgorithmNames.Sha256);
                IBuffer buf = CryptographicBuffer.ConvertStringToBinary("RedViewW10M::" + (raw ?? ""), BinaryStringEncoding.Utf8);
                IBuffer hashed = alg.HashData(buf);
                return CryptographicBuffer.EncodeToHexString(hashed);
            }
            catch
            {
                return raw ?? "";
            }
        }

        private static Point GetPatternNodeCenter(int index)
        {
            int col = index % 3;
            int row = index / 3;
            return new Point(40.0 + col * 80.0, 40.0 + row * 80.0);
        }

        private void InitPatternGridVisuals()
        {
            PatternNodesCanvas.Children.Clear();
            for (int i = 0; i < 9; i++)
            {
                Point c = GetPatternNodeCenter(i);
                Border core = new Border
                {
                    Width = 10,
                    Height = 10,
                    Background = new SolidColorBrush(Color.FromArgb(255, 110, 110, 125)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Border box = new Border
                {
                    Width = 34,
                    Height = 34,
                    Background = new SolidColorBrush(Color.FromArgb(255, 14, 14, 18)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(255, 48, 48, 60)),
                    BorderThickness = new Thickness(2),
                    Child = core
                };
                Canvas.SetLeft(box, c.X - 17.0);
                Canvas.SetTop(box, c.Y - 17.0);
                PatternNodesCanvas.Children.Add(box);
                _patternNodeBoxes[i] = box;
                _patternNodeCores[i] = core;
            }
        }

        private void RenderPatternVisuals()
        {
            PatternLinesCanvas.Children.Clear();
            SolidColorBrush accent = _palette.AccentBrush;
            SolidColorBrush idleBorder = new SolidColorBrush(Color.FromArgb(255, 48, 48, 60));
            SolidColorBrush idleCore = new SolidColorBrush(Color.FromArgb(255, 110, 110, 125));

            for (int i = 0; i < 9; i++)
            {
                if (_patternNodeBoxes[i] == null) continue;
                bool active = _patternPoints.Contains(i);
                _patternNodeBoxes[i].BorderBrush = active ? accent : idleBorder;
                _patternNodeCores[i].Background = active ? accent : idleCore;
            }

            for (int i = 0; i + 1 < _patternPoints.Count; i++)
            {
                Point p1 = GetPatternNodeCenter(_patternPoints[i]);
                Point p2 = GetPatternNodeCenter(_patternPoints[i + 1]);
                PatternLinesCanvas.Children.Add(new Line
                {
                    X1 = p1.X,
                    Y1 = p1.Y,
                    X2 = p2.X,
                    Y2 = p2.Y,
                    Stroke = accent,
                    StrokeThickness = 3
                });
            }

            if (_isDrawingPattern && _patternPoints.Count > 0)
            {
                Point last = GetPatternNodeCenter(_patternPoints[_patternPoints.Count - 1]);
                PatternLinesCanvas.Children.Add(new Line
                {
                    X1 = last.X,
                    Y1 = last.Y,
                    X2 = _patternCurrentPointer.X,
                    Y2 = _patternCurrentPointer.Y,
                    Stroke = _palette.AccentCoralBrush,
                    StrokeThickness = 2
                });
            }
        }

        private int HitTestPatternNode(Point pt)
        {
            for (int i = 0; i < 9; i++)
            {
                Point c = GetPatternNodeCenter(i);
                double dx = pt.X - c.X;
                double dy = pt.Y - c.Y;
                if (dx * dx + dy * dy <= 30.0 * 30.0)
                {
                    return i;
                }
            }
            return -1;
        }

        private void AddPatternNodeWithMidpoint(int node)
        {
            if (node < 0 || _patternPoints.Contains(node)) return;
            if (_patternPoints.Count > 0)
            {
                int prev = _patternPoints[_patternPoints.Count - 1];
                int r1 = prev / 3, c1 = prev % 3;
                int r2 = node / 3, c2 = node % 3;
                if ((r1 + r2) % 2 == 0 && (c1 + c2) % 2 == 0)
                {
                    int mid = ((r1 + r2) / 2) * 3 + ((c1 + c2) / 2);
                    if (!_patternPoints.Contains(mid))
                    {
                        _patternPoints.Add(mid);
                    }
                }
            }
            _patternPoints.Add(node);
        }

        private void Pattern_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            Point pt = e.GetCurrentPoint(PatternTouchGrid).Position;
            _patternPoints.Clear();
            _isDrawingPattern = true;
            _patternCurrentPointer = pt;
            AppLockErrorTxt.Text = "";
            PatternTouchGrid.CapturePointer(e.Pointer);

            int hit = HitTestPatternNode(pt);
            if (hit >= 0) AddPatternNodeWithMidpoint(hit);
            RenderPatternVisuals();
        }

        private void Pattern_PointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (!_isDrawingPattern) return;
            Point pt = e.GetCurrentPoint(PatternTouchGrid).Position;
            _patternCurrentPointer = pt;
            int hit = HitTestPatternNode(pt);
            if (hit >= 0) AddPatternNodeWithMidpoint(hit);
            RenderPatternVisuals();
        }

        private async void Pattern_PointerReleased(object sender, PointerRoutedEventArgs e)
        {
            if (!_isDrawingPattern) return;
            _isDrawingPattern = false;
            try { PatternTouchGrid.ReleasePointerCapture(e.Pointer); } catch { }
            RenderPatternVisuals();

            if (_patternPoints.Count < 4)
            {
                _patternPoints.Clear();
                RenderPatternVisuals();
                AppLockErrorTxt.Text = "CONNECT AT LEAST 4 DOTS";
                return;
            }

            string seq = string.Join("-", _patternPoints.Select(n => n.ToString()).ToArray());
            await ProcessCompletedPatternAsync(seq);
        }

        private void Pattern_PointerCanceled(object sender, PointerRoutedEventArgs e)
        {
            _isDrawingPattern = false;
            _patternPoints.Clear();
            RenderPatternVisuals();
        }

        private void UpdateAppLockDrawerButton()
        {
            DrawerLockNowBtn.Visibility = IsAppLockActive() ? Visibility.Visible : Visibility.Collapsed;
        }

        private void BuildAppLockSettingsButtons()
        {
            AppLockButtonsPanel.Children.Clear();
            bool hasPin = HasPinConfigured();
            bool hasPat = HasPatternConfigured();
            bool active = IsAppLockActive();

            AppLockButtonsPanel.Children.Add(MakeMetroOptionTile(hasPin ? "CHANGE PIN" : "SET PIN", hasPin && active, () =>
            {
                if (hasPin) OpenAppLock("VerifyChangePin", "PIN");
                else OpenAppLock("SetNewPin", "PIN");
            }));

            AppLockButtonsPanel.Children.Add(MakeMetroOptionTile(hasPat ? "CHANGE PATTERN" : "SET PATTERN", hasPat && active, () =>
            {
                if (hasPat) OpenAppLock("VerifyChangePattern", "Pattern");
                else OpenAppLock("SetNewPattern", "Pattern");
            }));

            if (active)
            {
                string verifyMethod = (hasPin && _store.Data.Settings.AppLockDefaultMethod == "PIN") || !hasPat ? "PIN" : "Pattern";
                AppLockButtonsPanel.Children.Add(MakeMetroOptionTile("DISABLE", false, () => OpenAppLock("VerifyDisable", verifyMethod)));
                AppLockButtonsPanel.Children.Add(MakeMetroOptionTile("LOCK NOW", false, () => OpenAppLock("Unlock", null)));
            }

            AppLockTimingPanel.Children.Clear();
            string curTiming = _store.Data.Settings.AppLockTiming ?? "Immediate";
            string[] timingVals = new string[] { "Immediate", "1m", "5m", "LaunchOnly" };
            string[] timingLbls = new string[] { "IMMEDIATE", "1 MIN", "5 MIN", "LAUNCH ONLY" };
            for (int i = 0; i < timingVals.Length; i++)
            {
                string cap = timingVals[i];
                AppLockTimingPanel.Children.Add(MakeMetroOptionTile(timingLbls[i], curTiming == cap, async () =>
                {
                    _store.Data.Settings.AppLockTiming = cap;
                    _store.Data.Settings.LockOnResume = (cap != "LaunchOnly");
                    await _store.SaveAsync();
                    BuildAppLockSettingsButtons();
                    ShowToast("Auto-lock: " + cap);
                }));
            }

            UpdateAppLockDrawerButton();
        }

        private void OpenAppLock(string mode, string forceMethod = null)
        {
            CommandDrawerPanel.Visibility = Visibility.Collapsed;
            _appLockMode = mode;
            _pinEntry = "";
            _patternPoints.Clear();
            _isDrawingPattern = false;
            if (mode != "ConfirmNewPin") _pinFirstEntry = "";
            if (mode != "ConfirmNewPattern") _patternFirstEntry = "";
            AppLockErrorTxt.Text = "";

            if (!string.IsNullOrEmpty(forceMethod))
            {
                _activeLockMethod = forceMethod;
            }
            else
            {
                string def = _store.Data.Settings.AppLockDefaultMethod ?? "PIN";
                if (def == "Pattern" && HasPatternConfigured()) _activeLockMethod = "Pattern";
                else if (HasPinConfigured()) _activeLockMethod = "PIN";
                else if (HasPatternConfigured()) _activeLockMethod = "Pattern";
                else _activeLockMethod = "PIN";
            }

            bool isPattern = _activeLockMethod == "Pattern";
            PinPadPanel.Visibility = isPattern ? Visibility.Collapsed : Visibility.Visible;
            PatternPadPanel.Visibility = isPattern ? Visibility.Visible : Visibility.Collapsed;

            bool canSwitch = (mode == "Unlock" || mode == "VerifyDisable") && HasPinConfigured() && HasPatternConfigured();
            AppLockSwitchMethodBtn.Visibility = canSwitch ? Visibility.Visible : Visibility.Collapsed;
            AppLockSwitchMethodTxt.Text = isPattern ? "USE 4-DIGIT PIN" : "USE PATTERN";

            if (mode == "Unlock")
            {
                AppLockTitleTxt.Text = isPattern ? "draw pattern" : "enter pin";
                AppLockCancelBtn.Visibility = Visibility.Collapsed;
            }
            else if (mode == "SetNewPin")
            {
                AppLockTitleTxt.Text = "set 4-digit pin";
                AppLockCancelBtn.Visibility = Visibility.Visible;
            }
            else if (mode == "ConfirmNewPin")
            {
                AppLockTitleTxt.Text = "confirm pin";
                AppLockCancelBtn.Visibility = Visibility.Visible;
            }
            else if (mode == "SetNewPattern")
            {
                AppLockTitleTxt.Text = "draw new pattern";
                AppLockCancelBtn.Visibility = Visibility.Visible;
            }
            else if (mode == "ConfirmNewPattern")
            {
                AppLockTitleTxt.Text = "confirm pattern";
                AppLockCancelBtn.Visibility = Visibility.Visible;
            }
            else if (mode == "VerifyChangePin")
            {
                AppLockTitleTxt.Text = "enter current pin";
                AppLockCancelBtn.Visibility = Visibility.Visible;
            }
            else if (mode == "VerifyChangePattern")
            {
                AppLockTitleTxt.Text = "draw current pattern";
                AppLockCancelBtn.Visibility = Visibility.Visible;
            }
            else if (mode == "VerifyDisable")
            {
                AppLockTitleTxt.Text = isPattern ? "pattern to disable" : "pin to disable";
                AppLockCancelBtn.Visibility = Visibility.Visible;
            }

            UpdatePinDotsUI();
            RenderPatternVisuals();
            AppLockOverlay.Visibility = Visibility.Visible;
        }

        private void CloseAppLock()
        {
            _pinEntry = "";
            _pinFirstEntry = "";
            _patternPoints.Clear();
            _patternFirstEntry = "";
            _isDrawingPattern = false;
            AppLockErrorTxt.Text = "";
            AppLockOverlay.Visibility = Visibility.Collapsed;
        }

        private void AppLockSwitchMethod_Click(object sender, RoutedEventArgs e)
        {
            string nextMethod = _activeLockMethod == "Pattern" ? "PIN" : "Pattern";
            OpenAppLock(_appLockMode, nextMethod);
        }

        private void UpdatePinDotsUI()
        {
            Border[] dots = new Border[] { PinDot0, PinDot1, PinDot2, PinDot3 };
            Border[] boxes = new Border[] { PinBox0, PinBox1, PinBox2, PinBox3 };
            for (int i = 0; i < 4; i++)
            {
                bool filled = i < _pinEntry.Length;
                dots[i].Visibility = filled ? Visibility.Visible : Visibility.Collapsed;
                boxes[i].BorderBrush = filled ? _palette.AccentBrush : _palette.BorderBrush;
            }
        }

        private async void PinDigit_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            string digit = btn != null && btn.Tag != null ? btn.Tag.ToString() : "";
            if (string.IsNullOrEmpty(digit) || _pinEntry.Length >= 4) return;

            _pinEntry += digit;
            AppLockErrorTxt.Text = "";
            UpdatePinDotsUI();

            if (_pinEntry.Length == 4)
            {
                await ProcessCompletedPinAsync();
            }
        }

        private void PinBackspace_Click(object sender, RoutedEventArgs e)
        {
            if (_pinEntry.Length > 0)
            {
                _pinEntry = _pinEntry.Substring(0, _pinEntry.Length - 1);
                UpdatePinDotsUI();
            }
        }

        private void PinClear_Click(object sender, RoutedEventArgs e)
        {
            _pinEntry = "";
            AppLockErrorTxt.Text = "";
            UpdatePinDotsUI();
        }

        private void AppLockCancel_Click(object sender, RoutedEventArgs e)
        {
            if (_appLockMode != "Unlock")
            {
                CloseAppLock();
            }
        }

        private void DrawerLockNow_Click(object sender, RoutedEventArgs e)
        {
            if (IsAppLockActive())
            {
                OpenAppLock("Unlock", null);
            }
        }

        private async Task ProcessCompletedPinAsync()
        {
            string entered = _pinEntry;
            string hash = HashSecret(entered);

            if (_appLockMode == "Unlock")
            {
                if (hash == _store.Data.Settings.AppLockPinHash)
                {
                    CloseAppLock();
                }
                else
                {
                    _pinEntry = "";
                    UpdatePinDotsUI();
                    AppLockErrorTxt.Text = "INCORRECT PIN — TRY AGAIN";
                }
                return;
            }

            if (_appLockMode == "SetNewPin")
            {
                _pinFirstEntry = entered;
                OpenAppLock("ConfirmNewPin", "PIN");
                return;
            }

            if (_appLockMode == "ConfirmNewPin")
            {
                if (entered == _pinFirstEntry)
                {
                    _store.Data.Settings.AppLockEnabled = true;
                    _store.Data.Settings.AppLockPinHash = hash;
                    _store.Data.Settings.AppLockDefaultMethod = "PIN";
                    await _store.SaveAsync();
                    CloseAppLock();
                    BuildSettingsUI();
                    ShowToast("App Lock PIN saved");
                }
                else
                {
                    _pinEntry = "";
                    UpdatePinDotsUI();
                    AppLockErrorTxt.Text = "PINS DO NOT MATCH — TRY AGAIN";
                }
                return;
            }

            if (_appLockMode == "VerifyChangePin")
            {
                if (hash == _store.Data.Settings.AppLockPinHash)
                {
                    OpenAppLock("SetNewPin", "PIN");
                }
                else
                {
                    _pinEntry = "";
                    UpdatePinDotsUI();
                    AppLockErrorTxt.Text = "INCORRECT CURRENT PIN";
                }
                return;
            }

            if (_appLockMode == "VerifyDisable")
            {
                if (hash == _store.Data.Settings.AppLockPinHash)
                {
                    _store.Data.Settings.AppLockEnabled = false;
                    _store.Data.Settings.AppLockPinHash = "";
                    _store.Data.Settings.AppLockPatternHash = "";
                    await _store.SaveAsync();
                    CloseAppLock();
                    BuildSettingsUI();
                    ShowToast("App Lock disabled");
                }
                else
                {
                    _pinEntry = "";
                    UpdatePinDotsUI();
                    AppLockErrorTxt.Text = "INCORRECT PIN";
                }
            }
        }

        private async Task ProcessCompletedPatternAsync(string seq)
        {
            string hash = HashSecret("PAT:" + seq);

            if (_appLockMode == "Unlock")
            {
                if (hash == _store.Data.Settings.AppLockPatternHash)
                {
                    CloseAppLock();
                }
                else
                {
                    _patternPoints.Clear();
                    RenderPatternVisuals();
                    AppLockErrorTxt.Text = "INCORRECT PATTERN — TRY AGAIN";
                }
                return;
            }

            if (_appLockMode == "SetNewPattern")
            {
                _patternFirstEntry = seq;
                OpenAppLock("ConfirmNewPattern", "Pattern");
                return;
            }

            if (_appLockMode == "ConfirmNewPattern")
            {
                if (seq == _patternFirstEntry)
                {
                    _store.Data.Settings.AppLockEnabled = true;
                    _store.Data.Settings.AppLockPatternHash = hash;
                    _store.Data.Settings.AppLockDefaultMethod = "Pattern";
                    await _store.SaveAsync();
                    CloseAppLock();
                    BuildSettingsUI();
                    ShowToast("App Lock Pattern saved");
                }
                else
                {
                    _patternPoints.Clear();
                    RenderPatternVisuals();
                    AppLockErrorTxt.Text = "PATTERNS DO NOT MATCH — TRY AGAIN";
                }
                return;
            }

            if (_appLockMode == "VerifyChangePattern")
            {
                if (hash == _store.Data.Settings.AppLockPatternHash)
                {
                    OpenAppLock("SetNewPattern", "Pattern");
                }
                else
                {
                    _patternPoints.Clear();
                    RenderPatternVisuals();
                    AppLockErrorTxt.Text = "INCORRECT CURRENT PATTERN";
                }
                return;
            }

            if (_appLockMode == "VerifyDisable")
            {
                if (hash == _store.Data.Settings.AppLockPatternHash)
                {
                    _store.Data.Settings.AppLockEnabled = false;
                    _store.Data.Settings.AppLockPinHash = "";
                    _store.Data.Settings.AppLockPatternHash = "";
                    await _store.SaveAsync();
                    CloseAppLock();
                    BuildSettingsUI();
                    ShowToast("App Lock disabled");
                }
                else
                {
                    _patternPoints.Clear();
                    RenderPatternVisuals();
                    AppLockErrorTxt.Text = "INCORRECT PATTERN";
                }
            }
        }
    }
}
