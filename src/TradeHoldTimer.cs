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

    #region Color parameters

    // Direct ColorRef parameters use native color pickers without dummy plotted series.
    [Category("Colors - Panel")]
    [DisplayName("Background")]
    [VolCustom(CategoryIndex = 4, PropertyIndex = 0)]
    public ColorRef PanelFillColor { get; set; } = ColorRef.FromRgb(25, 28, 34);

    [Category("Colors - Panel")]
    [DisplayName("Border")]
    [VolCustom(CategoryIndex = 4, PropertyIndex = 1)]
    public ColorRef PanelBorderColor { get; set; } = ColorRef.FromRgb(85, 92, 104);

    [Category("Colors - Panel")]
    [DisplayName("Dividers")]
    [VolCustom(CategoryIndex = 4, PropertyIndex = 2)]
    public ColorRef PanelDividerColor { get; set; } = ColorRef.FromRgb(65, 72, 84);

    [Category("Colors - Panel")]
    [DisplayName("Title")]
    [VolCustom(CategoryIndex = 4, PropertyIndex = 3)]
    public ColorRef PanelTitleColor { get; set; } = ColorRef.FromRgb(245, 245, 248);

    [Category("Colors - Panel")]
    [DisplayName("Column headings / Waiting")]
    [VolCustom(CategoryIndex = 4, PropertyIndex = 4)]
    public ColorRef PanelMutedColor { get; set; } = ColorRef.FromRgb(175, 178, 188);

    [Category("Colors - Panel")]
    [DisplayName("Footer")]
    [VolCustom(CategoryIndex = 4, PropertyIndex = 5)]
    public ColorRef PanelFooterColor { get; set; } = ColorRef.FromRgb(150, 153, 163);

    [Category("Colors - Position")]
    [DisplayName("FLAT")]
    [VolCustom(CategoryIndex = 5, PropertyIndex = 0)]
    public ColorRef PositionFlatColor { get; set; } = ColorRef.FromRgb(230, 230, 235);

    [Category("Colors - Position")]
    [DisplayName("HOLD")]
    [VolCustom(CategoryIndex = 5, PropertyIndex = 1)]
    public ColorRef PositionHoldColor { get; set; } = IMethodAPI.GetColorRefForTheme(ColorReferenceEnum.Down, ColorTypeEnum.Text);

    [Category("Colors - Position")]
    [DisplayName("MIN REACHED")]
    [VolCustom(CategoryIndex = 5, PropertyIndex = 2)]
    public ColorRef PositionMinColor { get; set; } = ColorRef.Yellow;

    [Category("Colors - Position")]
    [DisplayName("SAFE")]
    [VolCustom(CategoryIndex = 5, PropertyIndex = 3)]
    public ColorRef PositionSafeColor { get; set; } = IMethodAPI.GetColorRefForTheme(ColorReferenceEnum.Up, ColorTypeEnum.Text);

    [Category("Colors - News")]
    [DisplayName("Before background")]
    [VolCustom(CategoryIndex = 6, PropertyIndex = 0)]
    public ColorRef NewsBeforeFillColor { get; set; } = ColorRef.FromRgb(125, 25, 35);

    [Category("Colors - News")]
    [DisplayName("Release background")]
    [VolCustom(CategoryIndex = 6, PropertyIndex = 1)]
    public ColorRef NewsReleaseFillColor { get; set; } = ColorRef.FromRgb(165, 29, 45);

    [Category("Colors - News")]
    [DisplayName("Before / Release border")]
    [VolCustom(CategoryIndex = 6, PropertyIndex = 2)]
    public ColorRef NewsActiveBorderColor { get; set; } = ColorRef.FromRgb(190, 65, 75);

    [Category("Colors - News")]
    [DisplayName("Before / Release text")]
    [VolCustom(CategoryIndex = 6, PropertyIndex = 3)]
    public ColorRef NewsActiveTextColor { get; set; } = ColorRef.FromRgb(255, 240, 240);

    [Category("Colors - News")]
    [DisplayName("After background")]
    [VolCustom(CategoryIndex = 6, PropertyIndex = 4)]
    public ColorRef NewsAfterFillColor { get; set; } = ColorRef.FromRgb(105, 67, 24);

    [Category("Colors - News")]
    [DisplayName("After border")]
    [VolCustom(CategoryIndex = 6, PropertyIndex = 5)]
    public ColorRef NewsAfterBorderColor { get; set; } = ColorRef.FromRgb(190, 133, 60);

    [Category("Colors - News")]
    [DisplayName("After text")]
    [VolCustom(CategoryIndex = 6, PropertyIndex = 6)]
    public ColorRef NewsAfterTextColor { get; set; } = ColorRef.FromRgb(255, 211, 150);

    [Category("Colors - News")]
    [DisplayName("Idle background")]
    [VolCustom(CategoryIndex = 6, PropertyIndex = 7)]
    public ColorRef NewsIdleFillColor { get; set; } = ColorRef.FromRgb(36, 42, 50);

    [Category("Colors - News")]
    [DisplayName("Idle border")]
    [VolCustom(CategoryIndex = 6, PropertyIndex = 8)]
    public ColorRef NewsIdleBorderColor { get; set; } = ColorRef.FromRgb(75, 81, 92);

    [Category("Colors - News")]
    [DisplayName("Idle text")]
    [VolCustom(CategoryIndex = 6, PropertyIndex = 9)]
    public ColorRef NewsIdleTextColor { get; set; } = ColorRef.FromRgb(175, 181, 192);

    [Category("Colors - News")]
    [DisplayName("Calendar error background")]
    [VolCustom(CategoryIndex = 6, PropertyIndex = 10)]
    public ColorRef NewsErrorFillColor { get; set; } = ColorRef.FromRgb(95, 52, 20);

    [Category("Colors - News")]
    [DisplayName("Calendar error border")]
    [VolCustom(CategoryIndex = 6, PropertyIndex = 11)]
    public ColorRef NewsErrorBorderColor { get; set; } = ColorRef.FromRgb(165, 104, 46);

    [Category("Colors - News")]
    [DisplayName("Calendar error text")]
    [VolCustom(CategoryIndex = 6, PropertyIndex = 12)]
    public ColorRef NewsErrorTextColor { get; set; } = ColorRef.FromRgb(255, 240, 220);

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
    private IAnnotation _footer;

    private DateTime _lastEntryUtc;
    private decimal _lastNetQuantity;
    private bool _positionStateInitialized;
    private bool _positionSafe;
    private bool _hasDisplayState;
    private bool _displayNews;

    public override void OnSet(bool setDefault, bool themeOverride)
    {
        OnEndCall = CallHandler.HistRT;
        OnResizeCall = CallHandler.HistRT;
        // Do not repeat the timer settings in the platform's chart legend.
        // The registered indicator name is controlled by DeepCharts itself.
        Description = "";
    }

    public override void OnLoad()
    {
        _layout.Clear();
        _hasDisplayState = false;
        _displayNews = false;
        // Use the same native absolute-coordinate renderer as DeepLens.
        // Relative rectangle coordinates have not produced reliable fills.
        _panel = CreatePanelShape();
        _panel.BackColor = PanelFillColor;
        _panel.LineColor = PanelBorderColor;
        _panel.LineWidth = 1;

        _newsBackground = CreatePanelShape();
        _newsBackground.LineWidth = 1;
        _newsBackground.LineColor = NewsActiveBorderColor;

        _headerDivider = CreatePanelShape();
        _statusDivider = CreatePanelShape();
        _headerDivider.BackColor = _statusDivider.BackColor = PanelDividerColor;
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
        _positionSafe = false;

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
        label.ForeColor = PositionFlatColor;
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

        UpdateNewsBanner(isRt);
        _displayNews = _newsBanner.Visible;

        // Count only until the safety threshold. SAFE is latched separately
        // from the timer, and is cleared only on flat, entry, reversal or scale-in.
        TimeSpan elapsed = _lastNetQuantity == 0 || _positionSafe || _lastEntryUtc == DateTime.MinValue
            ? TimeSpan.Zero : DateTime.UtcNow - _lastEntryUtc;
        if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
        if (isRt && _lastNetQuantity != 0 && !_positionSafe &&
            _lastEntryUtc != DateTime.MinValue &&
            elapsed.TotalSeconds >= MinimumHoldSeconds + SafetyBufferSeconds)
        {
            _positionSafe = true;
            _lastEntryUtc = DateTime.MinValue;
            elapsed = TimeSpan.Zero;
            if (EnableAllSafeAlert && !string.IsNullOrWhiteSpace(AlertName?.SelValue))
                VAn.PlayAlert(AlertName.SelValue);
        }
        ColorRef positionColor = PositionFlatColor;
        string positionStatus = "WAITING";
        if (_lastNetQuantity != 0)
        {
            if (_positionSafe)
            {
                positionStatus = "SAFE";
                positionColor = PositionSafeColor;
            }
            else
                positionStatus = GetStatus(elapsed, out positionColor);
        }
        string[] values = {
            _lastNetQuantity > 0 ? "LONG" : _lastNetQuantity < 0 ? "SHORT" : "FLAT",
            _lastNetQuantity == 0 ? "--" : Math.Abs(_lastNetQuantity).ToString(),
            FormatElapsed(elapsed), positionStatus
        };
        var cells = _rowCells[0];
        for (int j = 0; j < 4; j++)
        {
            cells[j].Text = values[j];
            cells[j].ForeColor = positionColor;
        }

        _hasDisplayState = true;
        RefreshLayout();
    }

    // Never cache an estimated chart size during startup. Until the desktop
    // reports valid dimensions, defer drawing rather than stretching the panel.
    private void RefreshLayout()
    {
        if (!_hasDisplayState || _panel == null) return;
        double pixelWidth, pixelHeight;
        try
        {
            var measures = VAn.GetChartAreaMeasures(ChartAreaRef.Main);
            pixelWidth = measures.PixelWidth;
            pixelHeight = measures.PixelHeight;
        }
        catch (Exception)
        {
            HidePanel();
            return;
        }
        if (!double.IsFinite(pixelWidth) || !double.IsFinite(pixelHeight) ||
            pixelWidth <= 0 || pixelHeight <= 0)
        {
            HidePanel();
            return;
        }
        BuildLayout(pixelWidth, pixelHeight);
    }

    private void HidePanel()
    {
        foreach (var item in _layout) item.Shape.Visible = false;
        _newsBanner.Visible = false;
        _newsBackground.Visible = false;
    }

    private void BuildLayout(double pixelWidth, double pixelHeight)
    {
        const int shownRows = 1;
        int newsLines = _displayNews ? _newsBanner.Text.Split('\n').Length : 0;
        double linePixels = Math.Max(18, FontSize * 1.8);
        double line = linePixels / pixelHeight;
        double pad = 8 / pixelHeight;
        double newsLine = Math.Max(19, (FontSize + 1) * 1.8) / pixelHeight;
        double compactGap = 3 / pixelHeight;
        double newsPad = 4 / pixelHeight;
        double footerLine = Math.Max(13, (FontSize - 1) * 1.6) / pixelHeight;
        double newsHeight = newsLines == 0 ? 0 : compactGap + 2 * newsPad + newsLines * newsLine;
        // Title, column headings, one position row, compact footer, news.
        // The removed overall status is already represented by STATUS.
        double requestedHeight = 3 * pad + (2 + shownRows) * line + compactGap + footerLine + newsHeight;
        double layoutScale = Math.Min(1.0, .95 / requestedHeight);
        double panelHeight = requestedHeight * layoutScale;
        double desiredWidth = Math.Max(360, FontSize * 36) / pixelWidth;
        GetPanelBounds(panelHeight, Math.Min(desiredWidth, .96), out double left, out double top, out double right, out double bottom);

        _layout.Clear();
        AddBox(_panel, left, top, right, bottom);

        double width = right - left;
        double textX = left + width * 0.045;
        double[] columnX = { textX, left + width * .24, left + width * .39, left + width * .69 };
        double dividerHeight = 1.0 / pixelHeight;

        _title.X = textX;
        _title.Y = top + pad * layoutScale;
        _title.FontSize = FontSize + 1;
        _title.Text = "TRADE HOLD TIMER | v1.11";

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
            header.ForeColor = PanelMutedColor;
            AddLabel(header);
        }

        double rowStartY = top + (2 * pad + 2 * line) * layoutScale;
        double rowSpacing = line * layoutScale;

        var cells = _rowCells[0];
        for (int j = 0; j < 4; j++)
        {
            var cell = cells[j];
            cell.X = columnX[j];
            cell.Y = rowStartY;
            cell.FontSize = FontSize;
            AddLabel(cell);
        }

        double statusDividerY = rowStartY + shownRows * rowSpacing;
        AddBox(_statusDivider, textX, statusDividerY, right - width * .045, statusDividerY + dividerHeight);
        _footer.X = textX;
        _footer.Y = statusDividerY + compactGap * layoutScale;
        _footer.FontSize = Math.Max(8, FontSize - 1);
        _footer.Text = $"Min {MinimumHoldSeconds}s · Safe {MinimumHoldSeconds + SafetyBufferSeconds}s";

        _title.ForeColor = PanelTitleColor;
        _columns.ForeColor = PanelMutedColor;
        _footer.ForeColor = PanelFooterColor;

        AddLabel(_title);
        AddLabel(_footer);

        _newsBackground.Visible = false;
        if (_displayNews)
        {
            double newsTop = _footer.Y + (footerLine + compactGap) * layoutScale;
            AddBox(_newsBackground, left + width * .025, newsTop,
                right - width * .025, bottom - pad * layoutScale);
            _newsBanner.X = textX;
            _newsBanner.Y = newsTop + newsPad * layoutScale;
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
        // Resize and startup layout changes must remeasure the chart.
        // Only rebuild geometry; do not read trades, reset timers or play sounds.
        RefreshLayout();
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
        _newsBanner.ForeColor = NewsErrorTextColor;
        _newsBackground.BackColor = NewsErrorFillColor;
        _newsBackground.LineColor = NewsErrorBorderColor;

        if (PreviewNewsLayout)
        {
            _newsBackground.BackColor = NewsBeforeFillColor;
            _newsBackground.LineColor = NewsActiveBorderColor;
            _newsBanner.ForeColor = NewsActiveTextColor;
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
        // The weekly schedule is downloaded once per local day. Allow a
        // two-hour grace period for a missed or delayed daily refresh, but
        // never accept a snapshot outside its calendar coverage.
        const long maxCalendarAge = 26 * 60 * 60L;
        string calendarIssue = "";
        if (_newsReadError.Length != 0) calendarIssue = _newsReadError;
        else if (!_newsFileValid) calendarIssue = "Calendar unavailable";
        else if (_newsFetchedUtc > now + 120 || _newsGeneratedUtc > now + 120)
            calendarIssue = "Calendar clock mismatch";
        else if (_newsFromUtc > now) calendarIssue = "Calendar not yet valid";
        else if (_newsToUtc < now + window) calendarIssue = "Calendar coverage expired";
        else if (now - _newsFetchedUtc > maxCalendarAge || now - _newsGeneratedUtc > maxCalendarAge)
        {
            long ageHours = Math.Max(now - _newsFetchedUtc, now - _newsGeneratedUtc) / 3600;
            calendarIssue = $"Calendar stale ({ageHours}h)";
        }
        bool fresh = calendarIssue.Length == 0;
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
            if (!fresh)
            {
                _newsBanner.Text = "NEWS | " + calendarIssue;
                _newsBanner.Visible = true;
            }
            else
            {
                // Show the next event for the current local calendar day, even
                // outside the active warning window. Do not imply tomorrow's
                // event is today, and never hide an active warning.
                var today = DateTime.UtcNow.ToLocalTime().Date;
                var next = _newsEvents.Where(e => e.ReleaseUtc > now &&
                    UnixEpochUtc.AddSeconds(e.ReleaseUtc).ToLocalTime().Date == today)
                    .OrderBy(e => e.ReleaseUtc).FirstOrDefault();
                if (!isRt)
                    _newsBanner.Text = "NEWS | Waiting for live updates";
                else if (next != null)
                {
                    string nextTime = UnixEpochUtc.AddSeconds(next.ReleaseUtc).ToLocalTime().ToString("HH:mm");
                    string nextTitle = next.Title.Length > 27 ? next.Title.Substring(0, 24) + "..." : next.Title;
                    _newsBanner.Text = $"NEXT NEWS | {nextTime} {next.Currency}\n{nextTitle}" +
                        (next.Status == "tentative" ? " ?" : "");
                }
                else if (_newsToUtc >= (long)(today.AddDays(1).ToUniversalTime() - UnixEpochUtc).TotalSeconds - 1)
                    _newsBanner.Text = "NEWS | No more news today";
                else
                    _newsBanner.Text = "NEWS | No active warning";
                _newsBackground.BackColor = NewsIdleFillColor;
                _newsBackground.LineColor = NewsIdleBorderColor;
                _newsBanner.ForeColor = NewsIdleTextColor;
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
        _newsBackground.BackColor = releaseNow ? NewsReleaseFillColor :
            postNews ? NewsAfterFillColor : NewsBeforeFillColor;
        _newsBackground.LineColor = postNews ? NewsAfterBorderColor :
            NewsActiveBorderColor;
        _newsBanner.ForeColor = postNews ? NewsAfterTextColor :
            NewsActiveTextColor;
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
        if (!fresh) text += "\nWARNING: " + calendarIssue;
        if (!isRt) text += "\nWaiting for live updates";
        _newsBanner.Text = text;
        _newsBanner.Visible = true;
    }

    private void UpdateTradeLots(decimal net)
    {
        decimal previous = _lastNetQuantity;
        if (net == 0)
        {
            _lastEntryUtc = DateTime.MinValue;
            _positionSafe = false;
        }
        else if (!_positionStateInitialized || previous == 0 ||
            Math.Sign(previous) != Math.Sign(net) || Math.Abs(net) > Math.Abs(previous))
        {
            _lastEntryUtc = DateTime.UtcNow;
            _positionSafe = false;
        }
        // Partial exits retain the existing active timer or latched SAFE state.
        _positionStateInitialized = true;
        _lastNetQuantity = net;
    }

    private string GetStatus(TimeSpan elapsed, out ColorRef color)
    {
        double seconds = elapsed.TotalSeconds;

        if (seconds < MinimumHoldSeconds)
        {
            color = PositionHoldColor;
            return "HOLD";
        }

        if (seconds < MinimumHoldSeconds + SafetyBufferSeconds)
        {
            color = PositionMinColor;
            return "MIN REACHED";
        }

        color = PositionSafeColor;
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
