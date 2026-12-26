using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BeaconFix.Core;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using Shapes = System.Windows.Shapes;
using Uia = System.Windows.Automation;

namespace BeaconFix.Desktop.Controls;

/// <summary>
/// Native Windows 11 taskbar weather pill.
/// Uses a top-level WS_POPUP + WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_NOACTIVATE
/// overlay window with per-pixel premultiplied alpha (UpdateLayeredWindow) positioned directly above
/// Shell_TrayWnd (without SetParent, because Windows 11's Shell_TrayWnd attaches its XAML island via
/// CreateDesktopWindowTarget(isTopmost: TRUE), which composites over all child HWNDs).
/// </summary>
public sealed class TaskbarWeatherWidget : IDisposable
{
    private const double MinPillDipWidth = 224;
    private const double MaxPillDipWidth = 540;
    private const double PillDipHeight = 40;
    private const double SolarBarMinDipWidth = 34;
    private const string WindowClassName = "BeaconFixTaskbarWeatherWndClass";

    private enum EventColumnMode
    {
        None,
        Alert,
        Freeze,
        Rain,
        Wind,
        Aqi,
        Uv,
    }

    private static readonly WndProcDelegate StaticWndProc = DispatchWndProc;
    private static readonly Dictionary<IntPtr, TaskbarWeatherWidget> Instances = [];
    private static ushort _classAtom;

    private readonly Dispatcher _dispatcher;
    private readonly DesktopSettings _settings;
    private readonly Action<int> _openMainTab;
    private readonly Func<Task> _refreshAsync;
    private readonly Action _openSettings;
    private readonly TaskbarWeatherFlyout _flyout;
    private readonly TaskbarWeatherHoverCard _hoverCard = new();
    private readonly Forms.ContextMenuStrip _contextMenu;
    private readonly DispatcherTimer _keepAliveTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _hoverShowTimer = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private readonly WinEventDelegate _winEventProc;

    private readonly Border _pillBorder;
    private readonly Grid _iconWrap;
    private readonly WeatherIconControl _weatherIcon = new(28);
    private readonly Border _staleDot;
    private readonly TextBlock _tempText;
    private readonly Shapes.Path _tempTrendArrow;
    private readonly TextBlock _badgeText;
    private readonly TextBlock _conditionText;
    private readonly Border _dividerLine;
    private readonly Grid _rightDeckContainer;
    private readonly Grid _detailsGrid;
    private readonly TextBlock _loText;
    private readonly Border _rangeTrack;
    private readonly Border _rangeFill;
    private readonly ColumnDefinition _rangeLeftCol;
    private readonly ColumnDefinition _rangeRightCol;
    private readonly Border _rangeVeil;
    private readonly Border _rangeDot;
    private readonly Grid _freezeTickGrid;
    private readonly ColumnDefinition _freezeTickLeftCol;
    private readonly ColumnDefinition _freezeTickRightCol;
    private readonly Border _freezeTickMark;
    private readonly TextBlock _hiText;
    private readonly Shapes.Path _sunriseArc;
    private readonly Shapes.Path _sunriseStroke;
    private readonly TextBlock _sunriseText;
    private readonly Border _solarTrack;
    private readonly Border _solarFill;
    private readonly ColumnDefinition _solarLeftCol;
    private readonly ColumnDefinition _solarRightCol;
    private readonly Border _solarVeil;
    private readonly Border _solarOrb;
    private readonly Shapes.Path _sunsetArc;
    private readonly Shapes.Path _sunsetStroke;
    private readonly TextBlock _sunsetText;
    private readonly Grid _sparklineView;
    private readonly TextBlock _sparkHeaderLabel;
    private readonly TextBlock _sparkRangeText;
    private readonly TextBlock _sparkPopText;
    private readonly Canvas _sparklineCanvas;
    private readonly Grid _windView;
    private readonly Shapes.Path _windArrowPath;
    private readonly RotateTransform _windArrowRotate;
    private readonly TextBlock _windMainText;
    private readonly TextBlock _windSubText;
    private readonly Shapes.Path _pressureTrendArrow;
    private readonly Grid _locationView;
    private readonly Border _locDot;
    private readonly TextBlock _locTitleText;
    private readonly TextBlock _locSubText;
    private readonly StackPanel _viewDotsPanel;
    private readonly Border _eventDivider;
    private readonly StackPanel _eventStack;
    private readonly Grid _eventIconHost;
    private readonly Shapes.Path _eventCrystalPath;
    private readonly Shapes.Path _eventAlertPath;
    private readonly Shapes.Path _eventDropPath;
    private readonly Shapes.Path _eventWindArrow;
    private readonly RotateTransform _eventWindRotate;
    private readonly Border _eventDot;
    private readonly TextBlock _eventTopText;
    private readonly TextBlock _eventBottomText;
    private readonly Canvas _precipBarsCanvas;

    private WidgetSnapshot? _lastSnapshot;
    private EventColumnMode _eventMode = EventColumnMode.None;
    private bool _eventColumnAvailable;
    private WidgetLayoutTier _activeLayoutTier = WidgetLayoutTier.Full;
    private double _lastAvailableDipW = MaxPillDipWidth;
    private double _sparklineRenderWidth = 140.0;
    private int _activeRightView;
    private long _lastCycleTick = Environment.TickCount64;
    private int _lastSolarMinute = -1;
    private IntPtr _hwnd;
    private IntPtr _trackedTaskbar;
    private IntPtr _probedTaskbar;
    private bool _probedCentered;
    private int? _cachedStartLeftPhys;
    private int? _cachedRightmostTaskRightPhys;
    private int _probeInFlight;
    private long _lastProbeTick;
    private bool _probeDirty = true;
    private bool _loggedBarrierProbe;
    private long _lastTaskbarEventTick;
    private bool _hasRenderedFrame;
    private int _bmpW;
    private int _bmpH;
    private int _pushedBmpW;
    private int _pushedBmpH;
    private uint _pushedDpi;
    private uint _surfaceDpi;
    private double _lastLayoutScale = -1;
    private int _lastPosX = int.MinValue;
    private int _lastPosY = int.MinValue;
    private uint _dpi = 96;
    private double _scale = 1.0;

    private IntPtr _fgHook;
    private IntPtr _locHook;
    private IntPtr _cloakHook;
    private IntPtr _cachedFgHwnd;
    private bool _cachedFgIsShell;
    private uint _lastLoggedTbBand;
    private uint _lastLoggedMyBand;
    private long _lastRecreateTick;
    private bool _enabled = true;
    private bool _visible;
    private bool _hiddenForFullscreen;
    private bool _disposed;
    private bool _loggedPlacement;
    private bool _lightTheme;
    private bool _hovered;
    private bool _trackingMouseLeave;
    private bool _suppressNextButtonUp;
    private Rect _lastPillDipRect = new(12, 800, 128, PillDipHeight);
    private Rect _lastWorkAreaDip = new(0, 0, 1536, 816);
    private RECT _lastPillScreenPhys;
    private RECT _lastWorkPhys;

    public bool IsEnabled => _enabled;

    public TaskbarWeatherWidget(
        DesktopSettings settings,
        Action<int> openMainTab,
        Func<Task> refreshAsync,
        Action openSettings)
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        _settings = settings;
        _openMainTab = openMainTab;
        _refreshAsync = refreshAsync;
        _openSettings = openSettings;
        _enabled = settings.ShowTaskbarWidget;
        _activeRightView = WidgetViewCycle.EnsureEnabled(0, settings.WidgetCycleViewsMask);
        _winEventProc = OnWinEvent;

        _flyout = new TaskbarWeatherFlyout(openMainTab, refreshAsync, openSettings);
        _flyout.IsVisibleChanged += (_, _) =>
        {
            UpdatePillColors();
            RenderAndPush();
        };

        var uiFont = new FontFamily("Segoe UI Variable Text, Segoe UI");

        _pillBorder = new Border
        {
            Height = PillDipHeight,
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(0),
            BorderBrush = Brushes.Transparent,
            Padding = new Thickness(8, 3, 10, 3),
            SnapsToDevicePixels = true,
            UseLayoutRounding = true,
        };
        TextOptions.SetTextFormattingMode(_pillBorder, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(_pillBorder, TextRenderingMode.Grayscale);

        var grid = new Grid { VerticalAlignment = VerticalAlignment.Center };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _iconWrap = new Grid
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        _weatherIcon.VerticalAlignment = VerticalAlignment.Center;
        _iconWrap.Children.Add(_weatherIcon);
        _staleDot = new Border
        {
            Visibility = Visibility.Collapsed,
            Width = 5.5,
            Height = 5.5,
            CornerRadius = new CornerRadius(2.75),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 1),
            Background = BrushHex("#F59E0B"),
            BorderBrush = BrushHex("#AA000000"),
            BorderThickness = new Thickness(0.6),
        };
        _iconWrap.Children.Add(_staleDot);
        grid.Children.Add(_iconWrap);

        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

        // Left Column Line 1: Dynamic-colored temperature ("54°F") + 2-3h trend arrow + optional glyph
        var topRow = new StackPanel { Orientation = Orientation.Horizontal };

        _tempText = new TextBlock
        {
            Text = "—°",
            FontFamily = uiFont,
            FontSize = 12.4,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, -1, 0, 0),
        };
        topRow.Children.Add(_tempText);

        _tempTrendArrow = new Shapes.Path
        {
            Visibility = Visibility.Collapsed,
            Width = 7,
            Height = 7,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2.5, -0.5, 0, 0),
            StrokeThickness = 1.25,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            SnapsToDevicePixels = true,
        };
        topRow.Children.Add(_tempTrendArrow);

        _badgeText = new TextBlock
        {
            Visibility = Visibility.Collapsed,
            FontFamily = uiFont,
            FontSize = 10.2,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4.5, -0.5, 0, 0),
        };
        topRow.Children.Add(_badgeText);

        // Left Column Line 2: Condition / Feels-like divergence / Travel city / Hover summary
        _conditionText = new TextBlock
        {
            Text = "Weather",
            FontFamily = uiFont,
            FontSize = 10.9,
            FontWeight = FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, -0.5, 0, 0),
            MaxWidth = 136,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        textStack.Children.Add(topRow);
        textStack.Children.Add(_conditionText);
        Grid.SetColumn(textStack, 1);
        grid.Children.Add(textStack);

        // Minimalist 1 DIP hairline divider
        _dividerLine = new Border
        {
            Width = 1,
            Height = 22,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(9, 0, 9, 0),
            Background = BrushHex("#24FFFFFF"),
        };
        Grid.SetColumn(_dividerLine, 2);
        grid.Children.Add(_dividerLine);

        // Right Column Deck (Column 3): 4 cycleable views + micro-pip indicators
        _rightDeckContainer = new Grid
        {
            MinWidth = 148,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _rightDeckContainer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _rightDeckContainer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // View 0: Hi/Lo thermal bar (row 0) + Sunrise -> Day/Night progress bar -> Sunset (row 1)
        _detailsGrid = new Grid { VerticalAlignment = VerticalAlignment.Center };
        _detailsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _detailsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var hiLoRow = new Grid
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, -0.5, 0, 1.8),
        };
        hiLoRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hiLoRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hiLoRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _loText = new TextBlock
        {
            Text = "—°",
            FontFamily = uiFont,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        hiLoRow.Children.Add(_loText);

        _rangeTrack = new Border
        {
            MinWidth = 28,
            Height = 3.8,
            CornerRadius = new CornerRadius(1.9),
            Margin = new Thickness(6, 0.5, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = BrushHex("#24FFFFFF"),
        };
        var rangeGrid = new Grid();
        _rangeFill = new Border
        {
            CornerRadius = new CornerRadius(1.9),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        var rangePosGrid = new Grid();
        _rangeLeftCol = new ColumnDefinition { Width = new GridLength(0.5, GridUnitType.Star) };
        _rangeRightCol = new ColumnDefinition { Width = new GridLength(0.5, GridUnitType.Star) };
        rangePosGrid.ColumnDefinitions.Add(_rangeLeftCol);
        rangePosGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rangePosGrid.ColumnDefinitions.Add(_rangeRightCol);

        _rangeVeil = new Border
        {
            CornerRadius = new CornerRadius(0, 1.9, 1.9, 0),
            Background = BrushHex("#580B111E"),
        };
        Grid.SetColumn(_rangeVeil, 2);
        rangePosGrid.Children.Add(_rangeVeil);

        _rangeDot = new Border
        {
            Width = 5.2,
            Height = 5.2,
            CornerRadius = new CornerRadius(2.6),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(-2.6, -0.8, -2.6, -0.8),
            Background = Brushes.White,
            BorderBrush = BrushHex("#77000000"),
            BorderThickness = new Thickness(0.6),
        };
        Grid.SetColumn(_rangeDot, 1);
        rangePosGrid.Children.Add(_rangeDot);

        _freezeTickGrid = new Grid { Visibility = Visibility.Collapsed };
        _freezeTickLeftCol = new ColumnDefinition { Width = new GridLength(0.3, GridUnitType.Star) };
        _freezeTickRightCol = new ColumnDefinition { Width = new GridLength(0.7, GridUnitType.Star) };
        _freezeTickGrid.ColumnDefinitions.Add(_freezeTickLeftCol);
        _freezeTickGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _freezeTickGrid.ColumnDefinitions.Add(_freezeTickRightCol);
        _freezeTickMark = new Border
        {
            Width = 1.3,
            Height = 5.6,
            CornerRadius = new CornerRadius(0.6),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(-0.65, -1.0, -0.65, -1.0),
            Background = BrushHex("#D967E8F9"),
        };
        Grid.SetColumn(_freezeTickMark, 1);
        _freezeTickGrid.Children.Add(_freezeTickMark);

        rangeGrid.Children.Add(_rangeFill);
        rangeGrid.Children.Add(_freezeTickGrid);
        rangeGrid.Children.Add(rangePosGrid);
        _rangeTrack.Child = rangeGrid;
        Grid.SetColumn(_rangeTrack, 1);
        hiLoRow.Children.Add(_rangeTrack);

        _hiText = new TextBlock
        {
            Text = "—°",
            FontFamily = uiFont,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(_hiText, 2);
        hiLoRow.Children.Add(_hiText);

        var sunRow = new Grid
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, -0.3, 0, 0),
        };
        sunRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        sunRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        sunRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var riseCluster = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var riseIcon = CreateHorizonSunIcon(rising: true, out _sunriseArc, out _sunriseStroke);
        riseIcon.Margin = new Thickness(0, 0.5, 2.5, 0);
        riseCluster.Children.Add(riseIcon);

        _sunriseText = new TextBlock
        {
            Text = "--:--",
            FontFamily = uiFont,
            FontSize = 10.1,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center,
        };
        riseCluster.Children.Add(_sunriseText);
        sunRow.Children.Add(riseCluster);

        // Day-to-Night Solar Progress Bar
        _solarTrack = new Border
        {
            MinWidth = SolarBarMinDipWidth,
            Height = 3.8,
            CornerRadius = new CornerRadius(1.9),
            Margin = new Thickness(5.5, 0.5, 5.5, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = BrushHex("#24FFFFFF"),
        };
        var solarGrid = new Grid();
        _solarFill = new Border
        {
            CornerRadius = new CornerRadius(1.9),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        var solarPosGrid = new Grid();
        _solarLeftCol = new ColumnDefinition { Width = new GridLength(0.5, GridUnitType.Star) };
        _solarRightCol = new ColumnDefinition { Width = new GridLength(0.5, GridUnitType.Star) };
        solarPosGrid.ColumnDefinitions.Add(_solarLeftCol);
        solarPosGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        solarPosGrid.ColumnDefinitions.Add(_solarRightCol);

        _solarVeil = new Border
        {
            CornerRadius = new CornerRadius(0, 1.9, 1.9, 0),
            Background = BrushHex("#680B111E"),
        };
        Grid.SetColumn(_solarVeil, 2);
        solarPosGrid.Children.Add(_solarVeil);

        _solarOrb = new Border
        {
            Width = 5.6,
            Height = 5.6,
            CornerRadius = new CornerRadius(2.8),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(-2.8, -0.9, -2.8, -0.9),
            Background = BrushHex("#FEF08A"),
            BorderBrush = BrushHex("#F59E0B"),
            BorderThickness = new Thickness(0.8),
        };
        Grid.SetColumn(_solarOrb, 1);
        solarPosGrid.Children.Add(_solarOrb);

        solarGrid.Children.Add(_solarFill);
        solarGrid.Children.Add(solarPosGrid);
        _solarTrack.Child = solarGrid;
        Grid.SetColumn(_solarTrack, 1);
        sunRow.Children.Add(_solarTrack);

        var setCluster = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var setIcon = CreateHorizonSunIcon(rising: false, out _sunsetArc, out _sunsetStroke);
        setIcon.Margin = new Thickness(0, 0.5, 2.5, 0);
        setCluster.Children.Add(setIcon);

        _sunsetText = new TextBlock
        {
            Text = "--:--",
            FontFamily = uiFont,
            FontSize = 10.1,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center,
        };
        setCluster.Children.Add(_sunsetText);
        Grid.SetColumn(setCluster, 2);
        sunRow.Children.Add(setCluster);

        _detailsGrid.Children.Add(hiLoRow);
        Grid.SetRow(sunRow, 1);
        _detailsGrid.Children.Add(sunRow);
        _rightDeckContainer.Children.Add(_detailsGrid);

        // View 1: 8-hour temperature + precipitation sparkline
        _sparklineView = new Grid { VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        _sparklineView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _sparklineView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var sparkHdr = new Grid { Margin = new Thickness(0, -1, 0, 1) };
        sparkHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        sparkHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        sparkHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _sparkHeaderLabel = new TextBlock
        {
            Text = "8H",
            FontFamily = uiFont,
            FontSize = 9.4,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 5, 0),
        };
        _sparkRangeText = new TextBlock
        {
            Text = "—",
            FontFamily = uiFont,
            FontSize = 9.8,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        Grid.SetColumn(_sparkRangeText, 1);
        _sparkPopText = new TextBlock
        {
            Text = "",
            FontFamily = uiFont,
            FontSize = 9.4,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(5, 0, 0, 0),
        };
        Grid.SetColumn(_sparkPopText, 2);
        sparkHdr.Children.Add(_sparkHeaderLabel);
        sparkHdr.Children.Add(_sparkRangeText);
        sparkHdr.Children.Add(_sparkPopText);

        _sparklineCanvas = new Canvas
        {
            Width = 140,
            Height = 14,
            ClipToBounds = true,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetRow(_sparklineCanvas, 1);
        _sparklineView.Children.Add(sparkHdr);
        _sparklineView.Children.Add(_sparklineCanvas);
        _rightDeckContainer.Children.Add(_sparklineView);

        // View 2: Wind direction vector, speed/gusts, humidity/dew, pressure + trend arrow
        _windView = new Grid { VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        _windView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _windView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var windTopRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, -0.5, 0, 1.2),
        };
        _windArrowRotate = new RotateTransform(0, 5, 5);
        _windArrowPath = new Shapes.Path
        {
            Width = 10,
            Height = 10,
            Data = Geometry.Parse("M 5,1.2 L 5,8.8 M 2.4,4.0 L 5,1.2 L 7.6,4.0"),
            Stroke = BrushHex("#93C5FD"),
            StrokeThickness = 1.3,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            RenderTransform = _windArrowRotate,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0.5, 4, 0),
        };
        _windMainText = new TextBlock
        {
            Text = "Calm",
            FontFamily = uiFont,
            FontSize = 10.4,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 136,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        windTopRow.Children.Add(_windArrowPath);
        windTopRow.Children.Add(_windMainText);

        var windBotRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _windSubText = new TextBlock
        {
            Text = "—",
            FontFamily = uiFont,
            FontSize = 9.9,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 132,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _pressureTrendArrow = new Shapes.Path
        {
            Visibility = Visibility.Collapsed,
            Width = 7,
            Height = 7,
            StrokeThickness = 1.2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(3, 0.5, 0, 0),
        };
        windBotRow.Children.Add(_windSubText);
        windBotRow.Children.Add(_pressureTrendArrow);
        Grid.SetRow(windBotRow, 1);
        _windView.Children.Add(windTopRow);
        _windView.Children.Add(windBotRow);
        _rightDeckContainer.Children.Add(_windView);

        // View 3: Location + Fix quality
        _locationView = new Grid { VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        _locationView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _locationView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var locTopRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, -0.5, 0, 1.2),
        };
        _locDot = new Border
        {
            Width = 5.5,
            Height = 5.5,
            CornerRadius = new CornerRadius(2.75),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0.5, 4.5, 0),
            Background = BrushHex("#34D399"),
        };
        _locTitleText = new TextBlock
        {
            Text = "BeaconFix",
            FontFamily = uiFont,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 136,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        locTopRow.Children.Add(_locDot);
        locTopRow.Children.Add(_locTitleText);

        _locSubText = new TextBlock
        {
            Text = "Locating…",
            FontFamily = uiFont,
            FontSize = 9.9,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 144,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetRow(_locSubText, 1);
        _locationView.Children.Add(locTopRow);
        _locationView.Children.Add(_locSubText);
        _rightDeckContainer.Children.Add(_locationView);

        // Tiny pip dots showing which view is active
        _viewDotsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 1.5, 0, -1),
        };
        Grid.SetRow(_viewDotsPanel, 1);
        _rightDeckContainer.Children.Add(_viewDotsPanel);

        Grid.SetColumn(_rightDeckContainer, 3);
        grid.Children.Add(_rightDeckContainer);

        // Optional Smart Event Micro-Column (Col 4 divider + Col 5 priority panel: Alert > Freeze > Rain > Wind > AQI > UV)
        _eventDivider = new Border
        {
            Visibility = Visibility.Collapsed,
            Width = 1,
            Height = 22,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8.5, 0, 8.5, 0),
            Background = BrushHex("#337DD3FC"),
        };
        Grid.SetColumn(_eventDivider, 4);
        grid.Children.Add(_eventDivider);

        _eventStack = new StackPanel
        {
            Visibility = Visibility.Collapsed,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var eventTopRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, -0.5, 0, 1.0),
        };
        _eventIconHost = new Grid
        {
            Width = 11,
            Height = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0.5, 3.0, 0),
            SnapsToDevicePixels = true,
        };
        _eventCrystalPath = new Shapes.Path
        {
            Visibility = Visibility.Collapsed,
            Data = Geometry.Parse(
                "M 5.5,0.8 L 5.5,10.2 M 1.4,3.15 L 9.6,7.85 M 1.4,7.85 L 9.6,3.15 " +
                "M 4.1,2.2 L 5.5,3.4 L 6.9,2.2 M 4.1,8.8 L 5.5,7.6 L 6.9,8.8"),
            Stroke = BrushHex("#7DD3FC"),
            StrokeThickness = 1.15,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };
        _eventAlertPath = new Shapes.Path
        {
            Visibility = Visibility.Collapsed,
            Data = Geometry.Parse("M 5.5,1.2 L 10.2,9.5 L 0.8,9.5 Z M 5.5,4.2 L 5.5,6.6 M 5.5,8.0 L 5.5,8.3"),
            Stroke = BrushHex("#FDE047"),
            StrokeThickness = 1.15,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };
        _eventDropPath = new Shapes.Path
        {
            Visibility = Visibility.Collapsed,
            Data = Geometry.Parse("M 5.5,1.0 C 5.5,1.0 9.0,5.0 9.0,7.1 A 3.5,3.5 0 1 1 2.0,7.1 C 2.0,5.0 5.5,1.0 5.5,1.0 Z"),
            Stroke = BrushHex("#38BDF8"),
            Fill = BrushHex("#5538BDF8"),
            StrokeThickness = 1.05,
            StrokeLineJoin = PenLineJoin.Round,
        };
        _eventWindRotate = new RotateTransform(0, 5.5, 5.5);
        _eventWindArrow = new Shapes.Path
        {
            Visibility = Visibility.Collapsed,
            Data = Geometry.Parse("M 5.5,1.2 L 5.5,9.6 M 2.7,4.2 L 5.5,1.2 L 8.3,4.2"),
            Stroke = BrushHex("#FBBF24"),
            StrokeThickness = 1.25,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            RenderTransform = _eventWindRotate,
        };
        _eventDot = new Border
        {
            Visibility = Visibility.Collapsed,
            Width = 7,
            Height = 7,
            CornerRadius = new CornerRadius(3.5),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _eventIconHost.Children.Add(_eventCrystalPath);
        _eventIconHost.Children.Add(_eventAlertPath);
        _eventIconHost.Children.Add(_eventDropPath);
        _eventIconHost.Children.Add(_eventWindArrow);
        _eventIconHost.Children.Add(_eventDot);
        eventTopRow.Children.Add(_eventIconHost);

        _eventTopText = new TextBlock
        {
            Text = "Now",
            FontFamily = uiFont,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 86,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        eventTopRow.Children.Add(_eventTopText);

        _eventBottomText = new TextBlock
        {
            Text = "",
            FontFamily = uiFont,
            FontSize = 9.9,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, -0.5, 0, 0),
            MaxWidth = 96,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _precipBarsCanvas = new Canvas
        {
            Visibility = Visibility.Collapsed,
            Width = 54,
            Height = 10,
            ClipToBounds = true,
            Margin = new Thickness(0, 0.5, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        _eventStack.Children.Add(eventTopRow);
        _eventStack.Children.Add(_eventBottomText);
        _eventStack.Children.Add(_precipBarsCanvas);
        Grid.SetColumn(_eventStack, 5);
        grid.Children.Add(_eventStack);

        _pillBorder.Child = grid;

        ApplyActiveRightViewVisibility();
        UpdateViewDots();
        _contextMenu = BuildContextMenu();
        ApplyTaskbarTheme();

        SystemEvents.DisplaySettingsChanged += OnDisplayOrPreferenceChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        _keepAliveTimer.Tick += (_, _) =>
        {
            var curMinute = DateTime.Now.Hour * 60 + DateTime.Now.Minute;
            if (curMinute != _lastSolarMinute)
            {
                _lastSolarMinute = curMinute;
                UpdatePillColors();
                _hasRenderedFrame = false;
            }
            if (_settings.WidgetAutoCycleEnabled &&
                !_hovered &&
                !_flyout.IsVisible &&
                WidgetViewCycle.CountEnabled(_settings.WidgetCycleViewsMask) >= 2)
            {
                var intervalMs = Math.Clamp(_settings.WidgetAutoCycleSeconds, 2, 120) * 1000L;
                if (Environment.TickCount64 - _lastCycleTick >= intervalMs)
                    CycleRightView(1);
            }
            RepositionAndZOrder();
        };

        _hoverShowTimer.Tick += (_, _) =>
        {
            _hoverShowTimer.Stop();
            if (_disposed || !_enabled || !_hovered || _flyout.IsVisible || !_settings.WidgetShowHoverSummary || _lastSnapshot is null)
                return;
            _hoverCard.ShowAnchored(
                _lastPillDipRect,
                _lastWorkAreaDip,
                _lastPillScreenPhys.Left,
                _lastPillScreenPhys.Top,
                _lastPillScreenPhys.Right,
                _lastPillScreenPhys.Bottom,
                _dpi,
                _lastWorkPhys.Left,
                _lastWorkPhys.Top,
                _lastWorkPhys.Right,
                _lastWorkPhys.Bottom);
        };
    }

    public void ApplySettings()
    {
        _activeRightView = WidgetViewCycle.EnsureEnabled(_activeRightView, _settings.WidgetCycleViewsMask);
        _lastCycleTick = Environment.TickCount64;
        if (!_settings.WidgetShowHoverSummary)
        {
            _hoverShowTimer.Stop();
            _hoverCard.Dismiss();
        }
        ApplyActiveRightViewVisibility();
        UpdateViewDots();
        if (_lastSnapshot is not null)
        {
            UpdateSnapshot(_lastSnapshot);
        }
        else
        {
            UpdatePillColors();
            _hasRenderedFrame = false;
            RepositionAndZOrder();
        }
    }

    private void CycleRightView(int delta)
    {
        var next = WidgetViewCycle.Step(_activeRightView, _settings.WidgetCycleViewsMask, delta);
        _lastCycleTick = Environment.TickCount64;
        if (next == _activeRightView && _rightDeckContainer.Children.Count > 0)
            return;
        _activeRightView = next;
        ApplyActiveRightViewVisibility();
        UpdateViewDots();
        _hasRenderedFrame = false;
        RepositionAndZOrder();
    }

    private void ApplyActiveRightViewVisibility()
    {
        _detailsGrid.Visibility = _activeRightView == WidgetViewCycle.SunHiLo ? Visibility.Visible : Visibility.Collapsed;
        _sparklineView.Visibility = _activeRightView == WidgetViewCycle.Sparkline ? Visibility.Visible : Visibility.Collapsed;
        _windView.Visibility = _activeRightView == WidgetViewCycle.WindPressure ? Visibility.Visible : Visibility.Collapsed;
        _locationView.Visibility = _activeRightView == WidgetViewCycle.Location ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateViewDots()
    {
        _viewDotsPanel.Children.Clear();
        var norm = WidgetViewCycle.NormalizeMask(_settings.WidgetCycleViewsMask);
        if (WidgetViewCycle.CountEnabled(norm) < 2)
        {
            _viewDotsPanel.Visibility = Visibility.Collapsed;
            return;
        }

        _viewDotsPanel.Visibility = Visibility.Visible;
        var activeBrush = BrushHex(_lightTheme ? "#990F172A" : "#BBFFFFFF");
        var idleBrush = BrushHex(_lightTheme ? "#300F172A" : "#38FFFFFF");
        for (var i = 0; i < WidgetViewCycle.ViewCount; i++)
        {
            if ((norm & (1 << i)) == 0) continue;
            var isCurrent = i == _activeRightView;
            _viewDotsPanel.Children.Add(new Border
            {
                Width = isCurrent ? 6.5 : 2.5,
                Height = 2.5,
                CornerRadius = new CornerRadius(1.25),
                Margin = new Thickness(1.5, 0, 1.5, 0),
                Background = isCurrent ? activeBrush : idleBrush,
            });
        }
    }

    private void OnDisplayOrPreferenceChanged(object? sender, EventArgs e)
    {
        if (_disposed) return;
        _dispatcher.BeginInvoke(HandleRescaleEvent, DispatcherPriority.Send);
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_disposed) return;
        _dispatcher.BeginInvoke(HandleRescaleEvent, DispatcherPriority.Background);
    }

    private void HandleRescaleEvent()
    {
        if (_disposed || !_enabled) return;
        ApplyTaskbarTheme();
        _hasRenderedFrame = false;
        _pushedDpi = 0;
        _lastLayoutScale = -1;
        _loggedPlacement = false;
        _probeDirty = true;
        _loggedBarrierProbe = false;
        _cachedStartLeftPhys = null;
        _cachedRightmostTaskRightPhys = null;
        RepositionAndZOrder();

        // Explorer / GPU mux switches often settle taskbar RECT & monitor DPI 250-900ms after DisplaySettingsChanged.
        _ = Task.Run(async () =>
        {
            foreach (var delayMs in new[] { 250, 750 })
            {
                await Task.Delay(delayMs).ConfigureAwait(false);
                if (_disposed || !_enabled) return;
                _ = _dispatcher.BeginInvoke(RepositionAndZOrder, DispatcherPriority.Background);
            }
        });
    }

    public void Start()
    {
        _enabled = _settings.ShowTaskbarWidget;
        if (!_enabled)
        {
            _hoverShowTimer.Stop();
            _hoverCard.Dismiss();
            _flyout.Dismiss();
            HideSurface();
            _keepAliveTimer.Stop();
            return;
        }

        InstallWinEventHooks();
        RepositionAndZOrder();
        _keepAliveTimer.Start();
    }

    public void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        _settings.ShowTaskbarWidget = enabled;
        if (_enabled)
        {
            InstallWinEventHooks();
            RepositionAndZOrder();
            _keepAliveTimer.Start();
        }
        else
        {
            _keepAliveTimer.Stop();
            _hoverShowTimer.Stop();
            _hoverCard.Dismiss();
            _flyout.Dismiss();
            DestroySurface();
        }
    }

    public void ToggleFlyout()
    {
        _hoverShowTimer.Stop();
        _hoverCard.Dismiss();
        if (_flyout.IsVisible)
        {
            _flyout.Dismiss();
            return;
        }
        if (Environment.TickCount64 - _flyout.LastClosedTick < 260)
            return;

        RepositionAndZOrder();
        _flyout.ShowAnchored(
            _lastPillDipRect,
            _lastWorkAreaDip,
            _lastPillScreenPhys.Left,
            _lastPillScreenPhys.Top,
            _lastPillScreenPhys.Right,
            _lastPillScreenPhys.Bottom,
            _dpi,
            _lastWorkPhys.Left,
            _lastWorkPhys.Top,
            _lastWorkPhys.Right,
            _lastWorkPhys.Bottom);
    }

    public void ShowFlyoutExplicit()
    {
        _hoverShowTimer.Stop();
        _hoverCard.Dismiss();
        RepositionAndZOrder();
        if (_flyout.IsVisible)
        {
            _flyout.Activate();
            return;
        }
        _flyout.ShowAnchored(
            _lastPillDipRect,
            _lastWorkAreaDip,
            _lastPillScreenPhys.Left,
            _lastPillScreenPhys.Top,
            _lastPillScreenPhys.Right,
            _lastPillScreenPhys.Bottom,
            _dpi,
            _lastWorkPhys.Left,
            _lastWorkPhys.Top,
            _lastWorkPhys.Right,
            _lastWorkPhys.Bottom);
    }

    public static string FormatShortPlace(LocationSnapshot loc, string? overrideLabel = null, bool compact = false)
        => PlaceNameFormatter.FormatShortPlace(loc, overrideLabel, compact);

    public void UpdateSnapshot(WidgetSnapshot snapshot)
    {
        _lastSnapshot = snapshot;
        var w = snapshot.Weather;
        var cur = w.Current;

        _weatherIcon.Update(cur.Icon, cur.Condition, w.IsDay);
        if (w.Offline || w.Stale)
        {
            _staleDot.Visibility = Visibility.Visible;
            _staleDot.Background = BrushHex(w.Offline ? "#FB7185" : "#F59E0B");
        }
        else
        {
            _staleDot.Visibility = Visibility.Collapsed;
        }

        _tempText.Text = string.IsNullOrWhiteSpace(cur.Temp) || cur.Temp == "—" ? "—°" : cur.Temp;
        UpdateTempTrendArrow(w);
        UpdateConditionLine();

        if (w.Daily.Count > 0)
        {
            var today = w.Daily[0];
            _loText.Text = FormatDegShort(today.Lo);
            _hiText.Text = FormatDegShort(today.Hi);
        }
        else
        {
            _loText.Text = "—°";
            _hiText.Text = "—°";
        }

        if (w.Sun.Polar == "day")
        {
            _sunriseText.Text = "24h";
            _sunsetText.Text = "day";
        }
        else if (w.Sun.Polar == "night")
        {
            _sunriseText.Text = "Polar";
            _sunsetText.Text = "night";
        }
        else
        {
            _sunriseText.Text = FormatSunClockShort(w.Sun.Rise);
            _sunsetText.Text = FormatSunClockShort(w.Sun.Set);
        }

        UpdateSparklineView(snapshot);
        UpdateWindPressureView(snapshot);
        UpdateLocationView(snapshot);
        ApplyActiveRightViewVisibility();
        UpdateViewDots();
        UpdateEventColumn(snapshot);

        UpdatePillColors();
        _hoverCard.UpdateSnapshot(snapshot);
        _flyout.UpdateSnapshot(snapshot);
        _hasRenderedFrame = false;
        RepositionAndZOrder();
    }

    private void UpdateTopRowBadge(bool eventColumnShown)
    {
        if (_lastSnapshot is null)
        {
            _badgeText.Visibility = Visibility.Collapsed;
            return;
        }

        var w = _lastSnapshot.Weather;
        if (w.Alerts.Count > 0 && !(eventColumnShown && _eventMode == EventColumnMode.Alert))
        {
            _badgeText.Visibility = Visibility.Visible;
            _badgeText.Foreground = BrushHex(_lightTheme ? "#B45309" : "#FDE047");
            _badgeText.Text = "⚠";
        }
        else if (w.Frost.HasFreeze && !(eventColumnShown && _eventMode == EventColumnMode.Freeze))
        {
            _badgeText.Visibility = Visibility.Visible;
            _badgeText.Foreground = BrushHex(_lightTheme ? "#0284C7" : "#7DD3FC");
            _badgeText.Text = w.Frost.ActiveNow ? "❄Now" : "❄";
        }
        else if (w.Rain.Level is "now" or "soon" && !(eventColumnShown && _eventMode == EventColumnMode.Rain))
        {
            _badgeText.Visibility = Visibility.Visible;
            _badgeText.Foreground = BrushHex(_lightTheme ? "#0284C7" : "#7DD3FC");
            _badgeText.Text = w.Rain.Minutes is > 0 ? $"💧{w.Rain.Minutes}m" : "💧";
        }
        else
        {
            _badgeText.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateTempTrendArrow(WeatherSnapshot w)
    {
        if (w.Hourly.Count < 2)
        {
            _tempTrendArrow.Visibility = Visibility.Collapsed;
            return;
        }

        var isMetric = _settings.Units != WeatherUnits.Imperial;
        var h0 = ParseTempFahrenheit(w.Hourly[0].Temp, w.Hourly[0].TempValue, isMetric)
                 ?? ParseTempFahrenheit(w.Current.Temp, w.Current.TempValue, isMetric);
        var h2 = ParseTempFahrenheit(w.Hourly[Math.Min(2, w.Hourly.Count - 1)].Temp, w.Hourly[Math.Min(2, w.Hourly.Count - 1)].TempValue, isMetric);
        if (h0 is null || h2 is null)
        {
            _tempTrendArrow.Visibility = Visibility.Collapsed;
            return;
        }

        var deltaF = h2.Value - h0.Value;
        if (deltaF >= 2.0)
        {
            _tempTrendArrow.Visibility = Visibility.Visible;
            _tempTrendArrow.Data = Geometry.Parse("M 1.2,5.5 L 5.8,1.2 M 2.6,1.2 L 5.8,1.2 L 5.8,4.4");
            _tempTrendArrow.Stroke = BrushHex(_lightTheme ? "#D97706" : "#FCD34D");
        }
        else if (deltaF <= -2.0)
        {
            _tempTrendArrow.Visibility = Visibility.Visible;
            _tempTrendArrow.Data = Geometry.Parse("M 1.2,1.5 L 5.8,5.8 M 5.8,2.6 L 5.8,5.8 L 2.6,5.8");
            _tempTrendArrow.Stroke = BrushHex(_lightTheme ? "#0284C7" : "#7DD3FC");
        }
        else
        {
            _tempTrendArrow.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateConditionLine()
    {
        if (_lastSnapshot is null)
        {
            _conditionText.Text = "Weather";
            return;
        }

        var w = _lastSnapshot.Weather;
        var cur = w.Current;
        var cond = !string.IsNullOrWhiteSpace(cur.Condition) ? cur.Condition.Trim() : "Updating…";
        var isMetric = _settings.Units != WeatherUnits.Imperial;
        var curF = ParseTempFahrenheit(cur.Temp, cur.TempValue, isMetric);
        var feelsF = ParseTempFahrenheit(cur.Feels, cur.FeelsValue, isMetric);
        var feelsDiffF = curF is not null && feelsF is not null ? Math.Abs(feelsF.Value - curF.Value) : 0.0;
        var travelCity = !_lastSnapshot.Fix.AtHome && !string.IsNullOrWhiteSpace(_lastSnapshot.Location.City)
            ? _lastSnapshot.Location.City.Trim()
            : "";

        var compact = _activeLayoutTier is WidgetLayoutTier.CompactFull or WidgetLayoutTier.CompactNoEvent;
        _conditionText.Text = PlaceNameFormatter.FormatTravelConditionLine(
            cond,
            travelCity,
            FormatDegShort(cur.Feels),
            feelsDiffF,
            compact);

        ApplyConditionTextColor(w, curF, feelsF, feelsDiffF);
    }

    private void UpdateSparklineView(WidgetSnapshot snapshot)
    {
        _sparklineCanvas.Children.Clear();
        var w = snapshot.Weather;
        var isMetric = _settings.Units != WeatherUnits.Imperial;
        var pts = new List<(double TempF, string Display, double Pop, bool Snow)>(8);
        foreach (var h in w.Hourly.Take(8))
        {
            var tf = ParseTempFahrenheit(h.Temp, h.TempValue, isMetric);
            if (tf is null) continue;
            pts.Add((tf.Value, FormatDegShort(h.Temp), h.Pop ?? 0, h.Snow));
        }

        if (pts.Count < 2)
        {
            _sparkHeaderLabel.Foreground = BrushHex(_lightTheme ? "#64748B" : "#94A3B8");
            _sparkRangeText.Text = w.Hourly.Count > 0 ? FormatDegShort(w.Hourly[0].Temp) : "—";
            _sparkRangeText.Foreground = BrushHex(_lightTheme ? "#0F172A" : "#E2E8F0");
            _sparkPopText.Text = "";
            return;
        }

        var minIdx = 0;
        var maxIdx = 0;
        for (var i = 1; i < pts.Count; i++)
        {
            if (pts[i].TempF < pts[minIdx].TempF) minIdx = i;
            if (pts[i].TempF > pts[maxIdx].TempF) maxIdx = i;
        }
        var minF = pts[minIdx].TempF;
        var maxF = pts[maxIdx].TempF;
        var maxPop = pts.Max(p => p.Pop);

        _sparkHeaderLabel.Foreground = BrushHex(_lightTheme ? "#64748B" : "#94A3B8");
        _sparkRangeText.Text = $"{pts[minIdx].Display}–{pts[maxIdx].Display}";
        _sparkRangeText.Foreground = BrushHex(_lightTheme ? "#0F172A" : "#E2E8F0");
        if (maxPop >= 15)
        {
            _sparkPopText.Text = $"💧{Math.Round(maxPop):0}%";
            _sparkPopText.Foreground = BrushHex(_lightTheme ? "#0284C7" : "#38BDF8");
        }
        else
        {
            _sparkPopText.Text = "";
        }

        var W = _sparklineCanvas.Width > 0 && !double.IsNaN(_sparklineCanvas.Width) ? _sparklineCanvas.Width : 140.0;
        _sparklineRenderWidth = W;
        const double H = 14.0;
        const double PadX = 3.0;
        const double PadY = 2.2;
        var span = Math.Max(2.0, maxF - minF);
        var stepX = (W - PadX * 2) / (pts.Count - 1);

        // Background vertical precip bars
        for (var i = 0; i < pts.Count; i++)
        {
            if (pts[i].Pop < 15) continue;
            var barH = Math.Clamp(pts[i].Pop / 100.0 * (H - 2), 2.0, H - 2);
            var bar = new Border
            {
                Width = 6,
                Height = barH,
                CornerRadius = new CornerRadius(1.5, 1.5, 0, 0),
                Background = BrushHex(pts[i].Snow
                    ? (_lightTheme ? "#660284C7" : "#66BAE6FD")
                    : (_lightTheme ? "#550284C7" : "#5538BDF8")),
            };
            Canvas.SetLeft(bar, PadX + i * stepX - 3.0);
            Canvas.SetTop(bar, H - barH);
            _sparklineCanvas.Children.Add(bar);
        }

        var polyline = new Shapes.Polyline
        {
            Stroke = MakeGradient(TempToColor(minF, _lightTheme), TempToColor(maxF, _lightTheme)),
            StrokeThickness = 1.65,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };
        var coll = new PointCollection(pts.Count);
        for (var i = 0; i < pts.Count; i++)
        {
            var x = PadX + i * stepX;
            var norm = (pts[i].TempF - minF) / span;
            var y = (H - PadY) - norm * (H - PadY * 2);
            coll.Add(new Point(x, y));
        }
        polyline.Points = coll;
        _sparklineCanvas.Children.Add(polyline);

        var nowPt = coll[0];
        var dot = new Border
        {
            Width = 4.4,
            Height = 4.4,
            CornerRadius = new CornerRadius(2.2),
            Background = Freeze(new SolidColorBrush(TempToColor(pts[0].TempF, _lightTheme))),
            BorderBrush = BrushHex(_lightTheme ? "#AAFFFFFF" : "#AA000000"),
            BorderThickness = new Thickness(0.6),
        };
        Canvas.SetLeft(dot, nowPt.X - 2.2);
        Canvas.SetTop(dot, nowPt.Y - 2.2);
        _sparklineCanvas.Children.Add(dot);
    }

    private void UpdateWindPressureView(WidgetSnapshot snapshot)
    {
        var cur = snapshot.Weather.Current;
        var gusty = cur.GustSpeedMph is >= 20.0;
        if (cur.WindDeg is { } deg)
        {
            _windArrowRotate.Angle = (deg + 180.0) % 360.0;
            _windArrowPath.Visibility = Visibility.Visible;
        }
        else
        {
            _windArrowPath.Visibility = Visibility.Collapsed;
        }

        var windTxt = string.IsNullOrWhiteSpace(cur.Wind) || cur.Wind == "—" ? "Calm" : cur.Wind;
        if (gusty && !string.IsNullOrWhiteSpace(cur.Gusts))
        {
            var shortGust = cur.Gusts.Replace(" mph", "").Replace(" km/h", "");
            _windMainText.Text = $"{windTxt} · G{shortGust}";
            _windMainText.Foreground = BrushHex(_lightTheme ? "#B45309" : "#FCD34D");
            _windArrowPath.Stroke = BrushHex(_lightTheme ? "#D97706" : "#FBBF24");
        }
        else
        {
            _windMainText.Text = windTxt;
            _windMainText.Foreground = BrushHex(_lightTheme ? "#0F172A" : "#E2E8F0");
            _windArrowPath.Stroke = BrushHex(_lightTheme ? "#0284C7" : "#7DD3FC");
        }

        var pShort = string.IsNullOrWhiteSpace(cur.Pressure) || cur.Pressure == "—"
            ? ""
            : cur.Pressure.Replace(" inHg", "").Replace(" hPa", "");
        _windSubText.Text = pShort.Length > 0
            ? $"{cur.Humidity}% · {FormatDegShort(cur.DewPoint)} · {pShort}"
            : $"{cur.Humidity}% RH · Dew {FormatDegShort(cur.DewPoint)}";
        _windSubText.Foreground = BrushHex(_lightTheme ? "#475569" : "#B8C4D4");

        if (cur.PressureTrend == "rising")
        {
            _pressureTrendArrow.Visibility = Visibility.Visible;
            _pressureTrendArrow.Data = Geometry.Parse("M 1.2,5.5 L 5.8,1.2 M 2.6,1.2 L 5.8,1.2 L 5.8,4.4");
            _pressureTrendArrow.Stroke = BrushHex(_lightTheme ? "#059669" : "#34D399");
        }
        else if (cur.PressureTrend == "falling")
        {
            _pressureTrendArrow.Visibility = Visibility.Visible;
            _pressureTrendArrow.Data = Geometry.Parse("M 1.2,1.5 L 5.8,5.8 M 5.8,2.6 L 5.8,5.8 L 2.6,5.8");
            _pressureTrendArrow.Stroke = BrushHex(_lightTheme ? "#D97706" : "#FB923C");
        }
        else if (cur.PressureTrend == "steady")
        {
            _pressureTrendArrow.Visibility = Visibility.Visible;
            _pressureTrendArrow.Data = Geometry.Parse("M 1.0,3.5 L 6.0,3.5");
            _pressureTrendArrow.Stroke = BrushHex(_lightTheme ? "#64748B" : "#94A3B8");
        }
        else
        {
            _pressureTrendArrow.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateLocationView(WidgetSnapshot snapshot)
    {
        var loc = snapshot.Location;
        var fix = snapshot.Fix;
        var compact = _activeLayoutTier is WidgetLayoutTier.CompactFull or WidgetLayoutTier.CompactNoEvent;
        var shortPlace = FormatShortPlace(loc, _settings.PlaceLabel, compact);
        _locTitleText.Text = shortPlace;
        _locTitleText.Foreground = BrushHex(_lightTheme ? "#0F172A" : "#F1F5F9");

        var isIp = string.Equals(loc.Source, "ip", StringComparison.OrdinalIgnoreCase);
        var isAnchor = loc.Source is "anchor" or "spectranode-lan" or "manual";
        _locDot.Background = BrushHex(isIp
            ? "#F59E0B"
            : isAnchor
                ? "#34D399"
                : "#38BDF8");

        var srcTag = loc.Source switch
        {
            "spectranode-lan" => "STATION",
            "anchor" => "ANCHOR",
            "manual" => "PINNED",
            "ip" => "IP",
            _ => string.IsNullOrWhiteSpace(loc.Source) ? "FIX" : loc.Source.ToUpperInvariant(),
        };
        var accPart = loc.Accuracy >= 1000
            ? $"±{loc.Accuracy / 1000.0:0.#}km"
            : loc.Accuracy > 0
                ? $"±{WeatherUnits.JsRound(loc.Accuracy)}m"
                : "";
        var apPart = fix.ApCount > 0 ? $" · {fix.ApCount} APs" : "";
        _locSubText.Text = accPart.Length > 0 ? $"{srcTag} · {accPart}{apPart}" : $"{srcTag}{apPart}";
        _locSubText.Foreground = BrushHex(_lightTheme ? "#475569" : "#94A3B8");
    }

    private void UpdateEventColumn(WidgetSnapshot snapshot)
    {
        _eventCrystalPath.Visibility = Visibility.Collapsed;
        _eventAlertPath.Visibility = Visibility.Collapsed;
        _eventDropPath.Visibility = Visibility.Collapsed;
        _eventWindArrow.Visibility = Visibility.Collapsed;
        _eventDot.Visibility = Visibility.Collapsed;
        _eventBottomText.Visibility = Visibility.Visible;
        _precipBarsCanvas.Visibility = Visibility.Collapsed;
        _precipBarsCanvas.Children.Clear();

        if (!_settings.WidgetShowEventColumn)
        {
            _eventMode = EventColumnMode.None;
            _eventColumnAvailable = false;
            ApplyLayoutTier(_activeLayoutTier, _lastAvailableDipW);
            return;
        }

        var w = snapshot.Weather;
        var cur = w.Current;
        var isMetric = _settings.Units != WeatherUnits.Imperial;
        var next6 = w.Hourly.Take(6).ToList();
        var maxPop6 = next6.Count > 0 ? next6.Max(h => h.Pop ?? 0) : 0;
        var snowSoon = next6.Any(h => h.Snow && ((h.Pop ?? 0) >= 20 || h.Precip.Length > 0));

        if (w.Alerts.Count > 0)
        {
            _eventMode = EventColumnMode.Alert;
            var alert = w.Alerts[0];
            var critical = WeatherUnits.SeverityRank(alert.Severity) >= 3;
            _eventColumnAvailable = true;
            _eventAlertPath.Visibility = Visibility.Visible;
            _eventTopText.Text = ShortAlertEvent(alert.Event);
            _eventBottomText.Text = alert.Ends.Length > 0 ? $"to {alert.Ends}" : (string.IsNullOrWhiteSpace(alert.Severity) ? "Active" : alert.Severity);

            _eventDivider.Background = BrushHex(critical ? "#55F87171" : "#44F59E0B");
            var iconCol = BrushHex(_lightTheme ? (critical ? "#DC2626" : "#D97706") : (critical ? "#F87171" : "#FDE047"));
            _eventAlertPath.Stroke = iconCol;
            _eventTopText.Foreground = BrushHex(_lightTheme ? "#0F172A" : (critical ? "#FEE2E2" : "#FEF3C7"));
            _eventBottomText.Foreground = BrushHex(_lightTheme ? (critical ? "#B91C1C" : "#B45309") : (critical ? "#FCA5A5" : "#FCD34D"));
            ApplyLayoutTier(_activeLayoutTier, _lastAvailableDipW);
            return;
        }

        if (w.Frost.HasFreeze)
        {
            _eventMode = EventColumnMode.Freeze;
            _eventColumnAvailable = true;
            _eventCrystalPath.Visibility = Visibility.Visible;

            var dur = w.Frost.FreezeDurationHours > 0
                ? (w.Frost.OpenEnded ? $"{w.Frost.FreezeDurationHours}h+" : $"{w.Frost.FreezeDurationHours}h")
                : "";
            var minPart = !string.IsNullOrWhiteSpace(w.Frost.FreezeMin) && w.Frost.FreezeMin != "—"
                ? FormatDegShort(w.Frost.FreezeMin)
                : "";

            if (w.Frost.ActiveNow)
            {
                _eventTopText.Text = "Now";
                _eventBottomText.Text = dur.Length > 0 && w.Frost.FreezeEnd.Length > 0
                    ? $"{dur} · →{w.Frost.FreezeEnd}"
                    : dur.Length > 0
                        ? $"{dur} left"
                        : (minPart.Length > 0 ? $"low {minPart}" : "≤32°");
            }
            else
            {
                _eventTopText.Text = !string.IsNullOrWhiteSpace(w.Frost.FreezeStart) ? w.Frost.FreezeStart : "Soon";
                _eventBottomText.Text = dur.Length > 0 && minPart.Length > 0
                    ? $"for {dur} · {minPart}"
                    : dur.Length > 0
                        ? $"for {dur}"
                        : (minPart.Length > 0 ? $"low {minPart}" : "≤32°");
            }

            var freezeMinF = ParseTempFahrenheit(w.Frost.FreezeMin, null, isMetric) ?? ParseTempFahrenheit(w.Frost.Low, null, isMetric) ?? 30.0;
            var urgent = w.Frost.ActiveNow || w.Frost.HoursUntilFreeze <= 3;
            if (!_lightTheme)
            {
                _eventDivider.Background = BrushHex(urgent ? "#4838BDF8" : "#2E7DD3FC");
                if (freezeMinF <= 18.0)
                {
                    _eventCrystalPath.Stroke = BrushHex("#C084FC");
                    _eventTopText.Foreground = BrushHex("#F3E8FF");
                    _eventBottomText.Foreground = BrushHex("#C4B5FD");
                }
                else if (w.Frost.HardFreeze || freezeMinF <= 28.0)
                {
                    _eventCrystalPath.Stroke = BrushHex("#67E8F9");
                    _eventTopText.Foreground = BrushHex("#E0E7FF");
                    _eventBottomText.Foreground = BrushHex("#A5B4FC");
                }
                else if (urgent)
                {
                    _eventCrystalPath.Stroke = BrushHex("#38BDF8");
                    _eventTopText.Foreground = BrushHex("#E0F2FE");
                    _eventBottomText.Foreground = BrushHex("#7DD3FC");
                }
                else
                {
                    _eventCrystalPath.Stroke = BrushHex("#7DD3FC");
                    _eventTopText.Foreground = BrushHex("#DCEBFA");
                    _eventBottomText.Foreground = BrushHex("#93C5FD");
                }
            }
            else
            {
                _eventDivider.Background = BrushHex("#2E0284C7");
                _eventCrystalPath.Stroke = BrushHex(w.Frost.HardFreeze ? "#4F46E5" : "#0284C7");
                _eventTopText.Foreground = BrushHex("#0F172A");
                _eventBottomText.Foreground = BrushHex(w.Frost.HardFreeze ? "#4338CA" : "#0369A1");
            }
            ApplyLayoutTier(_activeLayoutTier, _lastAvailableDipW);
            return;
        }

        if (w.Rain.Level is "now" or "soon" || maxPop6 >= 35)
        {
            _eventMode = EventColumnMode.Rain;
            _eventColumnAvailable = true;
            if (snowSoon) _eventCrystalPath.Visibility = Visibility.Visible;
            else _eventDropPath.Visibility = Visibility.Visible;

            var kindWord = snowSoon ? "Snow" : "Rain";
            _eventTopText.Text = w.Rain.Level == "now"
                ? (w.Rain.Minutes is > 0 ? $"Clears {w.Rain.Minutes}m" : $"{kindWord} now")
                : w.Rain.Level == "soon"
                    ? (w.Rain.Minutes is > 0 ? $"{kindWord} {w.Rain.Minutes}m" : $"{kindWord} soon")
                    : $"{kindWord} {Math.Round(maxPop6):0}%";

            _eventDivider.Background = BrushHex(_lightTheme ? "#2E0284C7" : "#4438BDF8");
            var colHex = snowSoon ? (_lightTheme ? "#0284C7" : "#BAE6FD") : (_lightTheme ? "#0284C7" : "#38BDF8");
            _eventCrystalPath.Stroke = BrushHex(colHex);
            _eventDropPath.Stroke = BrushHex(colHex);
            _eventDropPath.Fill = BrushHex(_lightTheme ? "#440284C7" : "#5538BDF8");
            _eventTopText.Foreground = BrushHex(_lightTheme ? "#0F172A" : "#E0F2FE");

            if (next6.Count >= 3)
            {
                _eventBottomText.Visibility = Visibility.Collapsed;
                _precipBarsCanvas.Visibility = Visibility.Visible;
                for (var i = 0; i < next6.Count; i++)
                {
                    var pop = next6[i].Pop ?? (next6[i].Precip.Length > 0 ? 70 : 0);
                    var h = pop >= 5 ? Math.Clamp(pop / 100.0 * 10.0, 2.5, 10.0) : 2.0;
                    var bar = new Border
                    {
                        Width = 6,
                        Height = h,
                        CornerRadius = new CornerRadius(1.2),
                        Background = pop >= 20
                            ? BrushHex(next6[i].Snow ? (_lightTheme ? "#0284C7" : "#BAE6FD") : (_lightTheme ? "#0284C7" : "#38BDF8"))
                            : BrushHex(_lightTheme ? "#280F172A" : "#30FFFFFF"),
                    };
                    Canvas.SetLeft(bar, i * 9.5);
                    Canvas.SetTop(bar, 10.0 - h);
                    _precipBarsCanvas.Children.Add(bar);
                }
            }
            else
            {
                _eventBottomText.Text = string.IsNullOrWhiteSpace(w.Rain.Short) ? "Next 6h" : w.Rain.Short;
                _eventBottomText.Foreground = BrushHex(colHex);
            }
            ApplyLayoutTier(_activeLayoutTier, _lastAvailableDipW);
            return;
        }

        var windMph = cur.WindSpeedMph ?? 0;
        var gustMph = cur.GustSpeedMph ?? 0;
        if (windMph >= 18 || gustMph >= 24)
        {
            _eventMode = EventColumnMode.Wind;
            _eventColumnAvailable = true;
            _eventWindArrow.Visibility = Visibility.Visible;
            if (cur.WindDeg is { } deg) _eventWindRotate.Angle = (deg + 180.0) % 360.0;

            _eventTopText.Text = gustMph >= 24 && !string.IsNullOrWhiteSpace(cur.Gusts)
                ? $"G {cur.Gusts}"
                : cur.Wind;
            _eventBottomText.Text = cur.Wind != "—" ? cur.Wind : "Gusty";
            _eventDivider.Background = BrushHex(_lightTheme ? "#2ED97706" : "#44FBBF24");
            _eventWindArrow.Stroke = BrushHex(_lightTheme ? "#D97706" : "#FBBF24");
            _eventTopText.Foreground = BrushHex(_lightTheme ? "#0F172A" : "#FEF3C7");
            _eventBottomText.Foreground = BrushHex(_lightTheme ? "#B45309" : "#FCD34D");
            ApplyLayoutTier(_activeLayoutTier, _lastAvailableDipW);
            return;
        }

        if (cur.Aqi is >= 101)
        {
            _eventMode = EventColumnMode.Aqi;
            _eventColumnAvailable = true;
            _eventDot.Visibility = Visibility.Visible;
            var aqiHex = !string.IsNullOrWhiteSpace(cur.AqiColor) ? cur.AqiColor : "#FB923C";
            _eventDot.Background = BrushHex(aqiHex);
            _eventTopText.Text = $"AQI {WeatherUnits.JsRound(cur.Aqi.Value)}";
            _eventBottomText.Text = string.IsNullOrWhiteSpace(cur.AqiLabel) ? "Unhealthy" : cur.AqiLabel;
            _eventDivider.Background = BrushHex("#44FB923C");
            _eventTopText.Foreground = BrushHex(_lightTheme ? "#0F172A" : "#FED7AA");
            _eventBottomText.Foreground = BrushHex(_lightTheme ? "#C2410C" : "#FDBA74");
            ApplyLayoutTier(_activeLayoutTier, _lastAvailableDipW);
            return;
        }

        if (w.IsDay && cur.Uv is >= 6)
        {
            _eventMode = EventColumnMode.Uv;
            _eventColumnAvailable = true;
            _eventDot.Visibility = Visibility.Visible;
            _eventDot.Background = BrushHex("#FB923C");
            _eventTopText.Text = $"UV {WeatherUnits.JsRound(cur.Uv.Value)}";
            _eventBottomText.Text = string.IsNullOrWhiteSpace(cur.UvLabel) ? "High" : cur.UvLabel;
            _eventDivider.Background = BrushHex("#44FB923C");
            _eventTopText.Foreground = BrushHex(_lightTheme ? "#0F172A" : "#FED7AA");
            _eventBottomText.Foreground = BrushHex(_lightTheme ? "#C2410C" : "#FB923C");
            ApplyLayoutTier(_activeLayoutTier, _lastAvailableDipW);
            return;
        }

        _eventMode = EventColumnMode.None;
        _eventColumnAvailable = false;
        ApplyLayoutTier(_activeLayoutTier, _lastAvailableDipW);
    }

    private static string ShortAlertEvent(string eventName)
    {
        if (string.IsNullOrWhiteSpace(eventName)) return "Alert";
        return eventName.Trim()
            .Replace(" Advisory", " Adv", StringComparison.OrdinalIgnoreCase)
            .Replace(" Warning", " Warn", StringComparison.OrdinalIgnoreCase)
            .Replace(" Watch", " Watch", StringComparison.OrdinalIgnoreCase)
            .Replace(" Statement", " Stmt", StringComparison.OrdinalIgnoreCase);
    }

    private static void EnsureWindowClassRegistered()
    {
        if (_classAtom != 0) return;

        const uint CS_DBLCLKS = 0x0008;
        const int IDC_HAND = 32649;
        var wc = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            style = CS_DBLCLKS,
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(StaticWndProc),
            hInstance = GetModuleHandle(null),
            hCursor = LoadCursor(IntPtr.Zero, new IntPtr(IDC_HAND)),
            hbrBackground = IntPtr.Zero,
            lpszClassName = WindowClassName,
        };
        _classAtom = RegisterClassExW(ref wc);
    }

    private void EnsureSurface(IntPtr taskbar, int screenX, int screenY, int width, int height, bool forceRecreate = false)
    {
        const uint GW_OWNER = 4;
        GetWindowBand(taskbar, out var curTbBand);

        if (!forceRecreate && _hwnd != IntPtr.Zero && IsWindow(_hwnd) && _trackedTaskbar == taskbar)
        {
            // At fresh boot, Shell_TrayWnd starts in ZBID_IMMERSIVE_MOGO (band 6) for ~3s, causing initial
            // owner attachment from ZBID_DESKTOP (band 1) to fall back to owner=0x0. As soon as Shell_TrayWnd
            // settles into band 1, seamlessly recreate _hwnd so it acquires owner=taskbar + WS_EX_TOPMOST.
            var curOwner = GetWindow(_hwnd, GW_OWNER);
            if (curTbBand != 1 || curOwner == taskbar)
                return;
        }

        _lastRecreateTick = Environment.TickCount64;
        EnsureWindowClassRegistered();

        const int WS_POPUP = unchecked((int)0x80000000);
        const int WS_VISIBLE = 0x10000000;
        const int WS_EX_TOPMOST = 0x00000008;
        const int WS_EX_TOOLWINDOW = 0x00000080;
        const int WS_EX_LAYERED = 0x00080000;

        // Top-level topmost layered popup owned by Shell_TrayWnd (WS_POPUP + hWndParent = taskbar sets GWLP_HWNDPARENT
        // owner, NOT WS_CHILD SetParent). Being a top-level popup avoids Shell_TrayWnd's XAML island compositing over
        // child HWNDs, while owning by Shell_TrayWnd makes win32k carry _hwnd into ZBID_IMMERSIVE_MOGO (band 6)
        // alongside Shell_TrayWnd whenever the Start Menu or Search opens.
        var hInst = GetModuleHandle(null);
        IntPtr hwnd;
        var prevDpiCtx = SetThreadDpiAwarenessContext(new IntPtr(-4)); // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
        try
        {
            hwnd = CreateWindowExW(
                WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_LAYERED,
                WindowClassName,
                "BeaconFix Taskbar Weather",
                WS_POPUP | WS_VISIBLE,
                screenX, screenY, width, height,
                taskbar, IntPtr.Zero, hInst, IntPtr.Zero);
            if (hwnd == IntPtr.Zero)
            {
                hwnd = CreateWindowExW(
                    WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_LAYERED,
                    WindowClassName,
                    "BeaconFix Taskbar Weather",
                    WS_POPUP | WS_VISIBLE,
                    screenX, screenY, width, height,
                    IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);
            }
        }
        finally
        {
            if (prevDpiCtx != IntPtr.Zero)
                SetThreadDpiAwarenessContext(prevDpiCtx);
        }

        if (hwnd == IntPtr.Zero) return;

        var oldHwnd = _hwnd;
        var prevTrackedTaskbar = _trackedTaskbar;

        _hwnd = hwnd;
        _trackedTaskbar = taskbar;
        _surfaceDpi = _dpi;
        _pushedBmpW = 0;
        _pushedBmpH = 0;
        _pushedDpi = 0;
        _trackingMouseLeave = false;
        Instances[hwnd] = this;

        _bmpW = width;
        _bmpH = height;
        _lastPosX = screenX;
        _lastPosY = screenY;
        var ulwOk = PushLayeredFrame(screenX, screenY);

        GetWindowBand(hwnd, out var myBand);
        const uint SWP_NOACTIVATE = 0x0010;
        const uint SWP_SHOWWINDOW = 0x0040;
        const uint SWP_NOOWNERZORDER = 0x0200;
        var insertAfter = myBand == 1 ? new IntPtr(-1) : IntPtr.Zero;
        SetWindowPos(hwnd, insertAfter, screenX, screenY, width, height,
            SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOOWNERZORDER);
        _visible = true;
        _loggedPlacement = false;

        // Destroy the previous surface AFTER the new ULW frame is live on screen so swaps have zero flicker.
        if (oldHwnd != IntPtr.Zero && oldHwnd != hwnd)
        {
            Instances.Remove(oldHwnd);
            try { DestroyWindow(oldHwnd); } catch { }
        }

        if (prevTrackedTaskbar != taskbar || _locHook == IntPtr.Zero)
            ReinstallLocationHook(taskbar);

        try
        {
            var exAfter = GetWindowLong(hwnd, -20);
            var owner = GetWindow(hwnd, GW_OWNER);
            GetWindowBand(taskbar, out var tbBand);
            _lastLoggedMyBand = myBand;
            _lastLoggedTbBand = tbBand;
            GetWindowRect(hwnd, out var actualRect);
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "beaconfix-app.log"),
                $"{DateTimeOffset.Now:O} TaskbarWeatherWidget surface created (owned-ulw): ulw={ulwOk} ex=0x{exAfter:X8} owner=0x{owner.ToInt64():X} myBand={myBand} tbBand={tbBand} rect=({actualRect.Left},{actualRect.Top},{actualRect.Right},{actualRect.Bottom}){Environment.NewLine}");
        }
        catch { /* diagnostics */ }
    }

    private void DestroySurface()
    {
        _visible = false;
        _hovered = false;
        _trackingMouseLeave = false;
        _hoverShowTimer.Stop();
        _hoverCard.Dismiss();
        _hasRenderedFrame = false;
        _pushedBmpW = 0;
        _pushedBmpH = 0;
        _pushedDpi = 0;
        _surfaceDpi = 0;
        _lastPosX = int.MinValue;
        _lastPosY = int.MinValue;

        if (_hwnd != IntPtr.Zero)
        {
            var h = _hwnd;
            _hwnd = IntPtr.Zero;
            _trackedTaskbar = IntPtr.Zero;
            Instances.Remove(h);
            try { DestroyWindow(h); } catch { }
        }
    }

    private void HideSurface()
    {
        _hoverShowTimer.Stop();
        _hoverCard.Dismiss();
        if (_hwnd != IntPtr.Zero && _visible)
        {
            const int SW_HIDE = 0;
            ShowWindow(_hwnd, SW_HIDE);
            _visible = false;
        }
    }

    private void RenderAndPush()
    {
        if (_hwnd == IntPtr.Zero || _bmpW <= 0 || _bmpH <= 0) return;
        PushLayeredFrame(_lastPillScreenPhys.Left, _lastPillScreenPhys.Top);
    }

    private bool PushLayeredFrame(int screenX, int screenY)
    {
        if (_hwnd == IntPtr.Zero || _bmpW <= 0 || _bmpH <= 0) return false;

        var dipW = _bmpW / _scale;
        var dipH = _bmpH / _scale;
        ApplyRootDpiAndInvalidateIfNeeded(_scale);
        _pillBorder.Width = dipW;
        _pillBorder.Height = dipH;
        _pillBorder.Measure(new Size(dipW, dipH));
        _pillBorder.Arrange(new Rect(0, 0, dipW, dipH));
        _pillBorder.UpdateLayout();

        var rtb = new RenderTargetBitmap(_bmpW, _bmpH, _dpi, _dpi, PixelFormats.Pbgra32);
        rtb.Render(_pillBorder);

        var stride = _bmpW * 4;
        var pixels = new byte[stride * _bmpH];
        rtb.CopyPixels(pixels, stride, 0);

        var bmi = new BITMAPINFO
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFO>(),
            biWidth = _bmpW,
            biHeight = -_bmpH, // top-down premultiplied BGRA DIB
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0, // BI_RGB
        };

        var screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return false;
        var memDc = IntPtr.Zero;
        var dib = IntPtr.Zero;
        var oldObj = IntPtr.Zero;
        try
        {
            memDc = CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero) return false;

            dib = CreateDIBSection(screenDc, ref bmi, 0, out var bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero || bits == IntPtr.Zero) return false;

            Marshal.Copy(pixels, 0, bits, pixels.Length);
            oldObj = SelectObject(memDc, dib);

            var ptDst = new POINT { X = screenX, Y = screenY };
            var sz = new SIZE { Width = _bmpW, Height = _bmpH };
            var ptSrc = new POINT { X = 0, Y = 0 };
            var blend = new BLENDFUNCTION
            {
                BlendOp = 0, // AC_SRC_OVER
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = 1, // AC_SRC_ALPHA
            };
            const uint ULW_ALPHA = 0x00000002;
            var ok = UpdateLayeredWindow(_hwnd, screenDc, ref ptDst, ref sz, memDc, ref ptSrc, 0, ref blend, ULW_ALPHA);
            if (ok)
            {
                _hasRenderedFrame = true;
                _pushedBmpW = _bmpW;
                _pushedBmpH = _bmpH;
                _pushedDpi = _dpi;
                _lastPosX = screenX;
                _lastPosY = screenY;
            }
            return ok;
        }
        finally
        {
            if (memDc != IntPtr.Zero && oldObj != IntPtr.Zero)
                SelectObject(memDc, oldObj);
            if (dib != IntPtr.Zero)
                DeleteObject(dib);
            if (memDc != IntPtr.Zero)
                DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static IntPtr DispatchWndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (Instances.TryGetValue(hwnd, out var instance))
            return instance.InstanceWndProc(hwnd, msg, wParam, lParam);
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private IntPtr InstanceWndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        const uint WM_ERASEBKGND = 0x0014;
        const uint WM_MOUSEACTIVATE = 0x0021;
        const uint WM_MOUSEMOVE = 0x0200;
        const uint WM_LBUTTONDOWN = 0x0201;
        const uint WM_LBUTTONUP = 0x0202;
        const uint WM_LBUTTONDBLCLK = 0x0203;
        const uint WM_RBUTTONUP = 0x0205;
        const uint WM_MBUTTONDOWN = 0x0207;
        const uint WM_MOUSEWHEEL = 0x020A;
        const uint WM_MOUSELEAVE = 0x02A3;
        const uint WM_SETTINGCHANGE = 0x001A;
        const uint WM_DISPLAYCHANGE = 0x007E;
        const uint WM_DPICHANGED = 0x02E0;
        const int MA_ACTIVATE = 1;

        switch (msg)
        {
            case WM_ERASEBKGND:
                return new IntPtr(1);

            case WM_MOUSEACTIVATE:
                // Record whether the flyout was already open right before Windows transfers activation to this HWND.
                if (_flyout.IsVisible || Environment.TickCount64 - _flyout.LastClosedTick < 320)
                    _suppressNextButtonUp = true;
                return new IntPtr(MA_ACTIVATE);

            case WM_MOUSEMOVE:
            {
                if (!_trackingMouseLeave)
                {
                    var tme = new TRACKMOUSEEVENT
                    {
                        cbSize = (uint)Marshal.SizeOf<TRACKMOUSEEVENT>(),
                        dwFlags = 0x00000002, // TME_LEAVE
                        hwndTrack = hwnd,
                    };
                    if (TrackMouseEvent(ref tme))
                        _trackingMouseLeave = true;
                }
                if (!_hovered)
                {
                    _hovered = true;
                    _dispatcher.BeginInvoke(() =>
                    {
                        UpdatePillColors();
                        RenderAndPush();
                        if (_settings.WidgetShowHoverSummary && !_flyout.IsVisible)
                        {
                            _hoverShowTimer.Stop();
                            _hoverShowTimer.Start();
                        }
                    });
                }
                return IntPtr.Zero;
            }

            case WM_MOUSELEAVE:
            {
                _trackingMouseLeave = false;
                if (_hovered)
                {
                    _hovered = false;
                    _lastCycleTick = Environment.TickCount64;
                    _dispatcher.BeginInvoke(() =>
                    {
                        _hoverShowTimer.Stop();
                        _hoverCard.Dismiss();
                        UpdatePillColors();
                        RenderAndPush();
                    });
                }
                return IntPtr.Zero;
            }

            case WM_LBUTTONDOWN:
            case WM_LBUTTONDBLCLK:
            {
                SetCapture(hwnd);
                _dispatcher.BeginInvoke(() =>
                {
                    _hoverShowTimer.Stop();
                    _hoverCard.Dismiss();
                    if (_flyout.IsVisible || Environment.TickCount64 - _flyout.LastClosedTick < 320)
                        _flyout.Dismiss();
                });
                if (_flyout.IsVisible || Environment.TickCount64 - _flyout.LastClosedTick < 320)
                {
                    _suppressNextButtonUp = true;
                }
                return IntPtr.Zero;
            }

            case WM_LBUTTONUP:
            {
                ReleaseCapture();
                var suppress = _suppressNextButtonUp;
                _suppressNextButtonUp = false;
                if (!suppress)
                    _dispatcher.BeginInvoke(ShowFlyoutExplicit);
                return IntPtr.Zero;
            }

            case WM_RBUTTONUP:
                _dispatcher.BeginInvoke(() =>
                {
                    _hoverShowTimer.Stop();
                    _hoverCard.Dismiss();
                    _flyout.Dismiss();
                    _contextMenu.Show(Forms.Cursor.Position);
                });
                return IntPtr.Zero;

            case WM_MBUTTONDOWN:
                _dispatcher.BeginInvoke(async () => await _refreshAsync());
                return IntPtr.Zero;

            case WM_MOUSEWHEEL:
            {
                if (_settings.WidgetScrollWheelCycle && WidgetViewCycle.CountEnabled(_settings.WidgetCycleViewsMask) >= 2)
                {
                    var wheelDelta = unchecked((short)((wParam.ToInt64() >> 16) & 0xFFFF));
                    if (wheelDelta != 0)
                    {
                        var step = wheelDelta > 0 ? -1 : 1;
                        _dispatcher.BeginInvoke(() => CycleRightView(step));
                        return IntPtr.Zero;
                    }
                }
                break;
            }

            case WM_SETTINGCHANGE:
            case WM_DISPLAYCHANGE:
                _dispatcher.BeginInvoke(HandleRescaleEvent, DispatcherPriority.Background);
                break;

            case WM_DPICHANGED:
                _dispatcher.BeginInvoke(HandleRescaleEvent, DispatcherPriority.Send);
                return IntPtr.Zero;
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private void InstallWinEventHooks()
    {
        try
        {
            const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
            const uint EVENT_OBJECT_CLOAKED = 0x8017;
            const uint EVENT_OBJECT_UNCLOAKED = 0x8018;
            const uint WINEVENT_OUTOFCONTEXT = 0x0000;
            const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

            if (_fgHook == IntPtr.Zero)
            {
                _fgHook = SetWinEventHook(
                    EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND,
                    IntPtr.Zero, _winEventProc, 0, 0,
                    WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            }

            if (_cloakHook == IntPtr.Zero)
            {
                _cloakHook = SetWinEventHook(
                    EVENT_OBJECT_CLOAKED, EVENT_OBJECT_UNCLOAKED,
                    IntPtr.Zero, _winEventProc, 0, 0,
                    WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            }

            var taskbar = FindWindow("Shell_TrayWnd", null);
            if (taskbar != IntPtr.Zero && _locHook == IntPtr.Zero)
                ReinstallLocationHook(taskbar);
        }
        catch
        {
            // Timer fallback keeps placement accurate if hooks are unavailable.
        }
    }

    private void ReinstallLocationHook(IntPtr taskbar)
    {
        try
        {
            if (_locHook != IntPtr.Zero)
            {
                UnhookWinEvent(_locHook);
                _locHook = IntPtr.Zero;
            }
            const uint EVENT_OBJECT_REORDER = 0x8004;
            const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
            const uint WINEVENT_OUTOFCONTEXT = 0x0000;
            const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
            var tid = GetWindowThreadProcessId(taskbar, out var pid);
            if (tid != 0)
            {
                _locHook = SetWinEventHook(
                    EVENT_OBJECT_REORDER, EVENT_OBJECT_LOCATIONCHANGE,
                    IntPtr.Zero, _winEventProc, pid, tid,
                    WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            }
        }
        catch { }
    }

    private void OnWinEvent(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
        if (!_enabled || _disposed) return;
        if (eventType is 0x8017 or 0x8018 && idObject != 0) return;
        if (eventType is 0x8004 or 0x800B)
            _lastTaskbarEventTick = Environment.TickCount64;
        _dispatcher.BeginInvoke(RepositionAndZOrder, DispatcherPriority.Background);
    }

    private void RepositionAndZOrder()
    {
        if (!_enabled || _disposed) return;

        var taskbar = FindWindow("Shell_TrayWnd", null);
        if (taskbar == IntPtr.Zero || !IsWindowVisible(taskbar) || !GetWindowRect(taskbar, out var tb))
        {
            HideSurface();
            return;
        }

        var mon = GetMonitorBounds(taskbar);
        var tbWidth = tb.Right - tb.Left;
        var tbHeight = tb.Bottom - tb.Top;
        if (tbWidth < 80 || tbHeight < 24)
        {
            HideSurface();
            return;
        }

        var autoHidden = (tb.Top >= mon.Monitor.Bottom - 6 && tbHeight > 12) ||
                         (tb.Bottom <= mon.Monitor.Top + 6 && tbHeight > 12);
        var fullscreen = !autoHidden && IsMonitorCoveredByFullscreenApp(mon.Handle, mon.Monitor, taskbar);
        if (fullscreen != _hiddenForFullscreen)
        {
            _hiddenForFullscreen = fullscreen;
            if (fullscreen)
            {
                _flyout.Dismiss();
            }
            else
            {
                try
                {
                    File.AppendAllText(Path.Combine(Path.GetTempPath(), "beaconfix-app.log"),
                        $"{DateTimeOffset.Now:O} TaskbarWeatherWidget fullscreen ended: restoring pill{Environment.NewLine}");
                }
                catch { /* diagnostics */ }
            }
        }
        if (autoHidden || fullscreen)
        {
            HideSurface();
            return;
        }

        var rawDpi = GetEffectiveTaskbarDpi(taskbar, mon.Handle);
        var horizontalTaskbar = tbWidth >= tbHeight;
        var rawScale = rawDpi / 96.0;
        var scale = horizontalTaskbar
            ? Math.Clamp(Math.Min(rawScale, tbHeight / 44.0), 0.75, 4.0)
            : Math.Clamp(rawScale, 0.75, 4.0);
        var dpi = (uint)Math.Max(72, Math.Round(scale * 96.0));

        var maxPhysH = Math.Max(20, tbHeight - (int)Math.Round(6 * scale));
        var minPhysH = Math.Min(maxPhysH, (int)Math.Round(28 * scale));
        var pillPhysH = Math.Clamp((int)Math.Round(PillDipHeight * scale), minPhysH, maxPhysH);

        int pillPhysW;
        int screenPhysX;
        int screenPhysY;
        if (horizontalTaskbar)
        {
            screenPhysY = tb.Top + (tbHeight - pillPhysH) / 2;
            var isCentered = IsTaskbarCentered();
            int? trayLeftPhys = null;
            if (!isCentered)
            {
                var tray = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
                if (tray != IntPtr.Zero && GetWindowRect(tray, out var trayRect))
                    trayLeftPhys = trayRect.Left;
            }

            TriggerTaskbarBarrierProbeIfNeeded(taskbar, tb, scale, isCentered, trayLeftPhys);

            var slot = TaskbarWidgetLayout.ComputeHorizontalSlot(
                tb.Left,
                tb.Right,
                scale,
                isCentered,
                _cachedStartLeftPhys,
                trayLeftPhys,
                _cachedRightmostTaskRightPhys,
                MaxPillDipWidth);

            var (chosenTier, pillDipW) = TaskbarWidgetLayout.SelectTier(
                slot.AvailableDipWidth,
                _eventColumnAvailable,
                _activeLayoutTier,
                tier => MeasureTierDipWidth(tier, scale, pillPhysH / scale, slot.AvailableDipWidth));

            if (chosenTier == WidgetLayoutTier.Hidden)
            {
                if (_activeLayoutTier != WidgetLayoutTier.Hidden)
                {
                    _activeLayoutTier = WidgetLayoutTier.Hidden;
                    _lastAvailableDipW = slot.AvailableDipWidth;
                }
                HideSurface();
                return;
            }

            if (chosenTier != _activeLayoutTier)
            {
                var prevCompact = _activeLayoutTier is WidgetLayoutTier.CompactFull or WidgetLayoutTier.CompactNoEvent;
                var nextCompact = chosenTier is WidgetLayoutTier.CompactFull or WidgetLayoutTier.CompactNoEvent;
                _activeLayoutTier = chosenTier;
                _hasRenderedFrame = false;
                _loggedPlacement = false;
                if (prevCompact != nextCompact && _lastSnapshot is not null)
                {
                    UpdateConditionLine();
                    UpdateLocationView(_lastSnapshot);
                }
            }
            _lastAvailableDipW = slot.AvailableDipWidth;
            ApplyLayoutTier(chosenTier, slot.AvailableDipWidth);

            var slotSpanPhys = Math.Max(1, slot.SlotRightPhys - slot.SlotLeftPhys);
            pillPhysW = Math.Clamp((int)Math.Round(pillDipW * scale), 1, slotSpanPhys);
            screenPhysX = slot.AnchoredRight ? (slot.SlotRightPhys - pillPhysW) : slot.SlotLeftPhys;
        }
        else
        {
            var vertTier = _eventColumnAvailable ? WidgetLayoutTier.Full : WidgetLayoutTier.NoEvent;
            if (vertTier != _activeLayoutTier)
            {
                _activeLayoutTier = vertTier;
                _hasRenderedFrame = false;
                _loggedPlacement = false;
            }
            var availVertDip = Math.Max(MinPillDipWidth, tbWidth / scale);
            _lastAvailableDipW = availVertDip;
            var pillDipW = MeasureTierDipWidth(vertTier, scale, pillPhysH / scale, availVertDip);
            ApplyLayoutTier(vertTier, availVertDip);
            pillPhysW = Math.Min((int)Math.Round(pillDipW * scale), Math.Max(60, tbWidth - (int)Math.Round(8 * scale)));
            screenPhysX = tb.Left + (tbWidth - pillPhysW) / 2;
            screenPhysY = tb.Bottom - pillPhysH - (int)Math.Round(8 * scale);
        }

        _lastWorkPhys = mon.Work;
        _lastPillScreenPhys = new RECT
        {
            Left = screenPhysX,
            Top = screenPhysY,
            Right = screenPhysX + pillPhysW,
            Bottom = screenPhysY + pillPhysH,
        };
        _lastPillDipRect = new Rect(screenPhysX / scale, screenPhysY / scale, pillPhysW / scale, pillPhysH / scale);
        _lastWorkAreaDip = new Rect(
            mon.Work.Left / scale,
            mon.Work.Top / scale,
            Math.Max(320, (mon.Work.Right - mon.Work.Left) / scale),
            Math.Max(240, (mon.Work.Bottom - mon.Work.Top) / scale));

        var dpiChangedOnSurface = _hwnd != IntPtr.Zero && _surfaceDpi != 0 && _surfaceDpi != dpi;
        _dpi = dpi;
        _scale = scale;
        _bmpW = pillPhysW;
        _bmpH = pillPhysH;

        EnsureSurface(taskbar, screenPhysX, screenPhysY, pillPhysW, pillPhysH, forceRecreate: dpiChangedOnSurface);
        if (_hwnd == IntPtr.Zero) return;

        var haveLiveRect = GetWindowRect(_hwnd, out var liveRect);
        var liveW = haveLiveRect ? (liveRect.Right - liveRect.Left) : 0;
        var liveH = haveLiveRect ? (liveRect.Bottom - liveRect.Top) : 0;

        var sizeOrDpiChanged = !_hasRenderedFrame ||
                               _pushedDpi != dpi ||
                               _pushedBmpW != pillPhysW ||
                               _pushedBmpH != pillPhysH ||
                               (haveLiveRect && (liveW != pillPhysW || liveH != pillPhysH));
        var posChanged = _lastPosX != screenPhysX ||
                         _lastPosY != screenPhysY ||
                         (haveLiveRect && (liveRect.Left != screenPhysX || liveRect.Top != screenPhysY));

        if (sizeOrDpiChanged)
        {
            PushLayeredFrame(screenPhysX, screenPhysY);
        }

        var needsShowOrMove = !_visible || posChanged || sizeOrDpiChanged;
        var needsRaiseAboveTaskbar = needsShowOrMove || !IsAboveWindow(_hwnd, taskbar);
        if (needsRaiseAboveTaskbar)
        {
            const uint GW_HWNDPREV = 3;
            const uint SWP_NOSIZE = 0x0001;
            const uint SWP_NOMOVE = 0x0002;
            const uint SWP_NOACTIVATE = 0x0010;
            const uint SWP_SHOWWINDOW = 0x0040;
            const uint SWP_NOOWNERZORDER = 0x0200;

            GetWindowBand(_hwnd, out var myBandNow);
            GetWindowBand(taskbar, out var tbBandNow);

            var flags = SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOOWNERZORDER;
            if (!needsShowOrMove)
                flags |= SWP_NOMOVE | SWP_NOSIZE;

            if (myBandNow == 1)
            {
                // In ZBID_DESKTOP (band 1), HWND_TOPMOST (-1) places _hwnd at the top of the topmost group.
                SetWindowPos(_hwnd, new IntPtr(-1), screenPhysX, screenPhysY, pillPhysW, pillPhysH, flags);

                // Round-tripping through ZBID_IMMERSIVE_MOGO (band 6 -> band 1) strips WS_EX_TOPMOST on _hwnd,
                // and Windows denies SetWindowPos(HWND_TOPMOST) from non-foreground processes. Recreating via
                // CreateWindowExW(WS_EX_TOPMOST, ..., taskbar) unconditionally restores WS_EX_TOPMOST + owner.
                if (tbBandNow == 1 && !IsAboveWindow(_hwnd, taskbar) &&
                    Environment.TickCount64 - _lastRecreateTick >= 600)
                {
                    EnsureSurface(taskbar, screenPhysX, screenPhysY, pillPhysW, pillPhysH, forceRecreate: true);
                }
            }
            else
            {
                // Outside ZBID_DESKTOP (e.g. ZBID_IMMERSIVE_MOGO = band 6 when Start Menu is open),
                // HWND_TOPMOST (-1) fails with ERROR_INVALID_PARAMETER. Use HWND_TOP (0), and if a foreground
                // immersive window (StartMenuExperienceHost) blocks HWND_TOP, insert right below the window
                // immediately above Shell_TrayWnd so _hwnd sits directly above Shell_TrayWnd without stealing top.
                SetWindowPos(_hwnd, IntPtr.Zero, screenPhysX, screenPhysY, pillPhysW, pillPhysH, flags);

                if (!IsAboveWindow(_hwnd, taskbar))
                {
                    var prevAboveTb = GetWindow(taskbar, GW_HWNDPREV);
                    if (prevAboveTb != IntPtr.Zero && prevAboveTb != _hwnd &&
                        GetWindowBand(prevAboveTb, out var prevBand) && prevBand == myBandNow)
                    {
                        SetWindowPos(_hwnd, prevAboveTb, screenPhysX, screenPhysY, pillPhysW, pillPhysH, flags);
                    }
                }

                if (!IsAboveWindow(_hwnd, taskbar))
                {
                    SetWindowPos(_hwnd, IntPtr.Zero, screenPhysX, screenPhysY, pillPhysW, pillPhysH, flags & ~SWP_NOOWNERZORDER);
                }
            }

            _lastPosX = screenPhysX;
            _lastPosY = screenPhysY;
            _visible = true;
        }

        if (!_loggedPlacement)
        {
            _loggedPlacement = true;
            try
            {
                var above = IsAboveWindow(_hwnd, taskbar);
                var barrierX = (_cachedStartLeftPhys ?? _cachedRightmostTaskRightPhys)?.ToString(CultureInfo.InvariantCulture) ?? "none";
                File.AppendAllText(Path.Combine(Path.GetTempPath(), "beaconfix-app.log"),
                    $"{DateTimeOffset.Now:O} TaskbarWeatherWidget attached (owned-ulw): aboveTb={above} tb=({tb.Left},{tb.Top},{tb.Right},{tb.Bottom}) dpi={dpi} pos=({screenPhysX},{screenPhysY},{pillPhysW}x{pillPhysH}) tier={_activeLayoutTier} availDip={_lastAvailableDipW:0.#} barrierX={barrierX}{Environment.NewLine}");
            }
            catch { /* diagnostics */ }
        }
        else if (GetWindowBand(taskbar, out var curTbBand) && GetWindowBand(_hwnd, out var curMyBand) &&
                 (curTbBand != _lastLoggedTbBand || curMyBand != _lastLoggedMyBand))
        {
            _lastLoggedTbBand = curTbBand;
            _lastLoggedMyBand = curMyBand;
            try
            {
                const uint GW_OWNER = 4;
                var above = IsAboveWindow(_hwnd, taskbar);
                var ex = GetWindowLong(_hwnd, -20);
                var own = GetWindow(_hwnd, GW_OWNER);
                File.AppendAllText(Path.Combine(Path.GetTempPath(), "beaconfix-app.log"),
                    $"{DateTimeOffset.Now:O} TaskbarWeatherWidget band shift: myBand={curMyBand} tbBand={curTbBand} aboveTb={above} ex=0x{ex:X8} owner=0x{own.ToInt64():X}{Environment.NewLine}");
            }
            catch { /* diagnostics */ }
        }
    }

    private static bool IsAboveWindow(IntPtr targetHwnd, IntPtr referenceHwnd)
    {
        const uint GW_HWNDPREV = 3;
        var cur = GetWindow(referenceHwnd, GW_HWNDPREV);
        for (var i = 0; i < 256 && cur != IntPtr.Zero; i++)
        {
            if (cur == targetHwnd) return true;
            cur = GetWindow(cur, GW_HWNDPREV);
        }
        return false;
    }

    private bool IsMonitorCoveredByFullscreenApp(IntPtr hMonitor, RECT monitorRect, IntPtr taskbar)
    {
        const uint MONITOR_DEFAULTTONEAREST = 2;
        const int GWL_STYLE = -16;
        const int GWL_EXSTYLE = -20;
        const int WS_CAPTION = 0x00C00000;
        const int WS_THICKFRAME = 0x00040000;
        const int WS_EX_TOOLWINDOW = 0x00000080;
        const int WS_EX_TRANSPARENT = 0x00000020;
        const uint GW_HWNDNEXT = 2;

        var fg = GetForegroundWindow();
        var flyHwnd = new WindowInteropHelper(_flyout).Handle;
        var hoverHwnd = new WindowInteropHelper(_hoverCard).Handle;

        var fgIsShellOrOwn = fg == IntPtr.Zero ||
                             fg == _hwnd ||
                             fg == taskbar ||
                             (flyHwnd != IntPtr.Zero && fg == flyHwnd) ||
                             (hoverHwnd != IntPtr.Zero && fg == hoverHwnd);

        var fgClass = fg != IntPtr.Zero ? GetClassNameOf(fg) : "";
        if (!fgIsShellOrOwn)
        {
            if (IsShellWindowClass(fgClass) || IsShellExperienceWindow(fg, fgClass))
                fgIsShellOrOwn = true;
        }

        var qunsState = 0;
        try
        {
            if (SHQueryUserNotificationState(out var q) == 0)
                qunsState = q;
        }
        catch { }

        var taskbarAutoHide = IsTaskbarAutoHide();
        var fgOnThisMonitor = false;
        var fgMatchesFullscreen = false;
        var fgRect = new RECT();

        if (!fgIsShellOrOwn && fg != IntPtr.Zero)
        {
            var fgMon = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
            fgOnThisMonitor = hMonitor == IntPtr.Zero || fgMon == hMonitor;
            if (fgOnThisMonitor && TryGetWindowBoundsForFullscreen(fg, out fgRect))
            {
                var fgStyle = GetWindowLong(fg, GWL_STYLE);
                var fgEx = GetWindowLong(fg, GWL_EXSTYLE);
                var fgInfo = new FullscreenWindowInfo(
                    IsVisible: IsWindowVisible(fg),
                    IsMinimized: IsIconic(fg),
                    IsCloaked: IsWindowCloaked(fg),
                    IsOwnOrShell: false,
                    IsClickThroughOverlay: (fgEx & WS_EX_TRANSPARENT) != 0,
                    IsMaximized: IsZoomed(fg),
                    HasCaptionAndThickFrame: (fgStyle & (WS_CAPTION | WS_THICKFRAME)) == (WS_CAPTION | WS_THICKFRAME),
                    Left: fgRect.Left,
                    Top: fgRect.Top,
                    Right: fgRect.Right,
                    Bottom: fgRect.Bottom);
                fgMatchesFullscreen = TaskbarWidgetLayout.IsFullscreenAppWindow(
                    fgInfo, monitorRect.Left, monitorRect.Top, monitorRect.Right, monitorRect.Bottom, taskbarAutoHide);
            }
        }

        var occludedByBackground = false;
        var matchedHwnd = fgMatchesFullscreen ? fg : IntPtr.Zero;
        var matchedRect = fgRect;
        var matchedClass = fgClass;

        if (!fgIsShellOrOwn && !fgMatchesFullscreen)
        {
            var cur = GetTopWindow(IntPtr.Zero);
            for (var i = 0; i < 48 && cur != IntPtr.Zero; i++, cur = GetWindow(cur, GW_HWNDNEXT))
            {
                if (cur == _hwnd || cur == taskbar || (flyHwnd != IntPtr.Zero && cur == flyHwnd) || (hoverHwnd != IntPtr.Zero && cur == hoverHwnd))
                    continue;
                if (!IsWindowVisible(cur) || IsIconic(cur) || IsWindowCloaked(cur))
                    continue;

                var cls = GetClassNameOf(cur);
                if (IsShellWindowClass(cls) || IsShellExperienceWindow(cur, cls))
                    continue;

                var ex = GetWindowLong(cur, GWL_EXSTYLE);
                if ((ex & WS_EX_TRANSPARENT) != 0 || (ex & WS_EX_TOOLWINDOW) != 0)
                    continue;

                var curMon = MonitorFromWindow(cur, MONITOR_DEFAULTTONEAREST);
                if (hMonitor != IntPtr.Zero && curMon != hMonitor)
                    continue;

                if (!TryGetWindowBoundsForFullscreen(cur, out var r))
                    continue;
                if (r.Right - r.Left < 200 || r.Bottom - r.Top < 200)
                    continue;

                var st = GetWindowLong(cur, GWL_STYLE);
                var info = new FullscreenWindowInfo(
                    IsVisible: true,
                    IsMinimized: false,
                    IsCloaked: false,
                    IsOwnOrShell: false,
                    IsClickThroughOverlay: false,
                    IsMaximized: IsZoomed(cur),
                    HasCaptionAndThickFrame: (st & (WS_CAPTION | WS_THICKFRAME)) == (WS_CAPTION | WS_THICKFRAME),
                    Left: r.Left,
                    Top: r.Top,
                    Right: r.Right,
                    Bottom: r.Bottom);
                if (TaskbarWidgetLayout.IsFullscreenAppWindow(
                        info, monitorRect.Left, monitorRect.Top, monitorRect.Right, monitorRect.Bottom, taskbarAutoHide))
                {
                    occludedByBackground = true;
                    matchedHwnd = cur;
                    matchedRect = r;
                    matchedClass = cls;
                }
                break;
            }
        }

        var shouldHide = TaskbarWidgetLayout.ShouldHideForFullscreen(
            fgIsShellOrOwn,
            fgOnThisMonitor,
            qunsState,
            fgMatchesFullscreen,
            occludedByBackground);

        if (shouldHide && !_hiddenForFullscreen)
        {
            var target = matchedHwnd != IntPtr.Zero ? matchedHwnd : fg;
            var procName = GetProcessNameSafe(target);
            try
            {
                File.AppendAllText(Path.Combine(Path.GetTempPath(), "beaconfix-app.log"),
                    $"{DateTimeOffset.Now:O} TaskbarWeatherWidget fullscreen detected: proc={procName} cls={matchedClass} quns={qunsState} rect=({matchedRect.Left},{matchedRect.Top},{matchedRect.Right},{matchedRect.Bottom}) bg={occludedByBackground}{Environment.NewLine}");
            }
            catch { /* diagnostics */ }
        }

        return shouldHide;
    }

    private static bool IsShellWindowClass(string cls) =>
        cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or
            "XamlExplorerHostIslandWindow" or "Xaml_WindowedPopupClass" or
            "ForegroundStaging" or "Shell_InputSwitchTopLevelWindow" or "TopLevelWindowForOverflowXamlIsland" or
            "Windows.UI.Input.InputSite.WindowClass";

    private static bool IsWindowCloaked(IntPtr hwnd)
    {
        const int DWMWA_CLOAKED = 14;
        return DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0;
    }

    private static bool TryGetWindowBoundsForFullscreen(IntPtr hwnd, out RECT rect)
    {
        const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT dwmRect, Marshal.SizeOf<RECT>()) == 0 &&
            dwmRect.Right > dwmRect.Left && dwmRect.Bottom > dwmRect.Top)
        {
            rect = dwmRect;
            return true;
        }
        return GetWindowRect(hwnd, out rect);
    }

    private static bool IsTaskbarAutoHide()
    {
        try
        {
            const uint ABM_GETSTATE = 0x00000004;
            const int ABS_AUTOHIDE = 0x00000001;
            var data = new APPBARDATA { cbSize = (uint)Marshal.SizeOf<APPBARDATA>() };
            var state = SHAppBarMessage(ABM_GETSTATE, ref data);
            return ((int)state & ABS_AUTOHIDE) != 0;
        }
        catch
        {
            return false;
        }
    }

    private static string GetProcessNameSafe(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return "none";
        try
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0) return "unknown";
            using var proc = System.Diagnostics.Process.GetProcessById((int)pid);
            return proc.ProcessName;
        }
        catch
        {
            return "unknown";
        }
    }

    private bool IsShellExperienceWindow(IntPtr fg, string cls)
    {
        if (fg == _cachedFgHwnd)
            return _cachedFgIsShell;

        var isShell = IsShellProcessWindow(fg);
        if (!isShell && cls == "ApplicationFrameWindow")
        {
            var childCore = FindWindowEx(fg, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null);
            if (childCore != IntPtr.Zero)
                isShell = IsShellProcessWindow(childCore);
        }

        _cachedFgHwnd = fg;
        _cachedFgIsShell = isShell;
        return isShell;
    }

    private static bool IsShellProcessWindow(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0) return false;
        try
        {
            using var proc = System.Diagnostics.Process.GetProcessById((int)pid);
            var name = proc.ProcessName;
            return name.Equals("explorer", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("SearchHost", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("SearchApp", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("ShellExperienceHost", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Widgets", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("WidgetService", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("LockApp", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("TextInputHost", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("ScreenClippingHost", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("SnippingTool", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsTaskbarCentered()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            if (key?.GetValue("TaskbarAl") is int align)
                return align != 0;
        }
        catch { /* default Windows 11 is centered */ }
        return true;
    }

    private void ApplyTaskbarTheme()
    {
        _lightTheme = false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("SystemUsesLightTheme") is int v)
                _lightTheme = v != 0;
        }
        catch { /* dark default */ }
        UpdatePillColors();
    }

    private void ApplyRootDpiAndInvalidateIfNeeded(double scale)
    {
        VisualTreeHelper.SetRootDpi(_pillBorder, new DpiScale(scale, scale));
        if (Math.Abs(_lastLayoutScale - scale) > 0.001)
        {
            _lastLayoutScale = scale;
            InvalidateSubtreeLayout(_pillBorder);
        }
    }

    private static void InvalidateSubtreeLayout(DependencyObject node)
    {
        if (node is UIElement el)
        {
            el.InvalidateMeasure();
            el.InvalidateArrange();
            el.InvalidateVisual();
        }
        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
            InvalidateSubtreeLayout(VisualTreeHelper.GetChild(node, i));
    }

    private void TriggerTaskbarBarrierProbeIfNeeded(IntPtr taskbar, RECT tb, double scale, bool isCentered, int? trayLeftPhys)
    {
        if (_probedTaskbar != taskbar || _probedCentered != isCentered)
        {
            _probedTaskbar = taskbar;
            _probedCentered = isCentered;
            _cachedStartLeftPhys = null;
            _cachedRightmostTaskRightPhys = null;
            _probeDirty = true;
        }

        var now = Environment.TickCount64;
        var eventSettled = _lastTaskbarEventTick > _lastProbeTick &&
                           now - _lastTaskbarEventTick >= 280 &&
                           now - _lastProbeTick >= 350;
        var periodicDue = now - _lastProbeTick >= 1500;
        if (!_probeDirty && !eventSettled && !periodicDue)
            return;

        if (Interlocked.CompareExchange(ref _probeInFlight, 1, 0) != 0)
            return;

        _probeDirty = false;
        _lastProbeTick = now;

        _ = Task.Run(() =>
        {
            int? startLeft = null;
            int? rightmostTaskRight = null;
            string? probeErr = null;
            try
            {
                var root = Uia.AutomationElement.FromHandle(taskbar);
                if (root is not null)
                {
                    if (isCentered)
                    {
                        var startEl = root.FindFirst(
                            Uia.TreeScope.Descendants,
                            new Uia.PropertyCondition(Uia.AutomationElement.AutomationIdProperty, "StartButton"));
                        if (startEl is null)
                        {
                            startEl = root.FindFirst(
                                Uia.TreeScope.Descendants,
                                new Uia.AndCondition(
                                    new Uia.PropertyCondition(Uia.AutomationElement.ControlTypeProperty, Uia.ControlType.Button),
                                    new Uia.PropertyCondition(Uia.AutomationElement.NameProperty, "Start")));
                        }

                        if (startEl is not null)
                        {
                            var br = startEl.Current.BoundingRectangle;
                            var norm = TaskbarWidgetLayout.NormalizeUiaHorizontalBounds(
                                br.Left, br.Top, br.Right, br.Bottom,
                                tb.Left, tb.Top, tb.Right, tb.Bottom, scale);
                            if (norm is { } nb)
                                startLeft = nb.LeftPhys;
                        }
                    }
                    else
                    {
                        var maxRightLimit = trayLeftPhys is { } tl
                            ? tl - 4
                            : tb.Right - (int)Math.Round(120 * scale);
                        var buttons = root.FindAll(
                            Uia.TreeScope.Descendants,
                            new Uia.PropertyCondition(Uia.AutomationElement.ControlTypeProperty, Uia.ControlType.Button));
                        for (var i = 0; i < buttons.Count; i++)
                        {
                            try
                            {
                                var br = buttons[i].Current.BoundingRectangle;
                                var norm = TaskbarWidgetLayout.NormalizeUiaHorizontalBounds(
                                    br.Left, br.Top, br.Right, br.Bottom,
                                    tb.Left, tb.Top, tb.Right, tb.Bottom, scale);
                                if (norm is { } nb && nb.RightPhys < maxRightLimit)
                                {
                                    if (rightmostTaskRight is null || nb.RightPhys > rightmostTaskRight.Value)
                                        rightmostTaskRight = nb.RightPhys;
                                }
                            }
                            catch { }
                        }
                    }
                }

                if (isCentered && startLeft is null)
                {
                    var startHwnd = FindWindowEx(taskbar, IntPtr.Zero, "Start", null);
                    if (startHwnd != IntPtr.Zero && GetWindowRect(startHwnd, out var sr))
                    {
                        var norm = TaskbarWidgetLayout.NormalizeUiaHorizontalBounds(
                            sr.Left, sr.Top, sr.Right, sr.Bottom,
                            tb.Left, tb.Top, tb.Right, tb.Bottom, scale);
                        if (norm is { } nb)
                            startLeft = nb.LeftPhys;
                    }
                }
            }
            catch (Exception ex)
            {
                probeErr = ex.GetType().Name + ": " + ex.Message;
            }
            finally
            {
                Interlocked.Exchange(ref _probeInFlight, 0);
            }

            if (_disposed || !_enabled) return;
            _ = _dispatcher.BeginInvoke(() =>
            {
                if (_disposed || !_enabled || _probedTaskbar != taskbar || _probedCentered != isCentered)
                    return;

                var changed = false;
                if (isCentered)
                {
                    if (startLeft is { } s &&
                        (_cachedStartLeftPhys is null || Math.Abs(_cachedStartLeftPhys.Value - s) >= 2))
                    {
                        _cachedStartLeftPhys = s;
                        changed = true;
                    }
                }
                else
                {
                    if (rightmostTaskRight is { } r &&
                        (_cachedRightmostTaskRightPhys is null || Math.Abs(_cachedRightmostTaskRightPhys.Value - r) >= 2))
                    {
                        _cachedRightmostTaskRightPhys = r;
                        changed = true;
                    }
                }

                if (changed)
                {
                    _loggedPlacement = false;
                    RepositionAndZOrder();
                }

                if (changed || !_loggedBarrierProbe)
                {
                    _loggedBarrierProbe = true;
                    try
                    {
                        var bx = (isCentered ? _cachedStartLeftPhys : _cachedRightmostTaskRightPhys)?.ToString(CultureInfo.InvariantCulture) ?? "none";
                        var errPart = probeErr is not null ? $" err={probeErr}" : "";
                        File.AppendAllText(Path.Combine(Path.GetTempPath(), "beaconfix-app.log"),
                            $"{DateTimeOffset.Now:O} TaskbarWeatherWidget barrier probe: centered={isCentered} barrierX={bx} tier={_activeLayoutTier} availDip={_lastAvailableDipW:0.#} pos=({_lastPosX},{_lastPosY},{_bmpW}x{_bmpH}){errPart}{Environment.NewLine}");
                    }
                    catch { }
                }
            }, DispatcherPriority.Background);
        });
    }

    private void ApplyLayoutTier(WidgetLayoutTier tier, double availableDipW)
    {
        var effectiveTier = tier == WidgetLayoutTier.Hidden ? WidgetLayoutTier.TempOnly : tier;
        var isCompact = effectiveTier is WidgetLayoutTier.CompactFull or WidgetLayoutTier.CompactNoEvent;
        var showEvent = _eventColumnAvailable && effectiveTier is WidgetLayoutTier.Full or WidgetLayoutTier.CompactFull;
        var showRightDeck = effectiveTier is WidgetLayoutTier.Full or WidgetLayoutTier.CompactFull or WidgetLayoutTier.NoEvent or WidgetLayoutTier.CompactNoEvent;
        var showCondition = effectiveTier != WidgetLayoutTier.TempOnly;

        _pillBorder.Padding = (isCompact || !showRightDeck)
            ? new Thickness(6, 3, 6, 3)
            : new Thickness(8, 3, 10, 3);
        _iconWrap.Margin = (isCompact || !showRightDeck)
            ? new Thickness(0, 0, 5, 0)
            : new Thickness(0, 0, 8, 0);

        _dividerLine.Margin = isCompact
            ? new Thickness(6, 0, 6, 0)
            : new Thickness(9, 0, 9, 0);
        _dividerLine.Visibility = showRightDeck ? Visibility.Visible : Visibility.Collapsed;

        _rightDeckContainer.Visibility = showRightDeck ? Visibility.Visible : Visibility.Collapsed;
        _rightDeckContainer.MinWidth = isCompact ? 114 : 148;
        _rangeTrack.MinWidth = isCompact ? 18 : 28;
        _solarTrack.MinWidth = isCompact ? 18 : SolarBarMinDipWidth;
        _windMainText.MaxWidth = isCompact ? 112 : 164;
        _windSubText.MaxWidth = isCompact ? 108 : 164;
        _locTitleText.MaxWidth = isCompact ? 128 : (effectiveTier == WidgetLayoutTier.NoEvent ? 230 : 216);
        _locSubText.MaxWidth = isCompact ? 128 : (effectiveTier == WidgetLayoutTier.NoEvent ? 230 : 216);

        var targetSparkW = isCompact ? 112.0 : 140.0;
        if (Math.Abs(_sparklineCanvas.Width - targetSparkW) > 0.5)
            _sparklineCanvas.Width = targetSparkW;
        if (_lastSnapshot is not null && Math.Abs(_sparklineRenderWidth - targetSparkW) > 0.5)
            UpdateSparklineView(_lastSnapshot);

        _eventDivider.Margin = isCompact
            ? new Thickness(5.5, 0, 5.5, 0)
            : new Thickness(8.5, 0, 8.5, 0);
        _eventDivider.Visibility = showEvent ? Visibility.Visible : Visibility.Collapsed;
        _eventStack.Visibility = showEvent ? Visibility.Visible : Visibility.Collapsed;
        _eventTopText.MaxWidth = isCompact ? 76 : 86;
        _eventBottomText.MaxWidth = isCompact ? 82 : 96;

        _conditionText.Visibility = showCondition ? Visibility.Visible : Visibility.Collapsed;
        _conditionText.MaxWidth = effectiveTier == WidgetLayoutTier.CoreOnly
            ? Math.Clamp(availableDipW - 58, 52, 200)
            : (isCompact ? 116 : (effectiveTier == WidgetLayoutTier.NoEvent ? 224 : 210));

        UpdateTopRowBadge(showEvent);
    }

    private double MeasureTierDipWidth(WidgetLayoutTier tier, double scale, double dipH, double availableDipW)
    {
        ApplyRootDpiAndInvalidateIfNeeded(scale);
        ApplyLayoutTier(tier, availableDipW);
        _pillBorder.Width = double.NaN;
        _pillBorder.Height = dipH;
        _pillBorder.Measure(new Size(MaxPillDipWidth, dipH));
        var measured = Math.Ceiling(_pillBorder.DesiredSize.Width);
        if (tier is WidgetLayoutTier.Full or WidgetLayoutTier.CompactFull or WidgetLayoutTier.NoEvent or WidgetLayoutTier.CompactNoEvent &&
            availableDipW >= MinPillDipWidth)
        {
            return Math.Clamp(measured, MinPillDipWidth, MaxPillDipWidth);
        }
        return Math.Clamp(measured, 48.0, MaxPillDipWidth);
    }

    private void UpdatePillColors()
    {
        var active = _hovered || _flyout.IsVisible;
        _pillBorder.BorderBrush = Brushes.Transparent;

        if (!_lightTheme)
        {
            // OG Windows 11 style: completely invisible background at rest (#02000000 keeps alpha >= 1
            // so Win32 hit-testing catches clicks across the entire button), subtle taskbar highlight on hover.
            _pillBorder.Background = BrushHex(active ? "#18FFFFFF" : "#02000000");
            _dividerLine.Background = BrushHex(active ? "#34FFFFFF" : "#22FFFFFF");
            _rangeTrack.Background = BrushHex("#24FFFFFF");
            _solarTrack.Background = BrushHex("#24FFFFFF");
            _rangeVeil.Background = BrushHex("#5C0B111E");
            _solarVeil.Background = BrushHex("#6C0B111E");
            _rangeDot.Background = Brushes.White;
            _rangeDot.BorderBrush = BrushHex("#77000000");
        }
        else
        {
            _pillBorder.Background = BrushHex(active ? "#66FFFFFF" : "#02FFFFFF");
            _dividerLine.Background = BrushHex(active ? "#2C0F172A" : "#1E0F172A");
            _rangeTrack.Background = BrushHex("#220F172A");
            _solarTrack.Background = BrushHex("#220F172A");
            _rangeVeil.Background = BrushHex("#55E2E8F0");
            _solarVeil.Background = BrushHex("#60E2E8F0");
            _rangeDot.Background = BrushHex("#0F172A");
            _rangeDot.BorderBrush = BrushHex("#AAFFFFFF");
        }

        ApplyDynamicWeatherPalette();
    }

    private void ApplyDynamicWeatherPalette()
    {
        var isMetric = _settings.Units != WeatherUnits.Imperial;

        if (_lastSnapshot is null)
        {
            _tempText.Foreground = _lightTheme ? BrushHex("#0F172A") : Brushes.White;
            _conditionText.Foreground = _lightTheme ? BrushHex("#475569") : BrushHex("#DCE4EE");
            _loText.Foreground = _lightTheme ? BrushHex("#0284C7") : BrushHex("#7DD3FC");
            _hiText.Foreground = _lightTheme ? BrushHex("#B45309") : BrushHex("#FCD34D");
            _rangeFill.Background = MakeGradient(
                _lightTheme ? ColorFromHex("#0284C7") : ColorFromHex("#7DD3FC"),
                _lightTheme ? ColorFromHex("#D97706") : ColorFromHex("#FCD34D"));
            _solarFill.Background = MakeSolarGradient(isDayPhase: true, _lightTheme);
            SetBarRatio(_rangeLeftCol, _rangeRightCol, 0.5);
            SetBarRatio(_solarLeftCol, _solarRightCol, 0.5);
            SetHorizonIconColor(_sunriseArc, _sunriseStroke, _lightTheme ? ColorFromHex("#D97706") : ColorFromHex("#FDE047"));
            SetHorizonIconColor(_sunsetArc, _sunsetStroke, _lightTheme ? ColorFromHex("#EA580C") : ColorFromHex("#FB923C"));
            _sunriseText.Foreground = _lightTheme ? BrushHex("#334155") : BrushHex("#E2E8F0");
            _sunsetText.Foreground = _lightTheme ? BrushHex("#334155") : BrushHex("#CBD5E1");
            ApplyLayoutTier(_activeLayoutTier, _lastAvailableDipW);
            return;
        }

        var w = _lastSnapshot.Weather;
        var cur = w.Current;

        var curF = ParseTempFahrenheit(cur.Temp, cur.TempValue, isMetric) ?? 60.0;
        var loF = w.Daily.Count > 0 ? (ParseTempFahrenheit(w.Daily[0].Lo, null, isMetric) ?? (curF - 8)) : (curF - 8);
        var hiF = w.Daily.Count > 0 ? (ParseTempFahrenheit(w.Daily[0].Hi, null, isMetric) ?? (curF + 6)) : (curF + 6);
        if (hiF < loF) (loF, hiF) = (hiF, loF);

        var curColor = TempToColor(curF, _lightTheme);
        var loColor = TempToColor(loF, _lightTheme);
        var hiColor = TempToColor(hiF, _lightTheme);

        _tempText.Foreground = Freeze(new SolidColorBrush(curColor));
        _loText.Foreground = Freeze(new SolidColorBrush(loColor));
        _hiText.Foreground = Freeze(new SolidColorBrush(hiColor));
        _rangeFill.Background = MakeGradient(loColor, hiColor);

        var span = Math.Max(1.0, hiF - loF);
        var tempRatio = Math.Clamp((curF - loF) / span, 0.0, 1.0);
        SetBarRatio(_rangeLeftCol, _rangeRightCol, tempRatio);

        // 32°F (0°C) freezing threshold tick on the daily thermal range bar whenever today's range crosses freezing
        if (loF <= 32.0 && hiF > 32.0)
        {
            _freezeTickGrid.Visibility = Visibility.Visible;
            var freezeRatio = Math.Clamp((32.0 - loF) / span, 0.0, 1.0);
            SetBarRatio(_freezeTickLeftCol, _freezeTickRightCol, freezeRatio);
            _freezeTickMark.Background = BrushHex(_lightTheme ? "#CC0284C7" : "#DD67E8F9");
        }
        else
        {
            _freezeTickGrid.Visibility = Visibility.Collapsed;
        }

        // Dynamic condition / hover tint + re-theme deck & event views
        UpdateViewDots();
        UpdateTempTrendArrow(w);
        UpdateConditionLine();
        UpdateSparklineView(_lastSnapshot);
        UpdateWindPressureView(_lastSnapshot);
        UpdateLocationView(_lastSnapshot);
        UpdateEventColumn(_lastSnapshot);

        // Dynamic solar phase colors & Day-to-Night progress bar
        var nowMin = DateTime.Now.Hour * 60 + DateTime.Now.Minute;
        var riseMin = ParseTimeMinutes(w.Sun.Rise) ?? 420;
        var setMin = ParseTimeMinutes(w.Sun.Set) ?? 1050;
        if (setMin <= riseMin) setMin = riseMin + 600;
        var solarMid = (riseMin + setMin) / 2;

        var isDayPhase = nowMin >= riseMin && nowMin <= setMin;
        double solarProgress;
        if (w.Sun.Polar == "day")
        {
            isDayPhase = true;
            solarProgress = nowMin / 1440.0;
        }
        else if (w.Sun.Polar == "night")
        {
            isDayPhase = false;
            solarProgress = nowMin / 1440.0;
        }
        else if (isDayPhase)
        {
            // Sunrise (0%) -> Sunset (100%)
            solarProgress = Math.Clamp((double)(nowMin - riseMin) / Math.Max(1, setMin - riseMin), 0.0, 1.0);
        }
        else
        {
            // Sunset (0%) -> Midnight -> Sunrise (100%)
            var nightDuration = Math.Max(1, (1440 - setMin) + riseMin);
            var nightElapsed = nowMin > setMin ? (nowMin - setMin) : ((1440 - setMin) + nowMin);
            solarProgress = Math.Clamp((double)nightElapsed / nightDuration, 0.0, 1.0);
        }

        _solarFill.Background = MakeSolarGradient(isDayPhase, _lightTheme);
        SetBarRatio(_solarLeftCol, _solarRightCol, solarProgress);

        if (isDayPhase)
        {
            var nearSunset = setMin - nowMin <= 75;
            _solarOrb.Background = BrushHex(nearSunset ? "#FED7AA" : "#FEF08A");
            _solarOrb.BorderBrush = BrushHex(nearSunset ? "#F97316" : "#F59E0B");
        }
        else
        {
            _solarOrb.Background = BrushHex(w.Sun.MoonIllumination >= 75 ? "#F8FAFC" : "#E0E7FF");
            _solarOrb.BorderBrush = BrushHex("#818CF8");
        }

        if (!_lightTheme)
        {
            if (nowMin >= riseMin - 30 && nowMin < riseMin + 75)
            {
                // Dawn / Sunrise golden hour: Sunrise glows vivid dawn gold
                SetHorizonIconColor(_sunriseArc, _sunriseStroke, ColorFromHex("#FDE047"));
                _sunriseText.Foreground = BrushHex("#FEF3C7");
                SetHorizonIconColor(_sunsetArc, _sunsetStroke, ColorFromHex("#FDBA74"));
                _sunsetText.Foreground = BrushHex("#B6C2D2");
            }
            else if (isDayPhase)
            {
                // Daytime -> Golden hour: emphasize upcoming Sunset as afternoon progresses
                var nearSunset = setMin - nowMin <= 75;
                SetHorizonIconColor(_sunriseArc, _sunriseStroke, ColorFromHex("#D6B66E"));
                _sunriseText.Foreground = BrushHex("#B8C4D4");
                SetHorizonIconColor(_sunsetArc, _sunsetStroke, ColorFromHex(nearSunset ? "#FB7185" : "#FB923C"));
                _sunsetText.Foreground = BrushHex(nearSunset ? "#FED7AA" : (nowMin >= solarMid ? "#F1F5F9" : "#DCE4EE"));
            }
            else
            {
                // Night: next Sunrise glows warm dawn amber, past Sunset shifts to twilight violet
                SetHorizonIconColor(_sunriseArc, _sunriseStroke, ColorFromHex("#FCD34D"));
                _sunriseText.Foreground = BrushHex("#E2E8F0");
                SetHorizonIconColor(_sunsetArc, _sunsetStroke, ColorFromHex("#A5B4FC"));
                _sunsetText.Foreground = BrushHex("#94A3B8");
            }
        }
        else
        {
            var focusSunset = isDayPhase && nowMin >= solarMid;
            SetHorizonIconColor(_sunriseArc, _sunriseStroke, ColorFromHex("#D97706"));
            _sunriseText.Foreground = BrushHex(focusSunset ? "#64748B" : "#0F172A");
            SetHorizonIconColor(_sunsetArc, _sunsetStroke, ColorFromHex(isDayPhase ? "#EA580C" : "#6366F1"));
            _sunsetText.Foreground = BrushHex(focusSunset ? "#0F172A" : "#64748B");
        }
    }

    private static void SetBarRatio(ColumnDefinition leftCol, ColumnDefinition rightCol, double ratio)
    {
        var clamped = Math.Clamp(ratio, 0.0, 1.0);
        leftCol.Width = new GridLength(Math.Max(0.001, clamped), GridUnitType.Star);
        rightCol.Width = new GridLength(Math.Max(0.001, 1.0 - clamped), GridUnitType.Star);
    }

    private static LinearGradientBrush MakeSolarGradient(bool isDayPhase, bool lightTheme)
    {
        var g = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
        if (isDayPhase)
        {
            // Dawn gold -> midday sky -> golden-hour coral -> dusk indigo
            g.GradientStops.Add(new GradientStop(ColorFromHex(lightTheme ? "#F59E0B" : "#FDE047"), 0.0));
            g.GradientStops.Add(new GradientStop(ColorFromHex(lightTheme ? "#0284C7" : "#38BDF8"), 0.42));
            g.GradientStops.Add(new GradientStop(ColorFromHex(lightTheme ? "#EA580C" : "#FB923C"), 0.80));
            g.GradientStops.Add(new GradientStop(ColorFromHex(lightTheme ? "#4F46E5" : "#818CF8"), 1.0));
        }
        else
        {
            // Dusk violet -> deep midnight -> pre-dawn amber
            g.GradientStops.Add(new GradientStop(ColorFromHex("#818CF8"), 0.0));
            g.GradientStops.Add(new GradientStop(ColorFromHex("#312E81"), 0.50));
            g.GradientStops.Add(new GradientStop(ColorFromHex("#FBBF24"), 1.0));
        }
        g.Freeze();
        return g;
    }

    private void ApplyConditionTextColor(WeatherSnapshot w, double? curF, double? feelsF, double feelsDiffF)
    {
        if (feelsDiffF >= 5.0 && curF is not null && feelsF is not null)
        {
            var colder = feelsF.Value < curF.Value;
            _conditionText.Foreground = BrushHex(colder
                ? (_lightTheme ? "#0284C7" : "#7DD3FC")
                : (_lightTheme ? "#C2410C" : "#FDBA74"));
            return;
        }

        var condLower = (w.Current.Condition ?? "").ToLowerInvariant();
        if (!_lightTheme)
        {
            if (condLower.Contains("thunder") || condLower.Contains("storm"))
                _conditionText.Foreground = BrushHex("#FDE68A");
            else if (condLower.Contains("snow") || condLower.Contains("sleet") || condLower.Contains("ice") || condLower.Contains("blizzard"))
                _conditionText.Foreground = BrushHex("#BAE6FD");
            else if (condLower.Contains("rain") || condLower.Contains("drizzle") || condLower.Contains("shower"))
                _conditionText.Foreground = BrushHex("#93C5FD");
            else if (w.IsDay && (condLower.Contains("clear") || condLower.Contains("sun")))
                _conditionText.Foreground = BrushHex("#F1F5F9");
            else
                _conditionText.Foreground = BrushHex("#CBD5E1");
        }
        else
        {
            if (condLower.Contains("rain") || condLower.Contains("drizzle") || condLower.Contains("shower"))
                _conditionText.Foreground = BrushHex("#0369A1");
            else if (condLower.Contains("snow") || condLower.Contains("ice"))
                _conditionText.Foreground = BrushHex("#0284C7");
            else
                _conditionText.Foreground = BrushHex("#334155");
        }
    }

    private static Grid CreateHorizonSunIcon(bool rising, out Shapes.Path sunArc, out Shapes.Path strokePath)
    {
        var host = new Grid
        {
            Width = 13,
            Height = 11,
            VerticalAlignment = VerticalAlignment.Center,
            SnapsToDevicePixels = true,
        };

        sunArc = new Shapes.Path
        {
            Data = Geometry.Parse("M 3.3,9.4 A 3.2,3.2 0 0 1 9.7,9.4 Z"),
        };

        var arrowGeom = rising
            ? "M 1.0,9.4 L 12.0,9.4 M 3.3,9.4 A 3.2,3.2 0 0 1 9.7,9.4 M 4.7,3.4 L 6.5,1.4 L 8.3,3.4"
            : "M 1.0,9.4 L 12.0,9.4 M 3.3,9.4 A 3.2,3.2 0 0 1 9.7,9.4 M 4.7,1.5 L 6.5,3.5 L 8.3,1.5";

        strokePath = new Shapes.Path
        {
            Data = Geometry.Parse(arrowGeom),
            StrokeThickness = 1.2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };

        host.Children.Add(sunArc);
        host.Children.Add(strokePath);
        return host;
    }

    private static void SetHorizonIconColor(Shapes.Path fillArc, Shapes.Path strokePath, Color color)
    {
        fillArc.Fill = Freeze(new SolidColorBrush(Color.FromArgb(120, color.R, color.G, color.B)));
        strokePath.Stroke = Freeze(new SolidColorBrush(color));
    }

    private static readonly (double TempF, Color Col)[] LightTempStops =
    [
        (15, ColorFromHex("#0369A1")),
        (32, ColorFromHex("#0284C7")),
        (48, ColorFromHex("#0D9488")),
        (62, ColorFromHex("#B45309")),
        (76, ColorFromHex("#D97706")),
        (88, ColorFromHex("#EA580C")),
        (98, ColorFromHex("#DC2626")),
    ];

    private static readonly (double TempF, Color Col)[] DarkTempStops =
    [
        (15, ColorFromHex("#67E8F9")), // arctic cyan
        (32, ColorFromHex("#7DD3FC")), // frost sky
        (45, ColorFromHex("#99F6E4")), // cool mint
        (56, ColorFromHex("#FEF08A")), // crisp sunlit ivory-gold
        (68, ColorFromHex("#FCD34D")), // warm golden
        (80, ColorFromHex("#FB923C")), // amber-coral
        (94, ColorFromHex("#F87171")), // summer rose-red
    ];

    private static Color TempToColor(double tempF, bool lightTheme)
    {
        var stops = lightTheme ? LightTempStops : DarkTempStops;

        if (tempF <= stops[0].TempF) return stops[0].Col;
        for (var i = 0; i < stops.Length - 1; i++)
        {
            var a = stops[i];
            var b = stops[i + 1];
            if (tempF <= b.TempF)
            {
                var t = (tempF - a.TempF) / Math.Max(0.1, b.TempF - a.TempF);
                return LerpColor(a.Col, b.Col, t);
            }
        }
        return stops[^1].Col;
    }

    private static Color LerpColor(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        return Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    private static LinearGradientBrush MakeGradient(Color left, Color right)
    {
        var g = new LinearGradientBrush(left, right, new Point(0, 0.5), new Point(1, 0.5));
        g.Freeze();
        return g;
    }

    private static Color ColorFromHex(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static string FormatDegShort(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value == "—") return "—°";
        var trimmed = value.Trim();
        if (trimmed.EndsWith("°F", StringComparison.OrdinalIgnoreCase) || trimmed.EndsWith("°C", StringComparison.OrdinalIgnoreCase))
            return trimmed[..^1];
        return trimmed.EndsWith('°') ? trimmed : trimmed + "°";
    }

    private static double? ParseTempFahrenheit(string? display, double? rawNumeric, bool isMetric)
    {
        double val;
        if (rawNumeric is { } raw && !double.IsNaN(raw))
        {
            val = raw;
        }
        else if (!string.IsNullOrWhiteSpace(display))
        {
            var m = Regex.Match(display, @"-?\d+(\.\d+)?");
            if (!m.Success || !double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out val))
                return null;
        }
        else
        {
            return null;
        }

        var textHasC = display?.Contains('C', StringComparison.OrdinalIgnoreCase) == true;
        var textHasF = display?.Contains('F', StringComparison.OrdinalIgnoreCase) == true;
        if (textHasC || (!textHasF && isMetric))
            return val * 9.0 / 5.0 + 32.0;
        return val;
    }

    private static int? ParseTimeMinutes(string? hhmm) => SunMoon.ParseClockMinutes(hhmm);

    private static string FormatSunClockShort(string? clock)
    {
        if (string.IsNullOrWhiteSpace(clock) || clock == "—") return "--:--";
        var s = clock.Trim();
        if (s.EndsWith(" AM", StringComparison.OrdinalIgnoreCase))
            return s[..^3].Trim() + "a";
        if (s.EndsWith(" PM", StringComparison.OrdinalIgnoreCase))
            return s[..^3].Trim() + "p";
        var trimmed = s.TrimStart('0');
        return trimmed.Length == 0 ? s : (trimmed.StartsWith(':') ? "0" + trimmed : trimmed);
    }

    private Forms.ContextMenuStrip BuildContextMenu()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Weather Flyout", null, (_, _) => ShowFlyoutExplicit());
        menu.Items.Add("Next Widget View", null, (_, _) => CycleRightView(1));
        var autoCycleItem = new Forms.ToolStripMenuItem("Auto-Cycle Views")
        {
            Checked = _settings.WidgetAutoCycleEnabled,
        };
        autoCycleItem.Click += (_, _) =>
        {
            _settings.WidgetAutoCycleEnabled = !_settings.WidgetAutoCycleEnabled;
            _settings.Save();
            ApplySettings();
        };
        menu.Opening += (_, _) => autoCycleItem.Checked = _settings.WidgetAutoCycleEnabled;
        menu.Items.Add(autoCycleItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Open BeaconFix Forecast", null, (_, _) => _openMainTab(3));
        menu.Items.Add("Open Live Radar", null, (_, _) => _openMainTab(1));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Refresh Weather Now", null, async (_, _) => await _refreshAsync());
        menu.Items.Add("Settings…", null, (_, _) => _openSettings());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Hide Taskbar Weather Widget", null, (_, _) =>
        {
            _settings.ShowTaskbarWidget = false;
            _settings.Save();
            SetEnabled(false);
        });
        return menu;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _keepAliveTimer.Stop();
        _hoverShowTimer.Stop();
        SystemEvents.DisplaySettingsChanged -= OnDisplayOrPreferenceChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        if (_fgHook != IntPtr.Zero) { UnhookWinEvent(_fgHook); _fgHook = IntPtr.Zero; }
        if (_locHook != IntPtr.Zero) { UnhookWinEvent(_locHook); _locHook = IntPtr.Zero; }
        if (_cloakHook != IntPtr.Zero) { UnhookWinEvent(_cloakHook); _cloakHook = IntPtr.Zero; }
        try { _contextMenu.Dispose(); } catch { }
        try { _hoverCard.Close(); } catch { /* closing */ }
        try { _flyout.Close(); } catch { /* closing */ }
        DestroySurface();
    }

    private static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush BrushHex(string hex)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex);
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static uint GetEffectiveTaskbarDpi(IntPtr taskbar, IntPtr hMonitor)
    {
        if (hMonitor != IntPtr.Zero)
        {
            try
            {
                if (GetDpiForMonitor(hMonitor, 0 /* MDT_EFFECTIVE_DPI */, out var monDpiX, out _) == 0 && monDpiX >= 72)
                    return monDpiX;
            }
            catch { }
        }
        try
        {
            var dpi = GetDpiForWindow(taskbar);
            if (dpi >= 72) return dpi;
        }
        catch { /* older OS fallback */ }
        return 96;
    }

    private static (IntPtr Handle, RECT Monitor, RECT Work) GetMonitorBounds(IntPtr hwnd)
    {
        const uint MONITOR_DEFAULTTONEAREST = 2;
        var hmon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (hmon != IntPtr.Zero)
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(hmon, ref info))
                return (hmon, info.rcMonitor, info.rcWork);
        }
        return (IntPtr.Zero,
                new RECT { Left = 0, Top = 0, Right = 3840, Bottom = 2160 },
                new RECT { Left = 0, Top = 0, Right = 3840, Bottom = 2040 });
    }

    private static string GetClassNameOf(IntPtr hwnd)
    {
        var sb = new StringBuilder(64);
        var len = GetClassName(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString() : "";
    }

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    private delegate void WinEventDelegate(
        IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int Width;
        public int Height;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BLENDFUNCTION
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TRACKMOUSEEVENT
    {
        public uint cbSize;
        public uint dwFlags;
        public IntPtr hwndTrack;
        public uint dwHoverTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(
        int dwExStyle, string lpClassName, string lpWindowName, int dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadCursor(IntPtr hInstance, IntPtr lpCursorName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(
        IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
        IntPtr hdcSrc, ref POINT pptSrc, uint crKey, ref BLENDFUNCTION pblend, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT lpEventTrack);

    [DllImport("user32.dll")]
    private static extern IntPtr SetCapture(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr ho);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin, uint eventMax, IntPtr hmodWinEventProc,
        WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("user32.dll")]
    private static extern bool GetWindowBand(IntPtr hWnd, out uint pdwBand);

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int pquns);

    [DllImport("shell32.dll")]
    private static extern UIntPtr SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetTopWindow(IntPtr hWnd);
}
