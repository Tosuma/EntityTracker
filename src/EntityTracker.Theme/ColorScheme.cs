namespace EntityTracker.Theme;

/// <summary>
/// Every colour in EntityTracker: the app, its charts and the exported Project report. This is the only
/// place a colour is defined. <see cref="Base"/> names each colour once; every other section assigns a
/// base colour to one part of the application. To recolour something, change its assignment below
/// (or a base value, to change everything that uses it) and rebuild.
/// </summary>
/// <remarks>
/// The app's text, page, card, border and focus colours are not here: they follow the Windows light or
/// dark theme (Fluent) and change with it.
/// </remarks>
public static class ColorScheme
{
    /// <summary>The base colours. Every assignment below is one of these.</summary>
    public static class Base
    {
        // Brand
        public const string DarkGreen = "#141E1E";
        public const string Green100 = "#123836";
        public const string Green90 = "#2A4C4A";
        public const string Green80 = "#41605E";
        public const string Green60 = "#718886";
        public const string Green40 = "#A0AFAF";
        public const string Green30 = "#B8C3C3";
        public const string Green20 = "#D0D7D7";
        public const string Green10 = "#E7EBEB";
        public const string White = "#FFFFFF";
        /// <summary>No colour at all: the surface behind shows through.</summary>
        public const string None = "#00000000";
        public const string Black = "#000000";
        public const string Coral = "#FF6359";
        public const string CoralHover = "#FF786F";

        // Supporting colours
        public const string DeepTeal = "#0F6455";
        public const string Amber = "#D9922E";
        public const string PaleAmber = "#F6D9A8";
        public const string SelectionAmber = "#C8821E";
        public const string DeepCoral = "#C2382F";
        public const string Blush = "#FFE4E1";
        public const string Slate = "#55615F";
        public const string Mist = "#F6F8F8";
        public const string Snow = "#FAFBFB";
        public const string Frost = "#FBFCFC";
        public const string NotificationBlue = "#A6DCEB";
        public const string NotificationGreen = "#96E4AD";
        public const string NotificationRed = "#FF9C94";
        public const string NotificationYellow = "#FFD188";
    }

    /// <summary>
    /// Development statuses: badges, Overview cards, the "% implemented" bar, the dependency graph, the
    /// progress charts and the exported report.
    /// </summary>
    /// <remarks>
    /// Brand colours only. In progress and Reworking share one colour: both mean the entity is being worked
    /// on. Coral, the colour that asks for attention, is kept for Blocked; Rework needed is a calm mint, as
    /// the entity is done and blocks nothing. The dependency graph also draws a glyph per status, so a status
    /// is never told by colour alone. Not relevant is hollow: no fill and a dashed Green 60 edge, as it is out
    /// of scope and counts toward nothing.
    /// </remarks>
    public static class Status
    {
        public static readonly StatusColor NotStarted = new(Base.Green40, Base.DarkGreen);
        public static readonly StatusColor InProgress = new(Base.Green80, Base.White);
        public static readonly StatusColor ReworkNeeded = new(Base.NotificationGreen, Base.DarkGreen);
        public static readonly StatusColor Reworking = InProgress;
        public static readonly StatusColor Blocked = new(Base.Coral, Base.DarkGreen);
        public static readonly StatusColor DevelopmentCompleted = new(Base.DeepTeal, Base.White);
        public static readonly StatusColor Reconciled = new(Base.Green100, Base.White);
        public static readonly StatusColor NotRelevant = new(Base.None, Base.Green60, Base.Green60);
    }

    /// <summary>
    /// Work statuses in the app: the Overview's and the dashboard's work status badges. They share the
    /// development status colours where the meaning matches; waiting on dependencies is a soft pale amber,
    /// visible without competing with Blocked.
    /// </summary>
    public static class WorkStatus
    {
        public static readonly StatusColor Ready = Status.NotStarted;
        public static readonly StatusColor WaitingOnDependencies = new(Base.PaleAmber, Base.DarkGreen);
        public static readonly StatusColor Blocked = Status.Blocked;
        public static readonly StatusColor InProgress = Status.InProgress;
        public static readonly StatusColor Completed = Status.DevelopmentCompleted;
        public static readonly StatusColor Reconciled = Status.Reconciled;
        public static readonly StatusColor NotRelevant = Status.NotRelevant;
    }

    /// <summary>Work statuses in the exported report's tables: the same colours as in the app.</summary>
    public static class ReportWorkStatus
    {
        public static readonly StatusColor Ready = WorkStatus.Ready;
        public static readonly StatusColor WaitingOnDependencies = WorkStatus.WaitingOnDependencies;
        public static readonly StatusColor Blocked = WorkStatus.Blocked;
        public static readonly StatusColor InProgress = WorkStatus.InProgress;
        public static readonly StatusColor Completed = WorkStatus.Completed;
        public static readonly StatusColor Reconciled = WorkStatus.Reconciled;
        public static readonly StatusColor NotRelevant = WorkStatus.NotRelevant;
    }

    /// <summary>The rest of the app. Each entry becomes the brush "Brush.&lt;path&gt;", e.g. Brush.Surface.Primary.</summary>
    public static class App
    {
        public const string Accent = Base.Coral;

        public static class Text
        {
            public const string OnDark = Base.White;
            public const string OnDarkMuted = Base.Green10;
        }

        public static class Surface
        {
            public const string Primary = Base.Green100;
            public static readonly Tint Selected = new(Base.Green60, 0.30);
        }

        /// <summary>The scrim behind dialogs; Strong for focused catalog dialogs.</summary>
        public static class Overlay
        {
            public static readonly Tint Default = new(Base.DarkGreen, 0.60);
            public static readonly Tint Strong = new(Base.DarkGreen, 0.84);
        }

        /// <summary>
        /// "Recon. outdated" under a status: the entity was reconciled and has changed since, so it needs
        /// checking again. A soft wash of Amber, see-through so it suits the light and the dark page; the
        /// badge's text follows the theme and its Warning icon is the caution amber.
        /// </summary>
        public static readonly Tint ReconciliationOutdated = new(Base.Amber, 0.22);

        public static class Notification
        {
            public const string Information = Base.NotificationBlue;
            public const string Success = Base.NotificationGreen;
            public const string Failure = Base.NotificationRed;
            public const string Action = Base.NotificationYellow;
        }

        /// <summary>Review surfaces: possibly removed items, and retained warnings.</summary>
        public static class Review
        {
            public static class Missing
            {
                public const string Header = Base.Coral;
                public static readonly Tint Surface = new(Base.Coral, 0.10);
                public const string Border = Base.Coral;
            }

            public static class Warning
            {
                public const string Header = Base.Amber;
                public static readonly string Surface = WithAlpha(Base.Amber, 0x40);
                public const string Border = Base.Amber;
            }
        }

        /// <summary>
        /// The notification area icon's right-click menu. Windows draws that menu itself, outside the app's
        /// Fluent theme, so it gets its own light and dark colours, used with the app's effective theme.
        /// </summary>
        public static class NotificationAreaMenu
        {
            public static class Light
            {
                public const string Background = Base.White;
                public const string Text = Base.DarkGreen;
                public const string DisabledText = Base.Green60;
                public const string Hover = Base.Green10;
                public const string Separator = Base.Green20;
                public const string Border = Base.Green20;
            }

            public static class Dark
            {
                public const string Background = Base.DarkGreen;
                public const string Text = Base.White;
                public const string DisabledText = Base.Green40;
                public const string Hover = Base.Green90;
                public const string Separator = Base.Green80;
                public const string Border = Base.Green90;
            }
        }

        public static class Graph
        {
            /// <summary>Selected entities in the dependency graph.</summary>
            public const string Selection = Base.SelectionAmber;

            /// <summary>Text on a status colour in the tree view: dark on light colours, light on dark.</summary>
            public const string LabelOnLight = Base.Black;
            public const string LabelOnDark = Base.White;
        }
    }

    /// <summary>
    /// Progress charts: saved as images, in the exported report, and in the app's light theme. The trend
    /// lines use brand colours that read on light and dark canvases alike.
    /// </summary>
    public static class Chart
    {
        public const string Canvas = Base.White;
        public const string Text = Base.DarkGreen;
        public const string Grid = Base.Green20;
        public const string Entities = Base.Green80;
        public const string Implemented = Base.DeepTeal;
        public const string ReadyTrend = Base.Green60;
        public const string WaitingTrend = Base.Amber;
        /// <summary>The target line: the number of active entities the implemented line works towards.</summary>
        public const string Target = Base.Coral;
        /// <summary>
        /// The development status pie's slices, one per status in the order the chart lists them (Not
        /// started, Blocked, In progress, Rework needed, Reworking, Completed, Reconciled). A standard
        /// categorical palette rather than the status colours: evenly light, and told apart with colour
        /// blindness. Slices have no borders.
        /// </summary>
        public static readonly IReadOnlyList<string> Categories =
            ["#2A78D6", "#EB6834", "#1BAF7A", "#EDA100", "#E87BA4", "#008300", "#6250D6"];
        public const string TooltipBackground = Base.White;
    }

    /// <summary>
    /// The app's on-screen progress charts in the dark theme, drawn on the dark card. Saved and copied
    /// images and the exported report always use the light <see cref="Chart"/> colours.
    /// </summary>
    public static class DarkChart
    {
        public const string Text = Base.Green10;
        public const string Grid = Base.Green90;
        public const string TooltipBackground = Base.Green100;
        /// <summary>The pie's slices on the dark card: <see cref="Chart.Categories"/>, stepped for the dark canvas.</summary>
        public static readonly IReadOnlyList<string> Categories =
            ["#3987E5", "#D95926", "#199E70", "#C98500", "#D55181", "#008300", "#9085E9"];
    }

    /// <summary>
    /// The exported report's page. Each entry is the CSS variable "--&lt;kebab-name&gt;" in report.css, as are
    /// the base colours (for example --green-100).
    /// </summary>
    public static class Report
    {
        public const string Ink = Base.DarkGreen;
        public const string Muted = Base.Slate;
        public const string Surface = Base.White;
        public const string Page = Base.Mist;
        public const string Border = Base.Green20;
        public const string Focus = Base.SelectionAmber;
        public const string OnDark = Base.White;
        public const string HeaderMeta = Base.Green20;
        public const string Attention = Base.DeepCoral;
        public const string RowStripe = Base.Snow;
        public const string Highlight = Base.PaleAmber;
    }

    /// <summary>Gets "#AARRGGBB": the colour with the given opacity built in.</summary>
    public static string WithAlpha(string color, byte alpha) =>
        $"#{alpha:X2}{color.TrimStart('#')}";
}

/// <summary>A status's background colour and the colour of the text on it.</summary>
/// <summary>A status's colours: its fill and text, and, for a hollow status, the dashed edge drawn instead of a fill.</summary>
public readonly record struct StatusColor(string Fill, string Text, string? Edge = null);

/// <summary>A colour drawn see-through, at the given opacity (0–1).</summary>
public readonly record struct Tint(string Color, double Opacity);
