using System.ComponentModel;
using VolSysAPI;
using VolSysAPI.Indicators;
using VolumetricaAPI.Chart;
using VolumetricaControls;
using VolumetricaCore;
using static VolSysAPI.ExternalStructure;
using static VolSysAPI.Structure;

namespace DeepTradeHolder;

public enum TradeHoldPanelPosition
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight
}

/// <summary>
/// Trade Hold Timer for DeepCharts.
///
/// Tracks the chart account's observed net position and the most recent
/// observed entry/scale-in time. Partial exits do not shorten the hold timer.
/// </summary>
public class TradeHoldTimer : Indicator
{
    public static IndicatorDescriptionBase Register()
    {
        return new IndicatorDescriptionBase
        {
            Name = "Trade Hold Timer",
            Description = "Tracks how long active trades have been open.",
            Tags = new List<string> { "Trading", "Timer", "Prop Firm", "Scalping" }
        };
    }

    #region Parameters

    [Category("Timing")]
    [DisplayName("Minimum hold (seconds)")]
    [Description("Minimum trade duration before the MIN REACHED state.")]
    [VolCustom(CategoryIndex = 0, PropertyIndex = 0, MinValue = 1, MaxValue = 3600, IncrementValue = 1)]
    public int MinimumHoldSeconds { get; set; } = 15;

    [Category("Timing")]
    [DisplayName("Safety buffer (seconds)")]
    [Description("Extra time after the minimum hold before the SAFE state.")]
    [VolCustom(CategoryIndex = 0, PropertyIndex = 1, MinValue = 0, MaxValue = 60, IncrementValue = 1)]
    public int SafetyBufferSeconds { get; set; } = 2;

    [Category("Alerts")]
    [DisplayName("Enable ALL SAFE alert")]
    [Description("Play the selected sound once when the whole position first becomes ALL SAFE.")]
    [VolCustom(CategoryIndex = 1, PropertyIndex = 0)]
    public bool EnableAllSafeAlert { get; set; } = true;

    [Category("Alerts")]
    [DisplayName("Alert sound")]
    [VolCustom(CategoryIndex = 1, PropertyIndex = 1, IsAlert = true)]
    public DynamicList AlertName { get; set; } = new DynamicList();

    [Category("Layout")]
    [DisplayName("Panel position")]
    [Description("Chart corner for the entire Trade Hold Timer panel, including news alerts.")]
    [VolCustom(CategoryIndex = 2, PropertyIndex = 1)]
    public TradeHoldPanelPosition PanelPosition { get; set; } = TradeHoldPanelPosition.TopRight;

    [Category("Layout")]
    [DisplayName("Font size")]
    [VolCustom(CategoryIndex = 2, PropertyIndex = 2, MinValue = 8, MaxValue = 24, IncrementValue = 1)]
    public int FontSize { get; set; } = 11;

    [Category("News alerts")]
    [DisplayName("Enable high impact news")]
    [VolCustom(CategoryIndex = 3, PropertyIndex = 0)]
    public bool EnableNewsAlerts { get; set; } = true;

    [Category("News alerts")]
    [DisplayName("Warning minutes before release")]
    [VolCustom(CategoryIndex = 3, PropertyIndex = 1, MinValue = 1, MaxValue = 60, IncrementValue = 1)]
    public int NewsWarningMinutes { get; set; } = 10;

    [Category("News alerts")]
    [DisplayName("Calendar file override (blank = automatic)")]
    [VolCustom(CategoryIndex = 3, PropertyIndex = 2)]
    public string NewsCalendarPath { get; set; } = "";

    [Category("News alerts")]
    [DisplayName("Warning minutes after release")]
    [Description("Keep the warning visible after the scheduled release time. Zero disables the post-news interval.")]
    [VolCustom(CategoryIndex = 3, PropertyIndex = 3, MinValue = 0, MaxValue = 60, IncrementValue = 1)]
    public int NewsPostWarningMinutes { get; set; } = 5;

    [Category("News alerts")]
    [DisplayName("Preview news layout (TEST only)")]
    [Description("Display a labeled example news warning to test the panel layout. Disable before trading.")]
    [VolCustom(CategoryIndex = 3, PropertyIndex = 4)]
    public bool PreviewNewsLayout { get; set; } = false;

    #endregion

    #region Subgraph palette

    // These series expose the SDK's native color controls in Subgraphs.
    // They carry no bar values and must not create plotted points or affect scaling.
    abstract class PaletteSeriesAttribute : ChartSeriesAttribute
    {
        protected PaletteSeriesAttribute(string name, ColorRef color) : base(name)
        {
            CurrentStyle = SeriesType.Line;
            AvailableStyle = 0;
            PrimaryColor = color;
            OverrideAutoColor = true;
            CanSetColors = true;
            CanSetFontSize = false;
            IncludeOnAutoCenter = false;
            ShowInProp = true;
        }
    }

    class PanelFillSeriesAttribute : PaletteSeriesAttribute
    {
        public PanelFillSeriesAttribute() : base("Panel - Background", ColorRef.FromRgb(25, 28, 34)) { }
    }
    [PanelFillSeries]
    public ChartSeriesDefinition PanelFill { get; private set; }

    class PanelBorderSeriesAttribute : PaletteSeriesAttribute
    {
        public PanelBorderSeriesAttribute() : base("Panel - Border", ColorRef.FromRgb(85, 92, 104)) { }
    }
    [PanelBorderSeries]
    public ChartSeriesDefinition PanelBorder { get; private set; }

    class PanelDividerSeriesAttribute : PaletteSeriesAttribute
    {
        public PanelDividerSeriesAttribute() : base("Panel - Dividers", ColorRef.FromRgb(65, 72, 84)) { }
    }
    [PanelDividerSeries]
    public ChartSeriesDefinition PanelDivider { get; private set; }

    class PanelTitleSeriesAttribute : PaletteSeriesAttribute
    {
        public PanelTitleSeriesAttribute() : base("Panel - Title", ColorRef.FromRgb(245, 245, 248)) { }
    }
    [PanelTitleSeries]
    public ChartSeriesDefinition PanelTitle { get; private set; }

    class PanelMutedSeriesAttribute : PaletteSeriesAttribute
    {
        public PanelMutedSeriesAttribute() : base("Panel - Column headings / Waiting", ColorRef.FromRgb(175, 178, 188)) { }
    }
    [PanelMutedSeries]
    public ChartSeriesDefinition PanelMuted { get; private set; }

    class PanelFooterSeriesAttribute : PaletteSeriesAttribute
    {
        public PanelFooterSeriesAttribute() : base("Panel - Footer", ColorRef.FromRgb(150, 153, 163)) { }
    }
    [PanelFooterSeries]
    public ChartSeriesDefinition PanelFooter { get; private set; }

    class PositionFlatSeriesAttribute : PaletteSeriesAttribute
    {
        public PositionFlatSeriesAttribute() : base("Position - FLAT", ColorRef.FromRgb(230, 230, 235)) { }
    }
    [PositionFlatSeries]
    public ChartSeriesDefinition PositionFlat { get; private set; }

    class PositionHoldSeriesAttribute : PaletteSeriesAttribute
    {
        public PositionHoldSeriesAttribute() : base("Position - HOLD", IMethodAPI.GetColorRefForTheme(ColorReferenceEnum.Down, ColorTypeEnum.Text)) { }
    }
    [PositionHoldSeries]
    public ChartSeriesDefinition PositionHold { get; private set; }

    class PositionMinSeriesAttribute : PaletteSeriesAttribute
    {
        public PositionMinSeriesAttribute() : base("Position - MIN REACHED", ColorRef.Yellow) { }
    }
    [PositionMinSeries]
    public ChartSeriesDefinition PositionMin { get; private set; }

    class PositionSafeSeriesAttribute : PaletteSeriesAttribute
    {
        public PositionSafeSeriesAttribute() : base("Position - SAFE", IMethodAPI.GetColorRefForTheme(ColorReferenceEnum.Up, ColorTypeEnum.Text)) { }
    }
    [PositionSafeSeries]
    public ChartSeriesDefinition PositionSafe { get; private set; }

    class NewsBeforeFillSeriesAttribute : PaletteSeriesAttribute
    {
        public NewsBeforeFillSeriesAttribute() : base("News - Before background", ColorRef.FromRgb(125, 25, 35)) { }
    }
    [NewsBeforeFillSeries]
    public ChartSeriesDefinition NewsBeforeFill { get; private set; }

    class NewsReleaseFillSeriesAttribute : PaletteSeriesAttribute
    {
        public NewsReleaseFillSeriesAttribute() : base("News - Release background", ColorRef.FromRgb(165, 29, 45)) { }
    }
    [NewsReleaseFillSeries]
    public ChartSeriesDefinition NewsReleaseFill { get; private set; }

    class NewsActiveBorderSeriesAttribute : PaletteSeriesAttribute
    {
        public NewsActiveBorderSeriesAttribute() : base("News - Before / Release border", ColorRef.FromRgb(190, 65, 75)) { }
    }
    [NewsActiveBorderSeries]
    public ChartSeriesDefinition NewsActiveBorder { get; private set; }

    class NewsActiveTextSeriesAttribute : PaletteSeriesAttribute
    {
        public NewsActiveTextSeriesAttribute() : base("News - Before / Release text", ColorRef.FromRgb(255, 240, 240)) { }
    }
    [NewsActiveTextSeries]
    public ChartSeriesDefinition NewsActiveText { get; private set; }

    class NewsAfterFillSeriesAttribute : PaletteSeriesAttribute
    {
        public NewsAfterFillSeriesAttribute() : base("News - After background", ColorRef.FromRgb(105, 67, 24)) { }
    }
    [NewsAfterFillSeries]
    public ChartSeriesDefinition NewsAfterFill { get; private set; }

    class NewsAfterBorderSeriesAttribute : PaletteSeriesAttribute
    {
        public NewsAfterBorderSeriesAttribute() : base("News - After border", ColorRef.FromRgb(190, 133, 60)) { }
    }
    [NewsAfterBorderSeries]
    public ChartSeriesDefinition NewsAfterBorder { get; private set; }

    class NewsAfterTextSeriesAttribute : PaletteSeriesAttribute
    {
        public NewsAfterTextSeriesAttribute() : base("News - After text", ColorRef.FromRgb(255, 211, 150)) { }
    }
    [NewsAfterTextSeries]
    public ChartSeriesDefinition NewsAfterText { get; private set; }

    class NewsIdleFillSeriesAttribute : PaletteSeriesAttribute
    {
        public NewsIdleFillSeriesAttribute() : base("News - Idle background", ColorRef.FromRgb(36, 42, 50)) { }
    }
    [NewsIdleFillSeries]
    public ChartSeriesDefinition NewsIdleFill { get; private set; }

    class NewsIdleBorderSeriesAttribute : PaletteSeriesAttribute
    {
        public NewsIdleBorderSeriesAttribute() : base("News - Idle border", ColorRef.FromRgb(75, 81, 92)) { }
    }
    [NewsIdleBorderSeries]
    public ChartSeriesDefinition NewsIdleBorder { get; private set; }

    class NewsIdleTextSeriesAttribute : PaletteSeriesAttribute
    {
        public NewsIdleTextSeriesAttribute() : base("News - Idle text", ColorRef.FromRgb(175, 181, 192)) { }
    }
    [NewsIdleTextSeries]
    public ChartSeriesDefinition NewsIdleText { get; private set; }

    class NewsErrorFillSeriesAttribute : PaletteSeriesAttribute
    {
        public NewsErrorFillSeriesAttribute() : base("News - Calendar error background", ColorRef.FromRgb(95, 52, 20)) { }
    }
    [NewsErrorFillSeries]
    public ChartSeriesDefinition NewsErrorFill { get; private set; }

    class NewsErrorBorderSeriesAttribute : PaletteSeriesAttribute
    {
        public NewsErrorBorderSeriesAttribute() : base("News - Calendar error border", ColorRef.FromRgb(165, 104, 46)) { }
    }
    [NewsErrorBorderSeries]
    public ChartSeriesDefinition NewsErrorBorder { get; private set; }

    class NewsErrorTextSeriesAttribute : PaletteSeriesAttribute
    {
        public NewsErrorTextSeriesAttribute() : base("News - Calendar error text", ColorRef.FromRgb(255, 240, 220)) { }
    }
    [NewsErrorTextSeries]
    public ChartSeriesDefinition NewsErrorText { get; private set; }

    #endregion

    private IAnnotation _newsBackground;
    private IAnnotation _newsBanner;
    private sealed class NewsEvent
    {
        public long ReleaseUtc;
        public string Currency;
        public string Status;
        public string Title;
    }
    private readonly List<NewsEvent> _newsEvents = new List<NewsEvent>();
    private static readonly DateTime UnixEpochUtc = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private long _newsFetchedUtc, _newsGeneratedUtc, _newsFromUtc, _newsToUtc, _nextNewsReadUtc;
    private bool _newsFileValid;
    private string _newsReadError = "";

    private IAnnotation _panel;
    private IAnnotation _title;
    private IAnnotation _columns;
    private readonly List<IAnnotation> _rows = new List<IAnnotation>();
    private readonly List<IAnnotation> _columnLabels = new List<IAnnotation>();
    private readonly List<IAnnotation[]> _rowCells = new List<IAnnotation[]>();
    private IAnnotation _headerDivider, _statusDivider;
    private readonly List<(IAnnotation Shape, double X1, double Y1, double X2, double Y2, bool IsText)> _layout = new();
    private IAnnotation _overallStatus;
    private IAnnotation _footer;

    private DateTime _lastEntryUtc;
    private decimal _lastNetQuantity;
    private bool _positionStateInitialized;
    private bool _allSafeAlerted;

    public override void OnSet(bool setDefault, bool themeOverride)
    {
        OnEndCall = CallHandler.HistRT;
        OnResizeCall = CallHandler.HistRT;
        Description = $"v1.5 | Min {MinimumHoldSeconds}s · Safe {MinimumHoldSeconds + SafetyBufferSeconds}s";
    }

    public override void OnLoad()
    {
        _layout.Clear();
        // Use the same native absolute-coordinate renderer as DeepLens.
        // Relative rectangle coordinates have not produced reliable fills.
        _panel = CreatePanelShape();
        _panel.BackColor = PanelFill.PrimaryColor;
        _panel.LineColor = PanelBorder.PrimaryColor;
        _panel.LineWidth = 1;

        _newsBackground = CreatePanelShape();
        _newsBackground.LineWidth = 1;
        _newsBackground.LineColor = NewsActiveBorder.PrimaryColor;

        _headerDivider = CreatePanelShape();
        _statusDivider = CreatePanelShape();
        _headerDivider.BackColor = _statusDivider.BackColor = PanelDivider.PrimaryColor;
        _headerDivider.LineWidth = _statusDivider.LineWidth = 0;

        _title = CreateText(true, FontSize + 1);
        _columns = CreateText(true, FontSize);
        _columnLabels.Clear();
        _columnLabels.Add(_columns);
        for (int j = 1; j < 4; j++) _columnLabels.Add(CreateText(true, FontSize));

        _rows.Clear();
        _rowCells.Clear();
        for (int i = 0; i < 1; i++)
        {
            var cells = new IAnnotation[4];
            for (int j = 0; j < 4; j++) cells[j] = CreateText(false, FontSize);
            _rows.Add(cells[0]);
            _rowCells.Add(cells);
        }

        _overallStatus = CreateText(true, FontSize);
        _footer = CreateText(false, Math.Max(8, FontSize - 1));
        _newsBanner = CreateText(true, Math.Max(11, FontSize + 1));
        _newsBanner.BackColor = ColorRef.FromRgb(0, 0, 0).WithOpacity(0);
        _newsBanner.Visible = false;
        _newsEvents.Clear();
        _newsFileValid = false;
        _nextNewsReadUtc = 0;
        _newsReadError = "";

        _lastEntryUtc = DateTime.MinValue;
        _lastNetQuantity = 0;
        _positionStateInitialized = false;
        _allSafeAlerted = false;

        StatusMessage = null;
    }

    private IAnnotation CreatePanelShape()
    {
        var shape = VAn.CreateAnnotation(AnnotationType.Rectangle);
        shape.Area = ChartAreaRef.Main;
        shape.CoordinateXType = CoordinateTypeEnum.Absolute;
        shape.CoordinateYType = CoordinateTypeEnum.Absolute;
        shape.UseAxisWithSpace = false;
        shape.PlotForeground = true;
        shape.Margin = MarginEnum.None;
        shape.PixelMargin = 0;
        shape.MinPxForMargin = 0;
        shape.Visible = false;
        VAn.AddAnnotation(IndVars.Ann_List, shape);
        return shape;
    }

    private IAnnotation CreateText(bool bold, int fontSize)
    {
        var label = VAn.CreateAnnotation(AnnotationType.Text);
        label.Area = ChartAreaRef.Main;
        label.CoordinateXType = CoordinateTypeEnum.Absolute;
        label.CoordinateYType = CoordinateTypeEnum.Absolute;
        label.UseAxisWithSpace = false;
        label.PlotForeground = true;
        label.Margin = MarginEnum.None;
        label.PixelMargin = 0;
        label.MinPxForMargin = 0;
        label.Visible = false;
        label.TextAlign = TextAlignment.VLeftHTop;
        label.ForeColor = PositionFlat.PrimaryColor;
        label.FontBold = bold;
        label.FontSize = fontSize;
        VAn.AddAnnotation(IndVars.FrontAnnList, label);
        return label;
    }

    public override void OnEnd(bool isRt)
    {
        if (_panel == null)
            return;

        decimal net = TradingApi.PositionNetQuantity;
        if (isRt) UpdateTradeLots(net);

        // Size to the displayed rows rather than the configured row capacity.
        // Measure the chart to avoid large gaps on tall charts.
        UpdateNewsBanner(isRt);
        const int shownRows = 1;
        int newsLines = _newsBanner.Visible ? _newsBanner.Text.Split('\n').Length : 0;
        double pixelHeight = 650, pixelWidth = 1000;
        try
        {
            var measures = VAn.GetChartAreaMeasures(ChartAreaRef.Main);
            if (measures.PixelHeight > 0) pixelHeight = measures.PixelHeight;
            if (measures.PixelWidth > 0) pixelWidth = measures.PixelWidth;
        }
        catch (Exception) { /* Fall back to conservative dimensions. */ }
        double linePixels = Math.Max(18, FontSize * 1.8);
        double line = linePixels / pixelHeight;
        double pad = 8 / pixelHeight;
        double newsLine = Math.Max(19, (FontSize + 1) * 1.8) / pixelHeight;
        double newsHeight = newsLines == 0 ? 0 : 2 * pad + newsLines * newsLine;
        double requestedHeight = 5 * pad + (4 + shownRows) * line + newsHeight;
        double layoutScale = Math.Min(1.0, .95 / requestedHeight);
        double panelHeight = requestedHeight * layoutScale;
        double desiredWidth = Math.Max(360, FontSize * 36) / pixelWidth;
        GetPanelBounds(panelHeight, Math.Clamp(desiredWidth, .20, .96), out double left, out double top, out double right, out double bottom);

        _layout.Clear();
        AddBox(_panel, left, top, right, bottom);

        double width = right - left;
        double textX = left + width * 0.045;
        double[] columnX = { textX, left + width * .24, left + width * .39, left + width * .69 };
        double dividerHeight = 1.0 / pixelHeight;

        _title.X = textX;
        _title.Y = top + pad * layoutScale;
        _title.FontSize = FontSize + 1;
        _title.Text = "TRADE HOLD TIMER | v1.5";

        AddBox(_headerDivider, textX, top + (pad + line) * layoutScale,
            right - width * .045, top + (pad + line) * layoutScale + dividerHeight);
        string[] headers = { "SIDE", "QTY", "ELAPSED", "STATUS" };
        for (int j = 0; j < 4; j++)
        {
            var header = _columnLabels[j];
            header.X = columnX[j];
            header.Y = top + (2 * pad + line) * layoutScale;
            header.FontSize = FontSize;
            header.Text = headers[j];
            header.ForeColor = PanelMuted.PrimaryColor;
            AddLabel(header);
        }

        double rowStartY = top + (2 * pad + 2 * line) * layoutScale;
        double rowSpacing = line * layoutScale;

        // One net position, one timer: reset on entry, reversal or scale-in.
        // A reduction cannot prove which lot was closed, so retain the timer.
        TimeSpan elapsed = _lastNetQuantity == 0 ? TimeSpan.Zero :
            DateTime.UtcNow - _lastEntryUtc;
        if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
        ColorRef positionColor = PositionFlat.PrimaryColor;
        string positionStatus = _lastNetQuantity == 0 ? "WAITING" : GetStatus(elapsed, out positionColor);
        string[] values = {
            _lastNetQuantity > 0 ? "LONG" : _lastNetQuantity < 0 ? "SHORT" : "FLAT",
            _lastNetQuantity == 0 ? "--" : Math.Abs(_lastNetQuantity).ToString(),
            FormatElapsed(elapsed), positionStatus
        };
        var cells = _rowCells[0];
        for (int j = 0; j < 4; j++)
        {
            var cell = cells[j];
            cell.X = columnX[j];
            cell.Y = rowStartY;
            cell.FontSize = FontSize;
            cell.ForeColor = positionColor;
            cell.Text = values[j];
            AddLabel(cell);
        }

        double statusDividerY = rowStartY + shownRows * rowSpacing;
        AddBox(_statusDivider, textX, statusDividerY, right - width * .045, statusDividerY + dividerHeight);
        _overallStatus.X = textX;
        _overallStatus.Y = statusDividerY + pad * layoutScale;
        _overallStatus.FontSize = FontSize;

        bool allSafeNow = false;

        if (_lastNetQuantity == 0)
        {
            _overallStatus.Text = "POSITION: WAITING";
            _overallStatus.ForeColor = PanelMuted.PrimaryColor;
        }
        else
        {
            double youngestSeconds = elapsed.TotalSeconds;

            if (youngestSeconds < MinimumHoldSeconds)
            {
                _overallStatus.Text = "POSITION: NOT ALL SAFE";
                _overallStatus.ForeColor = PositionHold.PrimaryColor;
            }
            else if (youngestSeconds < MinimumHoldSeconds + SafetyBufferSeconds)
            {
                _overallStatus.Text = "POSITION: MIN REACHED";
                _overallStatus.ForeColor = PositionMin.PrimaryColor;
            }
            else
            {
                allSafeNow = true;
                _overallStatus.Text = "POSITION: ALL SAFE";
                _overallStatus.ForeColor = PositionSafe.PrimaryColor;
            }
        }

        if (allSafeNow)
        {
            if (isRt && EnableAllSafeAlert && !_allSafeAlerted)
            {
                if (!string.IsNullOrWhiteSpace(AlertName?.SelValue))
                    VAn.PlayAlert(AlertName.SelValue);

                _allSafeAlerted = true;
            }
        }
        else
        {
            _allSafeAlerted = false;
        }

        _footer.X = textX;
        _footer.Y = _overallStatus.Y + line * layoutScale;
        _footer.FontSize = Math.Max(8, FontSize - 1);
        _footer.Text = $"Min {MinimumHoldSeconds}s · Safe {MinimumHoldSeconds + SafetyBufferSeconds}s";

        _title.ForeColor = PanelTitle.PrimaryColor;
        _columns.ForeColor = PanelMuted.PrimaryColor;
        _footer.ForeColor = PanelFooter.PrimaryColor;

        AddLabel(_title);
        AddLabel(_overallStatus);
        AddLabel(_footer);

        _newsBackground.Visible = false;
        if (_newsBanner.Visible)
        {
            double newsTop = _footer.Y + (line + pad) * layoutScale;
            AddBox(_newsBackground, left + width * .025, newsTop,
                right - width * .025, bottom - pad * layoutScale);
            _newsBanner.X = textX;
            _newsBanner.Y = newsTop + pad * .5 * layoutScale;
            AddLabel(_newsBanner);
        }
        ProjectPanel();
    }

    private void AddBox(IAnnotation shape, double x1, double y1, double x2, double y2)
    {
        _layout.Add((shape, x1, y1, x2, y2, false));
    }

    private void AddLabel(IAnnotation label)
    {
        _layout.Add((label, label.X, label.Y, 0, 0, true));
    }

    // The layout is kept in normalized screen coordinates, while the SDK
    // draws every element using absolute chart-axis coordinates.
    private void ProjectPanel()
    {
        if (_layout.Count == 0) return;
        if (AxisX == null || AxisY == null)
        {
            foreach (var item in _layout) item.Shape.Visible = false;
            return;
        }
        double xmin = AxisX.ViewMinimum, xmax = AxisX.ViewMaximum;
        double ymin = AxisY.ViewMinimum, ymax = AxisY.ViewMaximum;
        if (!double.IsFinite(xmin) || !double.IsFinite(xmax) ||
            !double.IsFinite(ymin) || !double.IsFinite(ymax) ||
            xmax <= xmin || ymax <= ymin)
        {
            foreach (var item in _layout) item.Shape.Visible = false;
            return;
        }
        foreach (var item in _layout)
        {
            item.Shape.X = xmin + item.X1 * (xmax - xmin);
            item.Shape.Y = ymax - item.Y1 * (ymax - ymin);
            if (!item.IsText)
            {
                item.Shape.X2 = xmin + item.X2 * (xmax - xmin);
                item.Shape.Y2 = ymax - item.Y2 * (ymax - ymin);
            }
            item.Shape.Visible = true;
        }
    }

    public override void OnResizeAxis(bool isFinal)
    {
        // Only reproject cached layout; never observe or reset trade lots here.
        ProjectPanel();
    }

    private void ReadNewsCalendar(long now)
    {
        _nextNewsReadUtc = now + 10;
        try
        {
            string path = string.IsNullOrWhiteSpace(NewsCalendarPath) ? NewsCalendarDefaults.Path : NewsCalendarPath;
            var lines = VAn.FileReadAllLines(path);
            if (lines == null || lines.Length == 0 || lines.Length > 1001)
                throw new FormatException("Empty or invalid calendar file.");
            var header = lines[0].Split('|');
            if (header.Length != 6 || header[0] != "DTHNEWS2" ||
                !long.TryParse(header[1], out long fetched) ||
                !long.TryParse(header[2], out long generated) ||
                !long.TryParse(header[3], out long from) ||
                !long.TryParse(header[4], out long to) ||
                fetched <= 0 || generated <= 0 || from <= 0 || to <= from ||
                generated > fetched + 120 || string.IsNullOrWhiteSpace(header[5]))
                throw new FormatException("Invalid calendar header.");
            var events = new List<NewsEvent>();
            for (int i = 1; i < lines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                var parts = lines[i].Split('|');
                if (parts.Length != 4 || !long.TryParse(parts[0], out long release) ||
                    release < from || release > to || parts[1].Length != 3 ||
                    (parts[2] != "scheduled" && parts[2] != "moved" && parts[2] != "tentative") ||
                    string.IsNullOrWhiteSpace(parts[3]) || parts[3].Length > 160)
                    throw new FormatException("Invalid calendar event.");
                events.Add(new NewsEvent { ReleaseUtc = release, Currency = parts[1],
                    Status = parts[2], Title = parts[3] });
            }
            // A provider may remove a release as soon as its scheduled time passes.
            // Retain recently observed events for the post-news interval unless
            // the new snapshot contains that same title/currency at another time.
            long postWindow = Math.Clamp(NewsPostWarningMinutes, 0, 60) * 60L;
            foreach (var previous in _newsEvents)
            {
                if (previous.ReleaseUtc > now || now - previous.ReleaseUtc >= postWindow) continue;
                if (events.Any(e => e.Currency == previous.Currency && e.Title == previous.Title)) continue;
                events.Add(previous);
            }
            events.Sort((a,b) => a.ReleaseUtc.CompareTo(b.ReleaseUtc));
            _newsEvents.Clear();
            _newsEvents.AddRange(events);
            _newsFetchedUtc = fetched; _newsGeneratedUtc = generated;
            _newsFromUtc = from; _newsToUtc = to;
            _newsFileValid = true;
            _newsReadError = "";
        }
        catch (Exception)
        {
            // Retain the last good in-memory snapshot, but surface the read failure.
            _newsReadError = "News file unavailable - run setup";
        }
    }

    private void UpdateNewsBanner(bool isRt)
    {
        if (_newsBanner == null) return;
        _newsBanner.Visible = false;
        if (!EnableNewsAlerts) return;

        _newsBanner.FontSize = Math.Max(11, FontSize + 1);
        _newsBanner.ForeColor = NewsErrorText.PrimaryColor;
        _newsBackground.BackColor = NewsErrorFill.PrimaryColor;
        _newsBackground.LineColor = NewsErrorBorder.PrimaryColor;

        if (PreviewNewsLayout)
        {
            _newsBackground.BackColor = NewsBeforeFill.PrimaryColor;
            _newsBackground.LineColor = NewsActiveBorder.PrimaryColor;
            _newsBanner.ForeColor = NewsActiveText.PrimaryColor;
            _newsBanner.Text = "TEST 14:30 USD Non-Farm Payrolls 09:42";
            _newsBanner.Visible = true;
            return;
        }
        if (VAn.IsReplayData)
        {
            _newsBanner.Text = "NEWS | Disabled during replay";
            _newsBanner.Visible = true;
            return;
        }
        long now = (long)(DateTime.UtcNow - UnixEpochUtc).TotalSeconds;
        if (now >= _nextNewsReadUtc || now < _nextNewsReadUtc - 10)
            ReadNewsCalendar(now);

        long window = Math.Clamp(NewsWarningMinutes, 1, 60) * 60L;
        long postWindow = Math.Clamp(NewsPostWarningMinutes, 0, 60) * 60L;
        bool fresh = _newsFileValid && _newsFetchedUtc <= now + 120 &&
            now - _newsFetchedUtc <= 2700 && now - _newsGeneratedUtc <= 5400 &&
            _newsFromUtc <= now && _newsToUtc >= now + window;
        var upcoming = new List<NewsEvent>();
        if (_newsFileValid)
        {
            foreach (var news in _newsEvents)
            {
                long remaining = news.ReleaseUtc - now;
                if ((remaining >= 0 && remaining <= window) ||
                    (remaining < 0 && -remaining < postWindow))
                    upcoming.Add(news);
            }
        }
        if (upcoming.Count == 0)
        {
            if (!fresh || _newsReadError.Length != 0)
            {
                _newsBanner.Text = "NEWS | " + (_newsReadError.Length != 0 ? _newsReadError : "Calendar stale / incomplete");
                _newsBanner.Visible = true;
            }
            else
            {
                _newsBanner.Text = isRt ? "NEWS | No active warning" : "NEWS | Waiting for live updates";
                _newsBackground.BackColor = NewsIdleFill.PrimaryColor;
                _newsBackground.LineColor = NewsIdleBorder.PrimaryColor;
                _newsBanner.ForeColor = NewsIdleText.PrimaryColor;
                _newsBanner.Visible = true;
            }
            return;
        }
        // Prioritize the release moment, then upcoming events, then post-news
        // warnings. Recent post-news events sort by the latest expiry first.
        upcoming = upcoming.OrderBy(e =>
            e.ReleaseUtc <= now && now - e.ReleaseUtc < 5 ? 0 :
            e.ReleaseUtc > now ? 1 : 2)
            .ThenBy(e => e.ReleaseUtc > now ? e.ReleaseUtc : -e.ReleaseUtc).ToList();
        var first = upcoming[0];
        long seconds = first.ReleaseUtc - now;
        bool releaseNow = seconds <= 0 && seconds > -5;
        bool postNews = seconds < 0 && !releaseNow;
        _newsBackground.BackColor = releaseNow ? NewsReleaseFill.PrimaryColor :
            postNews ? NewsAfterFill.PrimaryColor : NewsBeforeFill.PrimaryColor;
        _newsBackground.LineColor = postNews ? NewsAfterBorder.PrimaryColor :
            NewsActiveBorder.PrimaryColor;
        _newsBanner.ForeColor = postNews ? NewsAfterText.PrimaryColor :
            NewsActiveText.PrimaryColor;
        string text = "";
        for (int i = 0; i < Math.Min(3, upcoming.Count); i++)
        {
            var news = upcoming[i];
            string title = news.Title.Length > 27 ? news.Title.Substring(0, 24) + "..." : news.Title;
            string time = UnixEpochUtc.AddSeconds(news.ReleaseUtc).ToLocalTime().ToString("HH:mm");
            long remaining = news.ReleaseUtc - now;
            long counter = remaining < 0 ? Math.Max(0, postWindow + remaining) : remaining;
            string timer = remaining <= 0 && remaining > -5 ? "NOW" :
                (remaining < 0 ? "+" : "") + $"{counter / 60:00}:{counter % 60:00}";
            if (i > 0) text += "\n";
            text += $"{time} {news.Currency} {title} {timer}" +
                (news.Status == "tentative" ? " ?" : "");
        }
        if (upcoming.Count > 3) text += $"\n+{upcoming.Count - 3} more";
        if (!fresh || _newsReadError.Length != 0) text += "\nWARNING: calendar not verified / stale";
        if (!isRt) text += "\nWaiting for live updates";
        _newsBanner.Text = text;
        _newsBanner.Visible = true;
    }

    private void UpdateTradeLots(decimal net)
    {
        decimal previous = _lastNetQuantity;
        if (net == 0)
            _lastEntryUtc = DateTime.MinValue;
        else if (!_positionStateInitialized || previous == 0 ||
            Math.Sign(previous) != Math.Sign(net) || Math.Abs(net) > Math.Abs(previous))
        {
            _lastEntryUtc = DateTime.UtcNow;
            _allSafeAlerted = false;
        }
        _positionStateInitialized = true;
        _lastNetQuantity = net;
    }

    private string GetStatus(TimeSpan elapsed, out ColorRef color)
    {
        double seconds = elapsed.TotalSeconds;

        if (seconds < MinimumHoldSeconds)
        {
            color = PositionHold.PrimaryColor;
            return "HOLD";
        }

        if (seconds < MinimumHoldSeconds + SafetyBufferSeconds)
        {
            color = PositionMin.PrimaryColor;
            return "MIN REACHED";
        }

        color = PositionSafe.PrimaryColor;
        return "SAFE";
    }

    private static string FormatElapsed(TimeSpan elapsed)
    {
        int minutes = (int)elapsed.TotalMinutes;
        return $"{minutes:00}:{elapsed.Seconds:00}.{elapsed.Milliseconds / 100}";
    }

    private void GetPanelBounds(double panelHeight, double panelWidth, out double left, out double top, out double right, out double bottom)
    {
        const double leftMarginX = 0.02;
        const double rightMarginX = 0.02;
        const double marginY = 0.025;

        switch (PanelPosition)
        {
            case TradeHoldPanelPosition.TopLeft:
                left = leftMarginX;
                top = marginY;
                break;

            case TradeHoldPanelPosition.BottomLeft:
                left = leftMarginX;
                top = 1.0 - marginY - panelHeight;
                break;

            case TradeHoldPanelPosition.BottomRight:
                left = 1.0 - panelWidth - rightMarginX;
                top = 1.0 - marginY - panelHeight;
                break;

            case TradeHoldPanelPosition.TopRight:
            default:
                left = 1.0 - panelWidth - rightMarginX;
                top = marginY;
                break;
        }

        right = left + panelWidth;
        bottom = top + panelHeight;
    }
}
