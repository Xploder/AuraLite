using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Win32;

namespace AuraLite;

public sealed partial class MainWindow : Window
{
    private static readonly string ProfilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AuraLite", "profiles.json");
    private static readonly string LanguagePath = Path.Combine(Path.GetDirectoryName(ProfilePath)!, "language.txt");
    private static readonly string LightingPath = Path.Combine(Path.GetDirectoryName(ProfilePath)!, "lighting.json");
    private LightingSettings lighting = new(false, null, []);
    private int resumeAttempts;
    private long sequence;
    private string languageChoice = "auto";
    private UiLanguage language = new("auto");
    private Phrase statusTitle = Phrase.Controller;
    private Phrase? statusMessage = Phrase.Ready;
    private string statusDetail = "";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private readonly SortedDictionary<string, SavedProfile> profiles = new(StringComparer.CurrentCultureIgnoreCase);
    private ControllerInfo? info;
    private string? devicePath;
    private readonly DispatcherQueueTimer applyTimer;
    private readonly DispatcherQueueTimer resumeTimer;
    private readonly NativeTray tray;
    private readonly Dictionary<int, PendingLighting> pending = [];
    private readonly Dictionary<int, LightingChange> applied = [];
    private bool scanning;
    private bool sending;
    private bool closing;
    private bool quitting;
    private bool ready;
    private int preferredChannel = 1;
    private readonly List<int> zoneIds = [];
    private SavedProfile? startupRetry;
    private readonly Dictionary<int, LightingProfile> zoneSettings = [];
    private bool updatingZones;
    private readonly Dictionary<string, SavedProfile> drafts = new(StringComparer.CurrentCultureIgnoreCase);
    private sealed record DeletedProfile(string Name, SavedProfile Profile, bool WasStartup);
    private DeletedProfile? deleted;
    private int changedZones;
    private string? editorName;

    private void RefreshProfileState()
    {
        var name = Profiles.SelectedItem as string;
        SavedProfile? saved = name is null ? null : profiles.GetValueOrDefault(name);
        bool available = saved is not null && info is not null && (info.CanControl(0) || info.CanControl(1));
        changedZones = available ? ProfileCatalog.ChangedZones(info!, saved!, zoneSettings.Values) : 0;
        bool dirty = changedZones > 0;
        bool hasDraft = name is not null && drafts.ContainsKey(name);
        bool loadedOnly = available && !sending && pending.Count == 0 &&
            ProfileCatalog.Snapshot(info!, saved!.Zones, SelectedZone).Zones.Any(z =>
                !applied.TryGetValue(z.Channel, out var value) || value != ToChange(z));
        ChangesRow.Visibility = available && (dirty || loadedOnly || hasDraft) ? Visibility.Visible : Visibility.Collapsed;
        ChangesText.Text = dirty ? string.Format(language[Phrase.Changed], changedZones)
            : hasDraft ? language[Phrase.DraftReady] : language[Phrase.Loaded];
        ChangeAction.Content = language[dirty ? Phrase.Save : hasDraft ? Phrase.ResumeDraft : Phrase.ApplyAll];
        ChangeAction.IsEnabled = dirty || (!sending && pending.Count == 0);
        ProfileActions.IsEnabled = saved is not null;
        ReapplyItem.Text = language[dirty ? Phrase.Reset : Phrase.Reapply];
        ReapplyItem.IsEnabled = available;
        DraftItem.Text = language[Phrase.Draft];
        DraftItem.Visibility = hasDraft && !dirty ? Visibility.Visible : Visibility.Collapsed;
        DraftItem.IsEnabled = available;
        UpdateProfileItem.IsEnabled = available;
        UndoRow.Visibility = deleted is null ? Visibility.Collapsed : Visibility.Visible;
        UndoText.Text = deleted is null ? "" : $"{language[Phrase.Deleted]} · {deleted.Name}";
        UndoButton.Content = language[Phrase.Undo];
    }

    private void ChangeClicked(object sender, RoutedEventArgs e)
    {
        if (changedZones > 0) UpdateProfileClicked(sender, e);
        else if (Profiles.SelectedItem is string name && drafts.ContainsKey(name)) DraftClicked(sender, e);
        else ReapplyClicked(sender, e);
    }

    private void ReapplyClicked(object sender, RoutedEventArgs e)
    {
        if (info is null || Profiles.SelectedItem is not string name) return;
        if (changedZones > 0) drafts.Remove(name);
        LoadProfileEditor(profiles[name]);
        ApplyProfile(profiles[name], force: true);
        RefreshProfileState();
    }

    private void DraftClicked(object sender, RoutedEventArgs e)
    {
        if (info is null || Profiles.SelectedItem is not string name || !drafts.Remove(name, out var draft)) return;
        LoadProfileEditor(draft);
        ApplyProfile(draft);
        RefreshProfileState();
    }

    private void UndoClicked(object sender, RoutedEventArgs e)
    {
        if (deleted is not { } entry) return;
        try
        {
            var updated = new SortedDictionary<string, SavedProfile>(profiles, profiles.Comparer);
            updated.Add(entry.Name, entry.Profile);
            SaveProfiles(updated);
            deleted = null;
            if (entry.WasStartup && lighting.StartupProfile is null)
                lighting = lighting with { StartupProfile = entry.Name };
            if (lighting.ActiveProfile is null)
            {
                editorName = entry.Name;
                lighting = lighting with { ActiveProfile = entry.Name };
            }
            RefreshProfiles();
            SaveLighting();
            SetStatus(Phrase.Restored, entry.Name, InfoBarSeverity.Success);
        }
        catch (Exception error) { ShowError(Phrase.Profiles, error); }
    }

    public MainWindow()
    {
        InitializeComponent();
        applyTimer = DispatcherQueue.CreateTimer();
        applyTimer.Interval = TimeSpan.FromMilliseconds(120);
        applyTimer.IsRepeating = false;
        applyTimer.Tick += async (_, _) => await ApplyPendingAsync();
        resumeTimer = DispatcherQueue.CreateTimer();
        resumeTimer.IsRepeating = false;
        resumeTimer.Tick += async (_, _) => await ResumeAsync();
        ExtendsContentIntoTitleBar = true;
        if (typeof(MainWindow).Assembly.GetName().Version is { } version)
        {
            Title = $"AuraLite v{version.ToString(3)}";
            WindowTitleBar.Subtitle = $"v{version.ToString(3)}";
        }
        SetTitleBar(WindowTitleBar);
        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AuraLite.ico");
        AppWindow.SetIcon(iconPath);
        tray = new NativeTray(WinRT.Interop.WindowNative.GetWindowHandle(this), iconPath,
            RestoreWindow, Quit, ScheduleResume, () => language[Phrase.TrayOpen], () => language[Phrase.TrayExit]);

        AppWindow.Closing += (_, args) =>
        {
            if (quitting || !tray.IsAvailable) return;
            args.Cancel = true;
            tray.Hide();
        };
        Closed += (_, _) =>
        {
            closing = true;
            applyTimer.Stop();
            resumeTimer.Stop();
            tray.Dispose();
        };
        var titleBar = AppWindow.TitleBar;
        titleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        titleBar.ButtonForegroundColor = Microsoft.UI.Colors.White;
        titleBar.ButtonInactiveForegroundColor = Microsoft.UI.Colors.LightGray;
        titleBar.ButtonHoverBackgroundColor = Windows.UI.Color.FromArgb(255, 56, 58, 68);
        titleBar.ButtonPressedBackgroundColor = Windows.UI.Color.FromArgb(255, 69, 72, 86);

        double scale = Math.Max(96u, GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this))) / 96d;
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        AppWindow.Resize(new Windows.Graphics.SizeInt32(
            Math.Min((int)Math.Round(840 * scale), area.Width),
            Math.Min((int)Math.Round(936 * scale), area.Height)));

        try
        {
            if (File.Exists(LanguagePath))
            {
                string persisted = File.ReadAllText(LanguagePath).Trim();
                if (Array.IndexOf(UiLanguage.Codes, persisted) >= 0) languageChoice = persisted;
            }
            if (File.Exists(LightingPath))
            {
                lighting = JsonSerializer.Deserialize(File.ReadAllText(LightingPath),
                    ProfileJsonContext.Default.LightingSettings) ?? lighting;
                RestoreLighting.IsChecked = lighting.Restore;
            }
            if (File.Exists(ProfilePath))
            {
                var stored = ProfileCatalog.Read(File.ReadAllText(ProfilePath), lighting.Channels ?? []);
                foreach (var item in stored) profiles[item.Key] = item.Value;
            }
            RefreshProfiles();
        }
        catch (Exception error)
        {
            ShowError(Phrase.Settings, error);
        }
        LoadAutostart();
        ApplyLanguage();
        ready = true;
        UpdateEffectControls();
    }

    private void Quit()
    {
        quitting = true;
        Close();
    }

    internal void RestoreWindow()
    {
        tray.Restore();
        Activate();
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    private void ApplyLanguage()
    {
        // Localizing the effect menu raises SelectionChanged.
        bool wasReady = ready;
        ready = false;
        language = new UiLanguage(languageChoice);
        LightingHeading.Text = language[Phrase.Lighting];
        ScanButton.Content = language[Phrase.Detect];
        RetryButton.Content = language[Phrase.Retry];
        if (nameIssue is Phrase issue) NameError.Text = language[issue];
        Channels.Header = language[Phrase.Channel];
        Channels.PlaceholderText = language[Phrase.ChooseChannel];
        Mode.Header = language[Phrase.Mode];
        int selectedMode = Math.Max(0, Mode.SelectedIndex);
        Mode.ItemsSource = new[] { language[Phrase.Static], language[Phrase.Cycle], language[Phrase.Rainbow] };
        Mode.SelectedIndex = selectedMode;
        CountHint.Text = language[Phrase.CountHint];
        UpdateHints();
        LedCount.Header = language[Phrase.LedCount];
        ProfilesHeading.Text = language[Phrase.Profiles];
        ProfileName.PlaceholderText = language[Phrase.ProfileName];
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ProfileName, language[Phrase.ProfileName]);
        NewProfileButton.Content = language[Phrase.NewProfile];
        SaveProfileButton.Content = language[Phrase.Save];
        CancelProfileButton.Content = language[Phrase.Cancel];
        UpdateProfileItem.Text = language[Phrase.UpdateProfile];
        DeleteProfileItem.Text = language[Phrase.Delete];
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ProfileActions, language[Phrase.ProfileActions]);
        Profiles.PlaceholderText = language[Phrase.Load];
        StartupProfile.Header = language[Phrase.StartupProfile];
        RefreshStartupProfiles();
        AutostartLabel.Text = language[Phrase.Autostart];
        RestoreLightingLabel.Text = language[Phrase.RestoreLighting];
        LanguagePicker.Header = language[Phrase.Language];

        LanguagePicker.Items.Clear();
        foreach (string name in UiLanguage.NativeNames)
            LanguagePicker.Items.Add(name.Length == 0 ? language[Phrase.WindowsDefault] : name);
        LanguagePicker.SelectedIndex = Array.IndexOf(UiLanguage.Codes, languageChoice);
        UpdateChannels();
        ready = wasReady;
        RefreshStatus();
        RefreshProfileState();
    }

    private void LanguageChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!ready || LanguagePicker.SelectedIndex < 0) return;
        languageChoice = UiLanguage.Codes[LanguagePicker.SelectedIndex];
        ApplyLanguage();
        try
        {
            SaveText(LanguagePath, languageChoice);
        }
        catch (Exception error) { ShowError(Phrase.Settings, error); }
    }

    private void SetStatus(Phrase title, Phrase message, InfoBarSeverity severity)
    {
        statusTitle = title;
        statusMessage = message;
        statusDetail = "";
        Status.Severity = severity;
        RefreshStatus();
    }

    private void SetStatus(Phrase title, string detail, InfoBarSeverity severity)
    {
        statusTitle = title;
        statusMessage = null;
        statusDetail = detail;
        Status.Severity = severity;
        RefreshStatus();
    }

    private void ShowError(Phrase title, Exception error)
    {
        if (error is UiException localized)
        {
            SetStatus(title, localized.Phrase, InfoBarSeverity.Error);
            return;
        }
        statusTitle = title;
        statusMessage = title is Phrase.SendFailed or Phrase.Unavailable ? Phrase.Connection : Phrase.ErrorDetails;
        statusDetail = error.Message;
        Status.Severity = InfoBarSeverity.Error;
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        bool retry = Status.Severity == InfoBarSeverity.Error && statusTitle is Phrase.Unavailable or Phrase.SendFailed;
        RetryButton.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
        Status.Title = language[statusTitle];
        Status.Message = statusMessage is Phrase message
            ? string.Join(" · ", new[] { language[message], statusDetail }.Where(text => text.Length > 0))
            : statusDetail;
        if (statusTitle == Phrase.LightingUpdated)
            Status.Message = updatedChannels.Length == 1
                ? updatedChannels[0] == 0 ? language[Phrase.Mainboard] : $"ARGB {updatedChannels[0]}"
                : string.Format(language[Phrase.Zones], updatedChannels.Length);
    }

    private int[] updatedChannels = [];

    private sealed class UiException(Phrase phrase) : Exception
    {
        public Phrase Phrase { get; } = phrase;
    }

    private int SelectedZone => Channels.SelectedIndex >= 0 && Channels.SelectedIndex < zoneIds.Count
        ? zoneIds[Channels.SelectedIndex] : preferredChannel;

    private void UpdateChannels()
    {
        updatingZones = true;
        zoneIds.Clear();
        Channels.Items.Clear();
        for (int channel = 1; channel <= (info?.ArgbChannels ?? 0); channel++)
        {
            zoneIds.Add(channel);
            Channels.Items.Add($"ARGB {channel}");
        }
        if (info?.CanControl(0) == true)
        {
            zoneIds.Add(0);
            Channels.Items.Add(language[Phrase.Mainboard]);
        }
        Channels.SelectedIndex = zoneIds.IndexOf(preferredChannel);
        updatingZones = false;
        UpdateEffectControls();
    }

    private void ZoneChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updatingZones || Channels.SelectedIndex < 0) return;
        preferredChannel = SelectedZone;
        if (zoneSettings.TryGetValue(preferredChannel, out LightingProfile? zone))
            LoadEditor(zone);
        UpdateEffectControls();
    }

    private void UpdateScanButton()
    {
        RetryButton.IsEnabled = ScanButton.IsEnabled = !scanning && !sending && pending.Count == 0;
        RefreshProfileState();
    }

    private async void ScanClicked(object sender, RoutedEventArgs e) => await DetectAsync();

    public async Task DetectAsync(bool restore = false, SavedProfile? startupProfile = null)
    {
        if (scanning || sending || pending.Count > 0) return;
        if (Channels.SelectedIndex >= 0) preferredChannel = SelectedZone;
        info = null;
        applied.Clear();
        scanning = true;
        UpdateScanButton();
        SetStatus(Phrase.Controller, Phrase.Detecting, InfoBarSeverity.Informational);
        try
        {
            await using Controller controller = await Controller.OpenAsync();
            info = controller.Info;
            devicePath = controller.Device.Path;
            var known = lighting.Controller == info ? lighting.Channels ?? [] : [];
            if (info.CanControl(0) || info.CanControl(1))
            {
                foreach (LightingProfile zone in ProfileCatalog.Snapshot(info, known.Concat(zoneSettings.Values), preferredChannel).Zones)
                    zoneSettings[zone.Channel] = zone;
            }
            if (zoneSettings.TryGetValue(preferredChannel, out LightingProfile? editorZone)) LoadEditor(editorZone);
            ShowDetected();
        }
        catch (Exception error)
        {
            ShowError(Phrase.Unavailable, error);
        }
        finally
        {
            UpdateChannels();
            scanning = false;
            UpdateScanButton();
        }

        if (!restore || closing || !lighting.Restore || info is not { } detected) return;
        if (startupProfile is not null)
        {
            ApplyProfile(startupProfile, automatic: true);
        }
        else if (detected == lighting.Controller)
        {
            LightingProfile[] saved = (lighting.Channels ?? [])
                .Where(profile => profile is { Count: >= 1 and <= 120, Brightness: >= 0 and <= 100,
                    ModeIndex: >= 0 and <= 2 } && detected.CanControl(profile.Channel))
                .ToArray();
            if (saved.Length > 0)
            {
                foreach (var zone in saved) zoneSettings[zone.Channel] = zone;
                LoadEditor(saved[^1]);
                foreach (LightingProfile profile in saved) Enqueue(profile, automatic: true);
            }
        }
    }

    internal async Task DetectAtStartupAsync()
    {
        SavedProfile? profile = LoadStartupProfile();
        await DetectAsync(restore: true, startupProfile: profile);
        if (info is null)
        {
            startupRetry = profile;
            ScheduleResume();
        }
    }

    private void ScheduleResume()
    {
        applied.Clear();
        if (!lighting.Restore || closing) return;
        resumeAttempts = 3;
        resumeTimer.Interval = TimeSpan.FromSeconds(1);
        resumeTimer.Stop();
        resumeTimer.Start();
    }

    private async Task ResumeAsync()
    {
        if (!lighting.Restore || closing) return;
        if (scanning || sending || pending.Count > 0)
        {
            resumeTimer.Start();
            return;
        }

        await DetectAsync(restore: true, startupProfile: startupRetry);
        if (info is not null) startupRetry = null;
        if (info is null && --resumeAttempts > 0)
        {
            resumeTimer.Interval = TimeSpan.FromSeconds(2);
            resumeTimer.Start();
        }
    }

    private void RestoreLightingChanged(object sender, RoutedEventArgs e)
    {
        if (!ready) return;
        lighting = lighting with { Restore = RestoreLighting.IsChecked == true };
        UpdateHints();
        if (!lighting.Restore)
        {
            startupRetry = null;
            resumeTimer.Stop();
        }
        SaveLighting();
    }

    private void SaveLighting()
    {
        try { SaveText(LightingPath, JsonSerializer.Serialize(lighting, ProfileJsonContext.Default.LightingSettings)); }
        catch (Exception error) { ShowError(Phrase.Settings, error); }
    }

    private void ShowDetected()
    {
        if (info is { } detected)
        {
            bool canControl = detected.CanControl(1) || detected.CanControl(0);
            SetStatus(canControl ? Phrase.Detected : Phrase.ReadOnly, FormatStatus(detected),
                canControl ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
        }
    }

    private static string FormatStatus(ControllerInfo detected) =>
        $"{detected.Firmware} · {detected.ArgbChannels} ARGB · {detected.RgbChannels} RGB";

    private void QueueLighting()
    {
        if (ready) UpdateHints();
        if (!ready || closing || scanning) return;
        int channel = SelectedZone;
        if (info?.CanControl(channel) != true || Mode.SelectedIndex < 0)
            return;

        if (!double.IsFinite(LedCount.Value) || LedCount.Value != Math.Truncate(LedCount.Value))
            return;
        LightingProfile zone = ReadEditor();
        zoneSettings[zone.Channel] = zone;
        Enqueue(zone);
    }

    private void Enqueue(LightingProfile profile, bool automatic = false, bool force = false)
    {
        pending[profile.Channel] = new PendingLighting(profile, automatic, ++sequence, force);
        applyTimer.Stop();
        applyTimer.Start();
        UpdateScanButton();
    }

    private async Task ApplyPendingAsync()
    {
        if (sending || closing || pending.Count == 0) return;
        sending = true;
        UpdateScanButton();
        PendingLighting[] changes = pending.Values.OrderBy(change => change.Sequence).ToArray();
        pending.Clear();
        ControllerInfo? target = info;
        bool settingsChanged = false;

        try
        {
            if (target is null) return;
            await using Controller controller = await Controller.OpenAsync();
            if (controller.Info != target || !StringComparer.OrdinalIgnoreCase.Equals(controller.Device.Path, devicePath))
                throw new UiException(Phrase.ConfigChanged);

            var completed = new List<int>();
            foreach (PendingLighting item in changes)
            {
                if (closing) break;
                if (item.Automatic && !lighting.Restore) continue;
                LightingProfile profile = item.Profile;
                LightingChange change = ToChange(profile);
                int channel = profile.Channel;
                if (item.Force || !applied.TryGetValue(channel, out LightingChange current) || current != change)
                {
                    await controller.ApplyAsync(channel, change.Mode, change.Color, change.Count);
                    applied[channel] = change;
                }
                completed.Add(channel);
                settingsChanged |= RememberLighting(target, profile);
            }
            if (!closing && completed.Count > 0)
            {
                updatedChannels = completed.ToArray();
                SetStatus(Phrase.LightingUpdated, "", InfoBarSeverity.Success);
            }
        }
        catch (Exception error)
        {
            pending.Clear();
            applyTimer.Stop();
            info = null;
            UpdateChannels();
            ShowError(Phrase.SendFailed, error);
        }
        finally
        {
            if (settingsChanged) SaveLighting();
            sending = false;
            if (!closing && pending.Count > 0 && !applyTimer.IsRunning) applyTimer.Start();
            UpdateScanButton();
        }
    }

    private bool RememberLighting(ControllerInfo controller, LightingProfile profile)
    {
        List<LightingProfile> channels = lighting.Controller == controller && lighting.Channels is not null
            ? lighting.Channels
            : [];
        if (channels.LastOrDefault() == profile) return false;
        channels.RemoveAll(saved => saved is null || saved.Channel == profile.Channel);
        channels.Add(profile);
        lighting = lighting with { Controller = controller, Channels = channels };
        return true;
    }

    private static LightingChange ToChange(LightingProfile profile) => profile.ModeIndex switch
    {
        1 => new LightingChange(LightingMode.ColorCycle, default, 0),
        2 => new LightingChange(LightingMode.Rainbow, default, 0),
        _ => new LightingChange(LightingMode.Static,
            new Rgb(profile.Red, profile.Green, profile.Blue).Scale(profile.Brightness), profile.Count)
    };

    private readonly record struct PendingLighting(LightingProfile Profile, bool Automatic, long Sequence, bool Force);

    private readonly record struct LightingChange(LightingMode Mode, Rgb Color, int Count);

    private void ColorChanged(ColorPicker sender, ColorChangedEventArgs e) => QueueLighting();

    private void BrightnessChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e) =>
        QueueLighting();

    private void LedCountChanged(NumberBox sender, NumberBoxValueChangedEventArgs e) => QueueLighting();

    private void ModeChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateEffectControls();
        QueueLighting();
    }


    private void UpdateEffectControls()
    {
        if (LedCount is null || Brightness is null || Picker is null) return;
        bool staticMode = Mode.SelectedIndex == 0;
        Brightness.IsEnabled = Picker.IsEnabled = staticMode;
        LedCount.IsEnabled = staticMode && SelectedZone != 0;
        LedCount.Visibility = SelectedZone == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (ready) UpdateHints();
    }

    private void UpdateHints()
    {
        bool direct = Mode.SelectedIndex == 0;
        Brightness.Header = language[direct && Brightness.Value == 0 ? Phrase.Off : Phrase.Brightness];
        CountHint.Visibility = direct && SelectedZone > 0 && LedCount.Value == 1
            ? Visibility.Visible : Visibility.Collapsed;
        StartupHint.Text = language[lighting.Restore ? Phrase.RestoreHint : Phrase.StartHint];
    }

    private LightingProfile ReadEditor()
    {
        if (Channels.Items.Count > 0 && Channels.SelectedIndex < 0)
            throw new UiException(Phrase.MissingChannel);
        if (!double.IsFinite(LedCount.Value) || LedCount.Value != Math.Truncate(LedCount.Value))
            throw new UiException(Phrase.InvalidCount);
        int channel = SelectedZone;
        var color = Picker.Color;
        return new LightingProfile(channel, Mode.SelectedIndex, color.R, color.G, color.B,
            (int)Brightness.Value, channel == 0 ? info?.FixedLeds ?? 1 : (int)LedCount.Value);
    }

    private void NewProfileClicked(object sender, RoutedEventArgs e)
    {
        NewProfileForm.Visibility = Visibility.Visible;
        NewProfileButton.IsEnabled = false;
        ProfileName.Focus(FocusState.Programmatic);
    }

    private void CancelProfileClicked(object sender, RoutedEventArgs e) => CloseProfileForm();

    private Phrase? nameIssue;

    private void ProfileNameChanged(object sender, TextChangedEventArgs e)
    {
        nameIssue = null;
        if (NameError is not null) NameError.Visibility = Visibility.Collapsed;
    }

    private void ProfileNameKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            e.Handled = true;
            SaveNewProfile();
        }
        else if (e.Key == Windows.System.VirtualKey.Escape)
        {
            e.Handled = true;
            CloseProfileForm();
        }
    }

    private void CloseProfileForm()
    {
        NewProfileForm.Visibility = Visibility.Collapsed;
        nameIssue = null;
        NameError.Visibility = Visibility.Collapsed;
        ProfileName.Text = "";
        NewProfileButton.IsEnabled = true;
        NewProfileButton.Focus(FocusState.Programmatic);
    }

    private void SaveClicked(object sender, RoutedEventArgs e) => SaveNewProfile();

    private void SaveNewProfile()
    {
        try
        {
            string name = ProfileName.Text.Trim();
            if (name.Length == 0) throw new UiException(Phrase.MissingName);
            if (profiles.ContainsKey(name)) throw new UiException(Phrase.DuplicateProfile);
            SaveProfile(name);
            CloseProfileForm();
        }
        catch (UiException error) when (error.Phrase is Phrase.MissingName or Phrase.DuplicateProfile)
        {
            nameIssue = error.Phrase;
            NameError.Text = language[error.Phrase];
            NameError.Visibility = Visibility.Visible;
            ProfileName.Focus(FocusState.Programmatic);
            NameError.StartBringIntoView();
        }
        catch (Exception error)
        {
            ShowError(Phrase.Profiles, error);
            ProfileName.Focus(FocusState.Programmatic);
        }
    }

    private void SaveProfile(string name)
    {
        if (info is null) throw new UiException(Phrase.Unavailable);
        LightingProfile editor = ReadEditor();
        zoneSettings[editor.Channel] = editor;
        var snapshot = ProfileCatalog.Snapshot(info, zoneSettings.Values, SelectedZone);
        var updated = new SortedDictionary<string, SavedProfile>(profiles, profiles.Comparer) { [name] = snapshot };
        SaveProfiles(updated);
        drafts.Remove(name);
        if (deleted is not null && SameProfile(deleted.Name, name)) deleted = null;
        SetActiveProfile(name);
        SetStatus(Phrase.Saved, name, InfoBarSeverity.Success);
    }

    private void UpdateProfileClicked(object sender, RoutedEventArgs e)
    {
        if (Profiles.SelectedItem is not string name) return;
        try { SaveProfile(name); }
        catch (Exception error) { ShowError(Phrase.Profiles, error); }
    }

    private void DeleteClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Profiles.SelectedItem is not string name || !profiles.ContainsKey(name)) return;
            var updated = new SortedDictionary<string, SavedProfile>(profiles, profiles.Comparer);
            var entry = new DeletedProfile(name, profiles[name], SameProfile(lighting.StartupProfile, name));
            updated.Remove(name);
            SaveProfiles(updated);
            deleted = entry;
            editorName = null;
            lighting = lighting with
            {
                ActiveProfile = SameProfile(lighting.ActiveProfile, name) ? null : lighting.ActiveProfile,
                StartupProfile = SameProfile(lighting.StartupProfile, name) ? null : lighting.StartupProfile
            };
            RefreshProfiles();
            SaveLighting();
            SetStatus(Phrase.Deleted, name, InfoBarSeverity.Informational);
        }
        catch (Exception error) { ShowError(Phrase.Profiles, error); }
    }

    private void SaveProfiles(SortedDictionary<string, SavedProfile> updated)
    {
        SaveText(ProfilePath, JsonSerializer.Serialize(updated, ProfileJsonContext.Default.SortedDictionaryStringSavedProfile));

        profiles.Clear();
        foreach (var item in updated) profiles.Add(item.Key, item.Value);
        RefreshProfiles();
    }

    private static void SaveText(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, content);
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private void RefreshProfiles()
    {
        bool wasReady = ready;
        ready = false;
        Profiles.ItemsSource = profiles.Keys.ToArray();
        Profiles.SelectedItem = CanonicalProfileName(lighting.ActiveProfile);
        RefreshStartupProfiles();
        ready = wasReady;
        RefreshProfileState();
    }

    private void RefreshStartupProfiles()
    {
        string[] names = profiles.Keys.ToArray();
        StartupProfile.ItemsSource = new[] { language[Phrase.LastProfile] }.Concat(names).ToArray();
        string? preferred = CanonicalProfileName(lighting.StartupProfile);
        StartupProfile.SelectedIndex = preferred is null ? 0 : Array.IndexOf(names, preferred) + 1;
    }

    private string? CanonicalProfileName(string? name) =>
        name is null ? null : profiles.Keys.FirstOrDefault(key => SameProfile(key, name));

    private bool SameProfile(string? first, string second) =>
        first is not null && profiles.Comparer.Compare(first, second) == 0;

    private SavedProfile? LoadStartupProfile()
    {
        string? name = CanonicalProfileName(lighting.StartupProfile) ?? CanonicalProfileName(lighting.ActiveProfile)
            ?? (profiles.Count == 1 ? profiles.Keys.First() : null);
        if (name is null || !profiles.TryGetValue(name, out SavedProfile? profile)) return null;
        bool wasReady = ready;
        ready = false;
        editorName = name;
        Profiles.SelectedItem = name;
        LoadProfileEditor(profile);
        ready = wasReady;
        return profile;
    }

    private void StartupProfileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ready || StartupProfile.SelectedIndex < 0) return;
        lighting = lighting with
        {
            StartupProfile = StartupProfile.SelectedIndex == 0 ? null : StartupProfile.SelectedItem as string
        };
        SaveLighting();
    }

    private void SetActiveProfile(string name)
    {
        editorName = name;
        lighting = lighting with { ActiveProfile = name };
        bool wasReady = ready;
        ready = false;
        Profiles.SelectedItem = CanonicalProfileName(name);
        ready = wasReady;
        RefreshProfileState();
        SaveLighting();
    }

    private void ProfileSelected(object sender, SelectionChangedEventArgs e)
    {
        if (ProfileActions is not null) ProfileActions.IsEnabled = Profiles.SelectedItem is string;
        if (!ready || Profiles.SelectedItem is not string name || !profiles.TryGetValue(name, out SavedProfile? profile)) return;
        if (info is not null && changedZones > 0 && editorName is string previous)
            drafts[previous] = ProfileCatalog.Snapshot(info, zoneSettings.Values, SelectedZone);
        SetActiveProfile(name);
        LoadProfileEditor(profile);
        ApplyProfile(profile);
    }

    private void LoadProfileEditor(SavedProfile profile)
    {
        zoneSettings.Clear();
        foreach (LightingProfile zone in profile.Zones) zoneSettings[zone.Channel] = zone;
        LightingProfile selected = profile.Zones.FirstOrDefault(zone => zone.Channel == profile.SelectedChannel)
            ?? profile.Zones[0];
        LoadEditor(selected);
    }

    private void ApplyProfile(SavedProfile profile, bool automatic = false, bool force = false)
    {
        if (info is null || (!info.CanControl(0) && !info.CanControl(1))) return;
        foreach (LightingProfile zone in ProfileCatalog.Snapshot(info, profile.Zones, profile.SelectedChannel).Zones)
        {
            zoneSettings[zone.Channel] = zone;
            Enqueue(zone, automatic, force);
        }
    }

    private void LoadEditor(LightingProfile profile)
    {
        bool wasReady = ready;
        ready = false;
        preferredChannel = profile.Channel;
        UpdateChannels();
        Mode.SelectedIndex = profile.ModeIndex;
        Picker.Color = Windows.UI.Color.FromArgb(255, profile.Red, profile.Green, profile.Blue);
        Brightness.Value = profile.Brightness;
        LedCount.Value = profile.Count;
        UpdateHints();
        ready = wasReady;
    }

    private void LoadAutostart()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
            string? command = key?.GetValue("AuraLite") as string;
            Autostart.IsChecked = command is not null;
            if (Environment.ProcessPath is { } executable &&
                string.Equals(command?.Trim(), $"\"{executable}\"", StringComparison.OrdinalIgnoreCase))
            {
                // Upgrade the previous command for this copy. Another installation keeps its own entry.
                using RegistryKey? writable = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
                if (writable is not null && writable.GetValue("AuraLite") as string == command)
                    writable.SetValue("AuraLite", AutostartCommand(executable));
            }
        }
        catch (Exception error)
        {
            ShowError(Phrase.Autostart, error);
        }
    }

    private static string AutostartCommand(string executable) => $"\"{executable}\" {App.TrayArgument}";

    private void AutostartChanged(object sender, RoutedEventArgs e)
    {
        if (!ready) return;
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (Autostart.IsChecked == true)
            {
                string executable = Environment.ProcessPath ?? throw new UiException(Phrase.MissingPath);
                key.SetValue("AuraLite", AutostartCommand(executable));
            }
            else key.DeleteValue("AuraLite", throwOnMissingValue: false);
        }
        catch (Exception error)
        {
            ready = false;
            Autostart.IsChecked = Autostart.IsChecked != true;
            ready = true;
            ShowError(Phrase.Autostart, error);
        }
    }
}

internal sealed record LightingSettings(bool Restore, ControllerInfo? Controller, List<LightingProfile>? Channels,
    string? ActiveProfile = null, string? StartupProfile = null);
