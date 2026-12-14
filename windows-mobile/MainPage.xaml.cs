using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RedViewW10M.Models;
using RedViewW10M.Services;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace RedViewW10M
{
    public sealed partial class MainPage : Page
    {
        private readonly LocalStoreService _store = new LocalStoreService();
        private readonly RedGifsApiService _api = new RedGifsApiService();

        private ThemePalette _palette = ThemeService.GetPalette("AMOLED");
        private string _activeNav = "Feed"; // Feed, Explore, History, Settings
        private string _activeFeedTab = "Global"; // Global, Subscriptions, Favorites
        private string _contextMode = "None"; // None, Search, Creator, Niche
        private string _contextValue = "";
        private string _contextTitle = "";

        private List<GifItem> _currentItems = new List<GifItem>();
        private int _currentPage = 1;
        private bool _isLoadingFeed = false;
        private bool _isInitialized = false;
        private bool _suppressToggleEvents = false;

        // Player state
        private List<GifItem> _playerItems = new List<GifItem>();
        private int _playerIndex = -1;
        private bool _isPlayerOpen = false;
        private bool _isPaused = false;
        private bool _isMuted = false;
        private bool _isUpdatingSlider = false;
        private bool _playerChromeVisible = true;
        private CancellationTokenSource _videoLoadCts;
        private DispatcherTimer _playerTimer;
        private DispatcherTimer _toastTimer;

        private static readonly string[] SortOrders = new string[] { "trending", "latest", "top7", "top28", "best" };
        private static readonly string[] LayoutModes = new string[] { "Staggered", "Grid", "List", "Fullscreen" };
        private static readonly string[] QualityModes = new string[] { "Auto", "HD", "SD" };

        public MainPage()
        {
            this.InitializeComponent();
            this.Loaded += MainPage_Loaded;
            this.SizeChanged += MainPage_SizeChanged;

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
        }

        private async void MainPage_Loaded(object sender, RoutedEventArgs e)
        {
            if (_isInitialized) return;
            _isInitialized = true;

            SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;

            await _store.LoadAsync();
            _api.ApiBaseUrl = _store.Data.Settings.ApiBaseUrl;
            _api.CacheLimitMb = _store.Data.Settings.CacheLimitMb;
            _isMuted = _store.Data.Settings.StartMuted;
            _activeFeedTab = _store.Data.Settings.DefaultFeed;
            if (_activeFeedTab != "Global" && _activeFeedTab != "Subscriptions" && _activeFeedTab != "Favorites")
                _activeFeedTab = "Global";

            ApplyTheme(_store.Data.Settings.Theme);
            UpdateTopControlsUI();
            BuildSettingsUI();
            SwitchBottomNav("Feed");
            await LoadFeedAsync(true);
        }

        private void MainPage_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (_isInitialized && _activeNav == "Feed" && !_isPlayerOpen && _currentItems.Count > 0)
            {
                RenderFeedItems();
            }
        }

        private void OnBackRequested(object sender, BackRequestedEventArgs e)
        {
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
                ExitContextMode();
                e.Handled = true;
                return;
            }
            if (_activeNav != "Feed")
            {
                SwitchBottomNav("Feed");
                e.Handled = true;
                return;
            }
        }

        // ==================== THEME ====================
        private void ApplyTheme(string themeName)
        {
            _palette = ThemeService.GetPalette(themeName);
            this.RequestedTheme = _palette.IsLight ? ElementTheme.Light : ElementTheme.Dark;
            this.Background = _palette.BackgroundBrush;
            RootGrid.Background = _palette.BackgroundBrush;
            TopBarBorder.Background = _palette.SurfaceBrush;
            TopBarBorder.BorderBrush = _palette.BorderBrush;
            BottomNavBorder.Background = _palette.SurfaceBrush;
            BottomNavBorder.BorderBrush = _palette.BorderBrush;
            LayoutCycleBorder.Background = _palette.SurfaceAltBrush;
            LayoutCycleTxt.Foreground = _palette.TextPrimaryBrush;
            SortCycleBorder.Background = _palette.SurfaceAltBrush;
            SortCycleTxt.Foreground = _palette.TextPrimaryBrush;
            RefreshFeedBorder.Background = _palette.SurfaceAltBrush;
            LoadMoreBorder.Background = _palette.SurfaceAltBrush;
            LoadMoreTxt.Foreground = _palette.TextPrimaryBrush;
            ExploreSearchBtnBorder.Background = _palette.AccentBrush;
            SimpleTitleTxt.Foreground = _palette.TextPrimaryBrush;
            ContextTitleTxt.Foreground = _palette.TextPrimaryBrush;
            ContextSubTxt.Foreground = _palette.TextSecondaryBrush;
            FeedStateTitleTxt.Foreground = _palette.TextPrimaryBrush;
            FeedStateSubTxt.Foreground = _palette.TextSecondaryBrush;
            FeedProgressRing.Foreground = _palette.AccentBrush;
            NichesProgressRing.Foreground = _palette.AccentBrush;
            PlayerProgressRing.Foreground = _palette.AccentBrush;

            UpdateFeedTabPills();
            UpdateBottomNavHighlights();
            if (_activeNav == "Feed" && _currentItems.Count > 0) RenderFeedItems();
            if (_activeNav == "History") RenderHistory();
            if (_activeNav == "Settings") BuildSettingsUI();
        }

        private void ShowToast(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return;
            ToastTxt.Text = msg;
            ToastBorder.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        // ==================== NAVIGATION ====================
        private void SwitchBottomNav(string nav)
        {
            _activeNav = nav;
            FeedViewContainer.Visibility = nav == "Feed" ? Visibility.Visible : Visibility.Collapsed;
            ExploreViewContainer.Visibility = nav == "Explore" ? Visibility.Visible : Visibility.Collapsed;
            HistoryViewContainer.Visibility = nav == "History" ? Visibility.Visible : Visibility.Collapsed;
            SettingsViewContainer.Visibility = nav == "Settings" ? Visibility.Visible : Visibility.Collapsed;

            if (nav == "Feed")
            {
                FeedTabsHeader.Visibility = _contextMode == "None" ? Visibility.Visible : Visibility.Collapsed;
                ContextHeader.Visibility = _contextMode != "None" ? Visibility.Visible : Visibility.Collapsed;
                SimpleTitleHeader.Visibility = Visibility.Collapsed;
            }
            else
            {
                FeedTabsHeader.Visibility = Visibility.Collapsed;
                ContextHeader.Visibility = Visibility.Collapsed;
                SimpleTitleHeader.Visibility = Visibility.Visible;
                SimpleTitleTxt.Text = nav == "Explore" ? "Explore & Search" : (nav == "History" ? "Watch History" : "Settings");
                SimpleHeaderActionBtn.Visibility = nav == "History" ? Visibility.Visible : Visibility.Collapsed;
                SimpleHeaderActionTxt.Text = "Clear All";
            }

            UpdateBottomNavHighlights();

            if (nav == "Explore")
            {
                RenderRecentSearches();
                if (NichesListPanel.Children.Count == 0)
                {
                    var t = LoadNichesAsync();
                }
            }
            else if (nav == "History")
            {
                RenderHistory();
            }
            else if (nav == "Settings")
            {
                BuildSettingsUI();
            }
        }

        private void UpdateBottomNavHighlights()
        {
            NavFeedTxt.Foreground = _activeNav == "Feed" ? _palette.AccentBrush : _palette.TextSecondaryBrush;
            NavExploreTxt.Foreground = _activeNav == "Explore" ? _palette.AccentBrush : _palette.TextSecondaryBrush;
            NavHistoryTxt.Foreground = _activeNav == "History" ? _palette.AccentBrush : _palette.TextSecondaryBrush;
            NavSettingsTxt.Foreground = _activeNav == "Settings" ? _palette.AccentBrush : _palette.TextSecondaryBrush;
        }

        private void UpdateFeedTabPills()
        {
            SetTabPill(TabGlobalPill, TabGlobalTxt, _activeFeedTab == "Global");
            SetTabPill(TabSubsPill, TabSubsTxt, _activeFeedTab == "Subscriptions");
            SetTabPill(TabFavsPill, TabFavsTxt, _activeFeedTab == "Favorites");
        }

        private void SetTabPill(Border pill, TextBlock txt, bool active)
        {
            pill.Background = active ? _palette.AccentBrush : new SolidColorBrush(Colors.Transparent);
            txt.Foreground = active ? new SolidColorBrush(Colors.White) : _palette.TextSecondaryBrush;
        }

        private void UpdateTopControlsUI()
        {
            AppSettings s = _store.Data.Settings;
            string layoutLabel = s.LayoutMode;
            if (s.LayoutMode == "Grid" || s.LayoutMode == "Staggered")
                layoutLabel += " " + s.GridColumns + "c";
            LayoutCycleTxt.Text = layoutLabel;

            if (_contextMode == "None" && _activeFeedTab == "Favorites")
            {
                SortCycleTxt.Text = s.RandomizeFavorites ? "Shuffled" : "Saved Order";
            }
            else
            {
                string label = FormatSortLabel(s.SortOrder);
                SortCycleTxt.Text = label;
                ContextSortTxt.Text = label;
            }
        }

        private static string FormatSortLabel(string order)
        {
            switch ((order ?? "").ToLowerInvariant())
            {
                case "latest": return "Latest";
                case "top7": return "Top 7d";
                case "top28": return "Top 28d";
                case "best": return "Best";
                default: return "Trending";
            }
        }

        private void NavFeed_Click(object sender, RoutedEventArgs e) { SwitchBottomNav("Feed"); }
        private void NavExplore_Click(object sender, RoutedEventArgs e) { SwitchBottomNav("Explore"); }
        private void NavHistory_Click(object sender, RoutedEventArgs e) { SwitchBottomNav("History"); }
        private void NavSettings_Click(object sender, RoutedEventArgs e) { SwitchBottomNav("Settings"); }

        private async void TabGlobal_Click(object sender, RoutedEventArgs e)
        {
            _contextMode = "None";
            _activeFeedTab = "Global";
            UpdateFeedTabPills();
            UpdateTopControlsUI();
            await LoadFeedAsync(true);
        }

        private async void TabSubs_Click(object sender, RoutedEventArgs e)
        {
            _contextMode = "None";
            _activeFeedTab = "Subscriptions";
            UpdateFeedTabPills();
            UpdateTopControlsUI();
            await LoadFeedAsync(true);
        }

        private async void TabFavs_Click(object sender, RoutedEventArgs e)
        {
            _contextMode = "None";
            _activeFeedTab = "Favorites";
            UpdateFeedTabPills();
            UpdateTopControlsUI();
            await LoadFeedAsync(true);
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
            else
            {
                RenderFeedItems();
            }
        }

        private async void SortCycle_Click(object sender, RoutedEventArgs e)
        {
            AppSettings s = _store.Data.Settings;
            if (_contextMode == "None" && _activeFeedTab == "Favorites")
            {
                s.RandomizeFavorites = !s.RandomizeFavorites;
                UpdateTopControlsUI();
                await _store.SaveAsync();
                await LoadFeedAsync(true);
                return;
            }

            int idx = Array.IndexOf(SortOrders, s.SortOrder);
            s.SortOrder = SortOrders[(idx + 1) % SortOrders.Length];
            UpdateTopControlsUI();
            await _store.SaveAsync();
            await LoadFeedAsync(true);
        }

        private async void RefreshFeed_Click(object sender, RoutedEventArgs e)
        {
            await LoadFeedAsync(true);
        }

        private async void LoadMore_Click(object sender, RoutedEventArgs e)
        {
            await LoadFeedAsync(false);
        }

        private async void SimpleHeaderAction_Click(object sender, RoutedEventArgs e)
        {
            if (_activeNav == "History")
            {
                _store.Data.WatchHistory.Clear();
                await _store.SaveAsync();
                RenderHistory();
                ShowToast("Watch history cleared");
            }
        }

        // ==================== CONTEXT DRILL-DOWN (SEARCH / CREATOR / NICHE) ====================
        private async Task OpenSearchAsync(string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return;
            string clean = query.Trim();
            _store.RecordSearch(clean);
            await _store.SaveAsync();

            if (clean.StartsWith("@") && clean.Length > 1)
            {
                await OpenCreatorAsync(clean.Substring(1));
                return;
            }

            _contextMode = "Search";
            _contextValue = clean;
            _contextTitle = "Search: " + clean;
            ContextTitleTxt.Text = _contextTitle;
            ContextSubTxt.Text = "RedGIFs tag & keyword search";
            ContextActionBtn.Visibility = Visibility.Collapsed;
            SwitchBottomNav("Feed");
            UpdateTopControlsUI();
            await LoadFeedAsync(true);
        }

        private async Task OpenCreatorAsync(string userName)
        {
            if (string.IsNullOrWhiteSpace(userName)) return;
            if (_isPlayerOpen) ClosePlayer();

            _contextMode = "Creator";
            _contextValue = userName.Trim();
            _contextTitle = "@" + _contextValue;
            ContextTitleTxt.Text = _contextTitle;
            ContextSubTxt.Text = "Loading profile...";
            ContextActionBtn.Visibility = Visibility.Visible;
            UpdateContextFollowButton();

            SwitchBottomNav("Feed");
            UpdateTopControlsUI();

            var profileTask = _api.GetCreatorProfileAsync(_contextValue);
            var feedTask = LoadFeedAsync(true);
            await Task.WhenAll(profileTask, feedTask);

            CreatorProfile p = profileTask.Result;
            if (p != null && _contextMode == "Creator" && string.Equals(_contextValue, userName.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                string verifiedTag = p.Verified ? " [Verified]" : "";
                ContextTitleTxt.Text = "@" + p.UserName + verifiedTag;
                ContextSubTxt.Text = GifItem.FormatCount(p.Followers) + " followers  •  " +
                                     GifItem.FormatCount(p.GifsCount) + " clips  •  " +
                                     GifItem.FormatCount(p.Views) + " views";
            }
        }

        private async Task OpenNicheAsync(NicheItem niche)
        {
            if (niche == null || string.IsNullOrEmpty(niche.Id)) return;
            _contextMode = "Niche";
            _contextValue = niche.Id;
            _contextTitle = niche.Name;
            ContextTitleTxt.Text = niche.Name;
            ContextSubTxt.Text = GifItem.FormatCount(niche.Subscribers) + " members  •  " + GifItem.FormatCount(niche.GifsCount) + " clips";
            ContextActionBtn.Visibility = Visibility.Collapsed;

            SwitchBottomNav("Feed");
            UpdateTopControlsUI();
            await LoadFeedAsync(true);
        }

        private void UpdateContextFollowButton()
        {
            bool sub = _store.IsSubscribed(_contextValue);
            ContextActionTxt.Text = sub ? "Following" : "Follow";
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
            ExitContextMode();
            await LoadFeedAsync(true);
        }

        private void ExitContextMode()
        {
            _contextMode = "None";
            _contextValue = "";
            FeedTabsHeader.Visibility = Visibility.Visible;
            ContextHeader.Visibility = Visibility.Collapsed;
            UpdateTopControlsUI();
        }

        // ==================== FEED LOADING ====================
        private async Task LoadFeedAsync(bool reset)
        {
            if (_isLoadingFeed) return;
            _isLoadingFeed = true;

            if (reset)
            {
                _currentPage = 1;
                _currentItems.Clear();
                FeedItemsHost.Children.Clear();
                LoadMoreBtn.Visibility = Visibility.Collapsed;
                SetFeedState(true, "Loading clips...", "Connecting to redgifs.com", false);
            }
            else
            {
                _currentPage++;
                LoadMoreTxt.Text = "Loading more...";
            }

            try
            {
                List<GifItem> fetched = new List<GifItem>();
                string order = _store.Data.Settings.SortOrder;

                if (_contextMode == "Search")
                {
                    fetched = await _api.SearchGifsAsync(_contextValue, order, _currentPage, 30);
                }
                else if (_contextMode == "Creator")
                {
                    fetched = await _api.GetCreatorGifsAsync(_contextValue, order, _currentPage, 30);
                }
                else if (_contextMode == "Niche")
                {
                    fetched = await _api.GetNicheGifsAsync(_contextValue, order, _currentPage, 30);
                }
                else if (_activeFeedTab == "Favorites")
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
                else if (_activeFeedTab == "Subscriptions")
                {
                    if (_store.Data.Subscriptions.Count == 0)
                    {
                        SetFeedState(false, "No subscriptions yet", "Open any clip or creator and tap Follow to build your Subscriptions feed.", false);
                        FeedCountTxt.Text = "0 clips";
                        _isLoadingFeed = false;
                        return;
                    }
                    fetched = await _api.GetSubscriptionsFeedAsync(_store.Data.Subscriptions, order, _currentPage);
                }
                else
                {
                    fetched = await _api.GetGlobalFeedAsync(order, _currentPage, 30);
                }

                // Apply excluded tag/creator filters (except when explicitly browsing Favorites or a specific Creator)
                if (_contextMode != "Creator" && _activeFeedTab != "Favorites")
                {
                    fetched = _store.FilterExcluded(fetched);
                }

                // Deduplicate by ID
                HashSet<string> existingIds = new HashSet<string>(_currentItems.Select(x => x.Id), StringComparer.OrdinalIgnoreCase);
                foreach (GifItem item in fetched)
                {
                    if (!string.IsNullOrEmpty(item.Id) && !existingIds.Contains(item.Id))
                    {
                        existingIds.Add(item.Id);
                        _currentItems.Add(item);
                    }
                }

                FeedCountTxt.Text = _currentItems.Count + " clips";

                if (_currentItems.Count == 0)
                {
                    string emptyTitle = _activeFeedTab == "Favorites" ? "No favorites saved yet" : "No clips found";
                    string emptySub = _activeFeedTab == "Favorites"
                        ? "Tap Fav on any clip to keep it here locally."
                        : "Try switching sort order or refreshing.";
                    SetFeedState(false, emptyTitle, emptySub, _activeFeedTab != "Favorites");
                }
                else
                {
                    FeedStatePanel.Visibility = Visibility.Collapsed;
                    FeedProgressRing.IsActive = false;
                    RenderFeedItems();

                    bool canLoadMore = !(_contextMode == "None" && _activeFeedTab == "Favorites") && fetched.Count >= 10;
                    LoadMoreBtn.Visibility = canLoadMore ? Visibility.Visible : Visibility.Collapsed;
                    LoadMoreTxt.Text = "Load More Clips";

                    if (reset && _store.Data.Settings.LayoutMode == "Fullscreen" && !_isPlayerOpen)
                    {
                        OpenPlayer(_currentItems, 0);
                    }
                }
            }
            catch (Exception ex)
            {
                if (reset)
                {
                    SetFeedState(false, "Could not load feed", ex.Message, true);
                }
                else
                {
                    LoadMoreTxt.Text = "Load More Clips";
                    ShowToast("Load more failed: " + ex.Message);
                }
            }
            finally
            {
                _isLoadingFeed = false;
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

        // ==================== FEED RENDERING (LIST / GRID / STAGGERED) ====================
        private void RenderFeedItems()
        {
            FeedItemsHost.Children.Clear();
            if (_currentItems.Count == 0) return;

            AppSettings s = _store.Data.Settings;
            string mode = s.LayoutMode == "Fullscreen" ? "Staggered" : s.LayoutMode;
            double availWidth = Window.Current != null ? Window.Current.Bounds.Width - 16 : 344;
            if (availWidth < 260) availWidth = 344;

            if (mode == "List")
            {
                StackPanel stack = new StackPanel();
                for (int i = 0; i < _currentItems.Count; i++)
                {
                    stack.Children.Add(BuildListCard(_currentItems[i], i, availWidth));
                }
                FeedItemsHost.Children.Add(stack);
                return;
            }

            int cols = s.GridColumns;
            if (cols < 2 || cols > 4) cols = 2;
            bool staggered = (mode == "Staggered");

            Grid colGrid = new Grid();
            StackPanel[] colPanels = new StackPanel[cols];
            double[] colHeights = new double[cols];
            double colWidth = (availWidth - ((cols - 1) * 6)) / cols;

            for (int c = 0; c < cols; c++)
            {
                colGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                StackPanel sp = new StackPanel();
                sp.Margin = new Thickness(c == 0 ? 0 : 3, 0, c == cols - 1 ? 0 : 3, 0);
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

                double cardImgHeight = staggered
                    ? Math.Max(110, Math.Min(310, colWidth / item.AspectRatio))
                    : Math.Max(120, colWidth * 1.25);

                colPanels[targetCol].Children.Add(BuildGridCard(item, i, cardImgHeight));
                colHeights[targetCol] += cardImgHeight + 36;
            }

            FeedItemsHost.Children.Add(colGrid);
        }

        private UIElement BuildGridCard(GifItem item, int index, double imgHeight)
        {
            Border card = new Border();
            card.Background = _palette.SurfaceBrush;
            card.BorderBrush = _palette.BorderBrush;
            card.BorderThickness = new Thickness(1);
            card.CornerRadius = new CornerRadius(10);
            card.Margin = new Thickness(0, 0, 0, 6);

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(imgHeight) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Poster area
            Grid mediaBox = new Grid();
            mediaBox.Background = _palette.SurfaceAltBrush;

            if (!string.IsNullOrEmpty(item.BestThumbUrl))
            {
                Image img = new Image();
                img.Stretch = Stretch.UniformToFill;
                BitmapImage bmp = new BitmapImage();
                bmp.DecodePixelWidth = 320;
                bmp.UriSource = new Uri(item.BestThumbUrl);
                img.Source = bmp;
                mediaBox.Children.Add(img);
            }

            // Duration badge (bottom-right)
            Border durBadge = new Border();
            durBadge.Background = new SolidColorBrush(Color.FromArgb(190, 0, 0, 0));
            durBadge.CornerRadius = new CornerRadius(6);
            durBadge.Padding = new Thickness(5, 2, 5, 2);
            durBadge.HorizontalAlignment = HorizontalAlignment.Right;
            durBadge.VerticalAlignment = VerticalAlignment.Bottom;
            durBadge.Margin = new Thickness(4);
            TextBlock durTxt = new TextBlock();
            durTxt.Text = (item.HasAudio ? "Snd " : "") + item.DurationText;
            durTxt.FontSize = 10;
            durTxt.Foreground = new SolidColorBrush(Colors.White);
            durBadge.Child = durTxt;
            mediaBox.Children.Add(durBadge);

            // Favorite indicator (top-right)
            if (_store.IsFavorite(item.Id))
            {
                Border favBadge = new Border();
                favBadge.Background = _palette.AccentBrush;
                favBadge.CornerRadius = new CornerRadius(8);
                favBadge.Padding = new Thickness(5, 1, 5, 1);
                favBadge.HorizontalAlignment = HorizontalAlignment.Right;
                favBadge.VerticalAlignment = VerticalAlignment.Top;
                favBadge.Margin = new Thickness(4);
                favBadge.Child = new TextBlock { Text = "Fav", FontSize = 9, FontWeight = Windows.UI.Text.FontWeights.Bold, Foreground = new SolidColorBrush(Colors.White) };
                mediaBox.Children.Add(favBadge);
            }

            // Tap to play
            Button tapBtn = new Button();
            tapBtn.Background = new SolidColorBrush(Colors.Transparent);
            tapBtn.BorderThickness = new Thickness(0);
            tapBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            tapBtn.VerticalAlignment = VerticalAlignment.Stretch;
            tapBtn.Padding = new Thickness(0);
            int capturedIndex = index;
            tapBtn.Click += (s, e) => OpenPlayer(_currentItems, capturedIndex);
            mediaBox.Children.Add(tapBtn);

            Grid.SetRow(mediaBox, 0);
            root.Children.Add(mediaBox);

            // Compact footer: creator + likes
            Grid footer = new Grid();
            footer.Margin = new Thickness(6, 5, 6, 5);
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Button creatorBtn = new Button();
            creatorBtn.Background = new SolidColorBrush(Colors.Transparent);
            creatorBtn.BorderThickness = new Thickness(0);
            creatorBtn.Padding = new Thickness(0);
            creatorBtn.HorizontalAlignment = HorizontalAlignment.Left;
            creatorBtn.Content = new TextBlock
            {
                Text = "@" + (string.IsNullOrEmpty(item.UserName) ? "unknown" : item.UserName),
                FontSize = 11,
                FontWeight = Windows.UI.Text.FontWeights.SemiBold,
                Foreground = _palette.TextPrimaryBrush,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            string capturedUser = item.UserName;
            creatorBtn.Click += async (s, e) => await OpenCreatorAsync(capturedUser);
            Grid.SetColumn(creatorBtn, 0);
            footer.Children.Add(creatorBtn);

            TextBlock likesTxt = new TextBlock();
            likesTxt.Text = GifItem.FormatCount(item.Likes);
            likesTxt.FontSize = 10;
            likesTxt.Foreground = _palette.TextSecondaryBrush;
            likesTxt.VerticalAlignment = VerticalAlignment.Center;
            likesTxt.Margin = new Thickness(4, 0, 0, 0);
            Grid.SetColumn(likesTxt, 1);
            footer.Children.Add(likesTxt);

            Grid.SetRow(footer, 1);
            root.Children.Add(footer);

            card.Child = root;
            return card;
        }

        private UIElement BuildListCard(GifItem item, int index, double width)
        {
            Border card = new Border();
            card.Background = _palette.SurfaceBrush;
            card.BorderBrush = _palette.BorderBrush;
            card.BorderThickness = new Thickness(1);
            card.CornerRadius = new CornerRadius(12);
            card.Margin = new Thickness(0, 0, 0, 10);

            StackPanel sp = new StackPanel();

            // Header row: Creator + Follow
            Grid header = new Grid();
            header.Margin = new Thickness(10, 8, 10, 6);
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Button creatorBtn = new Button();
            creatorBtn.Background = new SolidColorBrush(Colors.Transparent);
            creatorBtn.BorderThickness = new Thickness(0);
            creatorBtn.Padding = new Thickness(0);
            creatorBtn.HorizontalAlignment = HorizontalAlignment.Left;
            creatorBtn.Content = new TextBlock
            {
                Text = "@" + item.UserName + (item.Verified ? " [V]" : ""),
                FontSize = 13,
                FontWeight = Windows.UI.Text.FontWeights.Bold,
                Foreground = _palette.TextPrimaryBrush
            };
            string capturedUser = item.UserName;
            creatorBtn.Click += async (s, e) => await OpenCreatorAsync(capturedUser);
            Grid.SetColumn(creatorBtn, 0);
            header.Children.Add(creatorBtn);

            bool isFav = _store.IsFavorite(item.Id);
            Button favBtn = new Button();
            favBtn.Background = new SolidColorBrush(Colors.Transparent);
            favBtn.BorderThickness = new Thickness(0);
            favBtn.Padding = new Thickness(0);
            Border favPill = new Border
            {
                Background = isFav ? _palette.AccentBrush : _palette.SurfaceAltBrush,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 3, 10, 3),
                Child = new TextBlock { Text = isFav ? "Saved" : "Fav", FontSize = 11, Foreground = new SolidColorBrush(Colors.White) }
            };
            favBtn.Content = favPill;
            GifItem capturedItem = item;
            favBtn.Click += async (s, e) =>
            {
                bool nowFav = _store.ToggleFavorite(capturedItem);
                await _store.SaveAsync();
                favPill.Background = nowFav ? _palette.AccentBrush : _palette.SurfaceAltBrush;
                ((TextBlock)favPill.Child).Text = nowFav ? "Saved" : "Fav";
            };
            Grid.SetColumn(favBtn, 1);
            header.Children.Add(favBtn);
            sp.Children.Add(header);

            // Poster area (aspect-ratio safe, capped at 360px height)
            double imgH = Math.Max(180, Math.Min(360, width / item.AspectRatio));
            Grid mediaBox = new Grid();
            mediaBox.Height = imgH;
            mediaBox.Background = new SolidColorBrush(Colors.Black);

            if (!string.IsNullOrEmpty(item.BestThumbUrl))
            {
                Image img = new Image();
                img.Stretch = Stretch.Uniform;
                BitmapImage bmp = new BitmapImage();
                bmp.DecodePixelWidth = 480;
                bmp.UriSource = new Uri(item.BestThumbUrl);
                img.Source = bmp;
                mediaBox.Children.Add(img);
            }

            // Center play pill
            Border playPill = new Border();
            playPill.Background = new SolidColorBrush(Color.FromArgb(180, 0, 0, 0));
            playPill.CornerRadius = new CornerRadius(24);
            playPill.Width = 48;
            playPill.Height = 48;
            playPill.HorizontalAlignment = HorizontalAlignment.Center;
            playPill.VerticalAlignment = VerticalAlignment.Center;
            playPill.Child = new TextBlock { Text = ">", FontSize = 20, FontWeight = Windows.UI.Text.FontWeights.Bold, Foreground = new SolidColorBrush(Colors.White), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            mediaBox.Children.Add(playPill);

            Border durBadge = new Border();
            durBadge.Background = new SolidColorBrush(Color.FromArgb(190, 0, 0, 0));
            durBadge.CornerRadius = new CornerRadius(6);
            durBadge.Padding = new Thickness(6, 2, 6, 2);
            durBadge.HorizontalAlignment = HorizontalAlignment.Right;
            durBadge.VerticalAlignment = VerticalAlignment.Bottom;
            durBadge.Margin = new Thickness(8);
            durBadge.Child = new TextBlock { Text = (item.HasAudio ? "Audio  " : "") + item.DurationText, FontSize = 11, Foreground = new SolidColorBrush(Colors.White) };
            mediaBox.Children.Add(durBadge);

            Button playBtn = new Button();
            playBtn.Background = new SolidColorBrush(Colors.Transparent);
            playBtn.BorderThickness = new Thickness(0);
            playBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            playBtn.VerticalAlignment = VerticalAlignment.Stretch;
            int capturedIndex = index;
            playBtn.Click += (s, e) => OpenPlayer(_currentItems, capturedIndex);
            mediaBox.Children.Add(playBtn);

            sp.Children.Add(mediaBox);

            // Stats & tags row
            StackPanel info = new StackPanel();
            info.Margin = new Thickness(10, 6, 10, 8);
            info.Children.Add(new TextBlock
            {
                Text = GifItem.FormatCount(item.Likes) + " likes  •  " + GifItem.FormatCount(item.Views) + " views",
                FontSize = 11,
                Foreground = _palette.TextSecondaryBrush
            });

            if (item.Tags != null && item.Tags.Count > 0)
            {
                StackPanel tagRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
                int maxTags = Math.Min(4, item.Tags.Count);
                for (int t = 0; t < maxTags; t++)
                {
                    string tag = item.Tags[t];
                    Button tb = new Button();
                    tb.Background = new SolidColorBrush(Colors.Transparent);
                    tb.BorderThickness = new Thickness(0);
                    tb.Padding = new Thickness(0);
                    tb.Margin = new Thickness(0, 0, 6, 0);
                    tb.Content = new Border
                    {
                        Background = _palette.SurfaceAltBrush,
                        CornerRadius = new CornerRadius(10),
                        Padding = new Thickness(8, 3, 8, 3),
                        Child = new TextBlock { Text = "#" + tag, FontSize = 11, Foreground = _palette.TextPrimaryBrush }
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

        // ==================== FULLSCREEN VIDEO PLAYER ====================
        private void OpenPlayer(List<GifItem> sourceList, int startIndex)
        {
            if (sourceList == null || sourceList.Count == 0) return;
            _playerItems = new List<GifItem>(sourceList);
            if (startIndex < 0) startIndex = 0;
            if (startIndex >= _playerItems.Count) startIndex = _playerItems.Count - 1;

            _isPlayerOpen = true;
            _playerChromeVisible = true;
            PlayerTopBar.Visibility = Visibility.Visible;
            PlayerRightRail.Visibility = Visibility.Visible;
            PlayerBottomBar.Visibility = Visibility.Visible;
            FullscreenOverlay.Visibility = Visibility.Visible;

            var t = PlayIndexAsync(startIndex);
        }

        private void ClosePlayer()
        {
            CancelVideoLoad();
            _playerTimer.Stop();
            try
            {
                PlayerMedia.Stop();
                PlayerMedia.Source = null;
            }
            catch
            {
            }
            _isPlayerOpen = false;
            FullscreenOverlay.Visibility = Visibility.Collapsed;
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

        private async Task PlayIndexAsync(int index)
        {
            if (index < 0 || index >= _playerItems.Count) return;
            _playerIndex = index;
            GifItem item = _playerItems[_playerIndex];

            CancelVideoLoad();
            _videoLoadCts = new CancellationTokenSource();
            CancellationToken ct = _videoLoadCts.Token;

            _playerTimer.Stop();
            _isPaused = false;
            PlayerPlayPauseTxt.Text = "||";
            PlayerSeekSlider.Value = 0;
            PlayerTimeTxt.Text = "0:00 / " + item.DurationText;

            try
            {
                PlayerMedia.Stop();
                PlayerMedia.Source = null;
            }
            catch
            {
            }

            // Update chrome immediately
            PlayerCounterTxt.Text = (_playerIndex + 1) + " / " + _playerItems.Count;
            PlayerQualityTxt.Text = _store.Data.Settings.VideoQuality;
            PlayerCreatorTxt.Text = "@" + (string.IsNullOrEmpty(item.UserName) ? "unknown" : item.UserName);
            PlayerStatsTxt.Text = GifItem.FormatCount(item.Likes) + " likes  •  " + GifItem.FormatCount(item.Views) + " views";
            UpdatePlayerActionButtons(item);

            // Show poster immediately (strict Uniform aspect ratio)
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
            PlayerStatusTxt.Text = "Loading " + _store.Data.Settings.VideoQuality + " clip...";

            // Record in local Watch History
            _store.RecordWatch(item);
            var saveTask = _store.SaveAsync();

            try
            {
                StorageFile file = await _api.DownloadVideoToCacheAsync(item, _store.Data.Settings.VideoQuality, ct);
                if (ct.IsCancellationRequested || !_isPlayerOpen) return;

                if (file == null)
                {
                    PlayerProgressRing.IsActive = false;
                    PlayerStatusTxt.Text = "Video stream unavailable";
                    return;
                }

                IRandomAccessStream stream = await file.OpenAsync(FileAccessMode.Read);
                if (ct.IsCancellationRequested || !_isPlayerOpen)
                {
                    stream.Dispose();
                    return;
                }

                PlayerMedia.IsMuted = _isMuted;
                PlayerMedia.IsLooping = !_store.Data.Settings.AutoScroll;
                PlayerMedia.SetSource(stream, "video/mp4");
                PlayerMedia.Play();

                // Silently prefetch next clip for instant swipe
                if (_playerIndex + 1 < _playerItems.Count)
                {
                    GifItem nextItem = _playerItems[_playerIndex + 1];
                    string q = _store.Data.Settings.VideoQuality;
                    var prefetch = Task.Run(async () =>
                    {
                        try { await _api.DownloadVideoToCacheAsync(nextItem, q, CancellationToken.None); }
                        catch { }
                    });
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
            PlayerFavBorder.Background = fav ? _palette.AccentBrush : new SolidColorBrush(Color.FromArgb(136, 0, 0, 0));
            PlayerFavTxt.Text = fav ? "Saved" : "Fav";

            bool sub = _store.IsSubscribed(item.UserName);
            PlayerFollowBorder.Background = sub ? _palette.SurfaceAltBrush : _palette.AccentBrush;
            PlayerFollowTxt.Text = sub ? "Following" : "Follow";

            PlayerMuteTxt.Text = _isMuted ? "Mute" : "Snd";
        }

        private void PlayerMedia_MediaOpened(object sender, RoutedEventArgs e)
        {
            PlayerLoadingPanel.Visibility = Visibility.Collapsed;
            PlayerProgressRing.IsActive = false;
            PlayerPosterImage.Visibility = Visibility.Collapsed;
            _playerTimer.Start();
        }

        private async void PlayerMedia_MediaEnded(object sender, RoutedEventArgs e)
        {
            if (!_isPlayerOpen) return;
            if (_store.Data.Settings.AutoScroll)
            {
                if (_playerIndex + 1 < _playerItems.Count)
                {
                    await PlayIndexAsync(_playerIndex + 1);
                }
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

        private void PlayerMedia_MediaFailed(object sender, ExceptionRoutedEventArgs e)
        {
            PlayerLoadingPanel.Visibility = Visibility.Visible;
            PlayerProgressRing.IsActive = false;
            PlayerStatusTxt.Text = "Playback failed";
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
            double dy = e.Cumulative.Translation.Y;
            if (dy < -65 && _playerIndex + 1 < _playerItems.Count)
            {
                var t = PlayIndexAsync(_playerIndex + 1);
            }
            else if (dy > 65 && _playerIndex > 0)
            {
                var t = PlayIndexAsync(_playerIndex - 1);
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

        private void ClosePlayer_Click(object sender, RoutedEventArgs e) { ClosePlayer(); }

        private void PlayerPlayPause_Click(object sender, RoutedEventArgs e)
        {
            if (_isPaused)
            {
                PlayerMedia.Play();
                _isPaused = false;
                PlayerPlayPauseTxt.Text = "||";
            }
            else
            {
                PlayerMedia.Pause();
                _isPaused = true;
                PlayerPlayPauseTxt.Text = ">";
            }
        }

        private void PlayerMute_Click(object sender, RoutedEventArgs e)
        {
            _isMuted = !_isMuted;
            PlayerMedia.IsMuted = _isMuted;
            PlayerMuteTxt.Text = _isMuted ? "Mute" : "Snd";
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
            ShowToast(fav ? "Added to Favorites" : "Removed from Favorites");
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
            PlayerQualityTxt.Text = s.VideoQuality;
            await _store.SaveAsync();
            ShowToast("Quality: " + s.VideoQuality);
            await PlayIndexAsync(_playerIndex);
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
            ExcludeCreatorBtnTxt.Text = "Exclude Creator @" + (item.UserName ?? "");

            if (item.Tags == null || item.Tags.Count == 0)
            {
                TagsSheetList.Children.Add(new TextBlock { Text = "No tags listed on this clip.", FontSize = 13, Foreground = _palette.TextSecondaryBrush });
            }
            else
            {
                foreach (string tag in item.Tags)
                {
                    Grid row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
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
                            CornerRadius = new CornerRadius(10),
                            Padding = new Thickness(12, 8, 12, 8),
                            Child = new TextBlock { Text = "#" + tag, FontSize = 13, Foreground = new SolidColorBrush(Colors.White) }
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
                        Margin = new Thickness(8, 0, 0, 0),
                        Content = new Border
                        {
                            Background = new SolidColorBrush(Color.FromArgb(255, 74, 28, 28)),
                            CornerRadius = new CornerRadius(10),
                            Padding = new Thickness(10, 8, 10, 8),
                            Child = new TextBlock { Text = "Exclude", FontSize = 11, Foreground = new SolidColorBrush(Color.FromArgb(255, 255, 138, 128)) }
                        }
                    };
                    blockTagBtn.Click += async (s, ev) =>
                    {
                        _store.AddExcludedTag(capturedTag);
                        await _store.SaveAsync();
                        ShowToast("Excluded tag #" + capturedTag);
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

        // ==================== EXPLORE & NICHES ====================
        private async void ExploreSearch_Click(object sender, RoutedEventArgs e)
        {
            await OpenSearchAsync(ExploreSearchBox.Text);
        }

        private async void ExploreSearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter)
            {
                await OpenSearchAsync(ExploreSearchBox.Text);
            }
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
            if (hist.Count == 0) return;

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
                        CornerRadius = new CornerRadius(10),
                        Padding = new Thickness(12, 8, 12, 8),
                        Child = new TextBlock { Text = q, FontSize = 13, Foreground = _palette.TextPrimaryBrush }
                    }
                };
                string captured = q;
                btn.Click += async (s, e) => await OpenSearchAsync(captured);
                RecentSearchesPanel.Children.Add(btn);
            }
        }

        private async void RefreshNiches_Click(object sender, RoutedEventArgs e)
        {
            await LoadNichesAsync();
        }

        private async Task LoadNichesAsync()
        {
            NichesListPanel.Children.Clear();
            NichesProgressRing.Visibility = Visibility.Visible;
            NichesProgressRing.IsActive = true;
            try
            {
                List<NicheItem> niches = await _api.GetNichesAsync(1, 30);
                NichesProgressRing.IsActive = false;
                NichesProgressRing.Visibility = Visibility.Collapsed;

                foreach (NicheItem n in niches)
                {
                    Border card = new Border
                    {
                        Background = _palette.SurfaceBrush,
                        BorderBrush = _palette.BorderBrush,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(12),
                        Padding = new Thickness(12, 10, 12, 10),
                        Margin = new Thickness(0, 0, 0, 8)
                    };

                    StackPanel sp = new StackPanel();
                    sp.Children.Add(new TextBlock
                    {
                        Text = n.Name,
                        FontSize = 14,
                        FontWeight = Windows.UI.Text.FontWeights.Bold,
                        Foreground = _palette.TextPrimaryBrush
                    });
                    sp.Children.Add(new TextBlock
                    {
                        Text = GifItem.FormatCount(n.Subscribers) + " members  •  " + GifItem.FormatCount(n.GifsCount) + " clips",
                        FontSize = 11,
                        Foreground = _palette.TextSecondaryBrush,
                        Margin = new Thickness(0, 2, 0, 0)
                    });

                    Button tap = new Button
                    {
                        Background = new SolidColorBrush(Colors.Transparent),
                        BorderThickness = new Thickness(0),
                        Padding = new Thickness(0),
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Stretch,
                        Content = card
                    };
                    card.Child = sp;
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
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(8),
                    Margin = new Thickness(0, 0, 0, 8)
                };

                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                Border thumbBox = new Border
                {
                    Width = 72,
                    Height = 72,
                    CornerRadius = new CornerRadius(8),
                    Background = _palette.SurfaceAltBrush
                };
                if (!string.IsNullOrEmpty(item.BestThumbUrl))
                {
                    Image img = new Image { Stretch = Stretch.UniformToFill };
                    BitmapImage bmp = new BitmapImage { DecodePixelWidth = 160, UriSource = new Uri(item.BestThumbUrl) };
                    img.Source = bmp;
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
                    Text = item.DurationText + "  •  " + GifItem.FormatCount(item.Likes) + " likes  •  " + GifItem.FormatCount(item.Views) + " views",
                    FontSize = 11,
                    Foreground = _palette.TextSecondaryBrush,
                    Margin = new Thickness(0, 2, 0, 0)
                });
                if (item.Tags != null && item.Tags.Count > 0)
                {
                    meta.Children.Add(new TextBlock
                    {
                        Text = string.Join("  ", item.Tags.Take(3).Select(t => "#" + t)),
                        FontSize = 11,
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
            ApiUrlBox.Text = s.ApiBaseUrl;
            _suppressToggleEvents = false;

            // Theme pills (2 rows)
            ThemeButtonsPanel.Children.Clear();
            StackPanel row1 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            StackPanel row2 = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < ThemeService.AllThemes.Length; i++)
            {
                string tName = ThemeService.AllThemes[i];
                Button b = MakeOptionPill(tName, s.Theme == tName, async () =>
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

            // Default Feed
            DefaultFeedPanel.Children.Clear();
            string[] feeds = new string[] { "Global", "Subscriptions", "Favorites" };
            foreach (string f in feeds)
            {
                string captured = f;
                DefaultFeedPanel.Children.Add(MakeOptionPill(f, s.DefaultFeed == f, async () =>
                {
                    _store.Data.Settings.DefaultFeed = captured;
                    await _store.SaveAsync();
                    BuildSettingsUI();
                }));
            }

            // Default Layout
            LayoutOptionsPanel.Children.Clear();
            foreach (string l in LayoutModes)
            {
                string captured = l;
                LayoutOptionsPanel.Children.Add(MakeOptionPill(l, s.LayoutMode == l, async () =>
                {
                    _store.Data.Settings.LayoutMode = captured;
                    await _store.SaveAsync();
                    UpdateTopControlsUI();
                    BuildSettingsUI();
                }));
            }

            // Grid Columns
            ColumnsOptionsPanel.Children.Clear();
            int[] cols = new int[] { 2, 3, 4 };
            foreach (int c in cols)
            {
                int captured = c;
                ColumnsOptionsPanel.Children.Add(MakeOptionPill(c + " Cols", s.GridColumns == c, async () =>
                {
                    _store.Data.Settings.GridColumns = captured;
                    await _store.SaveAsync();
                    UpdateTopControlsUI();
                    BuildSettingsUI();
                }));
            }

            // Video Quality
            QualityOptionsPanel.Children.Clear();
            foreach (string q in QualityModes)
            {
                string captured = q;
                QualityOptionsPanel.Children.Add(MakeOptionPill(q, s.VideoQuality == q, async () =>
                {
                    _store.Data.Settings.VideoQuality = captured;
                    await _store.SaveAsync();
                    BuildSettingsUI();
                }));
            }

            // Excluded Tags
            ExcludedTagsPanel.Children.Clear();
            if (_store.Data.ExcludedTags.Count == 0)
            {
                ExcludedTagsPanel.Children.Add(new TextBlock { Text = "None. Tap Tags in the player to exclude any tag.", FontSize = 12, Foreground = _palette.TextSecondaryBrush });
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

            // Excluded Creators
            ExcludedCreatorsPanel.Children.Clear();
            if (_store.Data.ExcludedCreators.Count == 0)
            {
                ExcludedCreatorsPanel.Children.Add(new TextBlock { Text = "None. Tap Tags in the player to exclude a creator.", FontSize = 12, Foreground = _palette.TextSecondaryBrush });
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

        private Button MakeOptionPill(string label, bool active, Action onClick)
        {
            Button btn = new Button
            {
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 6, 0),
                Content = new Border
                {
                    Background = active ? _palette.AccentBrush : _palette.SurfaceAltBrush,
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(10, 6, 10, 6),
                    Child = new TextBlock
                    {
                        Text = label,
                        FontSize = 12,
                        FontWeight = active ? Windows.UI.Text.FontWeights.Bold : Windows.UI.Text.FontWeights.Normal,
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
                CornerRadius = new CornerRadius(8),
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
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 6, 10, 6),
                    Child = new TextBlock { Text = "Remove", FontSize = 11, Foreground = _palette.AccentBrush }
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
            _isMuted = StartMutedToggle.IsOn;
            await _store.SaveAsync();
            UpdateTopControlsUI();
        }

        private async void ExportData_Click(object sender, RoutedEventArgs e)
        {
            string msg = await _store.ExportToFileAsync();
            SettingsStatusTxt.Text = msg;
            ShowToast(msg);
        }

        private async void ImportData_Click(object sender, RoutedEventArgs e)
        {
            string msg = await _store.ImportFromFileAsync();
            SettingsStatusTxt.Text = msg;
            ApplyTheme(_store.Data.Settings.Theme);
            UpdateTopControlsUI();
            BuildSettingsUI();
            ShowToast(msg);
        }

        private async void ClearCache_Click(object sender, RoutedEventArgs e)
        {
            long freed = await _api.ClearVideoCacheAsync();
            double mb = freed / (1024.0 * 1024.0);
            string msg = "Cleared " + mb.ToString("0.0") + " MB of cached video";
            SettingsStatusTxt.Text = msg;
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
    }
}
