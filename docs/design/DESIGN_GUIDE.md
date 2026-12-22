# EntityTracker design guide

This guide defines the visual language for EntityTracker's WPF interface and generated reports.
The application uses the built-in .NET 10 WPF Fluent theme as its control baseline. Use semantic
resources instead of choosing colors directly in individual screens or controls.

## Brand palette

| Name | Hex | Intended use |
| --- | --- | --- |
| Dark Green | `#141E1E` | Brand dark surface and report text |
| Green 100% | `#123836` | Primary actions, dark surfaces, reconciled work |
| Green 90% | `#2A4C4A` | Primary-action hover state |
| Green 80% | `#41605E` | Strong borders, in-progress and ready states |
| Green 60% | `#718886` | Development-completed state and supporting graphics |
| Green 40% | `#A0AFAF` | Not-started state and neutral graphics |
| Green 30% | `#B8C3C3` | Report support color |
| Green 20% | `#D0D7D7` | Report chart grids |
| Green 10% | `#E7EBEB` | Text on dark green and report backgrounds |
| White | `#FFFFFF` | Text on dark green and report/chart canvas |
| Coral | `#FF6359` | Rework, blocked/error states, destructive actions |

The application icon is existing artwork and is not recolored by this guide.

Synchronization review uses one additional amber warning palette for retained, non-fatal
unresolved dependencies. Its centralized header and border color is `#D9922E`; its surface is a
translucent tint over the current theme surface and its text follows the active system text color.
These values are not status colors and must not replace Coral for errors, removal, destructive
actions, or blocked states.

## Contrast and text

Normal text must meet a contrast ratio of at least 4.5:1. Application text, secondary text, cards,
page surfaces, borders, selection, and focus derive from the active Fluent/System resources so they
remain legible in Light, Dark, and System modes. The fixed brand combinations below remain the
supported defaults:

- Dark Green text on White, Green 10%, Green 20%, Green 30%, Green 40%, Green 60%, or Coral.
- White or Green 10% text on Green 80%, Green 90%, or Green 100%.

Do not use White text on Green 40% or Green 60%, or Green 10% text on Green 60%; those
combinations do not provide enough contrast for normal text. Prefer Dark Green text on those
lighter backgrounds. Use White text on the primary Green 100% background.

Secondary application text uses the active system secondary/disabled text color. Do not
communicate a status by color alone: pair color with a name, icon, count, or other textual
explanation.

## Appearance modes

- `System` is the default and follows the Windows light/dark setting through WPF's built-in theme.
- `Light` and `Dark` pin the application to that appearance.
- The local choice is stored in `settings.json`; it is not Project or Tracker data.
- Theme changes apply to open application-owned surfaces immediately. Native Windows dialogs and
  chrome may continue to use system-owned presentation.
- The app's progress charts follow the theme: axes, grid, legends and tooltips use `Chart` colours
  in Light and `DarkChart` colours in Dark, on the card surface. Saved and copied chart images and the
  exported report never derive colors from the live application theme; they are always light.

## Semantic colors

Status colors are shared by the overview, dashboards, dependency graph, progress charts, PNG exports
and the exported report. They use only the official brand colours:

- In progress and Reworking share one colour, since both mean someone is working on the entity; the
  graph tells them apart by their marks.
- Coral, the colour that asks for attention, is kept for Blocked.
- Rework needed is a calm mint: the entity is done but needs changes, and blocks nothing.
- Waiting on dependencies is a soft pale amber: visible, without competing with Blocked.
- Recon. outdated (an entity reconciled and changed since) is a soft, see-through wash of Amber
  (`App.ReconciliationOutdated`, 22%) with the theme's text in regular weight and the amber Warning icon:
  it asks for a check without weighing more than the status above it. The icon and the lighter, regular
  text keep it apart from the solid pale amber of Waiting on dependencies.
- Completed and Reconciled keep deep teal and the sidebar's Green 100.
- Not relevant is hollow: no fill, a dashed Green 60 edge and Green 60 text, as it is out of scope and
  counts toward nothing (`StatusColor.Edge`; a badge draws the dashed edge over its border).
  **Hide Not relevant entities** (Settings → Tracker) leaves them out of the Overview tables and the
  graph until the Not relevant card or the Status filter asks for them; counts and progress don't change.
  The Project report's entity table leaves them out unless **Include Not relevant entities** is ticked on
  the Report page. Where a sentence or a checkbox names the status, it is drawn as a chip
  (`StatusChipStyle`).

Every badge's text reads on its fill (4.5:1 or more). Status badges, legend dots and swatches have no
outline in either theme: in the dark theme the dark fills (Green 80, deep teal, Green 100) sit quietly on
the page, and the badge text carries the status.

The development status pie is the exception: as a chart it uses a standard categorical palette
(`Chart.Categories`, with `DarkChart.Categories` stepped for the dark card) instead of the status colours,
which are too alike to compare as slices. The slices have no borders, and the legend names each status.
The Progress over time chart draws implemented entities as a teal area (`Chart.Implemented`) and In progress,
Not started and Blocked as thin lines in the pie's colours for those statuses, so a status keeps its colour
across the charts. Its target line (today's active entities) is Coral (`Chart.Target`) and dashed, so it
stays apart from the orange Blocked line. The weekly chart has two bars a week, side by side, in the app, its
images and the exported report alike: the net change in implemented entities in `Chart.Implemented` (below zero
when more stopped being implemented than became implemented, so its axis has no floor at zero), and the
entities in progress at the week's end in the pie's In progress colour. Every chart title shows
a short description when pointed at (`ProgressChartPresentationBuilder.GetDescription`).
The line charts (Progress over time, and Ready to start vs waiting on dependencies) are plain lines, without a
dot on every point: over a long period the dots crowd the chart. In the exported report, a dot shows only
on the day being pointed at, with its tooltip.

| Meaning | Color | Graph mark |
| --- | --- | --- |
| Not started / Ready | Green 40 `#A0AFAF` | none |
| In progress | Green 80 `#41605E` | Play |
| Rework needed | Notification green `#96E4AD` | Important |
| Reworking | Green 80 `#41605E` | Fast Forward |
| Blocked | Coral `#FF6359` | Subtract |
| Development completed / Completed | Deep teal `#0F6455` | Checkmark |
| Reconciled | Green 100 `#123836` | Checkmark Starburst |
| Not relevant | none, dashed Green 60 `#718886` edge and text | Prohibited |
| Waiting on dependencies | Pale amber `#F6D9A8` | (work status only) |
| Recon. outdated | Amber `#D9922E` at 22%, theme text | Warning (badge under the status, not in the graph) |
| Unresolved reference warning | Warning palette | Dependencies on names no entity has yet, in the Overview, entity details and the dependency graph |

A status is never told by colour alone: badges carry their name, and the dependency graph draws the
mark above inside each node large enough to read, and in its legend. Each mark is a filled Fluent System
Icon (from `Themes/EntityTrackerIcons.xaml`) in the status's text colour; in the tree, a Not relevant box
shows Prohibited in its empty band. The Warning icon is always amber (the caution colour), so a warning stays distinct from a
coral error. The Project dashboard's aggregate progress boxes carry no warning icons: each
status count shows its status colour as a 5 px bar along its left edge, with no outline. Active is not
a status and stays plain. The Overview's summary cards look the same: no box at rest, a 5 px status bar
(Total has none; Not relevant uses its Green 60 edge colour). Hovering shows a rounded box
(`Brush.Surface.Hover`), as a sidebar item does, and the selected card keeps its box
(`Brush.Surface.Selected` with a `Brush.Border.Medium` edge). Clicking the selected card again clears its
filter and returns to Total, keeping the sort; Total counts as selected whenever nothing is filtered.
The Project dashboard's Entity comparison uses the same card (`SummaryFilterButtonStyle`, in
`Themes/EntityTrackerComponents.xaml`). Blocked, Waiting on dependencies and Rework carry their status
colours (Waiting on dependencies its work status's pale amber); Missing, Different scope, Done vs stuck
and Unresolved are not statuses and carry a neutral Green 60 bar. Total comes first, with no bar, and works as on the Overview:
the comparison opens on every entity with Total chosen, and Total clears the cards. Unlike the Overview's
status cards, the comparison's cards add up: each chosen card adds its entities, since one entity can be
in several categories. A card with no entities is disabled.

**What's new** (Settings › About and the required-update screen) lists release notes, one per version,
newest first: the version and date in semibold over its message in secondary text (`ReleaseNoteTemplate`),
in a scroll area so many skipped versions don't push the rest of the page away. Its heading says what it
lists: "What's new in 1.1.0" before an update, "What's new since 1.0.0" after one.

A **due date** is shown as day-month-year with leading zeros (`dd-MM-yyyy`, 26-10-2026; `DueDateText`) in
the Overview's Due column, the details pane and the export, and as "—" when
there is none. It has no colour or icon: the order already puts the most urgent dates first. Date pickers
keep the Fluent `DatePicker` and the Windows date format.

"Implemented" (Completed, Reconciled, Rework needed and Reworking) explains itself without a description.
Wherever the number shows (the dashboard's progress box and Tracker cards, Portfolio, the Overview's
"% implemented" card) a thin bar (`ImplementedComposition`, 6 px, no outline) shows its parts' shares of
the relevant entities, left to right Reconciled, Rework needed, Reworking and Completed, in their status
colours. Pointing at the number lists the four counts (`ImplementedBreakdown`), and the report's
headline gives them as its hover title. The Overview's card is a summary card: clicking it filters to
those four statuses, which selects their cards too. The focus ring shows outside the card and only for keyboard navigation, so a click never covers it. Error text uses the theme's
critical colour (`Brush.Critical`), not a status colour, since status colours are fills.

### Colour scheme

Every colour in the app, its charts and the exported Project report is defined in one file:
[`src/EntityTracker.Theme/ColorScheme.cs`](../../src/EntityTracker.Theme/ColorScheme.cs). Nothing
else defines a colour; a test fails if a hex value, `rgb()`/`rgba()` or a colour built from numbers
appears anywhere else in `src`.

- `ColorScheme.Base` names each colour once (the brand palette above plus a few supporting tints).
- The other sections assign a base colour to one part of the application:
  - `Status` and `WorkStatus`: a fill and a text colour per development and work status.
  - `ReportWorkStatus`: the exported report's work status badges (the same colours as the app).
  - `App`: everything else in the app (accent, surfaces, overlays, notifications, review, graph).
  - `Chart`: the progress charts saved as images, in the exported report, and in the app's light theme.
  - `DarkChart`: the text, grid and tooltip of the app's progress charts in the dark theme.
  - `Report`: the exported report's page (text, borders, highlights).
- To recolour one thing, change its assignment, for example
  `Status.InProgress = new(Base.Coral, Base.DarkGreen)`. To change a colour everywhere it is used,
  change its `Base` value. Rebuild; the app, the charts and the report all follow.
- Each status's text colour must keep 4.5:1 contrast with its fill, and each status fill 3:1 with the
  light and dark pages and cards; tests check both, and that no two statuses share a fill.

The app's text, page, card, border and focus colours are not in the scheme: they follow the Windows
light or dark theme through Fluent resources.

Coral is the primary accent color. Reserve it for conditions or actions that deserve attention
rather than using it as decoration. The synchronization-review warning palette is the sole
exception and distinguishes retained, non-fatal unresolved references from removal/error states.
Destructive actions require confirmation where the workflow already calls for it.

## Components and interaction states

- Pages, cards, controls, hover, selection, borders, focus, disabled states, and tooltips use the
  built-in Fluent behavior plus theme-aware semantic Fluent resources.
- Primary buttons use Green 100% with White text. Secondary buttons use the active card/text
  resources. Destructive buttons use Coral with Dark Green text.
- A cancel that throws away the user's progress takes a second press: the button's label changes to
  "Confirm cancel" and a line says what will not happen. The button keeps its width, sized for the
  longer label.
- Normal controls have a 32-pixel baseline height, data rows are 36 pixels, and table headers are
  40 pixels. Layout spacing follows a 4/8/12/16/24 scale; normal cards use a 6-pixel radius.
- Keyboard focus must remain visibly distinct in every appearance. Popups and editor overlays move
  focus into their first useful field and restore it to the invoker when closed.
- The Overview's bulk edit panel is an editor overlay: the same scrim, focus scope and footer
  (primary Apply, then Cancel). Each field starts at "Keep as is" so an unchanged field is never
  applied, and closing it with chosen changes asks before discarding them, as the editor does.
  The toolbar that opens it keeps a quick "Set status to" box with a secondary Apply status button,
  so a status-only change needs no panel; the Edit button stays the toolbar's one primary action.
- Page headers: every page starts with `PageHeader`: a title or, for a breadcrumb, `Heading`; optional
  `Tabs` and a description; and the toolbar as its child, in a `WrapPanel` with `PageToolbarStyle`.
- Inline code uses `InlineCodeStyle` for monospace text with a padded, rounded, theme-aware background.
  Use it for literal paths and examples in Help, and for exact entity names inside schema push and
  import reviews, entity archive and permanent-delete confirmations and the approval of repository
  deletions. Keep the whole sentence
  available to assistive technology and put focus on the surrounding interactive controls.
- A development status named in running text (Help, a setting's description) uses `StatusChipStyle`:
  the shape of inline code, in the status's own badge fill and text colour and the body font, with
  `Tag` set to the `DevelopmentStatus`. Not relevant is hollow, with its dashed edge, as on the badge.
  Tooltips, automation names and lowercase descriptive uses stay plain text, and the paragraph's full
  sentence stays available to assistive technology.
- Help uses the same topic list as Settings and opens on Getting started. Topic headings and short
  task sections make the articles scannable. Keep keyboard focus on the topic list. Page Up and Page
  Down scroll the article from there.
- Tabs: `TextTabControlStyle` and `TextTabItemStyle` put text tabs on a line across the page, with a short bar
  under the selected tab. A tab keeps the room of its bold label, so selecting one doesn't move the others.
- Text roles: page headings use `PageHeadingTextStyle`, section headings `SectionHeadingTextStyle` (one size on
  every page), card names `CardTitleTextStyle`, details panes `DetailsTitleTextStyle` and summary numbers
  `MetricValueTextStyle` or `CompactMetricValueTextStyle`. Don't set a size at 16 px or larger on a page.
- Primary actions: a page header has at most one primary (dark) button, placed last, and **Open** on a
  card is primary too, since it's what the card is for. New entity leads on Tracker and schema pages; exports are secondary. Sync now is primary only while
  something is waiting to be synced.
- Button labels never end in "…", even when the button opens a dialog or a file picker (Import,
  Export, Remove, Choose file). Menu items keep the Windows convention: "…" when the item opens a
  dialog (Naming style…, Convert to schema…). Text that reports work in progress ends in "…"
  (Loading…).
- Coral confirms anything that removes something from view: Archive, Recycle, Retire and Permanently delete.
- A deletion for everyone (the approval of repository deletions) starts with the totals per type ("859 of
  1,330 entities"). When it is large, the number of entities must be typed before **Approve deletion** is
  enabled. The list scrolls between the two, so both stay in view, and
  has a collapsible section (`Expander`) per Tracker, collapsed when there are more than 20 lines.
- Dialogs: every in-app dialog is a `ModalDialog`. It dims the page, keeps Tab inside, moves the focus in
  and back to what opened it, and closes on Esc (an open list inside takes the first Esc, and only the
  top dialog closes). Sizes: **Small** (560) for questions and short forms, **Medium** (680) for lists,
  **Large** (up to 960, as tall as the page allows) for editors and reviews. The title has one style
  (`DialogTitleTextStyle`); the footer puts the commit first and Cancel last on the right, and an action
  that removes something alone on the left. The questions import and sync stop to ask (the Git name and
  email, a merge review, an approval of repository deletions) are dialogs in the main window too, not
  windows of their own (`InAppDialogs`).
- Show more: details that unfold in place use an `Expander` (the Git card's Details, a schema's unpushed
  changes); a button only opens another view. Tables use `EntityTrackerDataGridStyle`, and every text
  column centres its text in the row (`CenteredCellTextStyle`). A list that chooses what a page shows,
  such as Settings' categories, uses `NavigationListItemStyle`: the sidebar's selected look.
- Reviews of changes (schema import, Push to trackers, merge review) share one layout: a summary of
  what is decided with the "for all" actions beside it, then sections by kind of change
  (`ReviewSectionStyle`, `ReviewSectionHeaderStyle`, `ReviewSectionDescriptionTextStyle`): removals
  first, then changes, then additions, each with its own "for all". A section holds a card per item
  (`ReviewItemCardStyle`), each difference as a sentence (`ReviewSentenceTextStyle`) and its choices
  under it (`ReviewChoiceStyle`); a card of changed dependencies first shows what each side depends on
  (`ReviewComparisonTextStyle`), marking what is removed and added. What needs no decision sits in a
  collapsed `Expander`. Once anything is decided, Cancel asks to confirm, with both labels in one cell
  so the button keeps its width. Push may leave items undecided; a merge and an import need every
  change decided. Import and push say Apply and Skip; a merge, choosing between two versions, says
  Keep this computer's and Keep the repository's. In an import a choice another choice decides is
  shown disabled with the reason under it.
- More actions: "…" on cards and page headers and "⋮" on table rows open the native menu (`ContextMenu`
  through `ActionMenu.Open`). Recycle is coral in that menu (`DangerMenuItemStyle`). A label doesn't repeat
  what the card already says: **Rename**, **Recycle**. Export is a popup because it says what will be
  exported before you choose a format.
- Notification area icon: its right-click menu is a WinForms menu (WPF has no notification area icon), so
  it can't use the Fluent theme. It draws itself in `ColorScheme.App.NotificationAreaMenu`, light or dark
  with the app's effective appearance: brand greens, with a rounded hover. **Open EntityTracker** is bold
  as the default action; information such as **Last synced** is a disabled item that doesn't light up.
  Items that need a Project or Tracker are disabled without one. Each page item shows the window first.
  **Check for updates** is the one item that keeps the menu open: it reads "Checking for updates", then
  **Install update (x.y.z)** or the result, so the update can be installed without reopening the menu.
  **Exit** never opens a hidden window: while it syncs first, the icon's tooltip and **Last synced** item
  read "Syncing before exit" and **Exit** reads **Exit without syncing**; a Windows notification follows
  only after a minute. The window opens only when the sync fails, to say why.
  While an update is waiting the icon carries a dot in `ColorScheme.App.Notification.Success`, the colour of
  the sidebar's update dot, set off from the icon by a transparent ring.
- Windows notifications (toasts): only for something that needs the user while the window may be hidden,
  today a new or required update found by an automatic check, once per version. They don't depend on the
  notification area icon, and **Show Windows notifications** in Settings › General turns them off. Each has
  one button for the next step (**Install update**, or **Open EntityTracker** for a required update);
  clicking the body opens the window. An optional update's goes after Windows' notification time; a
  required update's stays until dismissed (Windows' reminder style). The in-app notice is shown either way.
- Table column headers: a filterable column opens its flyout (filter values and, where it applies,
  Sort). A column with nothing to filter, such as Entity, sorts on click instead: A–Z, Z–A, then the
  default order. The whole header takes the click, not only its title. Both show the active sort
  with an up or down arrow in the Windows accent colour (Fluent's `AccentFillColorDefaultBrush`); a
  filter column's filter icon stays and turns the accent colour while the column is filtered or sorted.
- The Schemas page lists schemas as cards with the size and layout of the dashboard's Tracker
  cards (name, entity count, Open and a "…" menu). An open schema has two tabs under its breadcrumb,
  Entities and Dependency graph (the built-in Fluent tab strip). The schema is a page of the Project
  dashboard, so it gets no sidebar section of its own. Both tabs work like a Tracker's Overview and
  Dependency graph: selecting
  an entity shows its read-only details in a pane on the right (group, depends on, used by) with Edit,
  and Edit or New entity opens the entity dialog. The dialog has Create entity, Create and add another
  and Cancel for a new entity, and Save, Cancel and the destructive Remove at the far left for an
  existing one; removing asks in place, naming the entities that depend on it. The graph uses the
  dependency tree, without status colours to explain. The open schema's toolbar has Export (a
  menu of Excel workbook or CSV file, like the Overview's Export) and Import as secondary buttons
  before New entity, with the Arrow export up and Arrow import icons; Import schema on the list has
  the Arrow import icon too.
  Between the heading and the tabs, a card says whether the schema's Trackers are up to date; when
  they aren't, it expands to list the unpushed changes, with Push to trackers at its right. The push
  review is a Large dialog over the open schema: what a push does on one line, that a push never changes progress fields
  on a quieter line of its own, then a card per Tracker with changes, holding an `Expander` that starts
  open: its header names the Tracker and says how many are decided, and Apply all, Skip all and
  Decide later sit beside it, outside the header so they don't fold it. Inside are the import's
  sections (removed entities, renamed and regrouped, changed dependencies, new entities), each change
  with Apply and Skip, neither preselected, whose tooltips say exactly what each does. Apply all and
  Skip all for every Tracker sit above the cards, and up-to-date Trackers are folded into one
  "Already up to date" `Expander` below them. Undecided changes are left for a later push. A dependency on an entity being added or
  linked has its own choice and says that the target must also be accepted in the same push.
- Informational overlays use a translucent Dark Green scrim. Focused catalog-management dialogs
  use the stronger scrim semantic so background content cannot compete with the active form.
- Missing/removal and error states use Coral with Dark Green explanatory text. Synchronization
  review uses a pale Coral fill for possibly removed entities and the dedicated yellow warning
  palette for retained unresolved dependencies.
- Charts use Dark Green for axes and labels, Green 20% for grid lines, the status mapping above for
  categories, Green 80% for positive/ready trends, and Coral for negative/blocked trends.

## Scrolling

Scrollable content must move by pixels, including lists of suggestions. WPF list controls can
default to logical item scrolling, which jumps by whole rows. Choose the setting for the control:

| Content | WPF setting |
| --- | --- |
| Short `ListBox`, including a suggestion popup | Set `ScrollViewer.CanContentScroll="False"` on the list. |
| Page content or `ItemsControl` inside a `ScrollViewer` | Set `CanContentScroll="False"` on the viewer. |
| Large virtualized `DataGrid` or list | Keep `ScrollViewer.CanContentScroll="True"` and set `VirtualizingPanel.ScrollUnit="Pixel"` with virtualization and recycling enabled. The shared DataGrid style already sets the pixel scroll unit. |

The dependency dropdown can browse every eligible entity. Its list uses virtualization with
pixel scrolling and a maximum height of 240 pixels (about eight rows), rather than limiting
the number of available results.

Give an independently scrolling list a finite height or `MaxHeight` so its own viewer can scroll.
Avoid placing it inside an unbounded `StackPanel` or another `ScrollViewer` that takes over its
scrolling. Use `VerticalScrollBarVisibility="Auto"` unless the layout calls for a persistent bar.

`MainWindow` routes mouse-wheel input through `MouseWheelScrollRouter` so nested viewers use
the Windows wheel setting and keep one scroll owner during a gesture. Do not add a local wheel
handler to compensate for item scrolling; set the scroll unit correctly. WPF `Popup` content is
hosted in a separate window, so the main-window router does not receive its wheel events. Give
scrollable popup content an explicit pixel-scrolling setting and verify it with the mouse wheel.

When adding or changing a scrollable area, check that a wheel step can stop partway through a
row, that the intended viewer owns the scroll, and that scrolling remains usable at its top and
bottom boundaries. Check with enough content to overflow the viewport.

## Implementation rules

WPF resources are composed by
[`src/EntityTracker.Wpf/Themes/EntityTrackerTheme.xaml`](../../src/EntityTracker.Wpf/Themes/EntityTrackerTheme.xaml)
from palette/surface, typography/spacing, and component dictionaries. The component layer adjusts
density and semantic command importance without replacing built-in Fluent control templates.
Feature XAML should reference semantic brush keys such as `Brush.Text.Primary`,
`Brush.Surface.Card`, `Brush.Status.ReworkNeeded`, or the shared button styles. Do not add raw hex
values to feature XAML.

The scheme reaches each part through one adapter:

- WPF: [`Themes/ColorSchemeResources.cs`](../../src/EntityTracker.Wpf/Themes/ColorSchemeResources.cs)
  turns every entry into a `Color` and a `SolidColorBrush` (keys such as `Brush.Brand.Green80`,
  `Brush.Status.InProgress` and `.Text`, `Brush.WorkStatus.Ready`, `Brush.Accent`). It is merged
  first in `EntityTrackerTheme.xaml`. `EntityTrackerPalette.xaml` keeps only the theme-following
  Fluent brushes.
- Charts: [`ProgressChartPalette.cs`](../../src/EntityTracker.Reporting/ProgressChartPalette.cs) reads
  the scheme as SkiaSharp colours.
- Exported report: `ProjectReportHtmlWriter` fills in report.css's colour variables (the base colours
  as `--green-100` etc. and `ColorScheme.Report` as `--ink` etc.) and writes the status and chart
  colours report.js needs next to the report's data.

`EntityTracker.Theme` has no dependencies, so Reporting can use it while staying independent of WPF.

Live charts sit on an explicit light report canvas inside theme-aware application cards so their
fixed Reporting labels remain readable in Dark mode. Native Windows chrome and operating-system
dialogs may retain system colors. New application-owned screens, overlays, charts, and exported
visual reports must follow this guide.
