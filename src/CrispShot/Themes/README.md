# CrispShot design system (Themes/)

Everything that decides how CrispShot looks: colour tokens for light and dark, metrics and type,
implicit and keyed control styles, `FluentWindow`, `ThemeManager`, `Glyphs` and the snapshot
gallery. Read this file instead of the XAML. Owned by WP1; feature builders use it and never
edit `Themes/`.

The look is Windows 11 (Settings, Snipping Tool, Notepad): quiet surfaces, hairline strokes,
4 px control radius, 8 px cards/flyouts/menus, 32 px controls, understated hover and pressed
states, a visible keyboard focus ring.

## 1. Rules (read these first)

1. **Colours: always `{DynamicResource ...Brush}`.** The theme switches live by replacing the colour
   dictionary; a `StaticResource` colour freezes the old theme. The lint rejects it.
2. **Everything else** (metrics, fonts, styles, templates): `{StaticResource ...}` is fine.
3. **Never hard-code a colour, font, radius or size** that has a token. Spacing comes from the
   scale 4 / 8 / 12 / 16 / 24 / 32.
4. **Most controls need no style at all.** `Button`, `ToggleButton`, `CheckBox`, `RadioButton`,
   `TextBox`, `PasswordBox`, `ComboBox`, `Slider`, `ScrollViewer`, `ScrollBar`, `ListBox`,
   `ContextMenu`, `MenuItem`, `ToolTip`, `Separator`, `ProgressBar`, `Hyperlink` are styled
   implicitly. Use a keyed style only for a variant (accent, subtle, icon, switch, ...).
5. **Do not put an implicit `TextBlock` style anywhere**: in WPF it also restyles the text inside
   every control template. Use the keyed text styles.
6. **Glyphs come from `Glyphs`** (`Themes/Glyphs.cs`), shown in `IconFontFamily`.
7. Run `python3 tools/check-xaml-resources.py` after touching XAML. It checks every
   `StaticResource`/`DynamicResource` key, that theme files merge what they use, StaticResource
   colour use, duplicate keys, and string keys passed to `FindResource`/`TryFindResource`/
   `SetResourceReference` in C#.

Namespaces used in the snippets:

```xml
xmlns:t="clr-namespace:CrispShot.Themes"
```

## 2. How it is loaded

`App.OnStartup` calls `ThemeManager.Initialize(this)`. That merges, at the front of
`Application.Resources.MergedDictionaries`:

1. `Colors.Dark.xaml` or `Colors.Light.xaml` (with accent brushes replaced by the Windows accent);
2. `Theme.xaml`, which merges in order: `Metrics`, `Typography`, `Controls.Base`,
   `Controls.Buttons`, `Controls.Toggles`, `Controls.Text`, `Controls.ComboBox`,
   `Controls.Slider`, `Controls.Menus`, `Controls.Lists`, `Controls.Surfaces`, `FluentWindow`.

Inside a resource dictionary file WPF resolves `StaticResource` only against that file and the
dictionaries it merges itself, never against sibling dictionaries, so each theme file merges what
it uses (`Controls.Base` brings `Metrics` and `Typography`). A feature's own `ResourceDictionary`
file that uses theme keys with `StaticResource` must do the same, or use `DynamicResource`.

Your own window or user-control XAML can use any key below without merging anything.

## 3. ThemeManager

| Member | Use |
|---|---|
| `Initialize(Application app, bool? forceDark = null)` | Once, in `App.OnStartup`, before any window. `null` follows Windows. |
| `SetPreference(bool? forceDark)` | Settings page "App theme": `null` = system, `true` = dark, `false` = light. Swaps immediately. |
| `Current` | `AppTheme.Light` or `AppTheme.Dark`. |
| `Accent` | The accent colour in use (Windows accent shade with 4.5:1 contrast, or `#60CDFF` / `#005FB8`). |
| `Preference` | What was last passed to `Initialize`/`SetPreference`. |
| `IsInitialized` | True after `Initialize`. |
| `event Changed` | On the UI thread after a theme or accent change has been applied. Repaint anything drawn in code (GDI overlay colours, cached bitmaps). |
| `GetColor(string brushKey)` | Current colour of a brush token for code that cannot use resources (WinForms/GDI overlay, `System.Drawing`). Unknown key: transparent. |
| `ApplyWindowChrome(Window w, bool isFlyout = false)` | DWM polish: dark title bar, rounded corners; for flyouts also the border colour and the transient (acrylic) backdrop on Windows 11 22H2+. Safe on Windows 10 (failures ignored). Call it in the constructor or after `SourceInitialized`; it waits for the HWND by itself. `FluentWindow` calls it for you. |

Windows changes are followed through `SystemEvents.UserPreferenceChanged` and window messages
(`WM_SETTINGCHANGE`, `WM_THEMECHANGED`, `WM_DWMCOLORIZATIONCOLORCHANGED`), debounced 250 ms
and applied on the UI thread.

All windows (`FluentWindow` or not) default to the UI font at 14 px. Text in popups (menus, tool
tips) is styled by their own styles.

```csharp
ThemeManager.Changed += (_, _) => overlayPen.Color = ToDrawing(ThemeManager.GetColor("AccentBrush"));
element.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");   // DynamicResource in code
var style = (Style)FindResource("AccentButtonStyle");                       // StaticResource in code
```

## 4. Colour tokens (`DynamicResource` only)

All are `SolidColorBrush` except the two gradient strokes at the end. Hex is `#AARRGGBB`.

| Key | Use | Dark | Light |
|---|---|---|---|
| **Surfaces** | | | |
| `WindowBackgroundBrush` | Window and page background | `#FF202020` | `#FFF3F3F3` |
| `SurfaceBrush` | Cards, flyouts, menus, tooltips, toasts | `#FF2B2B2B` | `#FFFFFFFF` |
| `SurfaceAltBrush` | Raised areas inside a surface (title bar strip, key caps, list headers) | `#FF323232` | `#FFF9F9F9` |
| `FlyoutBackgroundBrush` | Flyout window background; made translucent per window when a DWM backdrop is active | `#FF2B2B2B` | `#FFFFFFFF` |
| `ScrimBrush` | Dims content behind a modal layer | `#99000000` | `#4D000000` |
| **Strokes** | | | |
| `StrokeBrush` | Hairline: card and flyout borders, dividers | `#14FFFFFF` | `#0F000000` |
| `StrongStrokeBrush` | Stronger hairline: key caps, menu borders, separators that must read | `#24FFFFFF` | `#1F000000` |
| `ControlStrokeBrush` | Border of buttons, text boxes, combo boxes | `#12FFFFFF` | `#0F000000` |
| `ControlStrongStrokeBrush` | Outline of check boxes, radio buttons, switch (off), slider track; meets 3:1 | `#8BFFFFFF` | `#72000000` |
| `ControlStrongStrokeDisabledBrush` | Outlines above, disabled | `#28FFFFFF` | `#37000000` |
| **Control fills** | | | |
| `ControlFillBrush` | Standard button, text box, combo box | `#0FFFFFFF` | `#B3FFFFFF` |
| `ControlFillHoverBrush` | Same, hovered | `#15FFFFFF` | `#80F9F9F9` |
| `ControlFillPressedBrush` | Same, pressed | `#08FFFFFF` | `#4DF9F9F9` |
| `ControlFillDisabledBrush` | Same, disabled | `#0BFFFFFF` | `#4DF9F9F9` |
| `ControlFillInputActiveBrush` | Text box with keyboard focus | `#B31E1E1E` | `#FFFFFFFF` |
| `ControlHoverOverlayBrush` | Layer added on top of ControlFillBrush on hover (animated) | `#06FFFFFF` | `#05000000` |
| `ControlAltFillBrush` | Unchecked check box, radio button and switch | `#19000000` | `#06000000` |
| `ControlAltFillHoverBrush` | Same, hovered | `#0BFFFFFF` | `#0F000000` |
| `ControlAltFillPressedBrush` | Same, pressed | `#12FFFFFF` | `#18000000` |
| `SubtleFillHoverBrush` | Subtle buttons, list and menu items: hover (white 6% / black 4%) | `#0FFFFFFF` | `#0A000000` |
| `SubtleFillPressedBrush` | Same, pressed (white 4% / black 2%) | `#0AFFFFFF` | `#05000000` |
| `SubtleFillSelectedBrush` | Selected list and navigation item | `#0FFFFFFF` | `#0A000000` |
| **Text** | | | |
| `TextPrimaryBrush` | Body text, icons | `#FFFFFFFF` | `#FF1B1B1B` |
| `TextSecondaryBrush` | Descriptions, gesture text, pressed button text | `#FFC5C5C5` | `#FF5D5D5D` |
| `TextTertiaryBrush` | Hints, placeholders, inactive title | `#FF9A9A9A` | `#FF6E6E6E` |
| `TextDisabledBrush` | Disabled text and icons (exempt from contrast rules) | `#FF717171` | `#FFA0A0A0` |
| **Accent** (runtime values follow the Windows accent; these are the fallbacks) | | | |
| `AccentBrush` | Accent fills: accent button, checked boxes, switch on, slider, selection pill | `#FF60CDFF` | `#FF005FB8` |
| `AccentHoverOverlayBrush` | Layer added on top of AccentBrush on hover | `#1A202020` | `#1AFFFFFF` |
| `AccentPressedBrush` | Accent fill, pressed (accent at 80%) | `#CC60CDFF` | `#CC005FB8` |
| `AccentDisabledBrush` | Accent fill, disabled | `#28FFFFFF` | `#37000000` |
| `AccentTextBrush` | Accent-coloured text and icons on surfaces (links, active glyphs) | `#FF99EBFF` | `#FF003E92` |
| `AccentSelectionBrush` | Text selection highlight (drawn at 40% by WPF) | `#FF60CDFF` | `#FF005FB8` |
| `TextOnAccentBrush` | Text and glyphs on AccentBrush (black or white, whichever keeps 4.5:1) | `#FF000000` | `#FFFFFFFF` |
| `TextOnAccentSecondaryBrush` | Text on a pressed accent fill | `#80000000` | `#B3FFFFFF` |
| `TextOnAccentDisabledBrush` | Text on AccentDisabledBrush | `#87FFFFFF` | `#FFFFFFFF` |
| **Status** | | | |
| `DangerBrush` | Errors, destructive actions, recording dot | `#FFFF6B6B` | `#FFC42B1C` |
| `SuccessBrush` | Success | `#FF6CCB5F` | `#FF0F7B0F` |
| `WarningBrush` | Warnings | `#FFFCE100` | `#FF9D5D00` |
| `InfoBrush` | Informational icon; at runtime equals AccentTextBrush | `#FF60CDFF` | `#FF005FB8` |
| `DangerBackgroundBrush` | Info bar background, error | `#FF442726` | `#FFFDE7E9` |
| `SuccessBackgroundBrush` | Info bar background, success | `#FF393D1B` | `#FFDFF6DD` |
| `WarningBackgroundBrush` | Info bar background, warning | `#FF433519` | `#FFFFF4CE` |
| `InfoBackgroundBrush` | Info bar background, informational | `#FF2F2F2F` | `#FFF6F6F6` |
| `TextOnDangerBrush` | Text on DangerBrush (record button, badges) | `#FF000000` | `#FFFFFFFF` |
| **Focus** | | | |
| `FocusStrokeOuterBrush` | Keyboard focus ring, outer 2 px | `#FFFFFFFF` | `#E4000000` |
| `FocusStrokeInnerBrush` | Keyboard focus ring, inner 1 px | `#B3000000` | `#B3FFFFFF` |
| **Scroll bars** | | | |
| `ScrollBarThumbBrush` | Scroll bar thumb | `#8BFFFFFF` | `#72000000` |
| `ScrollBarTrackBrush` | Scroll bar track while hovered | `#E62B2B2B` | `#E6F9F9F9` |
| **Title bar** | | | |
| `CaptionButtonHoverBrush` | Minimise and maximise, hovered | `#0FFFFFFF` | `#0A000000` |
| `CaptionButtonPressedBrush` | Minimise and maximise, pressed | `#0AFFFFFF` | `#05000000` |
| `CaptionCloseHoverBrush` | Close, hovered | `#FFC42B1C` | `#FFC42B1C` |
| `CaptionClosePressedBrush` | Close, pressed | `#FFC83C30` | `#FFC83C30` |
| `CaptionCloseForegroundBrush` | Close glyph while hovered or pressed | `#FFFFFFFF` | `#FFFFFFFF` |
| **Gradient strokes** (`LinearGradientBrush`, top to bottom) | | | |
| `ControlElevationBorderBrush` | Border of standard buttons, combo boxes: slightly stronger bottom edge | `#18FFFFFF`→`#12FFFFFF` | `#0F000000`→`#29000000` |
| `AccentElevationBorderBrush` | Border of accent buttons and checked toggles | `#14FFFFFF`→`#24000000` | `#14FFFFFF`→`#66000000` |

Contrast (WCAG, checked for both themes): primary, secondary and tertiary text reach 4.5:1 on
`WindowBackgroundBrush`, `SurfaceBrush` and `SurfaceAltBrush`; secondary text reaches 4.5:1 on
every info-bar background; status colours reach 4.5:1 on window and surface and 3:1 on their
info-bar backgrounds; `ControlStrongStrokeBrush`, the scroll bar thumb and the focus ring reach
3:1. The runtime accent is chosen from the Windows palette (Light2 in dark mode, Dark1 in light
mode, then neighbours) so that `AccentBrush` and `AccentTextBrush` keep 4.5:1 against window,
surface and surface-alt colours; `TextOnAccentBrush` keeps 4.5:1 against `AccentBrush`.

**Common pairings**: text on any surface → `TextPrimaryBrush` / `TextSecondaryBrush`; text on
`AccentBrush` → `TextOnAccentBrush`; text on `DangerBrush` → `TextOnDangerBrush`; a status icon →
`DangerBrush` / `SuccessBrush` / `WarningBrush` / `InfoBrush`.

## 5. Metrics (`Metrics.xaml`, StaticResource)

| Key | Type | Value | Use |
|---|---|---|---|
| `Space4` `Space8` `Space12` `Space16` `Space24` `Space32` | Double | 4 … 32 | Spacer sizes, code |
| `PagePadding` | Thickness | 24 | Padding of a page / window body |
| `CardPadding` | Thickness | 16 | Inside cards (`CardStyle` sets it) |
| `FlyoutPadding` | Thickness | 16 | Inside flyouts (`FlyoutStyle` sets it) |
| `ControlPadding` | Thickness | 11,5,11,6 | Buttons |
| `TextControlPadding` | Thickness | 10,5,6,6 | Text boxes |
| `GapBelowSmall` / `GapBelowMedium` / `GapBelowLarge` | Thickness | 0,0,0,8 / 12 / 24 | Margin between stacked items / groups / sections |
| `GapRightSmall` / `GapRightMedium` | Thickness | 0,0,8,0 / 12 | Margin between items in a row |
| `ControlHeight` | Double | 32 | Height of buttons, boxes, combo boxes |
| `CompactControlHeight` | Double | 24 | Dense toolbars only |
| `ListItemHeight` | Double | 36 | List and navigation items |
| `MenuItemHeight` | Double | 32 | Menu items |
| `TitleBarHeight` | Double | 32 | Default FluentWindow title bar |
| `CaptionButtonWidth` | Double | 46 | Caption buttons |
| `IconSize` | Double | 16 | Glyph / icon box |
| `ControlCornerRadius` | CornerRadius | 4 | Controls |
| `ControlInnerCornerRadius` | CornerRadius | 3 | Something inset 1 px inside a control |
| `OverlayCornerRadius` | CornerRadius | 8 | Cards, flyouts, menus, drop-downs |
| `OverlayInnerCornerRadius` | CornerRadius | 7 | Something inset 1 px inside a card |
| `PillCornerRadius` | CornerRadius | 2 | Selection pill |
| `HairlineThickness` | Thickness | 1 | Card / divider strokes |
| `PopupShadowMargin` | Thickness | 8,4,8,12 | Room for the drawn shadow inside transparent popups |
| `FastDuration` | Duration | 120 ms | Hover fades, small state changes |
| `NormalDuration` | Duration | 160 ms | Flyout / toast fade and slide |
| `StandardEase` | CubicEase (EaseOut) | | Easing for those animations |

Motion: 120 to 160 ms fades and small (8 to 12 px) slides for flyouts and toasts, with
`StandardEase`. Nothing animates in the capture overlay.

```xml
<!-- Toast entrance: fade + 8 px slide -->
<Storyboard x:Key="ToastIn">
    <DoubleAnimation Storyboard.TargetProperty="Opacity" From="0" To="1" Duration="{StaticResource NormalDuration}" EasingFunction="{StaticResource StandardEase}" />
    <DoubleAnimation Storyboard.TargetProperty="(UIElement.RenderTransform).(TranslateTransform.Y)" From="8" To="0" Duration="{StaticResource NormalDuration}" EasingFunction="{StaticResource StandardEase}" />
</Storyboard>
```

## 6. Typography (`Typography.xaml`, StaticResource)

| Key | Value |
|---|---|
| `UiFontFamily` | `Segoe UI Variable Text, Segoe UI` (becomes `Segoe UI` when the variable font is missing or has no real semibold) |
| `DisplayFontFamily` | `Segoe UI Variable Display, Segoe UI` (same fallback) |
| `IconFontFamily` | `Segoe Fluent Icons, Segoe MDL2 Assets` |
| `MonospaceFontFamily` | `Cascadia Mono, Consolas` |
| `CaptionFontSize` 12 · `BodyFontSize` 14 · `SubtitleFontSize` 20 · `TitleFontSize` 28 | Doubles |
| `IconFontSize` 16 · `SmallIconFontSize` 12 · `CaptionGlyphFontSize` 10 | Doubles |

Text styles (`TargetType="TextBlock"`, keyed). Only the `*Secondary*` ones set a foreground, so
the others inherit (disabled and pressed colours keep working).

| Key | Look |
|---|---|
| `CaptionTextStyle` | 12, line height 16, wraps |
| `CaptionSecondaryTextStyle` | Caption in `TextSecondaryBrush` |
| `BodyTextStyle` | 14, line height 20, wraps |
| `BodySecondaryTextStyle` | Body in `TextSecondaryBrush` |
| `BodyStrongTextStyle` | Body, semibold |
| `SubtitleTextStyle` | 20 semibold, display font |
| `TitleTextStyle` | 28 semibold, display font |
| `IconTextStyle` | Icon font, 16, vertically centred |
| `SmallIconTextStyle` | Icon font, 12 |

```xml
<TextBlock Style="{StaticResource SubtitleTextStyle}" Text="Capture" />
<TextBlock Style="{StaticResource BodySecondaryTextStyle}" Text="What happens after a capture." />
<TextBlock Style="{StaticResource IconTextStyle}" Text="{x:Static t:Glyphs.Copy}" />
```

## 7. Controls

States everywhere: hover (fill change, 120 ms fade on buttons and list items), pressed (fill
change, text goes secondary), disabled (`TextDisabledBrush`, disabled fills), keyboard focus
(2 + 1 px ring 3 px outside the control, only after keyboard navigation), checked / selected
(accent fill or accent pill).

### Buttons (`Controls.Buttons.xaml`)

| Style | Kind | Use |
|---|---|---|
| (implicit) `Button` = `StandardButtonStyle` | Standard | Most actions |
| `AccentButtonStyle` | Accent fill | The one primary action of a view (Save, Copy) |
| `SubtleButtonStyle` | No fill until hover | Secondary actions, toolbar text buttons |
| `IconButtonStyle` | Subtle, 32 × 32, `Content` is a glyph | Toolbars, close buttons |
| `LinkButtonStyle` | Accent text, no fill | "Open folder" style actions |
| (implicit) `ToggleButton` = `ToggleButtonStyle` | Standard; accent fill when checked | On/off buttons |
| `IconToggleButtonStyle` | Subtle 32 × 32 glyph; accent fill when checked | Editor tool palette |
| (implicit) `RepeatButton` | Standard look | Steppers |
| (implicit) `Hyperlink` | Accent text, underline on hover | Links inside a `TextBlock` |

Templates (for `Template` setters on your own styles): `StandardButtonTemplate`,
`AccentButtonTemplate`, `SubtleButtonTemplate` (all `TargetType="ButtonBase"`),
`ToggleButtonTemplate`, `IconToggleButtonTemplate` (`ToggleButton`).

```xml
<StackPanel Orientation="Horizontal">
    <Button Style="{StaticResource AccentButtonStyle}" Content="Save" IsDefault="True" Margin="{StaticResource GapRightSmall}" />
    <Button Content="Cancel" IsCancel="True" />
</StackPanel>
<Button Style="{StaticResource IconButtonStyle}" Content="{x:Static t:Glyphs.Copy}" ToolTip="Copy (Ctrl+C)" AutomationProperties.Name="Copy" />
<ToggleButton Style="{StaticResource IconToggleButtonStyle}" Content="{x:Static t:Glyphs.Pen}" ToolTip="Pen" />
<!-- Glyph + label in a normal button -->
<Button>
    <StackPanel Orientation="Horizontal">
        <TextBlock Style="{StaticResource IconTextStyle}" Text="{x:Static t:Glyphs.Folder}" Margin="0,0,8,0" />
        <TextBlock Text="Open folder" />
    </StackPanel>
</Button>
```

Icon buttons have no visible label: always set `ToolTip` and `AutomationProperties.Name`.

### Selection controls (`Controls.Toggles.xaml`)

| Style | Use |
|---|---|
| (implicit) `CheckBox` = `CheckBoxStyle` | 20 px box, accent when checked, supports `IsThreeState` |
| (implicit) `RadioButton` = `RadioButtonStyle` | 20 px circle with accent ring when checked |
| `ToggleSwitchStyle` (on a `CheckBox`) | 40 × 20 switch. With no `Content` it shows "On"/"Off" next to it; with `Content` the label sits to its right |
| `SegmentedRadioButtonStyle` (on `RadioButton`s) + `SegmentedPanelStyle` (on the `Border` around them) | Segmented choice ("Region / Window / Full screen"); checked segment is accent-filled |

```xml
<CheckBox Content="Copy to clipboard after capture" IsChecked="{Binding CopyToClipboard}" />
<CheckBox Style="{StaticResource ToggleSwitchStyle}" IsChecked="{Binding StartWithWindows}" />
<Border Style="{StaticResource SegmentedPanelStyle}">
    <StackPanel Orientation="Horizontal">
        <RadioButton Style="{StaticResource SegmentedRadioButtonStyle}" Content="Region" IsChecked="True" />
        <RadioButton Style="{StaticResource SegmentedRadioButtonStyle}" Content="Window" />
        <!-- glyph-only segment: set the icon font on the button -->
        <RadioButton Style="{StaticResource SegmentedRadioButtonStyle}" Content="{x:Static t:Glyphs.FullScreen}"
                     FontFamily="{StaticResource IconFontFamily}" ToolTip="Full screen" />
    </StackPanel>
</Border>
```

Radio buttons group by parent panel; set `GroupName` when they do not share one.

### Text input (`Controls.Text.xaml`)

| Style / property | Use |
|---|---|
| (implicit) `TextBox` = `TextBoxStyle` | 32 px box, bottom stroke turns into a 2 px accent line on focus. `AcceptsReturn="True"` aligns text to the top |
| `t:TextBoxHelper.Placeholder` | Hint text shown while empty |
| (implicit) `PasswordBox` | Same look, no placeholder |
| `TextBoxTemplate` | The template, for your own TextBox styles |

```xml
<TextBox Text="{Binding FileNamePattern, UpdateSourceTrigger=PropertyChanged}" t:TextBoxHelper.Placeholder="CrispShot {date} {time}" />
```

Text boxes show focus through the accent line, so they have no focus ring.

### Combo box (`Controls.ComboBox.xaml`)

(implicit) `ComboBox` = `ComboBoxStyle` (min width 120, 32 high, chevron, drop-down on an 8 px
surface with shadow; `IsEditable="True"` supported) and (implicit) `ComboBoxItem` =
`ComboBoxItemStyle` (32 high, accent pill on the selected item). Internal pieces:
`ComboBoxToggleStyle`, `ComboBoxEditableTextBoxStyle`, `ComboBoxTemplate`.

```xml
<ComboBox ItemsSource="{Binding Formats}" SelectedItem="{Binding Format}" Width="200" />
```

### Slider (`Controls.Slider.xaml`)

(implicit) `Slider` = `SliderStyle`: 4 px track, accent fill up to the thumb, 20 px thumb with
an accent dot that grows on hover; horizontal and vertical; `TickPlacement` supported;
`IsMoveToPointEnabled` is on. Parts: `SliderFilledTrackStyle`, `SliderEmptyTrackStyle`,
`SliderThumbStyle`, `HorizontalSliderTemplate`, `VerticalSliderTemplate`.

```xml
<Slider Minimum="1" Maximum="20" Value="{Binding StrokeWidth}" Width="160" />
```

### Scrolling (`Controls.Base.xaml`)

(implicit) `ScrollViewer`: scroll bars float over the content (Windows 11 style) as a 2 px
line that grows to 6 px with a track on hover. Leave about 12 px of right padding in content
that has right-aligned elements. (implicit) `ScrollBar` is the thin bar; templates
`VerticalScrollBarTemplate`, `HorizontalScrollBarTemplate`, parts `ScrollBarThumbStyle`,
`TrackPageButtonStyle`.

### Menus and tool tips (`Controls.Menus.xaml`)

| Style | Use |
|---|---|
| (implicit) `ContextMenu` = `ContextMenuStyle` | 8 px surface with shadow, min width 200, UI font 14 |
| (implicit) `MenuItem` = `MenuItemStyle` | 32 px items. `Icon` = a glyph **string** renders in the icon font (an `Image` or other element works too); `InputGestureText` is right-aligned in the secondary colour; checkable items show a check mark; submenus show a chevron. Icon and gesture columns line up across the menu |
| (implicit) `Menu` | Menu bar (top-level items get `TopLevelMenuItemTemplate`) |
| `{x:Static MenuItem.SeparatorStyleKey}` | Separator inside menus (picked automatically for a `Separator` in a menu) |
| (implicit) `Separator` = `SeparatorStyle` | 1 px horizontal divider with 8 px above and below, for pages and cards |
| `VerticalSeparatorStyle` | 1 × 20 px divider between toolbar groups |
| (implicit) `ToolTip` = `ToolTipStyle` | 12 px text, wraps at 336 px |

```xml
<ContextMenu>
    <MenuItem Header="Capture region" Icon="{x:Static t:Glyphs.Region}" InputGestureText="Ctrl+Shift+S" Command="{Binding CaptureRegion}" />
    <MenuItem Header="Record screen" Icon="{x:Static t:Glyphs.Record}" InputGestureText="Ctrl+Shift+R" />
    <Separator />
    <MenuItem Header="Start with Windows" IsCheckable="True" IsChecked="{Binding Autostart}" />
    <MenuItem Header="Exit" Icon="{x:Static t:Glyphs.Exit}" />
</ContextMenu>
```

```csharp
var item = new MenuItem { Header = action.Title, Icon = action.Glyph, InputGestureText = hotkeyText };
```

Menus, drop-downs and tool tips draw their own shadow inside `PopupShadowMargin`, so their
visible edge sits 8 px right of and 4 px below the popup position.

### Lists (`Controls.Lists.xaml`)

| Style | Use |
|---|---|
| (implicit) `ListBox` = `ListBoxStyle` | Transparent, borderless list (put it in a card if it needs a frame) |
| (implicit) `ListBoxItem` = `ListBoxItemStyle` | 36 px item, hover fade, selected = subtle fill + 3 × 16 accent pill on the left |
| `NavigationListBoxStyle` + `NavigationListBoxItemStyle` | Side navigation (settings pages): items inset 4 px, 16 px text indent |
| `ListBoxTemplate`, `ListBoxItemTemplate` | Templates |

```xml
<ListBox Style="{StaticResource NavigationListBoxStyle}" ItemsSource="{Binding Pages}" SelectedItem="{Binding CurrentPage}" Width="240">
    <ListBox.ItemTemplate>
        <DataTemplate>
            <StackPanel Orientation="Horizontal">
                <TextBlock Style="{StaticResource IconTextStyle}" Text="{Binding Glyph}" Margin="0,0,12,0" />
                <TextBlock Text="{Binding Title}" VerticalAlignment="Center" />
            </StackPanel>
        </DataTemplate>
    </ListBox.ItemTemplate>
</ListBox>
```

### Surfaces and status (`Controls.Surfaces.xaml`)

| Style / control | Use |
|---|---|
| `CardStyle` (Border) | `SurfaceBrush`, hairline stroke, 8 px radius, 16 px padding. Group settings in cards with `GapBelowSmall` between them |
| `FlyoutStyle` (Border) | Root of toast / pin / flyout windows: `FlyoutBackgroundBrush`, strong stroke, 8 px radius, 16 px padding, sets UI font and primary text colour |
| `t:InfoBar` | Inline status: `Severity` (`Informational`, `Success`, `Warning`, `Error`), `Title`, `Message`, optional action in `Content`, `IsClosable` (close button sets `IsOpen=false` and raises `Closed`), `IsOpen` |
| `t:KeyCaps` | A hotkey as key-cap chips: `Keys="Ctrl+Shift+S"` (a `+` key is written `Ctrl++`). `KeyCaps.Split(string)` gives the parts |
| `KeyCapStyle` (Border) + `KeyCapTextStyle` (TextBlock) | A single chip by hand |
| (implicit) `ProgressBar` | 1 px track with a 3 px accent bar; `IsIndeterminate` slides a segment. Horizontal only |

```xml
<Border Style="{StaticResource CardStyle}" Margin="{StaticResource GapBelowSmall}">
    <Grid>
        <Grid.ColumnDefinitions><ColumnDefinition /><ColumnDefinition Width="Auto" /></Grid.ColumnDefinitions>
        <StackPanel>
            <TextBlock Style="{StaticResource BodyTextStyle}" Text="Start with Windows" />
            <TextBlock Style="{StaticResource CaptionSecondaryTextStyle}" Text="Keeps CrispShot in the tray after sign-in." />
        </StackPanel>
        <CheckBox Grid.Column="1" Style="{StaticResource ToggleSwitchStyle}" IsChecked="{Binding StartWithWindows}" />
    </Grid>
</Border>

<t:InfoBar Severity="Warning" Title="Hotkey conflict" Message="Ctrl+Shift+S is used by another app." IsClosable="True">
    <Button Content="Change" />
</t:InfoBar>

<t:KeyCaps Keys="{Binding RegionHotkeyText}" />
```

## 8. Windows

### FluentWindow (every normal window: editor, settings, dialogs)

Custom title bar on `WindowChrome`: app icon, title (12 px), optional `TitleBarContent`, and
Windows 11 caption buttons (close turns red). Keeps the DWM shadow, resize borders, snap,
double-click to maximise, the system menu (Alt+Space, right-click the title) and rounded corners
on Windows 11; the title bar dims when the window is inactive; a maximised window is kept inside
the monitor work area.

| Member | Default | Use |
|---|---|---|
| `TitleBarContent` | null | Toolbar or tabs placed in the title bar. Its controls get the mouse; empty space still drags |
| `TitleBarHeight` | 32 | Use 40 to 48 with `TitleBarContent` |
| `ShowIcon` / `ShowTitle` | true | Hide the icon or the title text (the taskbar still shows `Title`) |
| `Icon` | null | Title-bar icon; null shows the app icon (`EffectiveIcon`) |
| `ResizeMode` | | `CanMinimize` hides maximise; `NoResize` hides minimise and maximise |
| `ChromePadding`, `EffectiveIcon` | | Read-only, used by the template |

```xml
<t:FluentWindow x:Class="CrispShot.Features.Settings.SettingsWindow"
                xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                xmlns:t="clr-namespace:CrispShot.Themes"
                Title="CrispShot settings" Width="900" Height="640" MinWidth="640" MinHeight="480">
    <Grid Margin="{StaticResource PagePadding}"> ... </Grid>
</t:FluentWindow>
```

```xml
<!-- Editor: toolbar in the title bar -->
<t:FluentWindow ... TitleBarHeight="48">
    <t:FluentWindow.TitleBarContent>
        <StackPanel Orientation="Horizontal" VerticalAlignment="Center">
            <Button Style="{StaticResource IconButtonStyle}" Content="{x:Static t:Glyphs.Undo}" ToolTip="Undo (Ctrl+Z)" />
            <Separator Style="{StaticResource VerticalSeparatorStyle}" />
            <ToggleButton Style="{StaticResource IconToggleButtonStyle}" Content="{x:Static t:Glyphs.Arrow}" ToolTip="Arrow" />
        </StackPanel>
    </t:FluentWindow.TitleBarContent>
    ...
</t:FluentWindow>
```

The code-behind class must derive from `FluentWindow` (`public partial class SettingsWindow : FluentWindow`).
Do not set `Style` on a FluentWindow (it would drop the template), and do not set `WindowStyle`
or `AllowsTransparency`.

### Toasts, pins and other flyout windows

Plain `Window` subclasses. Recipe:

```xml
<Window ... WindowStyle="None" ResizeMode="NoResize" ShowInTaskbar="False" Topmost="True"
        Background="Transparent" SizeToContent="WidthAndHeight">
    <Border Style="{StaticResource FlyoutStyle}"> ... </Border>
</Window>
```

```csharp
public ToastWindow() { InitializeComponent(); ThemeManager.ApplyWindowChrome(this, isFlyout: true); }
```

`ApplyWindowChrome(..., isFlyout: true)` rounds the corners (Windows 11), sets the DWM border
colour and, on Windows 11 22H2+, the transient (acrylic) backdrop; it then makes this window's
`FlyoutBackgroundBrush` translucent so the backdrop shows through (a window with a transparent
background carries that tint itself and the card inside stays clear, so unrounded corners match). Elsewhere the flyout stays
opaque `SurfaceBrush`, and a transparent window background is replaced by `FlyoutBackgroundBrush`
(otherwise the area outside the rounded border would be black). With `AllowsTransparency="True"`
(layered window) there is no DWM backdrop or rounding: draw the 8 px radius yourself with
`FlyoutStyle` and leave a margin for a shadow if wanted.

## 9. Glyphs (`Themes/Glyphs.cs`)

`Glyphs.Name` constants hold one code point each, valid in both Segoe MDL2 Assets (Windows 10)
and Segoe Fluent Icons (Windows 11). Show them with `IconTextStyle`, `IconButtonStyle`,
`IconToggleButtonStyle`, `MenuItem.Icon`, or any element with `FontFamily="{StaticResource IconFontFamily}"`.
`Glyphs.All` lists them by name; `Glyphs.FindMissing(fontName)` checks an installed font.
Need another glyph? Ask WP1 (or the integrator) to add it, so it gets checked against both fonts.

| Group | Names (code point) |
|---|---|
| Capture | `Region` / `Crop` E7A8, `Window` E737, `FullScreen` E7F4, `Scroll` EC8F, `Record` E7C8, `Stop` E71A, `Pause` E769, `Play` E768, `Timer` E916, `Camera` E722, `Video` E714, `Microphone` E720, `Volume` E767, `Mute` E74F, `Picture` E8B9 |
| Editing | `Text` E8C1, `Edit` E70F, `Pen` E76D, `Highlight` E7E6, `Eraser` E75C, `Rectangle` E739, `Ellipse` EA3A, `Arrow` E72A, `Font` E8D2, `FontSize` E8E9, `Bold` E8DD, `Italic` E8DB, `Underline` E8DC, `Color` E790, `Rotate` E7AD, `Trim` E78A, `SelectAll` E8B3, `ClearSelection` E8E6, `Cut` E8C6, `Copy` E8C8, `Paste` E77F, `Undo` E7A7, `Redo` E7A6, `ZoomIn` E8A3, `ZoomOut` E71F, `Zoom` E71E, `View` E890, `Hide` ED1A, `List` E8FD |
| Files and windows | `Pin` E718, `Unpin` E77A, `Save` E74E, `SaveAs` E792, `Folder` E8B7, `FolderOpen` E838, `OpenFile` E8E5, `Document` E8A5, `Page` E7C3, `Delete` E74D, `Share` E72D, `Link` E71B, `Download` E896, `Print` E749, `OpenInNewWindow` E8A7, `NewWindow` E78B, `BackToWindow` E73F, `FullScreenExpand` E740 |
| App and navigation | `Settings` E713, `Keyboard` E765, `Home` E80F, `Personalize` E771, `System` E770, `Globe` E774, `Brightness` E706, `Notification` E7E7, `History` E81C, `Recent` E823, `Calendar` E787, `Search` E721, `Filter` E71C, `Sort` E8CB, `Refresh` E72C, `Sync` E895, `Lock` E72E, `Tag` E8EC, `Add` E710, `Remove` E738, `More` E712, `Exit` E7E8, `Help` E897 |
| Status | `Info` E946, `Warning` E7BA, `Error` E783, `Completed` E930, `Important` E8C9, `Check` E73E, `Accept` E8FB, `Close` E711 |
| Arrows | `Back` E72B, `Forward` E72A, `Up` E74A, `Down` E74B, `ChevronUp` E70E, `ChevronDown` E70D, `ChevronLeft` E76B, `ChevronRight` E76C, `GripperVertical` E784, `GripperHorizontal` E76F |
| Title bar (10 px) | `ChromeClose` E8BB, `ChromeMinimize` E921, `ChromeMaximize` E922, `ChromeRestore` E923 |

## 10. Gallery and checks

* `ThemeGallery.SaveSnapshots(dir)` (self-test, Windows) writes `theme-gallery-light.png` and
  `theme-gallery-dark.png` (every style in every state, every colour token, the type ramp, every
  glyph), plus `theme-window-*.png` (a shown FluentWindow with title-bar toolbar),
  `theme-combo-*.png` (its open drop-down), `theme-menu-*.png` (an open tray-style context menu)
  and `theme-tooltip-*.png`. It also inflates every resource, checks every glyph against the
  installed icon fonts and logs binding errors to `theme-gallery-bindings.txt`. It attempts every
  part, then throws one exception listing every problem.
* `python3 tools/check-xaml-resources.py` (Linux and CI): static key and merge-order check
  described in section 1.
