using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Shell;
using Microsoft.Win32;

namespace DuoCoStripPC
{
    public class MainWindow : Window
    {
        private readonly AppSettings _settings;
        private readonly BleManager _ble;
        private readonly AudioEngine _audio;
        private readonly SoftwareScheduler _scheduler;
        private TrayManager _tray;
        private ThemePalette _pal;
        private readonly Random _rng = new Random();

        private bool _powerOn = true;
        private bool _suppressUiEvents;
        private bool _isUserSeeking;
        private bool _isExiting;
        private bool _hasPlayedInitialSplash;
        private readonly bool _suppressInitialSplash;
        private int _activeNavIndex = 0;
        private string _activeModeCategory = "全部";
        private byte _selectedModeCode = 0x8A;

        // Root & Nav
        private Border _rootBorder;
        private Image _wallpaperImage;
        private Border _wallpaperDimOverlay;
        private SplashIntroOverlay _splashOverlay;
        private Border _headerBar;
        private Border _sidebarBorder;
        private Grid _mainContentHost;
        private readonly List<Button> _navButtons = new List<Button>();
        private readonly List<UIElement> _pages = new List<UIElement>();

        public bool ShouldStartHiddenInTray
        {
            get { return _settings != null && _settings.MinimizeToTray; }
        }

        // Header controls
        private TextBlock _lblStatusBadge;
        private Border _statusBadgeBorder;
        private ComboBox _cmbActiveGroup;
        private Button _btnMasterPower;
        private Button _btnShakeHeader;
        private Button _btnMaxRestore;
        private TextBlock _lblToast;
        private ColumnDefinition _sidebarColumn;
        private bool _sidebarCollapsed = false;

        // Adjust page
        private ColorWheelControl _colorWheel;
        private Border _colorPreviewSwatch;
        private TextBlock _lblRgbReadout;
        private StackPanel _manualRgbPanel;
        private Slider _sliderR, _sliderG, _sliderB;
        private TextBox _txtHexColor;
        private Slider _sliderBrightnessAdjust;
        private TextBlock _lblBrightnessAdjustVal;
        private Button _btnRingRgb, _btnRingWarm, _btnRingCold;
        private WrapPanel _memorySwatchWrap;
        private ComboBox _cmbQuickPin, _cmbSettingsPin;
        private CheckBox _chkMirrorWheel;

        // Style page
        private StackPanel _modeListPanel;
        private Slider _sliderSpeed, _sliderBrightnessStyle;
        private TextBlock _lblSpeedVal, _lblBrightnessStyleVal;

        // Music page
        private ListBox _lstTracks;
        private TextBlock _lblCurrentSong, _lblTimeProgress;
        private Slider _sliderMusicSeek, _sliderMusicSens, _sliderMusicMaxBri, _sliderBeatThresh, _sliderDecaySpeed;
        private ProgressBar _pbMusicLevel, _pbBass, _pbMid, _pbTreble;
        private Button _btnPlayPause, _btnRepeatMode, _btnMusicSyncToggle;
        private TextBlock _lblMusicSensVal, _lblMusicMaxBriVal, _lblBeatThreshVal, _lblDecaySpeedVal, _lblAudioDeviceName, _lblModeDesc;
        private Border _musicLedPreviewDot, _musicBeatIndicator;
        private readonly List<Border> _spectrumBars = new List<Border>();
        private readonly Dictionary<RhythmStyle, Button> _musicStyleButtons = new Dictionary<RhythmStyle, Button>();

        // Schedule page
        private StackPanel _scheduleListPanel;

        // Devices page
        private TextBlock _lblBtHealth;
        private Button _btnScanToggle;
        private StackPanel _discoveredListPanel;
        private StackPanel _savedListPanel;
        private ComboBox _cmbManageGroup;

        // Settings & Log page
        private TextBox _txtLog;
        private TextBox _txtCustomHex;
        private TextBox _txtSvcUuid, _txtCharUuid;

        public MainWindow() : this(false)
        {
        }

        public MainWindow(bool suppressInitialSplash)
        {
            _suppressInitialSplash = suppressInitialSplash;
            _settings = AppSettings.Load();
            _ble = new BleManager(_settings);
            _audio = new AudioEngine(_settings);
            _scheduler = new SoftwareScheduler(_settings, _ble);
            _pal = ThemePalette.FromSkin(_settings.Skin, _settings.UseWallpaper, _settings.CardOpacityPercent, _settings);

            Title = "duoCo Strip PC - 蓝牙灯带控制台";
            Width = 1040;
            Height = 720;
            MinWidth = 880;
            MinHeight = 620;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var chrome = new WindowChrome
            {
                CaptionHeight = 46,
                ResizeBorderThickness = new Thickness(6),
                CornerRadius = new CornerRadius(10),
                GlassFrameThickness = new Thickness(1),
                UseAeroCaptionButtons = false
            };
            WindowChrome.SetWindowChrome(this, chrome);
            SourceInitialized += delegate { ApplyWin11DarkRoundedFrame(); };
            StateChanged += delegate { UpdateMaximizeStateLayout(); };

            BuildFullLayout();
            WireEvents();

            _tray = new TrayManager(
                this,
                delegate { Dispatcher.Invoke((Action)delegate { SetMasterPower(true); }); },
                delegate { Dispatcher.Invoke((Action)delegate { SetMasterPower(false); }); },
                delegate { Dispatcher.Invoke((Action)ForceExit); });

            Loaded += OnWindowLoaded;
            Closing += OnWindowClosing;
            KeyDown += OnWindowKeyDown;
        }

        private async void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            if (!_hasPlayedInitialSplash && !_suppressInitialSplash && _settings.EnableSplashIntro && _splashOverlay != null)
            {
                _hasPlayedInitialSplash = true;
                _splashOverlay.Start();
            }

            RefreshTrackList();
            RefreshSavedDevicesUi();
            RefreshGroupDropdowns();
            RefreshScheduleList();
            RefreshModeList();
            UpdateColorReadout(_settings.LastR, _settings.LastG, _settings.LastB);
            _colorWheel.SetRgbMarker(_settings.LastR, _settings.LastG, _settings.LastB);

            string btStatus = await _ble.CheckBluetoothStatusAsync();
            UpdateBtHealthText(btStatus);

            if (btStatus == "OK")
            {
                await _ble.AutoConnectSavedAsync();
            }
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_isExiting && _settings.MinimizeToTray)
            {
                e.Cancel = true;
                Hide();
                ShowToast(_settings.EnglishUi ? "Minimized to system tray" : "已最小化到系统托盘，定时任务继续运行");
                return;
            }
            if (!_isExiting)
            {
                _isExiting = true;
                CleanupAll();
                if (Application.Current != null)
                {
                    Application.Current.Shutdown();
                }
            }
            else
            {
                CleanupAll();
            }
        }

        private void ForceExit()
        {
            _isExiting = true;
            CleanupAll();
            Application.Current.Shutdown();
        }

        private void CleanupAll()
        {
            try { _settings.Save(); } catch { }
            try { _scheduler.Dispose(); } catch { }
            try { _audio.Dispose(); } catch { }
            try { _ble.Dispose(); } catch { }
            try { if (_tray != null) _tray.Dispose(); } catch { }
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            if (_splashOverlay != null && _splashOverlay.Visibility == Visibility.Visible &&
                (e.Key == Key.Escape || e.Key == Key.Space || e.Key == Key.Enter))
            {
                e.Handled = true;
                _splashOverlay.Finish();
                return;
            }
            if (e.Key == Key.Space && _settings.ShakeEnabled && !(Keyboard.FocusedElement is TextBox))
            {
                e.Handled = true;
                TriggerRandomColor();
            }
        }

        private void WireEvents()
        {
            _ble.DeviceDiscovered += delegate
            {
                Dispatcher.BeginInvoke((Action)RefreshDiscoveredDevicesUi);
            };
            _ble.ConnectionsChanged += delegate
            {
                Dispatcher.BeginInvoke((Action)delegate
                {
                    UpdateConnectionBadge();
                    RefreshDiscoveredDevicesUi();
                    RefreshSavedDevicesUi();
                });
            };
            _ble.ScanStateChanged += delegate(bool scanning)
            {
                Dispatcher.BeginInvoke((Action)delegate
                {
                    if (_btnScanToggle != null)
                        _btnScanToggle.Content = scanning ? T("停止扫描", "Stop Scan") : T("扫描附近设备", "Scan Devices");
                });
            };
            _ble.LogMessage += delegate(string msg)
            {
                Dispatcher.BeginInvoke((Action)delegate
                {
                    if (_txtLog != null)
                    {
                        if (_txtLog.Text.Length > 12000)
                            _txtLog.Text = _txtLog.Text.Substring(_txtLog.Text.Length - 6000);
                        _txtLog.AppendText(msg + Environment.NewLine);
                        _txtLog.ScrollToEnd();
                    }
                });
            };

            _audio.TrackChanged += delegate(int idx)
            {
                Dispatcher.BeginInvoke((Action)delegate
                {
                    if (_lstTracks != null && idx >= 0 && idx < _lstTracks.Items.Count)
                        _lstTracks.SelectedIndex = idx;
                    if (_lblCurrentSong != null && idx >= 0 && idx < _audio.Tracks.Count)
                        _lblCurrentSong.Text = _audio.Tracks[idx].Title;
                });
            };
            _audio.PlayStateChanged += delegate(bool playing)
            {
                Dispatcher.BeginInvoke((Action)delegate
                {
                    if (_btnPlayPause != null)
                        _btnPlayPause.Content = playing ? T("暂停", "Pause") : T("播放", "Play");
                });
            };
            _audio.ProgressUpdated += delegate(TimeSpan pos, TimeSpan dur)
            {
                Dispatcher.BeginInvoke((Action)delegate
                {
                    if (_lblTimeProgress != null)
                        _lblTimeProgress.Text = string.Format("{0:mm\\:ss} / {1:mm\\:ss}", pos, dur);
                    if (_sliderMusicSeek != null && !_isUserSeeking && dur.TotalSeconds > 0)
                    {
                        _sliderMusicSeek.Maximum = dur.TotalSeconds;
                        _sliderMusicSeek.Value = Math.Min(dur.TotalSeconds, pos.TotalSeconds);
                    }
                });
            };
            _audio.AudioDeviceChanged += delegate(string devName)
            {
                Dispatcher.BeginInvoke((Action)delegate
                {
                    if (_lblAudioDeviceName != null)
                        _lblAudioDeviceName.Text = T("监听播放设备: ", "Output Device: ") + devName;
                });
            };
            _audio.SpectrumUpdated += delegate(AudioFrameMetrics m)
            {
                for (int i = 0; i < _spectrumBars.Count && i < m.SpectrumBars.Length; i++)
                {
                    double h = Math.Max(4.0, Math.Min(82.0, m.SpectrumBars[i] * 82.0));
                    _spectrumBars[i].Height = h;
                }
                if (_pbMusicLevel != null) _pbMusicLevel.Value = m.Overall * 100.0;
                if (_pbBass != null) _pbBass.Value = m.Bass * 100.0;
                if (_pbMid != null) _pbMid.Value = m.Mid * 100.0;
                if (_pbTreble != null) _pbTreble.Value = m.Treble * 100.0;
                if (_musicBeatIndicator != null)
                {
                    _musicBeatIndicator.Background = m.IsBeat
                        ? _pal.AccentBrush
                        : _pal.CardAltBg;
                }
            };
            _audio.AutoModeSwitched += delegate(RhythmStyle newStyle)
            {
                Dispatcher.BeginInvoke((Action)delegate
                {
                    HighlightMusicStyleButton(newStyle);
                    ShowToast(T("根据声音节奏自动切换律动模式: ", "Auto-switched rhythm mode: ") + GetRhythmStyleName(newStyle));
                });
            };
            _audio.HardwareModeTriggered += async delegate(byte modeCode, int speedPct)
            {
                await _ble.SendCommandAsync(DuoCoProtocol.BuildEffectMode(modeCode, _settings.ProtocolMode));
                await System.Threading.Tasks.Task.Delay(35);
                await _ble.SendCommandAsync(DuoCoProtocol.BuildSpeed(speedPct, _settings.ProtocolMode));
                ShowToast(string.Format(T("智能切换灯带硬件模式: 0x{0:X2} (速度 {1}%)", "HW Mode Switched: 0x{0:X2} (Speed {1}%)"), modeCode, speedPct));
            };
            _audio.RhythmSampled += async delegate(double level, byte r, byte g, byte b)
            {
                if (_musicLedPreviewDot != null && _audio.IsMusicSyncActive)
                {
                    _musicLedPreviewDot.Background = new SolidColorBrush(Color.FromRgb(r, g, b));
                }
                byte[] cmd = DuoCoProtocol.BuildColorRgb(
                    r, g, b, _settings.GlobalPinSequence, _settings.SoftwarePinRemap, _settings.ProtocolMode);
                await _ble.SendCommandAsync(cmd, true);
            };

            _scheduler.Triggered += delegate(string info)
            {
                Dispatcher.BeginInvoke((Action)delegate { ShowToast(info); });
            };
        }

        private string T(string zh, string en)
        {
            return _settings.EnglishUi ? en : zh;
        }

        private void BuildFullLayout()
        {
            _pal = ThemePalette.FromSkin(_settings.Skin, _settings.UseWallpaper, _settings.CardOpacityPercent, _settings);
            Background = _pal.WindowBg;
            try
            {
                if (!string.IsNullOrWhiteSpace(_settings.CustomFontFamily))
                    FontFamily = new FontFamily(_settings.CustomFontFamily);
            }
            catch { }
            FontSize = Math.Max(11, Math.Min(18, 13 + _settings.FontSizeOffset));

            _rootBorder = new Border { Background = _pal.WindowBg };
            var rootLayers = new Grid();

            _wallpaperImage = new Image
            {
                Stretch = Stretch.UniformToFill,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(_wallpaperImage, BitmapScalingMode.HighQuality);
            _wallpaperDimOverlay = new Border { IsHitTestVisible = false };
            ApplyWallpaperVisuals();

            rootLayers.Children.Add(_wallpaperImage);
            rootLayers.Children.Add(_wallpaperDimOverlay);

            var outerGrid = new Grid();
            outerGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(46) });
            outerGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Top Header (Integrated Antigravity-style custom title bar)
            _headerBar = BuildHeaderBar();
            Grid.SetRow(_headerBar, 0);
            outerGrid.Children.Add(_headerBar);

            // Body Split (Left Rail + Main Content)
            var bodyGrid = new Grid();
            _sidebarColumn = new ColumnDefinition { Width = new GridLength(_sidebarCollapsed ? 0 : 178) };
            bodyGrid.ColumnDefinitions.Add(_sidebarColumn);
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(bodyGrid, 1);

            _sidebarBorder = BuildSidebar();
            _sidebarBorder.Visibility = _sidebarCollapsed ? Visibility.Collapsed : Visibility.Visible;
            Grid.SetColumn(_sidebarBorder, 0);
            bodyGrid.Children.Add(_sidebarBorder);

            _mainContentHost = new Grid { Margin = new Thickness(18, 14, 18, 16) };
            Grid.SetColumn(_mainContentHost, 1);
            bodyGrid.Children.Add(_mainContentHost);

            _pages.Clear();
            _pages.Add(BuildAdjustPage());
            _pages.Add(BuildStylePage());
            _pages.Add(BuildMusicPage());
            _pages.Add(BuildSchedulePage());
            _pages.Add(BuildDevicesPage());
            _pages.Add(BuildSettingsPage());

            foreach (var p in _pages)
            {
                _mainContentHost.Children.Add(p);
            }
            SelectNavTab(_activeNavIndex);

            outerGrid.Children.Add(bodyGrid);
            rootLayers.Children.Add(outerGrid);

            if (_splashOverlay == null)
            {
                _splashOverlay = new SplashIntroOverlay();
            }
            else if (_splashOverlay.Parent is Panel)
            {
                ((Panel)_splashOverlay.Parent).Children.Remove(_splashOverlay);
            }
            Panel.SetZIndex(_splashOverlay, 999);
            rootLayers.Children.Add(_splashOverlay);

            _rootBorder.Child = rootLayers;
            Content = _rootBorder;
            UpdateMaximizeStateLayout();
        }

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private void ApplyWin11DarkRoundedFrame()
        {
            try
            {
                var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;
                int dark = 1;
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
                int round = 2;
                DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int)); // DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND
            }
            catch { }
        }

        private void UpdateMaximizeStateLayout()
        {
            if (_rootBorder != null)
            {
                _rootBorder.Padding = (WindowState == WindowState.Maximized)
                    ? new Thickness(7)
                    : new Thickness(0);
            }
            if (_btnMaxRestore != null)
            {
                _btnMaxRestore.Content = (WindowState == WindowState.Maximized) ? "❐" : "□";
                _btnMaxRestore.ToolTip = (WindowState == WindowState.Maximized) ? T("还原", "Restore") : T("最大化", "Maximize");
            }
        }

        public static BitmapImage LoadEmbeddedDefaultWallpaper()
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream("wallpaper.default_wallpaper.jpg"))
                {
                    if (s == null) return null;
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = s;
                    bmp.EndInit();
                    bmp.Freeze();
                    return bmp;
                }
            }
            catch
            {
                return null;
            }
        }

        private void ApplyWallpaperVisuals()
        {
            if (_wallpaperImage == null || _wallpaperDimOverlay == null) return;
            if (!_settings.UseWallpaper)
            {
                _wallpaperImage.Visibility = Visibility.Collapsed;
                _wallpaperImage.Source = null;
                _wallpaperDimOverlay.Visibility = Visibility.Collapsed;
                return;
            }

            ImageSource src = null;
            if (!string.IsNullOrWhiteSpace(_settings.CustomWallpaperPath) && File.Exists(_settings.CustomWallpaperPath))
            {
                try
                {
                    var customBmp = new BitmapImage();
                    customBmp.BeginInit();
                    customBmp.CacheOption = BitmapCacheOption.OnLoad;
                    customBmp.UriSource = new Uri(_settings.CustomWallpaperPath, UriKind.Absolute);
                    customBmp.EndInit();
                    customBmp.Freeze();
                    src = customBmp;
                }
                catch { src = null; }
            }
            if (src == null)
            {
                src = LoadEmbeddedDefaultWallpaper();
            }

            if (src != null)
            {
                _wallpaperImage.Source = src;
                _wallpaperImage.Visibility = Visibility.Visible;
                byte dimAlpha = (byte)Math.Max(0, Math.Min(230, _settings.WallpaperDimPercent * 255 / 100));
                Color tint = (_settings.Skin == ThemeSkin.CleanLight)
                    ? Color.FromArgb(dimAlpha, 244, 246, 250)
                    : Color.FromArgb(dimAlpha, 10, 14, 24);
                _wallpaperDimOverlay.Background = new SolidColorBrush(tint);
                _wallpaperDimOverlay.Visibility = Visibility.Visible;
            }
            else
            {
                _wallpaperImage.Visibility = Visibility.Collapsed;
                _wallpaperDimOverlay.Visibility = Visibility.Collapsed;
            }
        }

        private Border BuildHeaderBar()
        {
            var bar = new Border
            {
                Background = _pal.SidebarBg,
                BorderBrush = _pal.BorderBrush,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(12, 0, 0, 0)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Left: App glyph + sidebar toggle + title + connection badge
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            var logoRing = new Ellipse
            {
                Width = 16,
                Height = 16,
                StrokeThickness = 3.5,
                Stroke = new LinearGradientBrush(
                    Color.FromRgb(0, 210, 255),
                    Color.FromRgb(255, 70, 210),
                    45),
                Margin = new Thickness(2, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            left.Children.Add(logoRing);

            var btnSidebarToggle = CreateChromeIconButton("◧", T("折叠/展开侧边栏", "Toggle Sidebar"), false);
            btnSidebarToggle.Width = 32;
            btnSidebarToggle.Height = 32;
            btnSidebarToggle.Margin = new Thickness(0, 0, 8, 0);
            btnSidebarToggle.Click += delegate
            {
                _sidebarCollapsed = !_sidebarCollapsed;
                if (_sidebarColumn != null)
                    _sidebarColumn.Width = new GridLength(_sidebarCollapsed ? 0 : 178);
                if (_sidebarBorder != null)
                    _sidebarBorder.Visibility = _sidebarCollapsed ? Visibility.Collapsed : Visibility.Visible;
            };
            left.Children.Add(btnSidebarToggle);

            left.Children.Add(new TextBlock
            {
                Text = "duoCo Strip",
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = _pal.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            });
            left.Children.Add(new TextBlock
            {
                Text = " PC",
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Foreground = _pal.AccentBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 1, 12, 0)
            });

            _lblStatusBadge = new TextBlock
            {
                FontSize = 11.5,
                Foreground = _pal.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            };
            _statusBadgeBorder = new Border
            {
                Background = _pal.CardAltBg,
                BorderBrush = _pal.BorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(9, 3, 9, 3),
                Child = _lblStatusBadge,
                Cursor = Cursors.Hand
            };
            WindowChrome.SetIsHitTestVisibleInChrome(_statusBadgeBorder, true);
            _statusBadgeBorder.MouseLeftButtonUp += delegate { SelectNavTab(4); };
            left.Children.Add(_statusBadgeBorder);
            UpdateConnectionBadge();

            // Center Toast
            _lblToast = new TextBlock
            {
                FontSize = 12,
                Foreground = _pal.AccentBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(_lblToast, 1);
            grid.Children.Add(_lblToast);

            // Right Controls + Caption Buttons
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(right, 2);

            right.Children.Add(new TextBlock
            {
                Text = T("分组:", "Group:"),
                Foreground = _pal.TextMuted,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            });

            _cmbActiveGroup = new ComboBox { Width = 114, Height = 26, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            WindowChrome.SetIsHitTestVisibleInChrome(_cmbActiveGroup, true);
            _cmbActiveGroup.SelectionChanged += delegate
            {
                if (_suppressUiEvents || _cmbActiveGroup.SelectedItem == null) return;
                _settings.ActiveGroup = _cmbActiveGroup.SelectedItem.ToString();
                _settings.Save();
            };
            right.Children.Add(_cmbActiveGroup);

            _btnShakeHeader = UiFactory.CreatePillButton(T("摇一摇", "Shake"), _pal, false);
            _btnShakeHeader.Padding = new Thickness(10, 4, 10, 4);
            _btnShakeHeader.FontSize = 12;
            _btnShakeHeader.Margin = new Thickness(0, 0, 8, 0);
            _btnShakeHeader.ToolTip = T("随机切换灯光颜色 (快捷键: Space)", "Randomize light color (Shortcut: Space)");
            WindowChrome.SetIsHitTestVisibleInChrome(_btnShakeHeader, true);
            _btnShakeHeader.Click += delegate { TriggerRandomColor(); };
            right.Children.Add(_btnShakeHeader);

            _btnMasterPower = UiFactory.CreatePillButton(T("开关: 已开启", "Power: ON"), _pal, true);
            _btnMasterPower.Padding = new Thickness(12, 4, 12, 4);
            _btnMasterPower.FontSize = 12;
            _btnMasterPower.Margin = new Thickness(0, 0, 10, 0);
            WindowChrome.SetIsHitTestVisibleInChrome(_btnMasterPower, true);
            _btnMasterPower.Click += delegate { SetMasterPower(!_powerOn); };
            right.Children.Add(_btnMasterPower);

            // Subtle divider
            right.Children.Add(new Border
            {
                Width = 1,
                Height = 18,
                Background = _pal.BorderBrush,
                Margin = new Thickness(2, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center
            });

            // Minimize / Maximize / Close caption buttons (Antigravity style)
            var btnMin = CreateChromeIconButton("─", T("最小化", "Minimize"), false);
            btnMin.Click += delegate { WindowState = WindowState.Minimized; };
            right.Children.Add(btnMin);

            _btnMaxRestore = CreateChromeIconButton(WindowState == WindowState.Maximized ? "❐" : "□", T("最大化", "Maximize"), false);
            _btnMaxRestore.Click += delegate
            {
                WindowState = (WindowState == WindowState.Maximized) ? WindowState.Normal : WindowState.Maximized;
            };
            right.Children.Add(_btnMaxRestore);

            var btnClose = CreateChromeIconButton("✕", T("关闭", "Close"), true);
            btnClose.Click += delegate { Close(); };
            right.Children.Add(btnClose);

            grid.Children.Add(left);
            grid.Children.Add(right);
            bar.Child = grid;
            return bar;
        }

        private Button CreateChromeIconButton(string glyph, string tooltip, bool isClose)
        {
            var btn = new Button
            {
                Content = glyph,
                Width = 42,
                Height = 46,
                FontSize = 13,
                Foreground = _pal.TextMuted,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                ToolTip = tooltip,
                VerticalContentAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            WindowChrome.SetIsHitTestVisibleInChrome(btn, true);

            // Clean flat template without default white WPF hover chrome
            var template = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border), "bd");
            bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            template.VisualTree = bd;

            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            Brush hoverBg = isClose
                ? new SolidColorBrush(Color.FromRgb(196, 43, 28))
                : new SolidColorBrush(Color.FromArgb(38, 255, 255, 255));
            hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, hoverBg, "bd"));
            hoverTrigger.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
            template.Triggers.Add(hoverTrigger);

            btn.Template = template;
            return btn;
        }

        private Border BuildSidebar()
        {
            var border = new Border
            {
                Background = _pal.SidebarBg,
                BorderBrush = _pal.BorderBrush,
                BorderThickness = new Thickness(0, 0, 1, 0),
                Padding = new Thickness(10, 14, 10, 14)
            };

            var stack = new StackPanel();
            _navButtons.Clear();

            string[] titles = new[]
            {
                T("🎨  调色盘", "🎨  Adjust"),
                T("✨  动态模式", "✨  Style"),
                T("🎵  音乐律动", "🎵  Music"),
                T("⏰  定时开关", "⏰  Schedule"),
                T("📡  设备管理", "📡  Devices"),
                T("⚙  设置与日志", "⚙  Settings")
            };

            for (int i = 0; i < titles.Length; i++)
            {
                int idx = i;
                var btn = new Button
                {
                    Content = titles[i],
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Padding = new Thickness(14, 11, 12, 11),
                    Margin = new Thickness(0, 0, 0, 6),
                    FontSize = 14,
                    BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand
                };
                btn.Click += delegate { SelectNavTab(idx); };
                _navButtons.Add(btn);
                stack.Children.Add(btn);
            }

            // Bottom quick hint
            stack.Children.Add(new TextBlock
            {
                Text = T("支持 ELK-BLEDOM / MELK\n最多同时控制 8 台灯带", "ELK-BLEDOM / MELK\nUp to 8 strips at once"),
                FontSize = 11,
                Foreground = _pal.TextMuted,
                Margin = new Thickness(8, 22, 6, 0),
                TextWrapping = TextWrapping.Wrap
            });

            border.Child = stack;
            return border;
        }

        private void SelectNavTab(int index)
        {
            _activeNavIndex = index;
            for (int i = 0; i < _pages.Count; i++)
            {
                _pages[i].Visibility = (i == index) ? Visibility.Visible : Visibility.Collapsed;
            }
            for (int i = 0; i < _navButtons.Count; i++)
            {
                bool active = (i == index);
                _navButtons[i].Background = active ? _pal.AccentSoftBrush : Brushes.Transparent;
                _navButtons[i].BorderBrush = active ? _pal.AccentBrush : Brushes.Transparent;
                _navButtons[i].Foreground = active ? _pal.TextPrimary : _pal.TextMuted;
                _navButtons[i].FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }

        #region 1. Adjust Page
        private UIElement BuildAdjustPage()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });

            // Left: Color Ring Card
            var leftCard = UiFactory.CreateCard(_pal, new Thickness(18), new Thickness(0));
            var leftStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };

            var ringTabs = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) };
            _btnRingRgb = UiFactory.CreatePillButton(T("彩光色环", "RGB Ring"), _pal, true);
            _btnRingWarm = UiFactory.CreatePillButton(T("冷暖光", "Warm/Cool"), _pal, false);
            _btnRingCold = UiFactory.CreatePillButton(T("冷光白", "Cold White"), _pal, false);
            _btnRingRgb.Margin = new Thickness(0, 0, 6, 0);
            _btnRingWarm.Margin = new Thickness(0, 0, 6, 0);

            _btnRingRgb.Click += delegate { SwitchColorRing(ColorRingMode.RgbColor); };
            _btnRingWarm.Click += delegate { SwitchColorRing(ColorRingMode.WarmCold); };
            _btnRingCold.Click += delegate { SwitchColorRing(ColorRingMode.ColdWhite); };

            ringTabs.Children.Add(_btnRingRgb);
            ringTabs.Children.Add(_btnRingWarm);
            ringTabs.Children.Add(_btnRingCold);
            leftStack.Children.Add(ringTabs);

            _colorWheel = new ColorWheelControl
            {
                Margin = new Thickness(0, 4, 0, 14),
                MirrorHorizontal = _settings.MirrorColorWheel
            };
            _colorWheel.RgbSelected += async delegate(byte r, byte g, byte b)
            {
                StopAudioSyncIfActive();
                UpdateColorReadout(r, g, b);
                byte[] cmd = DuoCoProtocol.BuildColorRgb(r, g, b, _settings.GlobalPinSequence, _settings.SoftwarePinRemap, _settings.ProtocolMode);
                await _ble.SendCommandAsync(cmd, true);
            };
            _colorWheel.WarmPercentSelected += async delegate(int warmPct)
            {
                StopAudioSyncIfActive();
                byte r = (byte)(255 * warmPct / 100 + 210 * (100 - warmPct) / 100);
                byte g = (byte)(170 * warmPct / 100 + 230 * (100 - warmPct) / 100);
                byte b = (byte)(60 * warmPct / 100 + 255 * (100 - warmPct) / 100);
                UpdateColorReadout(r, g, b);
                if (_settings.RgbSimulateCct)
                {
                    await _ble.SendCommandAsync(DuoCoProtocol.BuildColorRgb(r, g, b, _settings.GlobalPinSequence, _settings.SoftwarePinRemap, _settings.ProtocolMode), true);
                }
                else
                {
                    await _ble.SendCommandAsync(DuoCoProtocol.BuildColorTemp(warmPct, _settings.ProtocolMode), true);
                }
            };
            _colorWheel.ColdLevelSelected += async delegate(int lvl)
            {
                StopAudioSyncIfActive();
                byte v = (byte)(lvl * 255 / 100);
                UpdateColorReadout(v, v, v);
                if (_settings.RgbSimulateCct)
                {
                    await _ble.SendCommandAsync(DuoCoProtocol.BuildColorRgb(v, v, v, _settings.GlobalPinSequence, _settings.SoftwarePinRemap, _settings.ProtocolMode), true);
                }
                else
                {
                    await _ble.SendCommandAsync(DuoCoProtocol.BuildColdWhite(lvl, _settings.ProtocolMode), true);
                }
            };
            leftStack.Children.Add(_colorWheel);

            // RGB readout pill (click to toggle manual R/G/B)
            var readoutBtn = new Border
            {
                Background = _pal.CardAltBg,
                BorderBrush = _pal.BorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 8, 12, 8),
                Cursor = Cursors.Hand
            };
            var readoutRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            _colorPreviewSwatch = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(6),
                BorderBrush = Brushes.White,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 10, 0)
            };
            _lblRgbReadout = new TextBlock { FontSize = 13, Foreground = _pal.TextPrimary, VerticalAlignment = VerticalAlignment.Center };
            readoutRow.Children.Add(_colorPreviewSwatch);
            readoutRow.Children.Add(_lblRgbReadout);
            readoutBtn.Child = readoutRow;
            readoutBtn.MouseLeftButtonUp += delegate
            {
                _manualRgbPanel.Visibility = _manualRgbPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            };
            leftStack.Children.Add(readoutBtn);

            // Pin Calibration + Color Wheel Mirror Bar (fix mirrored/swapped strip colors)
            var calBar = new Border
            {
                Background = _pal.CardAltBg,
                BorderBrush = _pal.BorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 12, 0, 0)
            };
            var calStack = new StackPanel();
            var calRow1 = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) };
            calRow1.Children.Add(new TextBlock
            {
                Text = T("颜色不对/线序:", "Pin Order:"),
                FontSize = 12,
                Foreground = _pal.TextMuted,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            });

            _cmbQuickPin = new ComboBox { Width = 78, FontSize = 12, Margin = new Thickness(0, 0, 8, 0) };
            foreach (PinSequence ps in Enum.GetValues(typeof(PinSequence))) _cmbQuickPin.Items.Add(ps);
            _cmbQuickPin.SelectedItem = _settings.GlobalPinSequence;
            _cmbQuickPin.SelectionChanged += async delegate
            {
                if (_suppressUiEvents || _cmbQuickPin.SelectedItem == null) return;
                await ApplyPinSequenceAsync((PinSequence)_cmbQuickPin.SelectedItem);
            };
            calRow1.Children.Add(_cmbQuickPin);

            var btnWizard = UiFactory.CreatePillButton(T("一键校准线序", "Calibrate Pins"), _pal, true);
            btnWizard.Padding = new Thickness(10, 4, 10, 4);
            btnWizard.FontSize = 11;
            btnWizard.Click += delegate { RunPinCalibrationWizard(); };
            calRow1.Children.Add(btnWizard);
            calStack.Children.Add(calRow1);

            _chkMirrorWheel = new CheckBox
            {
                Content = T("水平镜像色环 (左右对称反转)", "Mirror Color Wheel Horizontally"),
                IsChecked = _settings.MirrorColorWheel,
                Foreground = _pal.TextMuted,
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            _chkMirrorWheel.Checked += delegate
            {
                _settings.MirrorColorWheel = true;
                _settings.Save();
                if (_colorWheel != null) _colorWheel.MirrorHorizontal = true;
            };
            _chkMirrorWheel.Unchecked += delegate
            {
                _settings.MirrorColorWheel = false;
                _settings.Save();
                if (_colorWheel != null) _colorWheel.MirrorHorizontal = false;
            };
            calStack.Children.Add(_chkMirrorWheel);

            calBar.Child = calStack;
            leftStack.Children.Add(calBar);

            leftCard.Child = leftStack;
            Grid.SetColumn(leftCard, 0);
            grid.Children.Add(leftCard);

            // Right: Presets + Memory Swatches + Brightness + Manual RGB
            var rightScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var rightStack = new StackPanel { Margin = new Thickness(0, 0, 4, 0) };
            rightScroll.Content = rightStack;
            Grid.SetColumn(rightScroll, 2);

            // Quick Preset Swatches
            var presetCard = UiFactory.CreateCard(_pal, new Thickness(16), new Thickness(0, 0, 0, 14));
            var presetInner = new StackPanel();
            presetInner.Children.Add(UiFactory.CreateSectionTitle(T("快捷经典色块", "Classic Presets"), _pal));
            var swatchWrap = new WrapPanel();
            var presets = new[]
            {
                Tuple.Create("红 Red", (byte)255, (byte)0, (byte)0),
                Tuple.Create("绿 Green", (byte)0, (byte)255, (byte)0),
                Tuple.Create("蓝 Blue", (byte)0, (byte)0, (byte)255),
                Tuple.Create("黄 Yellow", (byte)255, (byte)230, (byte)0),
                Tuple.Create("青 Cyan", (byte)0, (byte)245, (byte)255),
                Tuple.Create("紫 Purple", (byte)185, (byte)0, (byte)255),
                Tuple.Create("白 White", (byte)255, (byte)255, (byte)255)
            };
            foreach (var p in presets)
            {
                byte pr = p.Item2, pg = p.Item3, pb = p.Item4;
                var chip = new Border
                {
                    Width = 42,
                    Height = 42,
                    CornerRadius = new CornerRadius(21),
                    Background = new SolidColorBrush(Color.FromRgb(pr, pg, pb)),
                    BorderBrush = _pal.BorderBrush,
                    BorderThickness = new Thickness(2),
                    Margin = new Thickness(0, 0, 10, 8),
                    Cursor = Cursors.Hand,
                    ToolTip = p.Item1
                };
                chip.MouseLeftButtonUp += async delegate
                {
                    StopAudioSyncIfActive();
                    SwitchColorRing(ColorRingMode.RgbColor);
                    UpdateColorReadout(pr, pg, pb);
                    _colorWheel.SetRgbMarker(pr, pg, pb);
                    await _ble.SendCommandAsync(DuoCoProtocol.BuildColorRgb(pr, pg, pb, _settings.GlobalPinSequence, _settings.SoftwarePinRemap, _settings.ProtocolMode));
                };
                swatchWrap.Children.Add(chip);
            }
            presetInner.Children.Add(swatchWrap);
            presetCard.Child = presetInner;
            rightStack.Children.Add(presetCard);

            // 10 Memory Color Swatches Card
            var memCard = UiFactory.CreateCard(_pal, new Thickness(16), new Thickness(0, 0, 0, 12));
            var memInner = new StackPanel();
            var memHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var btnSaveNextMem = UiFactory.CreatePillButton(T("+ 存当前色", "+ Save Color"), _pal, false);
            btnSaveNextMem.Padding = new Thickness(10, 4, 10, 4);
            btnSaveNextMem.FontSize = 11;
            DockPanel.SetDock(btnSaveNextMem, Dock.Right);
            btnSaveNextMem.Click += delegate { SaveCurrentColorToNextEmptySlot(); };
            memHeader.Children.Add(btnSaveNextMem);
            memHeader.Children.Add(UiFactory.CreateSectionTitle(T("记忆色块 (10个)", "Memory Colors (10)"), _pal));
            memInner.Children.Add(memHeader);

            memInner.Children.Add(new TextBlock
            {
                Text = T("空位左键存入 · 已存左键使用 · 右键删除", "Empty: click to save · Filled: click to apply, right-click to delete"),
                FontSize = 11,
                Foreground = _pal.TextMuted,
                Margin = new Thickness(0, -4, 0, 10)
            });

            _memorySwatchWrap = new WrapPanel();
            memInner.Children.Add(_memorySwatchWrap);
            memCard.Child = memInner;
            rightStack.Children.Add(memCard);
            RefreshMemorySwatches();

            // Brightness Card
            var brightCard = UiFactory.CreateCard(_pal, new Thickness(16), new Thickness(0, 0, 0, 14));
            var brightInner = new StackPanel();
            var brightHeader = new DockPanel();
            brightHeader.Children.Add(UiFactory.CreateSectionTitle(T("全局亮度调节", "Brightness"), _pal));
            _lblBrightnessAdjustVal = new TextBlock
            {
                Text = _settings.Brightness + "%",
                Foreground = _pal.AccentBrush,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            DockPanel.SetDock(_lblBrightnessAdjustVal, Dock.Right);
            brightHeader.Children.Add(_lblBrightnessAdjustVal);
            brightInner.Children.Add(brightHeader);

            _sliderBrightnessAdjust = new Slider { Minimum = 1, Maximum = 100, Value = _settings.Brightness };
            _sliderBrightnessAdjust.ValueChanged += async delegate
            {
                if (_suppressUiEvents) return;
                int val = (int)Math.Round(_sliderBrightnessAdjust.Value);
                _settings.Brightness = val;
                _lblBrightnessAdjustVal.Text = val + "%";
                if (_sliderBrightnessStyle != null)
                {
                    _suppressUiEvents = true;
                    _sliderBrightnessStyle.Value = val;
                    _lblBrightnessStyleVal.Text = val + "%";
                    _suppressUiEvents = false;
                }
                await _ble.SendCommandAsync(DuoCoProtocol.BuildBrightness(val, _settings.ProtocolMode), true);
            };
            brightInner.Children.Add(_sliderBrightnessAdjust);
            brightCard.Child = brightInner;
            rightStack.Children.Add(brightCard);

            // Manual RGB Fine Tuning Card
            var manualCard = UiFactory.CreateCard(_pal, new Thickness(16), new Thickness(0));
            var manualStack = new StackPanel();
            manualStack.Children.Add(UiFactory.CreateSectionTitle(T("RGB 手调面板 (点击左侧 RGB 标签展开/收起)", "Manual RGB Calibration"), _pal));

            _manualRgbPanel = new StackPanel { Visibility = Visibility.Visible };
            _sliderR = CreateRgbRow(_manualRgbPanel, "R", Color.FromRgb(255, 70, 70), _settings.LastR);
            _sliderG = CreateRgbRow(_manualRgbPanel, "G", Color.FromRgb(60, 230, 110), _settings.LastG);
            _sliderB = CreateRgbRow(_manualRgbPanel, "B", Color.FromRgb(65, 145, 255), _settings.LastB);

            var hexRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            hexRow.Children.Add(new TextBlock { Text = "HEX #", Foreground = _pal.TextMuted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            _txtHexColor = new TextBox { Width = 92, Padding = new Thickness(6, 4, 6, 4), Text = string.Format("{0:X2}{1:X2}{2:X2}", _settings.LastR, _settings.LastG, _settings.LastB) };
            var btnApplyHex = UiFactory.CreatePillButton(T("应用", "Apply"), _pal, false);
            btnApplyHex.Margin = new Thickness(8, 0, 0, 0);
            btnApplyHex.Click += async delegate
            {
                try
                {
                    string h = _txtHexColor.Text.Trim().TrimStart('#');
                    if (h.Length == 6)
                    {
                        byte r = Convert.ToByte(h.Substring(0, 2), 16);
                        byte g = Convert.ToByte(h.Substring(2, 2), 16);
                        byte b = Convert.ToByte(h.Substring(4, 2), 16);
                        UpdateColorReadout(r, g, b);
                        _colorWheel.SetRgbMarker(r, g, b);
                        await _ble.SendCommandAsync(DuoCoProtocol.BuildColorRgb(r, g, b, _settings.GlobalPinSequence, _settings.SoftwarePinRemap, _settings.ProtocolMode));
                    }
                }
                catch { ShowToast(T("无效的 6 位 Hex 颜色值", "Invalid 6-digit HEX color")); }
            };
            hexRow.Children.Add(_txtHexColor);
            hexRow.Children.Add(btnApplyHex);
            _manualRgbPanel.Children.Add(hexRow);

            manualStack.Children.Add(_manualRgbPanel);
            manualCard.Child = manualStack;
            rightStack.Children.Add(manualCard);

            grid.Children.Add(rightScroll);
            return grid;
        }

        private void RefreshMemorySwatches()
        {
            if (_memorySwatchWrap == null) return;
            _memorySwatchWrap.Children.Clear();

            for (int i = 0; i < 10; i++)
            {
                int slotIdx = i;
                string hex = (slotIdx < _settings.MemoryColors.Count) ? _settings.MemoryColors[slotIdx] : string.Empty;
                bool hasColor = false;
                byte mr = 0, mg = 0, mb = 0;
                if (!string.IsNullOrWhiteSpace(hex))
                {
                    try
                    {
                        string h = hex.Trim().TrimStart('#');
                        if (h.Length == 6)
                        {
                            mr = Convert.ToByte(h.Substring(0, 2), 16);
                            mg = Convert.ToByte(h.Substring(2, 2), 16);
                            mb = Convert.ToByte(h.Substring(4, 2), 16);
                            hasColor = true;
                        }
                    }
                    catch { hasColor = false; }
                }

                var chip = new Border
                {
                    Width = 38,
                    Height = 38,
                    CornerRadius = new CornerRadius(10),
                    Background = hasColor ? new SolidColorBrush(Color.FromRgb(mr, mg, mb)) : _pal.CardAltBg,
                    BorderBrush = hasColor ? Brushes.White : _pal.BorderBrush,
                    BorderThickness = new Thickness(hasColor ? 1.5 : 1),
                    Margin = new Thickness(0, 0, 8, 8),
                    Cursor = Cursors.Hand,
                    ToolTip = hasColor
                        ? string.Format(T("记忆色块 #{0}: #{1:X2}{2:X2}{3:X2} (左键使用 / 右键删除)", "Memory #{0}: #{1:X2}{2:X2}{3:X2} (Click apply / Right-click delete)"), slotIdx + 1, mr, mg, mb)
                        : string.Format(T("记忆色块 #{0} (空 - 点击存入当前颜色)", "Memory #{0} (Empty - Click to save current color)"), slotIdx + 1)
                };

                if (!hasColor)
                {
                    chip.Child = new TextBlock
                    {
                        Text = "+" + (slotIdx + 1),
                        FontSize = 11,
                        Foreground = _pal.TextMuted,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                }

                if (hasColor)
                {
                    var menu = new ContextMenu();
                    var miDelete = new MenuItem { Header = T("删除此记忆色块", "Delete this memory color") };
                    miDelete.Click += delegate
                    {
                        _settings.MemoryColors[slotIdx] = string.Empty;
                        _settings.Save();
                        RefreshMemorySwatches();
                        ShowToast(string.Format(T("已删除记忆色块 #{0}", "Deleted memory slot #{0}"), slotIdx + 1));
                    };
                    menu.Items.Add(miDelete);
                    chip.ContextMenu = menu;
                }

                chip.MouseLeftButtonUp += async delegate
                {
                    if (!hasColor)
                    {
                        SaveCurrentColorToSlot(slotIdx);
                        return;
                    }
                    StopAudioSyncIfActive();
                    SwitchColorRing(ColorRingMode.RgbColor);
                    UpdateColorReadout(mr, mg, mb);
                    _colorWheel.SetRgbMarker(mr, mg, mb);
                    await _ble.SendCommandAsync(DuoCoProtocol.BuildColorRgb(mr, mg, mb, _settings.GlobalPinSequence, _settings.SoftwarePinRemap, _settings.ProtocolMode));
                    ShowToast(string.Format(T("已应用记忆色块 #{0}: #{1:X2}{2:X2}{3:X2}", "Applied memory #{0}: #{1:X2}{2:X2}{3:X2}"), slotIdx + 1, mr, mg, mb));
                };

                _memorySwatchWrap.Children.Add(chip);
            }
        }

        private void SaveCurrentColorToSlot(int slotIdx)
        {
            if (slotIdx < 0 || slotIdx >= 10) return;
            string hex = string.Format("#{0:X2}{1:X2}{2:X2}", _settings.LastR, _settings.LastG, _settings.LastB);
            _settings.MemoryColors[slotIdx] = hex;
            _settings.Save();
            RefreshMemorySwatches();
            ShowToast(string.Format(T("已将 {0} 存入记忆色块 #{1}", "Saved {0} to memory #{1}"), hex, slotIdx + 1));
        }

        private void SaveCurrentColorToNextEmptySlot()
        {
            for (int i = 0; i < 10; i++)
            {
                if (string.IsNullOrWhiteSpace(_settings.MemoryColors[i]))
                {
                    SaveCurrentColorToSlot(i);
                    return;
                }
            }
            ShowToast(T("10个记忆色块已满，请先右键删除后再存入", "All 10 slots full; right-click a slot to delete first"));
        }

        private Slider CreateRgbRow(Panel parent, string label, Color accent, byte initVal)
        {
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            row.Children.Add(new TextBlock
            {
                Text = label,
                Foreground = new SolidColorBrush(accent),
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            });

            var slider = new Slider { Minimum = 0, Maximum = 255, Value = initVal };
            slider.ValueChanged += async delegate
            {
                if (_suppressUiEvents) return;
                byte r = (byte)Math.Round(_sliderR.Value);
                byte g = (byte)Math.Round(_sliderG.Value);
                byte b = (byte)Math.Round(_sliderB.Value);
                UpdateColorReadout(r, g, b);
                _colorWheel.SetRgbMarker(r, g, b);
                await _ble.SendCommandAsync(DuoCoProtocol.BuildColorRgb(r, g, b, _settings.GlobalPinSequence, _settings.SoftwarePinRemap, _settings.ProtocolMode), true);
            };
            Grid.SetColumn(slider, 1);
            row.Children.Add(slider);
            parent.Children.Add(row);
            return slider;
        }

        private void SwitchColorRing(ColorRingMode mode)
        {
            _colorWheel.Mode = mode;
            _btnRingRgb.Background = (mode == ColorRingMode.RgbColor) ? _pal.AccentBrush : _pal.CardAltBg;
            _btnRingRgb.Foreground = (mode == ColorRingMode.RgbColor) ? Brushes.White : _pal.TextPrimary;
            _btnRingWarm.Background = (mode == ColorRingMode.WarmCold) ? _pal.AccentBrush : _pal.CardAltBg;
            _btnRingWarm.Foreground = (mode == ColorRingMode.WarmCold) ? Brushes.White : _pal.TextPrimary;
            _btnRingCold.Background = (mode == ColorRingMode.ColdWhite) ? _pal.AccentBrush : _pal.CardAltBg;
            _btnRingCold.Foreground = (mode == ColorRingMode.ColdWhite) ? Brushes.White : _pal.TextPrimary;
        }

        private void UpdateColorReadout(byte r, byte g, byte b)
        {
            _settings.LastR = r;
            _settings.LastG = g;
            _settings.LastB = b;

            _suppressUiEvents = true;
            if (_colorPreviewSwatch != null)
                _colorPreviewSwatch.Background = new SolidColorBrush(Color.FromRgb(r, g, b));
            if (_lblRgbReadout != null)
                _lblRgbReadout.Text = string.Format("RGB ({0}, {1}, {2})  #{0:X2}{1:X2}{2:X2}  ({3})", r, g, b, T("点击切换手调", "Click for Manual"));
            if (_sliderR != null) _sliderR.Value = r;
            if (_sliderG != null) _sliderG.Value = g;
            if (_sliderB != null) _sliderB.Value = b;
            if (_txtHexColor != null) _txtHexColor.Text = string.Format("{0:X2}{1:X2}{2:X2}", r, g, b);
            _suppressUiEvents = false;
        }
        #endregion

        #region 2. Style / Modes Page
        private UIElement BuildStylePage()
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Filter Pills
            var filterCard = UiFactory.CreateCard(_pal, new Thickness(12), new Thickness(0, 0, 0, 12));
            var filterRow = new StackPanel { Orientation = Orientation.Horizontal };
            string[] cats = new[] { "全部", "静态模式", "跳变模式", "渐变模式", "频闪模式" };
            foreach (string c in cats)
            {
                string cat = c;
                var btn = UiFactory.CreatePillButton(cat, _pal, cat == _activeModeCategory);
                btn.Margin = new Thickness(0, 0, 8, 0);
                btn.Click += delegate
                {
                    _activeModeCategory = cat;
                    foreach (Button child in filterRow.Children)
                    {
                        bool sel = child.Content.ToString() == _activeModeCategory;
                        child.Background = sel ? _pal.AccentBrush : _pal.CardAltBg;
                        child.Foreground = sel ? Brushes.White : _pal.TextPrimary;
                    }
                    RefreshModeList();
                };
                filterRow.Children.Add(btn);
            }
            filterCard.Child = filterRow;
            Grid.SetRow(filterCard, 0);
            grid.Children.Add(filterCard);

            // Modes List
            var listCard = UiFactory.CreateCard(_pal, new Thickness(12), new Thickness(0, 0, 0, 12));
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _modeListPanel = new StackPanel();
            sv.Content = _modeListPanel;
            listCard.Child = sv;
            Grid.SetRow(listCard, 1);
            grid.Children.Add(listCard);

            // Speed & Brightness Bottom Card
            var slidersCard = UiFactory.CreateCard(_pal, new Thickness(14), new Thickness(0));
            var slidersGrid = new Grid();
            slidersGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            slidersGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            slidersGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Speed
            var spdStack = new StackPanel();
            var spdHdr = new DockPanel();
            spdHdr.Children.Add(new TextBlock { Text = T("变换速度", "Effect Speed"), Foreground = _pal.TextPrimary, FontWeight = FontWeights.SemiBold });
            _lblSpeedVal = new TextBlock { Text = _settings.Speed + "%", Foreground = _pal.AccentBrush, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(_lblSpeedVal, Dock.Right);
            spdHdr.Children.Add(_lblSpeedVal);
            spdStack.Children.Add(spdHdr);
            _sliderSpeed = new Slider { Minimum = 0, Maximum = 100, Value = _settings.Speed, Margin = new Thickness(0, 6, 0, 0) };
            _sliderSpeed.ValueChanged += async delegate
            {
                if (_suppressUiEvents) return;
                int v = (int)Math.Round(_sliderSpeed.Value);
                _settings.Speed = v;
                _lblSpeedVal.Text = v + "%";
                await _ble.SendCommandAsync(DuoCoProtocol.BuildSpeed(v, _settings.ProtocolMode), true);
            };
            spdStack.Children.Add(_sliderSpeed);
            Grid.SetColumn(spdStack, 0);
            slidersGrid.Children.Add(spdStack);

            // Brightness
            var brStack = new StackPanel();
            var brHdr = new DockPanel();
            brHdr.Children.Add(new TextBlock { Text = T("模式亮度", "Brightness"), Foreground = _pal.TextPrimary, FontWeight = FontWeights.SemiBold });
            _lblBrightnessStyleVal = new TextBlock { Text = _settings.Brightness + "%", Foreground = _pal.AccentBrush, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(_lblBrightnessStyleVal, Dock.Right);
            brHdr.Children.Add(_lblBrightnessStyleVal);
            brStack.Children.Add(brHdr);
            _sliderBrightnessStyle = new Slider { Minimum = 1, Maximum = 100, Value = _settings.Brightness, Margin = new Thickness(0, 6, 0, 0) };
            _sliderBrightnessStyle.ValueChanged += async delegate
            {
                if (_suppressUiEvents) return;
                int v = (int)Math.Round(_sliderBrightnessStyle.Value);
                _settings.Brightness = v;
                _lblBrightnessStyleVal.Text = v + "%";
                if (_sliderBrightnessAdjust != null)
                {
                    _suppressUiEvents = true;
                    _sliderBrightnessAdjust.Value = v;
                    _lblBrightnessAdjustVal.Text = v + "%";
                    _suppressUiEvents = false;
                }
                await _ble.SendCommandAsync(DuoCoProtocol.BuildBrightness(v, _settings.ProtocolMode), true);
            };
            brStack.Children.Add(_sliderBrightnessStyle);
            Grid.SetColumn(brStack, 2);
            slidersGrid.Children.Add(brStack);

            slidersCard.Child = slidersGrid;
            Grid.SetRow(slidersCard, 2);
            grid.Children.Add(slidersCard);

            return grid;
        }

        private void RefreshModeList()
        {
            if (_modeListPanel == null) return;
            _modeListPanel.Children.Clear();

            var filtered = DuoCoProtocol.AllModes.Where(m => _activeModeCategory == "全部" || m.CategoryZh == _activeModeCategory);
            foreach (var m in filtered)
            {
                var mode = m;
                bool active = mode.Code == _selectedModeCode;
                var row = new Border
                {
                    Background = active ? _pal.AccentSoftBrush : _pal.CardAltBg,
                    BorderBrush = active ? _pal.AccentBrush : _pal.BorderBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(12, 9, 12, 9),
                    Margin = new Thickness(0, 0, 0, 6),
                    Cursor = Cursors.Hand
                };

                var dp = new DockPanel();
                var dot = new Ellipse
                {
                    Width = 14,
                    Height = 14,
                    Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(mode.PreviewHex)),
                    Margin = new Thickness(0, 0, 12, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(dot, Dock.Left);
                dp.Children.Add(dot);

                var hexTag = new TextBlock
                {
                    Text = string.Format("0x{0:X2} · {1}", mode.Code, mode.CategoryZh),
                    Foreground = _pal.TextMuted,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(hexTag, Dock.Right);
                dp.Children.Add(hexTag);

                dp.Children.Add(new TextBlock
                {
                    Text = _settings.EnglishUi ? mode.NameEn : mode.NameZh,
                    Foreground = _pal.TextPrimary,
                    FontSize = 14,
                    FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                    VerticalAlignment = VerticalAlignment.Center
                });

                row.Child = dp;
                row.MouseLeftButtonUp += async delegate
                {
                    StopAudioSyncIfActive();
                    _selectedModeCode = mode.Code;
                    RefreshModeList();
                    await _ble.SendCommandAsync(DuoCoProtocol.BuildEffectMode(mode.Code, _settings.ProtocolMode));
                };
                _modeListPanel.Children.Add(row);
            }
        }
        #endregion

        #region 3. Music Page (WASAPI PC Audio Beat Sync + Auxiliary Player)
        private UIElement BuildMusicPage()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.22, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.95, GridUnitType.Star) });

            // LEFT: PC System Audio Beat Sync Hero Card (Scrollable)
            var syncCard = UiFactory.CreateCard(_pal, new Thickness(14), new Thickness(0));
            var syncScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var sStack = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };

            var syncHdr = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            syncHdr.Children.Add(UiFactory.CreateSectionTitle(T("电脑播放声音实时律动 (WASAPI 频谱)", "PC System Audio Beat Sync"), _pal));

            _btnMusicSyncToggle = UiFactory.CreatePillButton(
                _audio.IsMusicSyncActive ? T("律动已开启 (点击停止)", "Sync: ON") : T("开启电脑声音律动", "Start PC Audio Sync"),
                _pal, true);
            DockPanel.SetDock(_btnMusicSyncToggle, Dock.Right);
            _btnMusicSyncToggle.Click += delegate
            {
                ToggleMusicSync(!_audio.IsMusicSyncActive);
            };
            syncHdr.Children.Add(_btnMusicSyncToggle);
            sStack.Children.Add(syncHdr);

            // Audio output device bar + refresh
            var devBar = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var btnRefreshAudio = UiFactory.CreatePillButton(T("刷新音频设备", "Refresh Audio"), _pal, false);
            btnRefreshAudio.Padding = new Thickness(10, 4, 10, 4);
            btnRefreshAudio.FontSize = 11;
            DockPanel.SetDock(btnRefreshAudio, Dock.Right);
            btnRefreshAudio.Click += delegate
            {
                _audio.RefreshAudioEndpoints();
                ShowToast(T("正在重新连接系统默认播放设备...", "Rebinding default Windows playback device..."));
            };
            devBar.Children.Add(btnRefreshAudio);

            _lblAudioDeviceName = new TextBlock
            {
                Text = T("监听播放设备: ", "Output Device: ") + _audio.RenderDeviceName,
                FontSize = 12,
                Foreground = _pal.TextMuted,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            devBar.Children.Add(_lblAudioDeviceName);
            sStack.Children.Add(devBar);

            // Live 12-band spectrum visualizer + Beat LED indicator
            var visBorder = new Border
            {
                Background = _pal.CardAltBg,
                BorderBrush = _pal.BorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 12, 14, 10),
                Margin = new Thickness(0, 0, 0, 12)
            };
            var visGrid = new Grid();
            visGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(88) });
            visGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var barsGrid = new Grid { VerticalAlignment = VerticalAlignment.Bottom };
            _spectrumBars.Clear();
            string[] barColors = new[]
            {
                "#FF3366", "#FF5544", "#FF8822", "#FFBB00",
                "#66EE44", "#00E676", "#00E5FF", "#00B0FF",
                "#448AFF", "#7C4DFF", "#D500F9", "#FF4081"
            };
            for (int i = 0; i < 12; i++)
            {
                barsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var bar = new Border
                {
                    Height = 6,
                    Margin = new Thickness(3, 0, 3, 0),
                    CornerRadius = new CornerRadius(4, 4, 2, 2),
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(barColors[i]))
                };
                Grid.SetColumn(bar, i);
                barsGrid.Children.Add(bar);
                _spectrumBars.Add(bar);
            }
            Grid.SetRow(barsGrid, 0);
            visGrid.Children.Add(barsGrid);

            var statusBar = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            var leftInd = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _musicBeatIndicator = new Border
            {
                Width = 54,
                Height = 20,
                CornerRadius = new CornerRadius(10),
                Background = _pal.CardBg,
                BorderBrush = _pal.BorderBrush,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 10, 0),
                Child = new TextBlock
                {
                    Text = "BEAT",
                    FontSize = 10,
                    FontWeight = FontWeights.Bold,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            leftInd.Children.Add(_musicBeatIndicator);

            _musicLedPreviewDot = new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromRgb(_settings.LastR, _settings.LastG, _settings.LastB)),
                BorderBrush = Brushes.White,
                BorderThickness = new Thickness(1.5),
                Margin = new Thickness(0, 0, 8, 0)
            };
            leftInd.Children.Add(_musicLedPreviewDot);
            leftInd.Children.Add(new TextBlock
            {
                Text = T("灯光实时同步色", "Live LED Color"),
                FontSize = 11,
                Foreground = _pal.TextMuted,
                VerticalAlignment = VerticalAlignment.Center
            });
            statusBar.Children.Add(leftInd);

            _pbMusicLevel = new ProgressBar { Height = 8, Minimum = 0, Maximum = 100, Width = 140, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(_pbMusicLevel, Dock.Right);
            statusBar.Children.Add(_pbMusicLevel);

            // 3-band Bass / Mid / Treble live meters
            var bandRow = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            bandRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bandRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            bandRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bandRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            bandRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _pbBass = CreateBandMeter(bandRow, 0, T("低音 Bass", "Bass"), Color.FromRgb(255, 80, 100));
            _pbMid = CreateBandMeter(bandRow, 2, T("中音 Mid", "Mid"), Color.FromRgb(0, 225, 145));
            _pbTreble = CreateBandMeter(bandRow, 4, T("高音 Treble", "Treble"), Color.FromRgb(50, 185, 255));

            var visOuter = new StackPanel();
            visOuter.Children.Add(visGrid);
            visOuter.Children.Add(bandRow);
            visBorder.Child = visOuter;
            sStack.Children.Add(visBorder);

            // 11 Sound-Reactive Modes
            sStack.Children.Add(new TextBlock
            {
                Text = T("声音跳动模式 (点击切换不同听音变灯效果)", "Sound-Reactive Rhythm Modes"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = _pal.TextPrimary,
                Margin = new Thickness(0, 0, 0, 6)
            });

            _musicStyleButtons.Clear();
            var styleRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            var styleDefs = new[]
            {
                RhythmStyle.Dynamic,
                RhythmStyle.Classic,
                RhythmStyle.Disco,
                RhythmStyle.BassPunch,
                RhythmStyle.RgbPrism,
                RhythmStyle.DualColorJump,
                RhythmStyle.TrebleSparkle,
                RhythmStyle.RainbowWave,
                RhythmStyle.EnergyBreath,
                RhythmStyle.Soft,
                RhythmStyle.AutoHardwareMode
            };
            foreach (var st in styleDefs)
            {
                var mode = st;
                var b = UiFactory.CreatePillButton(GetRhythmStyleName(mode), _pal, mode == _audio.MusicStyle);
                b.Padding = new Thickness(10, 5, 10, 5);
                b.FontSize = 12;
                b.Margin = new Thickness(0, 0, 6, 6);
                b.Click += delegate
                {
                    _audio.MusicStyle = mode;
                    _settings.MusicStyle = mode;
                    _settings.Save();
                    HighlightMusicStyleButton(mode);
                };
                _musicStyleButtons[mode] = b;
                styleRow.Children.Add(b);
            }
            sStack.Children.Add(styleRow);

            _lblModeDesc = new TextBlock
            {
                Text = GetRhythmStyleDesc(_audio.MusicStyle),
                FontSize = 11,
                Foreground = _pal.AccentBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            };
            sStack.Children.Add(_lblModeDesc);

            // Color Palette & Auto-Cycle row
            var palRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            palRow.Children.Add(new TextBlock
            {
                Text = T("律动配色方案: ", "Color Palette: "),
                Foreground = _pal.TextPrimary,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            });
            var cmbPalette = new ComboBox { Width = 148, FontSize = 12, Margin = new Thickness(0, 0, 14, 0) };
            cmbPalette.Items.Add(T("霓虹全彩", "Full Rainbow"));
            cmbPalette.Items.Add(T("赛博蓝紫", "Cyber Blue-Purple"));
            cmbPalette.Items.Add(T("烈焰红橙", "Flame Red-Orange"));
            cmbPalette.Items.Add(T("极光青绿", "Aurora Green-Cyan"));
            cmbPalette.Items.Add(T("红蓝警灯", "Red-Blue Flash"));
            cmbPalette.Items.Add(T("冷暖白交替", "Warm-Cool White"));
            cmbPalette.SelectedIndex = (int)_settings.MusicPalette;
            cmbPalette.SelectionChanged += delegate
            {
                if (cmbPalette.SelectedIndex >= 0)
                {
                    var p = (MusicColorPalette)cmbPalette.SelectedIndex;
                    _settings.MusicPalette = p;
                    _audio.ColorPalette = p;
                    _settings.Save();
                }
            };
            palRow.Children.Add(cmbPalette);

            var chkAutoCycle = new CheckBox
            {
                Content = T("每16拍自动轮换跳动模式", "Auto-cycle modes every 16 beats"),
                IsChecked = _settings.MusicAutoCycleModes,
                Foreground = _pal.TextPrimary,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            };
            chkAutoCycle.Checked += delegate { _settings.MusicAutoCycleModes = true; _settings.Save(); };
            chkAutoCycle.Unchecked += delegate { _settings.MusicAutoCycleModes = false; _settings.Save(); };
            palRow.Children.Add(chkAutoCycle);
            sStack.Children.Add(palRow);

            // Sensitivity + Beat Threshold + Decay Speed + Max Brightness
            var slidersGrid = new Grid();
            slidersGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            slidersGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            slidersGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            slidersGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            slidersGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Col 0 Row 0: Sensitivity
            var sensBox = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            var sensHdr = new DockPanel();
            sensHdr.Children.Add(new TextBlock { Text = T("拾音增益灵敏度", "Audio Gain"), Foreground = _pal.TextPrimary, FontSize = 12 });
            _lblMusicSensVal = new TextBlock { Text = _audio.Sensitivity + "%", Foreground = _pal.AccentBrush, FontWeight = FontWeights.Bold, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(_lblMusicSensVal, Dock.Right);
            sensHdr.Children.Add(_lblMusicSensVal);
            sensBox.Children.Add(sensHdr);
            _sliderMusicSens = new Slider { Minimum = 10, Maximum = 100, Value = _audio.Sensitivity, Margin = new Thickness(0, 4, 0, 0) };
            _sliderMusicSens.ValueChanged += delegate
            {
                if (_suppressUiEvents) return;
                int v = (int)Math.Round(_sliderMusicSens.Value);
                _audio.Sensitivity = v;
                _settings.MicSensitivity = v;
                _settings.Save();
                _lblMusicSensVal.Text = v + "%";
            };
            sensBox.Children.Add(_sliderMusicSens);
            Grid.SetRow(sensBox, 0); Grid.SetColumn(sensBox, 0);
            slidersGrid.Children.Add(sensBox);

            // Col 2 Row 0: Beat Threshold
            var threshBox = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            var threshHdr = new DockPanel();
            threshHdr.Children.Add(new TextBlock { Text = T("鼓点触发门槛", "Beat Threshold"), Foreground = _pal.TextPrimary, FontSize = 12 });
            _lblBeatThreshVal = new TextBlock { Text = _settings.MusicBeatThreshold + "%", Foreground = _pal.AccentBrush, FontWeight = FontWeights.Bold, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(_lblBeatThreshVal, Dock.Right);
            threshHdr.Children.Add(_lblBeatThreshVal);
            threshBox.Children.Add(threshHdr);
            _sliderBeatThresh = new Slider { Minimum = 10, Maximum = 100, Value = _settings.MusicBeatThreshold, Margin = new Thickness(0, 4, 0, 0) };
            _sliderBeatThresh.ValueChanged += delegate
            {
                int v = (int)Math.Round(_sliderBeatThresh.Value);
                _settings.MusicBeatThreshold = v;
                _settings.Save();
                _lblBeatThreshVal.Text = v + "%";
            };
            threshBox.Children.Add(_sliderBeatThresh);
            Grid.SetRow(threshBox, 0); Grid.SetColumn(threshBox, 2);
            slidersGrid.Children.Add(threshBox);

            // Col 0 Row 1: Decay Speed
            var decayBox = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            var decayHdr = new DockPanel();
            decayHdr.Children.Add(new TextBlock { Text = T("灯光回落速度", "Decay Snappiness"), Foreground = _pal.TextPrimary, FontSize = 12 });
            _lblDecaySpeedVal = new TextBlock { Text = _settings.MusicDecaySpeed + "%", Foreground = _pal.AccentBrush, FontWeight = FontWeights.Bold, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(_lblDecaySpeedVal, Dock.Right);
            decayHdr.Children.Add(_lblDecaySpeedVal);
            decayBox.Children.Add(decayHdr);
            _sliderDecaySpeed = new Slider { Minimum = 10, Maximum = 100, Value = _settings.MusicDecaySpeed, Margin = new Thickness(0, 4, 0, 0) };
            _sliderDecaySpeed.ValueChanged += delegate
            {
                int v = (int)Math.Round(_sliderDecaySpeed.Value);
                _settings.MusicDecaySpeed = v;
                _settings.Save();
                _lblDecaySpeedVal.Text = v + "%";
            };
            decayBox.Children.Add(_sliderDecaySpeed);
            Grid.SetRow(decayBox, 1); Grid.SetColumn(decayBox, 0);
            slidersGrid.Children.Add(decayBox);

            // Col 2 Row 1: Max Brightness
            var maxBriBox = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            var maxBriHdr = new DockPanel();
            maxBriHdr.Children.Add(new TextBlock { Text = T("律动最高亮度", "Max Brightness"), Foreground = _pal.TextPrimary, FontSize = 12 });
            _lblMusicMaxBriVal = new TextBlock { Text = _settings.MusicMaxBrightness + "%", Foreground = _pal.AccentBrush, FontWeight = FontWeights.Bold, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(_lblMusicMaxBriVal, Dock.Right);
            maxBriHdr.Children.Add(_lblMusicMaxBriVal);
            maxBriBox.Children.Add(maxBriHdr);
            _sliderMusicMaxBri = new Slider { Minimum = 10, Maximum = 100, Value = _settings.MusicMaxBrightness, Margin = new Thickness(0, 4, 0, 0) };
            _sliderMusicMaxBri.ValueChanged += delegate
            {
                int v = (int)Math.Round(_sliderMusicMaxBri.Value);
                _settings.MusicMaxBrightness = v;
                _settings.Save();
                _lblMusicMaxBriVal.Text = v + "%";
            };
            maxBriBox.Children.Add(_sliderMusicMaxBri);
            Grid.SetRow(maxBriBox, 1); Grid.SetColumn(maxBriBox, 2);
            slidersGrid.Children.Add(maxBriBox);

            sStack.Children.Add(slidersGrid);

            var chkSilenceOff = new CheckBox
            {
                Content = T("电脑无声音时自动熄灭灯带（取消勾选则保持微亮待机）", "Turn off strip on silence (uncheck for dim idle glow)"),
                IsChecked = _settings.MusicOffOnSilence,
                Foreground = _pal.TextPrimary,
                FontSize = 12
            };
            chkSilenceOff.Checked += delegate { _settings.MusicOffOnSilence = true; _settings.Save(); };
            chkSilenceOff.Unchecked += delegate { _settings.MusicOffOnSilence = false; _settings.Save(); };
            sStack.Children.Add(chkSilenceOff);

            syncScroll.Content = sStack;
            syncCard.Child = syncScroll;
            Grid.SetColumn(syncCard, 0);
            grid.Children.Add(syncCard);

            // RIGHT: Auxiliary Built-in / Local Music Player
            var rightDock = new DockPanel();
            Grid.SetColumn(rightDock, 2);

            var playerCard = UiFactory.CreateCard(_pal, new Thickness(14), new Thickness(0, 0, 0, 12));
            DockPanel.SetDock(playerCard, Dock.Top);
            var pStack = new StackPanel();
            pStack.Children.Add(UiFactory.CreateSectionTitle(T("本地播放器 (可选 · 播放音乐后同样触发左侧律动)", "Optional Local Player"), _pal));

            _lblCurrentSong = new TextBlock
            {
                Text = T("支持直接用网易云 / QQ音乐 / B站等任意软件播放", "Play from any PC app or choose a track below"),
                FontSize = 12,
                Foreground = _pal.TextMuted,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            pStack.Children.Add(_lblCurrentSong);

            _sliderMusicSeek = new Slider { Minimum = 0, Maximum = 100, Margin = new Thickness(0, 10, 0, 4) };
            _sliderMusicSeek.AddHandler(MouseLeftButtonDownEvent, new MouseButtonEventHandler(delegate { _isUserSeeking = true; }), true);
            _sliderMusicSeek.AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler(delegate
            {
                _isUserSeeking = false;
                _audio.Seek(_sliderMusicSeek.Value);
            }), true);
            pStack.Children.Add(_sliderMusicSeek);

            _lblTimeProgress = new TextBlock { Text = "00:00 / 00:00", FontSize = 11, Foreground = _pal.TextMuted, Margin = new Thickness(0, 0, 0, 8) };
            pStack.Children.Add(_lblTimeProgress);

            var ctrlRow = new WrapPanel();
            var btnPrev = UiFactory.CreatePillButton(T("上一首", "Prev"), _pal, false);
            _btnPlayPause = UiFactory.CreatePillButton(T("播放", "Play"), _pal, true);
            var btnNext = UiFactory.CreatePillButton(T("下一首", "Next"), _pal, false);
            _btnRepeatMode = UiFactory.CreatePillButton(T("列表循环", "Loop"), _pal, false);

            btnPrev.Margin = new Thickness(0, 0, 6, 4);
            _btnPlayPause.Margin = new Thickness(0, 0, 6, 4);
            btnNext.Margin = new Thickness(0, 0, 6, 4);

            btnPrev.Click += delegate { _audio.Previous(); };
            _btnPlayPause.Click += delegate { _audio.TogglePlayPause(); };
            btnNext.Click += delegate { _audio.Next(); };
            _btnRepeatMode.Click += delegate
            {
                int next = ((int)_audio.RepeatMode + 1) % 3;
                _audio.RepeatMode = (PlayRepeatMode)next;
                if (_audio.RepeatMode == PlayRepeatMode.ListLoop) _btnRepeatMode.Content = T("列表循环", "Loop");
                else if (_audio.RepeatMode == PlayRepeatMode.SingleLoop) _btnRepeatMode.Content = T("单曲循环", "Single");
                else _btnRepeatMode.Content = T("随机播放", "Shuffle");
            };

            ctrlRow.Children.Add(btnPrev);
            ctrlRow.Children.Add(_btnPlayPause);
            ctrlRow.Children.Add(btnNext);
            ctrlRow.Children.Add(_btnRepeatMode);
            pStack.Children.Add(ctrlRow);
            playerCard.Child = pStack;
            rightDock.Children.Add(playerCard);

            var listCard = UiFactory.CreateCard(_pal, new Thickness(14), new Thickness(0));
            var listDock = new DockPanel();
            var topBar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            topBar.Children.Add(UiFactory.CreateSectionTitle(T("内置及本地曲目", "Tracks"), _pal));
            var btnAddMusic = UiFactory.CreatePillButton(T("+ 添加", "+ Add"), _pal, false);
            btnAddMusic.Padding = new Thickness(10, 4, 10, 4);
            DockPanel.SetDock(btnAddMusic, Dock.Right);
            btnAddMusic.Click += delegate
            {
                var ofd = new OpenFileDialog
                {
                    Multiselect = true,
                    Filter = "Audio Files|*.mp3;*.wav;*.wma;*.m4a;*.aac;*.flac|All Files|*.*"
                };
                if (ofd.ShowDialog() == true)
                {
                    _audio.AddLocalFiles(ofd.FileNames, _settings);
                    RefreshTrackList();
                }
            };
            topBar.Children.Add(btnAddMusic);
            DockPanel.SetDock(topBar, Dock.Top);
            listDock.Children.Add(topBar);

            _lstTracks = new ListBox
            {
                Background = _pal.CardAltBg,
                Foreground = _pal.TextPrimary,
                BorderBrush = _pal.BorderBrush,
                FontSize = 12
            };
            _lstTracks.MouseDoubleClick += delegate
            {
                if (_lstTracks.SelectedIndex >= 0)
                {
                    _audio.PlayTrack(_lstTracks.SelectedIndex);
                    if (!_audio.IsMusicSyncActive) ToggleMusicSync(true);
                }
            };
            listDock.Children.Add(_lstTracks);
            listCard.Child = listDock;
            rightDock.Children.Add(listCard);
            grid.Children.Add(rightDock);

            return grid;
        }

        private ProgressBar CreateBandMeter(Grid parent, int col, string label, Color color)
        {
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock { Text = label, FontSize = 10, Foreground = _pal.TextMuted, Margin = new Thickness(0, 0, 0, 2) });
            var pb = new ProgressBar
            {
                Height = 6,
                Minimum = 0,
                Maximum = 100,
                Foreground = new SolidColorBrush(color),
                Background = _pal.CardBg
            };
            stack.Children.Add(pb);
            Grid.SetColumn(stack, col);
            parent.Children.Add(stack);
            return pb;
        }

        private void HighlightMusicStyleButton(RhythmStyle active)
        {
            foreach (var kv in _musicStyleButtons)
            {
                bool sel = kv.Key == active;
                kv.Value.Background = sel ? _pal.AccentBrush : _pal.CardAltBg;
                kv.Value.Foreground = sel ? Brushes.White : _pal.TextPrimary;
            }
            if (_lblModeDesc != null) _lblModeDesc.Text = GetRhythmStyleDesc(active);
        }

        private string GetRhythmStyleName(RhythmStyle st)
        {
            switch (st)
            {
                case RhythmStyle.Dynamic: return T("动感跳变", "Dynamic Beat");
                case RhythmStyle.Classic: return T("经典七彩", "Classic 7");
                case RhythmStyle.Disco: return T("迪斯科爆闪", "Disco Strobe");
                case RhythmStyle.BassPunch: return T("重低音暴击", "Bass Punch");
                case RhythmStyle.RgbPrism: return T("三频混色", "3-Band RGB");
                case RhythmStyle.DualColorJump: return T("双色对跳", "Dual Jump");
                case RhythmStyle.TrebleSparkle: return T("高音火花", "Treble Sparkle");
                case RhythmStyle.RainbowWave: return T("彩虹音浪", "Rainbow Wave");
                case RhythmStyle.EnergyBreath: return T("能量呼吸", "Breath");
                case RhythmStyle.AutoHardwareMode: return T("智能切换硬件模式", "Auto HW Switch");
                default: return T("柔和流光", "Soft Flow");
            }
        }

        private string GetRhythmStyleDesc(RhythmStyle st)
        {
            switch (st)
            {
                case RhythmStyle.Dynamic: return T("当前效果：踩中低音鼓点瞬间爆亮并跳切对比色，鼓点间快速随节奏回落。", "Snappy brightness flash & hue jump on bass beats.");
                case RhythmStyle.Classic: return T("当前效果：每次鼓点在经典七彩纯色间循环切换，清晰有律动感。", "Cycles pure colors on every detected beat.");
                case RhythmStyle.Disco: return T("当前效果：伴随鼓点与高音快速爆闪切换色彩，适合派对蹦迪氛围。", "Rapid party strobe flashes on beats & treble spikes.");
                case RhythmStyle.BassPunch: return T("当前效果：专注捕捉重低音/贝斯脉冲，低频越强光冲越猛。", "Reacts powerfully to sub-bass & kick drums.");
                case RhythmStyle.RgbPrism: return T("当前效果：低音控制红光、中音控制绿光、高音控制蓝光，实时合成三频混彩。", "Maps Bass->Red, Mid->Green, Treble->Blue live.");
                case RhythmStyle.DualColorJump: return T("当前效果：根据下方所选配色方案，在主副双色之间随鼓点交替跳变。", "Alternates between two themed colors on beats.");
                case RhythmStyle.TrebleSparkle: return T("当前效果：人声与镲片高音触发冷白/高亮火花闪烁，低音保持氛围底色。", "High-frequency vocals/hi-hats trigger bright sparkles.");
                case RhythmStyle.RainbowWave: return T("当前效果：音量越大彩虹色相流动越快，呈现连续音浪滚动感。", "Continuous rainbow flow speed proportional to volume.");
                case RhythmStyle.EnergyBreath: return T("当前效果：色彩随旋律平稳缓变，亮度跟随音量呼吸起伏。", "Smooth breathing glow following overall loudness.");
                case RhythmStyle.AutoHardwareMode: return T("当前效果：根据音乐强弱自动给灯带下发硬件模式（舒缓→渐变，节奏→跳变，高潮→频闪）。", "Automatically switches strip hardware modes by song intensity.");
                default: return T("当前效果：柔和流畅的彩色渐变跟随。", "Gentle melodic color flow.");
            }
        }

        private void ToggleMusicSync(bool enable)
        {
            _audio.IsMusicSyncActive = enable;
            if (_btnMusicSyncToggle != null)
            {
                _btnMusicSyncToggle.Content = enable ? T("律动已开启 (点击停止)", "Sync: ON") : T("开启电脑声音律动", "Start PC Audio Sync");
                _btnMusicSyncToggle.Background = enable ? _pal.AccentBrush : _pal.CardAltBg;
                _btnMusicSyncToggle.Foreground = enable ? Brushes.White : _pal.TextPrimary;
            }
        }

        private void RefreshTrackList()
        {
            if (_lstTracks == null) return;
            _lstTracks.Items.Clear();
            foreach (var t in _audio.Tracks)
            {
                _lstTracks.Items.Add((t.IsBuiltIn ? "🎵 " : "📁 ") + t.Title);
            }
        }
        #endregion

        #region 4. Schedule Page
        private UIElement BuildSchedulePage()
        {
            var dock = new DockPanel();
            var topCard = UiFactory.CreateCard(_pal, new Thickness(14), new Thickness(0, 0, 0, 12));
            var topRow = new DockPanel();
            topRow.Children.Add(new TextBlock
            {
                Text = T("定时开关灯 (同时支持软件后台精确定时 + 一键同步设备硬件时钟)", "Schedules (PC background timer + Hardware clock sync)"),
                Foreground = _pal.TextMuted,
                VerticalAlignment = VerticalAlignment.Center
            });

            var btns = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(btns, Dock.Right);

            var btnSyncClock = UiFactory.CreatePillButton(T("同步硬件时间", "Sync Clock"), _pal, false);
            btnSyncClock.Margin = new Thickness(0, 0, 8, 0);
            btnSyncClock.Click += async delegate
            {
                await _ble.SendCommandAsync(DuoCoProtocol.BuildTimeSync(DateTime.Now));
                foreach (var s in _settings.Schedules)
                {
                    await _ble.SendCommandAsync(DuoCoProtocol.BuildHardwareSchedule(s));
                    await Task.Delay(40);
                }
                ShowToast(T("已发送硬件时间与定时指令", "Clock & schedules synced to device"));
            };

            var btnAddOn = UiFactory.CreatePillButton(T("+ 添加定时开灯", "+ Schedule ON"), _pal, true);
            btnAddOn.Margin = new Thickness(0, 0, 8, 0);
            btnAddOn.Click += delegate
            {
                _settings.Schedules.Add(new ScheduleItem { IsTurnOn = true, Hour = 18, Minute = 0, Enabled = true, WeekMask = 0x7F });
                _settings.Save();
                RefreshScheduleList();
            };

            var btnAddOff = UiFactory.CreatePillButton(T("+ 添加定时关灯", "+ Schedule OFF"), _pal, false);
            btnAddOff.Click += delegate
            {
                _settings.Schedules.Add(new ScheduleItem { IsTurnOn = false, Hour = 23, Minute = 0, Enabled = true, WeekMask = 0x7F });
                _settings.Save();
                RefreshScheduleList();
            };

            btns.Children.Add(btnSyncClock);
            btns.Children.Add(btnAddOn);
            btns.Children.Add(btnAddOff);
            topRow.Children.Add(btns);
            topCard.Child = topRow;
            DockPanel.SetDock(topCard, Dock.Top);
            dock.Children.Add(topCard);

            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _scheduleListPanel = new StackPanel();
            sv.Content = _scheduleListPanel;
            dock.Children.Add(sv);
            return dock;
        }

        private void RefreshScheduleList()
        {
            if (_scheduleListPanel == null) return;
            _scheduleListPanel.Children.Clear();

            string[] dayNames = _settings.EnglishUi
                ? new[] { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" }
                : new[] { "周一", "周二", "周三", "周四", "周五", "周六", "周日" };

            foreach (var item in _settings.Schedules.ToList())
            {
                var sched = item;
                var card = UiFactory.CreateCard(_pal, new Thickness(14), new Thickness(0, 0, 0, 10));
                var row = new DockPanel();

                var left = new StackPanel();
                left.Children.Add(new TextBlock
                {
                    Text = sched.IsTurnOn ? T("☀ 定时开灯", "☀ Turn ON") : T("🌙 定时关灯", "🌙 Turn OFF"),
                    FontSize = 15,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = sched.IsTurnOn ? _pal.AccentBrush : _pal.TextPrimary,
                    Margin = new Thickness(0, 0, 0, 8)
                });

                var timeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
                var cmbH = new ComboBox { Width = 64 };
                for (int h = 0; h < 24; h++) cmbH.Items.Add(h.ToString("D2"));
                cmbH.SelectedIndex = sched.Hour;
                cmbH.SelectionChanged += delegate
                {
                    if (cmbH.SelectedIndex >= 0) { sched.Hour = cmbH.SelectedIndex; _settings.Save(); }
                };

                var cmbM = new ComboBox { Width = 64 };
                for (int m = 0; m < 60; m++) cmbM.Items.Add(m.ToString("D2"));
                cmbM.SelectedIndex = sched.Minute;
                cmbM.SelectionChanged += delegate
                {
                    if (cmbM.SelectedIndex >= 0) { sched.Minute = cmbM.SelectedIndex; _settings.Save(); }
                };

                timeRow.Children.Add(cmbH);
                timeRow.Children.Add(new TextBlock { Text = " : ", Foreground = _pal.TextPrimary, FontSize = 16, VerticalAlignment = VerticalAlignment.Center });
                timeRow.Children.Add(cmbM);
                left.Children.Add(timeRow);

                var weekRow = new StackPanel { Orientation = Orientation.Horizontal };
                for (int d = 0; d < 7; d++)
                {
                    int bit = 1 << d;
                    bool on = (sched.WeekMask & bit) != 0;
                    var dayBtn = UiFactory.CreatePillButton(dayNames[d], _pal, on);
                    dayBtn.Padding = new Thickness(8, 4, 8, 4);
                    dayBtn.FontSize = 11;
                    dayBtn.Margin = new Thickness(0, 0, 4, 0);
                    dayBtn.Click += delegate
                    {
                        sched.WeekMask ^= bit;
                        _settings.Save();
                        RefreshScheduleList();
                    };
                    weekRow.Children.Add(dayBtn);
                }
                left.Children.Add(weekRow);
                row.Children.Add(left);

                var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(right, Dock.Right);

                var chk = new CheckBox
                {
                    Content = T("启用", "Enabled"),
                    IsChecked = sched.Enabled,
                    Foreground = _pal.TextPrimary,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 12, 0)
                };
                chk.Checked += async delegate
                {
                    sched.Enabled = true;
                    _settings.Save();
                    await _ble.SendCommandAsync(DuoCoProtocol.BuildHardwareSchedule(sched));
                };
                chk.Unchecked += async delegate
                {
                    sched.Enabled = false;
                    _settings.Save();
                    await _ble.SendCommandAsync(DuoCoProtocol.BuildHardwareSchedule(sched));
                };

                var btnDel = UiFactory.CreatePillButton(T("删除", "Delete"), _pal, false);
                btnDel.Click += delegate
                {
                    _settings.Schedules.Remove(sched);
                    _settings.Save();
                    RefreshScheduleList();
                };

                right.Children.Add(chk);
                right.Children.Add(btnDel);
                row.Children.Add(right);

                card.Child = row;
                _scheduleListPanel.Children.Add(card);
            }
        }
        #endregion

        #region 6. Devices & Groups Page
        private UIElement BuildDevicesPage()
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Top Scan & Group Controls
            var topCard = UiFactory.CreateCard(_pal, new Thickness(14), new Thickness(0, 0, 0, 12));
            var topStack = new StackPanel();

            var scanRow = new DockPanel();
            _lblBtHealth = new TextBlock { Text = T("正在检查蓝牙状态...", "Checking Bluetooth..."), Foreground = _pal.TextMuted, VerticalAlignment = VerticalAlignment.Center };
            scanRow.Children.Add(_lblBtHealth);

            var scanActions = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(scanActions, Dock.Right);

            var chkFilter = new CheckBox
            {
                Content = T("仅显示灯带设备", "LED Strips Only"),
                IsChecked = _settings.FilterKnownNamesOnly,
                Foreground = _pal.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            };
            chkFilter.Checked += delegate { _settings.FilterKnownNamesOnly = true; _settings.Save(); };
            chkFilter.Unchecked += delegate { _settings.FilterKnownNamesOnly = false; _settings.Save(); };

            _btnScanToggle = UiFactory.CreatePillButton(T("扫描附近设备", "Scan Devices"), _pal, true);
            _btnScanToggle.Click += async delegate
            {
                if (_ble.IsScanning)
                {
                    _ble.StopScan();
                }
                else
                {
                    string st = await _ble.CheckBluetoothStatusAsync();
                    UpdateBtHealthText(st);
                    if (st == "OK") _ble.StartScan();
                    else ShowToast(st);
                }
            };

            scanActions.Children.Add(chkFilter);
            scanActions.Children.Add(_btnScanToggle);
            scanRow.Children.Add(scanActions);
            topStack.Children.Add(scanRow);

            // Group Management Bar
            var grpRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            grpRow.Children.Add(new TextBlock { Text = T("分组管理:", "Groups:"), Foreground = _pal.TextPrimary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            _cmbManageGroup = new ComboBox { Width = 140, Margin = new Thickness(0, 0, 8, 0) };
            grpRow.Children.Add(_cmbManageGroup);

            var btnNewGrp = UiFactory.CreatePillButton(T("+ 新建分组", "+ New Group"), _pal, false);
            btnNewGrp.Margin = new Thickness(0, 0, 8, 0);
            btnNewGrp.Click += delegate
            {
                string name = UiFactory.PromptInput(this, T("新建分组", "New Group"), T("请输入分组名称:", "Group Name:"), "");
                if (!string.IsNullOrWhiteSpace(name))
                {
                    name = name.Trim();
                    if (!_settings.Groups.Contains(name))
                    {
                        _settings.Groups.Add(name);
                        _settings.Save();
                        RefreshGroupDropdowns();
                        RefreshSavedDevicesUi();
                    }
                }
            };

            var btnDelGrp = UiFactory.CreatePillButton(T("删除分组", "Delete Group"), _pal, false);
            btnDelGrp.Click += delegate
            {
                if (_cmbManageGroup.SelectedItem == null) return;
                string grp = _cmbManageGroup.SelectedItem.ToString();
                if (_settings.Groups.Count <= 1)
                {
                    ShowToast(T("至少保留一个分组", "Keep at least one group"));
                    return;
                }
                _settings.Groups.Remove(grp);
                string fallback = _settings.Groups[0];
                foreach (var d in _settings.SavedDevices)
                {
                    if (d.GroupName == grp) d.GroupName = fallback;
                }
                if (_settings.ActiveGroup == grp) _settings.ActiveGroup = "全部设备";
                _settings.Save();
                RefreshGroupDropdowns();
                RefreshSavedDevicesUi();
            };

            grpRow.Children.Add(btnNewGrp);
            grpRow.Children.Add(btnDelGrp);
            topStack.Children.Add(grpRow);

            topCard.Child = topStack;
            Grid.SetRow(topCard, 0);
            grid.Children.Add(topCard);

            // Split: Discovered vs Saved Devices
            var cols = new Grid();
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(cols, 1);

            var discCard = UiFactory.CreateCard(_pal, new Thickness(14), new Thickness(0));
            var discDock = new DockPanel();
            var discTitle = UiFactory.CreateSectionTitle(T("附近扫描到的设备", "Discovered Nearby BLE"), _pal);
            DockPanel.SetDock(discTitle, Dock.Top);
            discDock.Children.Add(discTitle);
            var discSv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _discoveredListPanel = new StackPanel();
            discSv.Content = _discoveredListPanel;
            discDock.Children.Add(discSv);
            discCard.Child = discDock;
            Grid.SetColumn(discCard, 0);
            cols.Children.Add(discCard);

            var savedCard = UiFactory.CreateCard(_pal, new Thickness(14), new Thickness(0));
            var savedDock = new DockPanel();
            var savedTitle = UiFactory.CreateSectionTitle(T("我的设备 (最近连接 / 分组)", "My Devices & Groups"), _pal);
            DockPanel.SetDock(savedTitle, Dock.Top);
            savedDock.Children.Add(savedTitle);
            var savedSv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _savedListPanel = new StackPanel();
            savedSv.Content = _savedListPanel;
            savedDock.Children.Add(savedSv);
            savedCard.Child = savedDock;
            Grid.SetColumn(savedCard, 2);
            cols.Children.Add(savedCard);

            grid.Children.Add(cols);
            return grid;
        }

        private void RefreshDiscoveredDevicesUi()
        {
            if (_discoveredListPanel == null) return;
            _discoveredListPanel.Children.Clear();

            foreach (var d in _ble.GetDiscoveredDevices())
            {
                var dev = d;
                bool isConn = _ble.IsConnected(dev.Address);
                var row = new Border
                {
                    Background = _pal.CardAltBg,
                    BorderBrush = dev.IsLikelyLedStrip ? _pal.AccentBrush : _pal.BorderBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 8, 10, 8),
                    Margin = new Thickness(0, 0, 0, 8)
                };

                var dp = new DockPanel();
                var btn = UiFactory.CreatePillButton(isConn ? T("断开", "Disconnect") : T("连接", "Connect"), _pal, !isConn);
                btn.Padding = new Thickness(10, 5, 10, 5);
                DockPanel.SetDock(btn, Dock.Right);
                btn.Click += async delegate
                {
                    if (_ble.IsConnected(dev.Address))
                        _ble.Disconnect(dev.Address);
                    else
                        await _ble.ConnectAsync(dev.Address, dev.Name);
                };
                dp.Children.Add(btn);

                var info = new StackPanel();
                info.Children.Add(new TextBlock
                {
                    Text = (dev.IsLikelyLedStrip ? "💡 " : "📶 ") + dev.Name,
                    Foreground = _pal.TextPrimary,
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 13
                });
                info.Children.Add(new TextBlock
                {
                    Text = dev.MacText + "  |  RSSI: " + dev.Rssi + " dBm",
                    Foreground = _pal.TextMuted,
                    FontSize = 11
                });
                dp.Children.Add(info);
                row.Child = dp;
                _discoveredListPanel.Children.Add(row);
            }
        }

        private void RefreshSavedDevicesUi()
        {
            if (_savedListPanel == null) return;
            _savedListPanel.Children.Clear();

            foreach (var d in _settings.SavedDevices.ToList())
            {
                var dev = d;
                bool isConn = _ble.IsConnected(dev.Address);
                var row = new Border
                {
                    Background = isConn ? _pal.AccentSoftBrush : _pal.CardAltBg,
                    BorderBrush = isConn ? _pal.AccentBrush : _pal.BorderBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 8, 10, 8),
                    Margin = new Thickness(0, 0, 0, 8)
                };

                var stack = new StackPanel();
                var top = new DockPanel();

                var actions = new StackPanel { Orientation = Orientation.Horizontal };
                DockPanel.SetDock(actions, Dock.Right);

                var btnConn = UiFactory.CreatePillButton(isConn ? T("断开", "Disconnect") : T("连接", "Connect"), _pal, !isConn);
                btnConn.Padding = new Thickness(8, 4, 8, 4);
                btnConn.FontSize = 11;
                btnConn.Margin = new Thickness(0, 0, 6, 0);
                btnConn.Click += async delegate
                {
                    if (_ble.IsConnected(dev.Address)) _ble.Disconnect(dev.Address);
                    else await _ble.ConnectAsync(dev.Address, dev.CustomName);
                };

                var btnRename = UiFactory.CreatePillButton(T("重命名", "Rename"), _pal, false);
                btnRename.Padding = new Thickness(8, 4, 8, 4);
                btnRename.FontSize = 11;
                btnRename.Margin = new Thickness(0, 0, 6, 0);
                btnRename.Click += delegate
                {
                    string nn = UiFactory.PromptInput(this, T("重命名设备", "Rename Device"), T("新名称:", "New Name:"), dev.CustomName);
                    if (!string.IsNullOrWhiteSpace(nn))
                    {
                        dev.CustomName = nn.Trim();
                        _settings.Save();
                        RefreshSavedDevicesUi();
                    }
                };

                var btnDel = UiFactory.CreatePillButton(T("删除", "Del"), _pal, false);
                btnDel.Padding = new Thickness(8, 4, 8, 4);
                btnDel.FontSize = 11;
                btnDel.Click += delegate
                {
                    _ble.Disconnect(dev.Address);
                    _settings.SavedDevices.Remove(dev);
                    _settings.Save();
                    RefreshSavedDevicesUi();
                };

                actions.Children.Add(btnConn);
                actions.Children.Add(btnRename);
                actions.Children.Add(btnDel);
                top.Children.Add(actions);

                var titleStack = new StackPanel();
                titleStack.Children.Add(new TextBlock
                {
                    Text = (isConn ? "🟢 " : "⚪ ") + dev.CustomName,
                    Foreground = _pal.TextPrimary,
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 13
                });
                titleStack.Children.Add(new TextBlock
                {
                    Text = dev.MacText,
                    Foreground = _pal.TextMuted,
                    FontSize = 11
                });
                top.Children.Add(titleStack);
                stack.Children.Add(top);

                // Group & Auto-Connect row
                var meta = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
                meta.Children.Add(new TextBlock { Text = T("分组: ", "Group: "), Foreground = _pal.TextMuted, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
                var cmbGrp = new ComboBox { Width = 110, FontSize = 11, Margin = new Thickness(0, 0, 12, 0) };
                foreach (var g in _settings.Groups) cmbGrp.Items.Add(g);
                cmbGrp.SelectedItem = dev.GroupName;
                cmbGrp.SelectionChanged += delegate
                {
                    if (cmbGrp.SelectedItem != null)
                    {
                        dev.GroupName = cmbGrp.SelectedItem.ToString();
                        _settings.Save();
                    }
                };
                meta.Children.Add(cmbGrp);

                var chkAuto = new CheckBox
                {
                    Content = T("自动连接", "Auto-Connect"),
                    IsChecked = dev.AutoConnect,
                    Foreground = _pal.TextPrimary,
                    FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center
                };
                chkAuto.Checked += delegate { dev.AutoConnect = true; _settings.Save(); };
                chkAuto.Unchecked += delegate { dev.AutoConnect = false; _settings.Save(); };
                meta.Children.Add(chkAuto);

                stack.Children.Add(meta);
                row.Child = stack;
                _savedListPanel.Children.Add(row);
            }
        }

        private void RefreshGroupDropdowns()
        {
            _suppressUiEvents = true;
            if (_cmbActiveGroup != null)
            {
                _cmbActiveGroup.Items.Clear();
                _cmbActiveGroup.Items.Add("全部设备");
                foreach (var g in _settings.Groups) _cmbActiveGroup.Items.Add(g);
                _cmbActiveGroup.SelectedItem = _settings.ActiveGroup;
                if (_cmbActiveGroup.SelectedIndex < 0) _cmbActiveGroup.SelectedIndex = 0;
            }
            if (_cmbManageGroup != null)
            {
                _cmbManageGroup.Items.Clear();
                foreach (var g in _settings.Groups) _cmbManageGroup.Items.Add(g);
                if (_cmbManageGroup.Items.Count > 0) _cmbManageGroup.SelectedIndex = 0;
            }
            _suppressUiEvents = false;
        }
        #endregion

        #region 7. Settings & Log Page
        private UIElement BuildSettingsPage()
        {
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var stack = new StackPanel();

            // 1. Pin Sequence + Skin + Language
            var genCard = UiFactory.CreateCard(_pal, new Thickness(16), new Thickness(0, 0, 0, 12));
            var genStack = new StackPanel();
            genStack.Children.Add(UiFactory.CreateSectionTitle(T("线序校准 / 主题换肤 / 常规设置", "Pin Sequence, Theme & Preferences"), _pal));

            var row1 = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };

            // Pin Sequence
            row1.Children.Add(new TextBlock { Text = T("灯带线序: ", "Pin Order: "), Foreground = _pal.TextPrimary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            _cmbSettingsPin = new ComboBox { Width = 100, Margin = new Thickness(0, 0, 10, 0) };
            foreach (PinSequence ps in Enum.GetValues(typeof(PinSequence))) _cmbSettingsPin.Items.Add(ps);
            _cmbSettingsPin.SelectedItem = _settings.GlobalPinSequence;
            _cmbSettingsPin.SelectionChanged += async delegate
            {
                if (_suppressUiEvents || _cmbSettingsPin.SelectedItem == null) return;
                await ApplyPinSequenceAsync((PinSequence)_cmbSettingsPin.SelectedItem);
            };
            row1.Children.Add(_cmbSettingsPin);

            var chkSoftRemap = new CheckBox
            {
                Content = T("软件同步映射RGB", "Software RGB Remap"),
                IsChecked = _settings.SoftwarePinRemap,
                Foreground = _pal.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 18, 0)
            };
            chkSoftRemap.Checked += async delegate
            {
                _settings.SoftwarePinRemap = true;
                _settings.Save();
                // Reset hardware pin order to neutral RGB (1,2,3) so software & hardware never double-swap
                await _ble.SendCommandAsync(DuoCoProtocol.BuildPinSequence(PinSequence.RGB));
                await System.Threading.Tasks.Task.Delay(30);
                await _ble.SendCommandAsync(DuoCoProtocol.BuildColorRgb(_settings.LastR, _settings.LastG, _settings.LastB, _settings.GlobalPinSequence, true, _settings.ProtocolMode));
            };
            chkSoftRemap.Unchecked += async delegate
            {
                _settings.SoftwarePinRemap = false;
                _settings.Save();
                await _ble.SendCommandAsync(DuoCoProtocol.BuildPinSequence(_settings.GlobalPinSequence));
                await System.Threading.Tasks.Task.Delay(30);
                await _ble.SendCommandAsync(DuoCoProtocol.BuildColorRgb(_settings.LastR, _settings.LastG, _settings.LastB, _settings.GlobalPinSequence, false, _settings.ProtocolMode));
            };
            row1.Children.Add(chkSoftRemap);

            // Skin
            row1.Children.Add(new TextBlock { Text = T("皮肤换肤: ", "Skin: "), Foreground = _pal.TextPrimary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            var cmbSkin = new ComboBox { Width = 140, Margin = new Thickness(0, 0, 18, 0) };
            foreach (ThemeSkin sk in Enum.GetValues(typeof(ThemeSkin))) cmbSkin.Items.Add(sk);
            cmbSkin.SelectedItem = _settings.Skin;
            cmbSkin.SelectionChanged += delegate
            {
                if (cmbSkin.SelectedItem == null) return;
                var sel = (ThemeSkin)cmbSkin.SelectedItem;
                if (sel != _settings.Skin)
                {
                    _settings.Skin = sel;
                    _settings.Save();
                    RebuildUiPreservingState();
                }
            };
            row1.Children.Add(cmbSkin);

            // Language
            var btnLang = UiFactory.CreatePillButton(_settings.EnglishUi ? "Switch to 中文" : "Switch to English", _pal, false);
            btnLang.Click += delegate
            {
                _settings.EnglishUi = !_settings.EnglishUi;
                _settings.Save();
                RebuildUiPreservingState();
            };
            row1.Children.Add(btnLang);
            genStack.Children.Add(row1);

            // Toggles row
            var row2 = new WrapPanel();
            var chkAutoStart = new CheckBox { Content = T("启动自动连接", "Auto-connect on start"), IsChecked = _settings.AutoConnectOnStart, Foreground = _pal.TextPrimary, Margin = new Thickness(0, 0, 16, 0) };
            chkAutoStart.Checked += delegate { _settings.AutoConnectOnStart = true; _settings.Save(); };
            chkAutoStart.Unchecked += delegate { _settings.AutoConnectOnStart = false; _settings.Save(); };

            var chkShake = new CheckBox { Content = T("启用摇一摇/空格换色", "Enable Shake / Spacebar color"), IsChecked = _settings.ShakeEnabled, Foreground = _pal.TextPrimary, Margin = new Thickness(0, 0, 16, 0) };
            chkShake.Checked += delegate { _settings.ShakeEnabled = true; _settings.Save(); };
            chkShake.Unchecked += delegate { _settings.ShakeEnabled = false; _settings.Save(); };

            var chkSimCct = new CheckBox { Content = T("RGB模拟冷暖/冷光白", "Simulate CCT/White via RGB"), IsChecked = _settings.RgbSimulateCct, Foreground = _pal.TextPrimary };
            chkSimCct.Checked += delegate { _settings.RgbSimulateCct = true; _settings.Save(); };
            chkSimCct.Unchecked += delegate { _settings.RgbSimulateCct = false; _settings.Save(); };

            row2.Children.Add(chkAutoStart);
            row2.Children.Add(chkShake);
            row2.Children.Add(chkSimCct);
            genStack.Children.Add(row2);
            genCard.Child = genStack;
            stack.Children.Add(genCard);

            // 1B. Font & Color Settings Card (Standalone Block)
            var fontCard = UiFactory.CreateCard(_pal, new Thickness(16), new Thickness(0, 0, 0, 12));
            var fontStack = new StackPanel();
            var fontHdr = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var btnResetFont = UiFactory.CreatePillButton(T("恢复默认字体与颜色", "Reset Font & Colors"), _pal, false);
            btnResetFont.Padding = new Thickness(10, 4, 10, 4);
            btnResetFont.FontSize = 11;
            DockPanel.SetDock(btnResetFont, Dock.Right);
            btnResetFont.Click += delegate
            {
                _settings.CustomFontFamily = "Microsoft YaHei UI";
                _settings.FontSizeOffset = 0;
                _settings.CustomTextPrimaryHex = string.Empty;
                _settings.CustomTextMutedHex = string.Empty;
                _settings.CustomAccentHex = string.Empty;
                _settings.Save();
                RebuildUiPreservingState();
                ShowToast(T("已恢复默认字体与颜色", "Restored default font & colors"));
            };
            fontHdr.Children.Add(btnResetFont);
            fontHdr.Children.Add(UiFactory.CreateSectionTitle(T("字体与界面颜色设置", "Font & Color Appearance"), _pal));
            fontStack.Children.Add(fontHdr);

            var fontRow1 = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            fontRow1.Children.Add(new TextBlock { Text = T("界面字体: ", "Font: "), Foreground = _pal.TextPrimary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            var cmbFont = new ComboBox { Width = 175, Margin = new Thickness(0, 0, 18, 0) };
            string[] fonts = new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "KaiTi", "FangSong", "Segoe UI", "Consolas" };
            foreach (string fn in fonts) cmbFont.Items.Add(fn);
            if (!fonts.Contains(_settings.CustomFontFamily)) cmbFont.Items.Add(_settings.CustomFontFamily);
            cmbFont.SelectedItem = _settings.CustomFontFamily;
            cmbFont.SelectionChanged += delegate
            {
                if (cmbFont.SelectedItem == null) return;
                string f = cmbFont.SelectedItem.ToString();
                if (f != _settings.CustomFontFamily)
                {
                    _settings.CustomFontFamily = f;
                    _settings.Save();
                    RebuildUiPreservingState();
                }
            };
            fontRow1.Children.Add(cmbFont);

            fontRow1.Children.Add(new TextBlock { Text = T("字号大小: ", "Font Size: "), Foreground = _pal.TextPrimary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            var cmbFontSize = new ComboBox { Width = 108 };
            var sizeOpts = new[]
            {
                Tuple.Create(-1, T("偏小 (12px)", "Small (12)")),
                Tuple.Create(0, T("标准 (13px)", "Normal (13)")),
                Tuple.Create(1, T("适中 (14px)", "Medium (14)")),
                Tuple.Create(2, T("较大 (15px)", "Large (15)")),
                Tuple.Create(3, T("特大 (16px)", "XL (16)"))
            };
            int selIdx = 1;
            for (int i = 0; i < sizeOpts.Length; i++)
            {
                cmbFontSize.Items.Add(sizeOpts[i].Item2);
                if (sizeOpts[i].Item1 == _settings.FontSizeOffset) selIdx = i;
            }
            cmbFontSize.SelectedIndex = selIdx;
            cmbFontSize.SelectionChanged += delegate
            {
                if (cmbFontSize.SelectedIndex < 0) return;
                int off = sizeOpts[cmbFontSize.SelectedIndex].Item1;
                if (off != _settings.FontSizeOffset)
                {
                    _settings.FontSizeOffset = off;
                    _settings.Save();
                    RebuildUiPreservingState();
                }
            };
            fontRow1.Children.Add(cmbFontSize);
            fontStack.Children.Add(fontRow1);

            fontStack.Children.Add(BuildColorOverrideRow(
                T("主文字颜色", "Primary Text"),
                _settings.CustomTextPrimaryHex,
                new[] { "#F0F4FA", "#FFF8E7", "#B8F2FF", "#FFD1E8", "#C8FFE0", "#1E2430" },
                delegate(string hex) { _settings.CustomTextPrimaryHex = hex; _settings.Save(); RebuildUiPreservingState(); }));

            fontStack.Children.Add(BuildColorOverrideRow(
                T("次要文字颜色", "Muted Text"),
                _settings.CustomTextMutedHex,
                new[] { "#8B9BB4", "#B8C4D9", "#D4B8FF", "#9EE8D8", "#FFD8A8", "#647084" },
                delegate(string hex) { _settings.CustomTextMutedHex = hex; _settings.Save(); RebuildUiPreservingState(); }));

            fontStack.Children.Add(BuildColorOverrideRow(
                T("主题强调色", "Accent Color"),
                _settings.CustomAccentHex,
                new[] { "#00D2FF", "#B366FF", "#FF4D6D", "#00E676", "#FFAB00", "#FF66B2" },
                delegate(string hex) { _settings.CustomAccentHex = hex; _settings.Save(); RebuildUiPreservingState(); }));

            fontCard.Child = fontStack;
            stack.Children.Add(fontCard);

            // 1C. Wallpaper Settings Card (Standalone Block)
            var wpCard = UiFactory.CreateCard(_pal, new Thickness(16), new Thickness(0, 0, 0, 12));
            var wpStack = new StackPanel();
            wpStack.Children.Add(UiFactory.CreateSectionTitle(T("背景壁纸设置", "Background Wallpaper"), _pal));

            var wpRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            var chkWallpaper = new CheckBox
            {
                Content = T("启用背景壁纸", "Enable Wallpaper"),
                IsChecked = _settings.UseWallpaper,
                Foreground = _pal.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 14, 0)
            };
            chkWallpaper.Checked += delegate
            {
                _settings.UseWallpaper = true;
                _settings.Save();
                RebuildUiPreservingState();
            };
            chkWallpaper.Unchecked += delegate
            {
                _settings.UseWallpaper = false;
                _settings.Save();
                RebuildUiPreservingState();
            };
            wpRow.Children.Add(chkWallpaper);

            var btnPickWp = UiFactory.CreatePillButton(T("选择自定义壁纸...", "Choose Wallpaper..."), _pal, true);
            btnPickWp.Padding = new Thickness(10, 5, 10, 5);
            btnPickWp.FontSize = 12;
            btnPickWp.Margin = new Thickness(0, 0, 8, 0);
            btnPickWp.Click += delegate
            {
                var ofd = new OpenFileDialog
                {
                    Title = T("选择自定义背景壁纸", "Choose Custom Wallpaper"),
                    Filter = "Image Files|*.jpg;*.jpeg;*.png;*.bmp;*.webp|All Files|*.*"
                };
                if (ofd.ShowDialog() == true)
                {
                    _settings.CustomWallpaperPath = ofd.FileName;
                    _settings.UseWallpaper = true;
                    _settings.Save();
                    RebuildUiPreservingState();
                    ShowToast(T("已应用自定义壁纸: ", "Custom wallpaper applied: ") + System.IO.Path.GetFileName(ofd.FileName));
                }
            };
            wpRow.Children.Add(btnPickWp);

            var btnResetWp = UiFactory.CreatePillButton(T("恢复默认壁纸", "Reset Default"), _pal, false);
            btnResetWp.Padding = new Thickness(10, 5, 10, 5);
            btnResetWp.FontSize = 12;
            btnResetWp.Margin = new Thickness(0, 0, 12, 0);
            btnResetWp.Click += delegate
            {
                _settings.CustomWallpaperPath = string.Empty;
                _settings.UseWallpaper = true;
                _settings.WallpaperDimPercent = 42;
                _settings.CardOpacityPercent = 82;
                _settings.Save();
                RebuildUiPreservingState();
                ShowToast(T("已恢复默认内置壁纸", "Restored default wallpaper"));
            };
            wpRow.Children.Add(btnResetWp);

            string wpLabel = string.IsNullOrWhiteSpace(_settings.CustomWallpaperPath)
                ? T("当前：默认壁纸", "Current: Default")
                : T("当前：", "Current: ") + System.IO.Path.GetFileName(_settings.CustomWallpaperPath);
            wpRow.Children.Add(new TextBlock
            {
                Text = wpLabel,
                Foreground = _pal.TextMuted,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            });
            wpStack.Children.Add(wpRow);

            var wpSliders = new Grid();
            wpSliders.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            wpSliders.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            wpSliders.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var dimBox = new StackPanel();
            var dimHdr = new DockPanel();
            dimHdr.Children.Add(new TextBlock { Text = T("壁纸遮罩暗度", "Wallpaper Dim"), Foreground = _pal.TextMuted, FontSize = 12 });
            var lblDimVal = new TextBlock { Text = _settings.WallpaperDimPercent + "%", Foreground = _pal.AccentBrush, FontWeight = FontWeights.Bold, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(lblDimVal, Dock.Right);
            dimHdr.Children.Add(lblDimVal);
            dimBox.Children.Add(dimHdr);
            var sldDim = new Slider { Minimum = 0, Maximum = 85, Value = _settings.WallpaperDimPercent, Margin = new Thickness(0, 4, 0, 0) };
            sldDim.ValueChanged += delegate
            {
                int v = (int)Math.Round(sldDim.Value);
                _settings.WallpaperDimPercent = v;
                _settings.Save();
                lblDimVal.Text = v + "%";
                ApplyWallpaperVisuals();
            };
            dimBox.Children.Add(sldDim);
            Grid.SetColumn(dimBox, 0);
            wpSliders.Children.Add(dimBox);

            var opBox = new StackPanel();
            var opHdr = new DockPanel();
            opHdr.Children.Add(new TextBlock { Text = T("卡片面板不透明度", "Card Opacity"), Foreground = _pal.TextMuted, FontSize = 12 });
            var lblOpVal = new TextBlock { Text = _settings.CardOpacityPercent + "%", Foreground = _pal.AccentBrush, FontWeight = FontWeights.Bold, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(lblOpVal, Dock.Right);
            opHdr.Children.Add(lblOpVal);
            opBox.Children.Add(opHdr);
            var sldOp = new Slider { Minimum = 45, Maximum = 98, Value = _settings.CardOpacityPercent, Margin = new Thickness(0, 4, 0, 0) };
            sldOp.AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler(delegate
            {
                _settings.CardOpacityPercent = (int)Math.Round(sldOp.Value);
                _settings.Save();
                RebuildUiPreservingState();
            }), true);
            sldOp.ValueChanged += delegate
            {
                int v = (int)Math.Round(sldOp.Value);
                lblOpVal.Text = v + "%";
            };
            opBox.Children.Add(sldOp);
            Grid.SetColumn(opBox, 2);
            wpSliders.Children.Add(opBox);
            wpStack.Children.Add(wpSliders);

            wpCard.Child = wpStack;
            stack.Children.Add(wpCard);

            // 1D. Startup Card (Standalone Block)
            var bootCard = UiFactory.CreateCard(_pal, new Thickness(16), new Thickness(0, 0, 0, 12));
            var bootStack = new StackPanel();
            bootStack.Children.Add(UiFactory.CreateSectionTitle(T("开机启动设置", "Startup Settings"), _pal));
            var chkWinBoot = new CheckBox
            {
                Content = T("开机自动启动 duoCo Strip PC", "Launch automatically on Windows startup"),
                IsChecked = IsWindowsStartupEnabled(),
                Foreground = _pal.TextPrimary,
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center
            };
            chkWinBoot.Checked += delegate
            {
                if (!SetWindowsStartup(true))
                {
                    chkWinBoot.IsChecked = false;
                }
                else
                {
                    ShowToast(T("已开启开机自启动", "Windows startup enabled"));
                }
            };
            chkWinBoot.Unchecked += delegate
            {
                SetWindowsStartup(false);
                ShowToast(T("已取消开机自启动", "Windows startup disabled"));
            };
            bootStack.Children.Add(chkWinBoot);
            bootCard.Child = bootStack;
            stack.Children.Add(bootCard);

            // 1E. Close Main Panel Card (Standalone Block)
            var closeCard = UiFactory.CreateCard(_pal, new Thickness(16), new Thickness(0, 0, 0, 12));
            var closeStack = new StackPanel();
            closeStack.Children.Add(UiFactory.CreateSectionTitle(T("关闭主面板", "Close Main Window"), _pal));
            var closeRadios = new StackPanel();
            var rbTray = new RadioButton
            {
                GroupName = "CloseMainPanelAction",
                Content = T("最小化到托盘，不退出程序", "Minimize to tray, keep running"),
                IsChecked = _settings.MinimizeToTray,
                Foreground = _pal.TextPrimary,
                FontSize = 13,
                Margin = new Thickness(0, 0, 0, 8)
            };
            var rbExit = new RadioButton
            {
                GroupName = "CloseMainPanelAction",
                Content = T("退出程序", "Exit program"),
                IsChecked = !_settings.MinimizeToTray,
                Foreground = _pal.TextPrimary,
                FontSize = 13
            };
            rbTray.Checked += delegate
            {
                _settings.MinimizeToTray = true;
                _settings.Save();
            };
            rbExit.Checked += delegate
            {
                _settings.MinimizeToTray = false;
                _settings.Save();
            };
            closeRadios.Children.Add(rbTray);
            closeRadios.Children.Add(rbExit);
            closeStack.Children.Add(closeRadios);
            closeCard.Child = closeStack;
            stack.Children.Add(closeCard);

            // 1F. Splash Intro Card (Standalone Block)
            var splashCard = UiFactory.CreateCard(_pal, new Thickness(16), new Thickness(0, 0, 0, 12));
            var splashStack = new StackPanel();
            splashStack.Children.Add(UiFactory.CreateSectionTitle(T("开屏动画设置", "Splash Intro Animation"), _pal));
            var splashRow = new WrapPanel();
            var chkSplash = new CheckBox
            {
                Content = T("启动时播放无声全屏开屏视频 (第4s-6s)", "Play muted full-window intro video (4s-6s)"),
                IsChecked = _settings.EnableSplashIntro,
                Foreground = _pal.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 14, 0)
            };
            chkSplash.Checked += delegate { _settings.EnableSplashIntro = true; _settings.Save(); };
            chkSplash.Unchecked += delegate { _settings.EnableSplashIntro = false; _settings.Save(); };
            splashRow.Children.Add(chkSplash);

            var btnReplaySplash = UiFactory.CreatePillButton(T("立即预览 / 重播开屏动画", "Replay Intro"), _pal, true);
            btnReplaySplash.Padding = new Thickness(10, 4, 10, 4);
            btnReplaySplash.FontSize = 12;
            btnReplaySplash.Click += delegate
            {
                if (_splashOverlay != null) _splashOverlay.Start();
            };
            splashRow.Children.Add(btnReplaySplash);
            splashStack.Children.Add(splashRow);
            splashCard.Child = splashStack;
            stack.Children.Add(splashCard);

            // 2. BLE Protocol & UUID Config
            var protoCard = UiFactory.CreateCard(_pal, new Thickness(16), new Thickness(0, 0, 0, 12));
            var protoStack = new StackPanel();
            protoStack.Children.Add(UiFactory.CreateSectionTitle(T("BLE 协议兼容与 UUID 配置", "BLE Protocol Variant & GATT UUIDs"), _pal));

            var pRow1 = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            pRow1.Children.Add(new TextBlock { Text = T("协议版本: ", "Protocol: "), Foreground = _pal.TextPrimary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            var cmbProto = new ComboBox { Width = 180, Margin = new Thickness(0, 0, 14, 0) };
            foreach (ProtocolVariant pv in Enum.GetValues(typeof(ProtocolVariant))) cmbProto.Items.Add(pv);
            cmbProto.SelectedItem = _settings.ProtocolMode;
            cmbProto.SelectionChanged += delegate
            {
                if (cmbProto.SelectedItem != null)
                {
                    _settings.ProtocolMode = (ProtocolVariant)cmbProto.SelectedItem;
                    _settings.Save();
                }
            };
            pRow1.Children.Add(cmbProto);
            protoStack.Children.Add(pRow1);

            var pRow2 = new WrapPanel();
            pRow2.Children.Add(new TextBlock { Text = "Service UUID: ", Foreground = _pal.TextMuted, VerticalAlignment = VerticalAlignment.Center });
            _txtSvcUuid = new TextBox { Width = 260, Text = _settings.ServiceUuid, Margin = new Thickness(4, 0, 12, 0), Padding = new Thickness(4) };
            pRow2.Children.Add(_txtSvcUuid);

            pRow2.Children.Add(new TextBlock { Text = "Write Char UUID: ", Foreground = _pal.TextMuted, VerticalAlignment = VerticalAlignment.Center });
            _txtCharUuid = new TextBox { Width = 260, Text = _settings.WriteCharUuid, Margin = new Thickness(4, 0, 10, 0), Padding = new Thickness(4) };
            pRow2.Children.Add(_txtCharUuid);

            var btnSaveUuid = UiFactory.CreatePillButton(T("保存", "Save"), _pal, false);
            btnSaveUuid.Click += delegate
            {
                _settings.ServiceUuid = _txtSvcUuid.Text.Trim();
                _settings.WriteCharUuid = _txtCharUuid.Text.Trim();
                _settings.Save();
                ShowToast(T("UUID 设置已保存", "UUID settings saved"));
            };
            pRow2.Children.Add(btnSaveUuid);
            protoStack.Children.Add(pRow2);
            protoCard.Child = protoStack;
            stack.Children.Add(protoCard);

            // 3. Raw Hex Sender & Live Log
            var logCard = UiFactory.CreateCard(_pal, new Thickness(16), new Thickness(0, 0, 0, 12));
            var logStack = new StackPanel();
            logStack.Children.Add(UiFactory.CreateSectionTitle(T("自定义 Hex 指令调试与收发日志", "Custom Hex Sender & BLE Log"), _pal));

            var hexBar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var btnSendHex = UiFactory.CreatePillButton(T("发送 Hex", "Send Hex"), _pal, true);
            DockPanel.SetDock(btnSendHex, Dock.Right);
            btnSendHex.Click += async delegate
            {
                try
                {
                    byte[] bytes = DuoCoProtocol.ParseHex(_txtCustomHex.Text);
                    if (bytes != null) await _ble.SendCommandAsync(bytes);
                }
                catch (Exception ex) { ShowToast(ex.Message); }
            };
            hexBar.Children.Add(btnSendHex);

            _txtCustomHex = new TextBox
            {
                Text = "7e 07 05 03 ff 00 00 10 ef",
                Margin = new Thickness(0, 0, 8, 0),
                Padding = new Thickness(6, 5, 6, 5),
                FontFamily = new FontFamily("Consolas")
            };
            hexBar.Children.Add(_txtCustomHex);
            logStack.Children.Add(hexBar);

            _txtLog = new TextBox
            {
                Height = 160,
                IsReadOnly = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                Background = _pal.CardAltBg,
                Foreground = _pal.TextPrimary,
                BorderBrush = _pal.BorderBrush
            };
            logStack.Children.Add(_txtLog);
            logCard.Child = logStack;
            stack.Children.Add(logCard);

            // 4. Instructions & About
            var aboutCard = UiFactory.CreateCard(_pal, new Thickness(16), new Thickness(0));
            var aboutStack = new StackPanel();
            aboutStack.Children.Add(UiFactory.CreateSectionTitle(T("使用说明与关于", "Instructions & About"), _pal));
            aboutStack.Children.Add(new TextBlock
            {
                Text = T(
                    "duoCo Strip PC (参考原版 shy.smartled v5.4.3 功能架构)\n" +
                    "1. 请先确保 Windows 蓝牙已开启，灯带已通电且未被手机 App 占用连接。\n" +
                    "2. 前往「设备管理」点击「扫描附近设备」，找到 ELK-BLEDOM / MELK 等设备并连接（最多支持 8 台）。\n" +
                    "3. 支持彩光/冷暖/冷光三色环调色、29种动态模式、11种电脑播放声音律动跳变、分组控制、线序校准、定时开关及系统托盘驻留。",
                    "duoCo Strip PC (Desktop port matching shy.smartled v5.4.3 feature set)\n" +
                    "1. Ensure Windows Bluetooth is ON and your LED strip is powered and not held by another phone.\n" +
                    "2. Go to Devices -> Scan Devices -> Connect your ELK-BLEDOM / MELK strip (up to 8 devices).\n" +
                    "3. Supports RGB/CCT/Cold wheels, 29 dynamic modes, 11 PC system-audio beat sync modes, groups, pin calibration, schedules, and tray mode."),
                Foreground = _pal.TextMuted,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 20
            });
            aboutCard.Child = aboutStack;
            stack.Children.Add(aboutCard);

            sv.Content = stack;
            return sv;
        }
        #endregion

        #region Helpers & Actions
        private async void SetMasterPower(bool on)
        {
            _powerOn = on;
            if (_btnMasterPower != null)
            {
                _btnMasterPower.Content = _powerOn ? T("开关: 已开启", "Power: ON") : T("开关: 已关闭", "Power: OFF");
                _btnMasterPower.Background = _powerOn ? _pal.AccentBrush : _pal.CardAltBg;
                _btnMasterPower.Foreground = _powerOn ? Brushes.White : _pal.TextPrimary;
            }
            if (!on) StopAudioSyncIfActive();
            await _ble.SendCommandAsync(DuoCoProtocol.BuildPower(_powerOn, _settings.ProtocolMode));
        }

        private async void TriggerRandomColor()
        {
            if (!_settings.ShakeEnabled) return;
            StopAudioSyncIfActive();
            byte r, g, b;
            AudioEngine.HsvToRgb(_rng.Next(360), 0.85 + _rng.NextDouble() * 0.15, 1.0, out r, out g, out b);
            SwitchColorRing(ColorRingMode.RgbColor);
            UpdateColorReadout(r, g, b);
            _colorWheel.SetRgbMarker(r, g, b);
            await _ble.SendCommandAsync(DuoCoProtocol.BuildColorRgb(r, g, b, _settings.GlobalPinSequence, _settings.SoftwarePinRemap, _settings.ProtocolMode));
            ShowToast(string.Format(T("摇一摇换色: #{0:X2}{1:X2}{2:X2}", "Shake Color: #{0:X2}{1:X2}{2:X2}"), r, g, b));
        }

        private void StopAudioSyncIfActive()
        {
            if (_audio.IsMusicSyncActive)
            {
                ToggleMusicSync(false);
            }
        }

        private void UpdateConnectionBadge()
        {
            if (_lblStatusBadge == null) return;
            int cnt = _ble.ConnectedCount;
            _lblStatusBadge.Text = cnt > 0
                ? string.Format(T("🟢 已连接 {0} 台设备", "🟢 {0} Connected"), cnt)
                : T("⚪ 未连接设备", "⚪ Disconnected");
        }

        private void UpdateBtHealthText(string status)
        {
            if (_lblBtHealth == null) return;
            _lblBtHealth.Text = status == "OK"
                ? T("蓝牙适配器正常，准备就绪", "Bluetooth adapter ready")
                : status;
        }

        private void RebuildUiPreservingState()
        {
            BuildFullLayout();
            RefreshTrackList();
            RefreshSavedDevicesUi();
            RefreshDiscoveredDevicesUi();
            RefreshGroupDropdowns();
            RefreshScheduleList();
            RefreshModeList();
            UpdateColorReadout(_settings.LastR, _settings.LastG, _settings.LastB);
            _colorWheel.SetRgbMarker(_settings.LastR, _settings.LastG, _settings.LastB);
        }

        private async System.Threading.Tasks.Task ApplyPinSequenceAsync(PinSequence seq)
        {
            _settings.GlobalPinSequence = seq;
            _settings.Save();

            _suppressUiEvents = true;
            if (_cmbQuickPin != null) _cmbQuickPin.SelectedItem = seq;
            if (_cmbSettingsPin != null) _cmbSettingsPin.SelectedItem = seq;
            _suppressUiEvents = false;

            if (!_settings.SoftwarePinRemap)
            {
                // Hardware-only remap mode
                await _ble.SendCommandAsync(DuoCoProtocol.BuildPinSequence(seq));
                await System.Threading.Tasks.Task.Delay(35);
            }
            // Immediately re-send current RGB color so user sees live strip result
            await _ble.SendCommandAsync(DuoCoProtocol.BuildColorRgb(
                _settings.LastR, _settings.LastG, _settings.LastB,
                seq, _settings.SoftwarePinRemap, _settings.ProtocolMode));
            ShowToast(string.Format(T("线序已切换为 {0} 并已更新灯光", "Pin order set to {0}"), seq));
        }

        private async void RunPinCalibrationWizard()
        {
            StopAudioSyncIfActive();
            // Step 1: send raw channel 1 = 255
            await _ble.SendCommandAsync(DuoCoProtocol.BuildColorRgb(255, 0, 0, PinSequence.RGB, false, _settings.ProtocolMode));

            int ch1 = AskActualColorDialog(
                T("第 1/2 步：已向灯带发送第1通道测试信号。\n请问此时灯带实际亮什么颜色？",
                  "Step 1/2: Sent test signal to Channel 1.\nWhat color is the strip actually showing?"),
                -1);
            if (ch1 < 0) return;

            // Step 2: send raw channel 2 = 255
            await _ble.SendCommandAsync(DuoCoProtocol.BuildColorRgb(0, 255, 0, PinSequence.RGB, false, _settings.ProtocolMode));

            int ch2 = AskActualColorDialog(
                T("第 2/2 步：已向灯带发送第2通道测试信号。\n请问此时灯带实际亮什么颜色？",
                  "Step 2/2: Sent test signal to Channel 2.\nWhat color is the strip actually showing?"),
                ch1);
            if (ch2 < 0) return;

            int ch3 = 3 - ch1 - ch2;
            PinSequence detected = PinSequence.RGB;
            if (ch1 == 0 && ch2 == 1 && ch3 == 2) detected = PinSequence.RGB;
            else if (ch1 == 0 && ch2 == 2 && ch3 == 1) detected = PinSequence.RBG;
            else if (ch1 == 1 && ch2 == 0 && ch3 == 2) detected = PinSequence.GRB;
            else if (ch1 == 1 && ch2 == 2 && ch3 == 0) detected = PinSequence.GBR;
            else if (ch1 == 2 && ch2 == 0 && ch3 == 1) detected = PinSequence.BRG;
            else if (ch1 == 2 && ch2 == 1 && ch3 == 0) detected = PinSequence.BGR;

            _settings.SoftwarePinRemap = true;
            await ApplyPinSequenceAsync(detected);
            ShowToast(string.Format(T("线序校准完成！已识别为 {0} 并实时生效", "Calibrated! Pin order = {0}"), detected));
        }

        private int AskActualColorDialog(string message, int excludeChannel)
        {
            var dlg = new Window
            {
                Title = T("灯带线序校准向导", "Pin Order Calibration"),
                Width = 370,
                Height = 190,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                ResizeMode = ResizeMode.NoResize,
                Background = _pal.CardBg,
                Foreground = _pal.TextPrimary
            };
            var root = new StackPanel { Margin = new Thickness(18) };
            root.Children.Add(new TextBlock
            {
                Text = message,
                Foreground = _pal.TextPrimary,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 16)
            });

            int chosen = -1;
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var defs = new[]
            {
                Tuple.Create(0, T("红色 Red", "Red"), Color.FromRgb(235, 50, 50)),
                Tuple.Create(1, T("绿色 Green", "Green"), Color.FromRgb(30, 200, 90)),
                Tuple.Create(2, T("蓝色 Blue", "Blue"), Color.FromRgb(45, 115, 255))
            };
            foreach (var d in defs)
            {
                int ch = d.Item1;
                if (ch == excludeChannel) continue;
                var btn = new Button
                {
                    Content = d.Item2,
                    Width = 96,
                    Height = 36,
                    Margin = new Thickness(6, 0, 6, 0),
                    Foreground = Brushes.White,
                    FontWeight = FontWeights.SemiBold,
                    Background = new SolidColorBrush(d.Item3),
                    Cursor = Cursors.Hand
                };
                btn.Click += delegate { chosen = ch; dlg.DialogResult = true; dlg.Close(); };
                row.Children.Add(btn);
            }
            root.Children.Add(row);
            dlg.Content = root;
            return dlg.ShowDialog() == true ? chosen : -1;
        }

        private UIElement BuildColorOverrideRow(string label, string currentHex, string[] presets, Action<string> onApply)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            row.Children.Add(new TextBlock
            {
                Text = label + ":",
                Foreground = _pal.TextMuted,
                Width = 96,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12
            });

            foreach (string hx in presets)
            {
                string hex = hx;
                bool active = string.Equals(currentHex, hex, StringComparison.OrdinalIgnoreCase);
                var chip = new Border
                {
                    Width = 24,
                    Height = 24,
                    CornerRadius = new CornerRadius(6),
                    Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
                    BorderBrush = active ? _pal.AccentBrush : _pal.BorderBrush,
                    BorderThickness = new Thickness(active ? 2.5 : 1),
                    Margin = new Thickness(0, 0, 6, 0),
                    Cursor = Cursors.Hand,
                    ToolTip = hex
                };
                chip.MouseLeftButtonUp += delegate { if (onApply != null) onApply(hex); };
                row.Children.Add(chip);
            }

            var btnPick = UiFactory.CreatePillButton(T("自定义...", "Custom..."), _pal, false);
            btnPick.Padding = new Thickness(8, 3, 8, 3);
            btnPick.FontSize = 11;
            btnPick.Margin = new Thickness(4, 0, 6, 0);
            btnPick.Click += delegate
            {
                using (var cd = new System.Windows.Forms.ColorDialog())
                {
                    cd.FullOpen = true;
                    if (!string.IsNullOrWhiteSpace(currentHex))
                    {
                        try
                        {
                            var wc = (Color)ColorConverter.ConvertFromString(currentHex);
                            cd.Color = System.Drawing.Color.FromArgb(wc.R, wc.G, wc.B);
                        }
                        catch { }
                    }
                    if (cd.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    {
                        string picked = string.Format("#{0:X2}{1:X2}{2:X2}", cd.Color.R, cd.Color.G, cd.Color.B);
                        if (onApply != null) onApply(picked);
                    }
                }
            };
            row.Children.Add(btnPick);

            var btnDefault = UiFactory.CreatePillButton(T("默认", "Default"), _pal, false);
            btnDefault.Padding = new Thickness(8, 3, 8, 3);
            btnDefault.FontSize = 11;
            btnDefault.Click += delegate { if (onApply != null) onApply(string.Empty); };
            row.Children.Add(btnDefault);

            return row;
        }

        private const string StartupRegKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string StartupRegValueName = "duoCoStripPC";

        private static bool IsWindowsStartupEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(StartupRegKeyPath, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(StartupRegValueName);
                    return val != null && !string.IsNullOrWhiteSpace(val.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        private bool SetWindowsStartup(bool enable)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(StartupRegKeyPath, true))
                {
                    if (key == null) return false;
                    if (enable)
                    {
                        string exePath = Process.GetCurrentProcess().MainModule.FileName;
                        key.SetValue(StartupRegValueName, "\"" + exePath + "\" --startup");
                    }
                    else
                    {
                        key.DeleteValue(StartupRegValueName, false);
                    }
                    return true;
                }
            }
            catch (Exception ex)
            {
                ShowToast(T("设置开机自启动失败: ", "Startup setting failed: ") + ex.Message);
                return false;
            }
        }

        private void ShowToast(string msg)
        {
            if (_lblToast != null) _lblToast.Text = msg;
        }

        public void BringToFront()
        {
            Show();
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            bool prevTop = Topmost;
            Topmost = true;
            Activate();
            Focus();
            Topmost = prevTop;
        }
        #endregion
    }
}
