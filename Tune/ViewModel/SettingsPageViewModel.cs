using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using Tune.Assets.Localization;
using Tune.Client.Controllers;
using Tune.Client.Presenters;
using Tune.DeveloperTools;
using Tune.DeveloperTools.Mcp;
using Tune.Engine;
using Tune.ExtendView.Hosting;
using Tune.Helpers.Localization;
using Tune.Local;
using Tune.Models.Messages;
using Tune.Models.ViewModelImpl;
using Tune.Services.FileDialog;
using Tune.Values.Static;

namespace Tune.ViewModel
{
    /// <summary>
    /// Backs the settings page: categories on the left, the settings of the selected
    /// category on the right, and a save button that writes the settings to disk.
    /// </summary>
    public partial class SettingsPageViewModel : ObservableObject
    {
        /// <summary>Stored AudioApi value that selects the WASAPI device.</summary>
        private const string WasapiApiName = "wasapi";

        /// <summary>Language as it is stored on disk, used to tell whether there are changes.</summary>
        private string _savedLanguage = string.Empty;

        /// <summary>Audio API as it is stored on disk, used to tell whether there are changes.</summary>
        private string _savedAudioApi = string.Empty;

        /// <summary>Equalizer band minimum as it is stored on disk.</summary>
        private string _savedBandMinimum = string.Empty;

        /// <summary>Equalizer band maximum as it is stored on disk.</summary>
        private string _savedBandMaximum = string.Empty;

        /// <summary>Equalizer band step as it is stored on disk.</summary>
        private string _savedBandStep = string.Empty;

        /// <summary>Lyric lines per timestamp as stored on disk.</summary>
        private int _savedLineLimit;

        /// <summary>Gets or sets which line is shown under the main lyric: translation or third line.</summary>
        [ObservableProperty]
        private string _selectedSecondaryLyric = TuneSettings.Default.SecondaryLyric;

        /// <summary>Secondary lyric as it is stored on disk, used to tell whether there are changes.</summary>
        private string _savedSecondaryLyric = TuneSettings.Default.SecondaryLyric;


        /// <summary>
        /// Gets or sets which secondary lyric option is selected, counted from zero, because a
        /// combo box index is zero based and the stored value is not.
        /// </summary>
        public int SelectedSecondaryLyricIndex
        {
            get => string.Equals(SelectedSecondaryLyric, "third", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            set => SelectedSecondaryLyric = value == 1 ? "third" : "translation";
        }

        /// <summary>The line limit as a combo box index, which counts from zero.</summary>
        public int SelectedLineLimitIndex
        {
            get => SelectedLineLimit - 1;
            set => SelectedLineLimit = value + 1;
        }

        /// <summary>The lyric presenter, so a saved line limit takes effect right away.</summary>
        private readonly MusicLyricPresenter _musicLyric;

        /// <summary>The live ExtendView plugin store, shared with the main panel.</summary>
        private readonly ExtendViewPluginManager _pluginManager;

        /// <summary>The picker used to choose a plugin package.</summary>
        private readonly IFileDialogService _fileDialogService;

        /// <summary>The live debug toggle and MCP endpoint options.</summary>
        private readonly DeveloperToolsService _developerTools;

        /// <summary>The embedded MCP server whose status is shown in settings.</summary>
        private readonly McpServerController _mcpController;

        // ==== Categories ====

        public ObservableCollection<string> Categories { get; } = new()
        {
            LangStrings.CategoryGeneral,
            LangStrings.CategoryAudio,
            LangStrings.CategoryEffect,
            LangStrings.CategoryLyric,
            LangStrings.CategoryAbout,
            LangStrings.CategoryPlugins,
            LangStrings.CategoryDeveloperTools,
        };

        [ObservableProperty]
        private int _selectedCategoryIndex;

        public bool IsGeneralSelected => SelectedCategoryIndex == 0;
        public bool IsAudioSelected => SelectedCategoryIndex == 1;
        public bool IsEffectSelected => SelectedCategoryIndex == 2;
        public bool IsLyricSelected => SelectedCategoryIndex == 3;
        public bool IsAboutSelected => SelectedCategoryIndex == 4;
        public bool IsPluginsSelected => SelectedCategoryIndex == 5;
        public bool IsDeveloperToolsSelected => SelectedCategoryIndex == 6;
        public bool IsSaveVisible => !IsPluginsSelected && !IsDeveloperToolsSelected;

        // ==== ExtendView plugins ====

        /// <summary>Gets the installed packages shown in the plugin manager.</summary>
        public ObservableCollection<ExtendViewPluginInfo> InstalledPlugins => _pluginManager.InstalledPlugins;

        /// <summary>Gets or sets the package selected for removal.</summary>
        [ObservableProperty]
        private ExtendViewPluginInfo? _selectedPlugin;

        /// <summary>Gets the outcome of the latest installation or removal.</summary>
        [ObservableProperty]
        private string _pluginStatusMessage = string.Empty;

        /// <summary>Gets a value indicating whether the uninstall button is available.</summary>
        public bool CanUninstallPlugin => SelectedPlugin != null;

        /// <summary>Gets the inverse of CanUninstallPlugin for the custom button's disabled state.</summary>
        public bool IsUninstallDisabled => !CanUninstallPlugin;

        /// <summary>Gets the label for the enable/disable lifecycle button.</summary>
        public string TogglePluginLabel => SelectedPlugin?.IsEnabled == false
            ? LangStrings.PluginEnableSelected
            : LangStrings.PluginDisableSelected;

        partial void OnSelectedPluginChanged(ExtendViewPluginInfo? value)
        {
            OnPropertyChanged(nameof(CanUninstallPlugin));
            OnPropertyChanged(nameof(IsUninstallDisabled));
            OnPropertyChanged(nameof(TogglePluginLabel));
            UninstallPluginCommand.NotifyCanExecuteChanged();
            ToggleSelectedPluginCommand.NotifyCanExecuteChanged();
        }

        // ==== Developer tools ====

        [ObservableProperty]
        private int _selectedDeveloperSectionIndex;

        public bool IsWebImportSelected => SelectedDeveloperSectionIndex == 0;
        public bool IsLlmSupportSelected => SelectedDeveloperSectionIndex == 1;
        public bool IsDebugSelected => SelectedDeveloperSectionIndex == 2;

        partial void OnSelectedDeveloperSectionIndexChanged(int value)
        {
            OnPropertyChanged(nameof(IsWebImportSelected));
            OnPropertyChanged(nameof(IsLlmSupportSelected));
            OnPropertyChanged(nameof(IsDebugSelected));
        }

        /// <summary>Gets or sets the outcome shown on the dedicated WebView import panel.</summary>
        [ObservableProperty]
        private string _webImportStatusMessage = string.Empty;

        /// <summary>Gets the sample web plugin location shown to plugin authors.</summary>
        public string WebPluginSamplePath => Path.Combine(AppContext.BaseDirectory, "SampleWebPlugins");

        /// <summary>Gets or sets the pending MCP enabled state before Apply is pressed.</summary>
        [ObservableProperty]
        private bool _mcpEnabledDraft;

        /// <summary>Gets or sets the pending MCP port text before Apply is pressed.</summary>
        [ObservableProperty]
        private string _mcpPortText = string.Empty;

        /// <summary>Gets or sets feedback from the last MCP apply or copy action.</summary>
        [ObservableProperty]
        private string _mcpActionMessage = string.Empty;

        /// <summary>Gets the endpoint currently configured for MCP clients.</summary>
        public string McpEndpoint => _developerTools.McpEndpoint;

        /// <summary>Gets the live running/stopped/error status of the embedded server.</summary>
        public string McpServerStatus => _mcpController.StatusText;

        /// <summary>Gets a ready-to-paste MCP client configuration for the loopback endpoint.</summary>
        public string McpClientConfig =>
            "{\"mcpServers\":{\"tune\":{\"type\":\"http\",\"url\":\"" + McpEndpoint + "\"}}}";

        /// <summary>Gets or sets the single debugging toggle that enables F12 for WebView2 pages.</summary>
        public bool IsDebugEnabled
        {
            get => _developerTools.IsDebugEnabled;
            set
            {
                if (_developerTools.IsDebugEnabled == value)
                    return;

                _developerTools.IsDebugEnabled = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DebugStatusText));
            }
        }

        /// <summary>Gets the live debugging status text.</summary>
        public string DebugStatusText => _developerTools.DebugStatusText;

        // ==== General settings ====

        public ObservableCollection<LanguageOption> Languages { get; } = new()
        {
            new LanguageOption(LocalizationManager.SystemLanguage, LangStrings.LanguageSystem),
            new LanguageOption("zh-CN", "中文"),
            new LanguageOption("en", "English")
        };

        [ObservableProperty]
        private LanguageOption _selectedLanguage;

        // ==== Audio settings ====

        public ObservableCollection<AudioApiOption> AudioApis { get; } = new()
        {
            new AudioApiOption(WasapiApiName, "WASAPI"),
            new AudioApiOption(AudioPlayerEngine.WaveOutApiName, "WaveOut")
        };

        [ObservableProperty]
        private AudioApiOption _selectedAudioApi;

        // ==== Effect settings ====

        /// <summary>Gets or sets the smallest gain an equalizer band accepts, as typed.</summary>
        [ObservableProperty]
        private int _selectedLineLimit;

        [ObservableProperty]
        private string _bandMinimumText = string.Empty;

        /// <summary>Gets or sets the largest gain an equalizer band accepts, as typed.</summary>
        [ObservableProperty]
        private string _bandMaximumText = string.Empty;

        /// <summary>Gets or sets the gain an equalizer band moves by, as typed.</summary>
        [ObservableProperty]
        private string _bandStepText = string.Empty;

        // ==== Save state ====

        [ObservableProperty]
        private string _saveHint = string.Empty;

        public bool IsSaveDisabled => !HasChanges();

        // ==== About ====

        public string AppName => Strings.APPLICATION_NAME;

        public string VersionText =>
            Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? Strings.NO_CONTENT;

        public string RuntimeText =>
            System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription;

        // ==== Constructor ====

        public SettingsPageViewModel(
            PlayerController playerController,
            MusicPlaybackController playback,
            MusicDisplayPresenter musicDisplay,
            MusicLyricPresenter musicLyric,
            ExtendViewPluginManager pluginManager,
            IFileDialogService fileDialogService,
            DeveloperToolsService developerTools,
            McpServerController mcpController)
        {
            // Show the stored values, falling back to the first entry when one is unknown.
            _musicLyric = musicLyric;
            _pluginManager = pluginManager;
            _fileDialogService = fileDialogService;
            _developerTools = developerTools;
            _mcpController = mcpController;
            _mcpEnabledDraft = developerTools.IsMcpEnabled;
            _mcpPortText = developerTools.McpPort.ToString(CultureInfo.InvariantCulture);
            developerTools.Changed += OnDeveloperToolsChanged;
            mcpController.StateChanged += OnMcpStateChanged;
            _savedLanguage = TuneSettings.Default.Language;
            _savedAudioApi = TuneSettings.Default.AudioApi;

            _selectedLanguage = Languages.FirstOrDefault(option =>
                option.Value.Equals(_savedLanguage, StringComparison.OrdinalIgnoreCase))
                ?? Languages[0];

            _selectedAudioApi = AudioApis.FirstOrDefault(option =>
                option.Value.Equals(_savedAudioApi, StringComparison.OrdinalIgnoreCase))
                ?? AudioApis[0];

            // Numbers are shown in the invariant form they are stored in.
            _savedBandMinimum = BandMinimumText = Format(TuneSettings.Default.EffectEqBandMinimum);
            _savedBandMaximum = BandMaximumText = Format(TuneSettings.Default.EffectEqBandMaximum);
            _savedBandStep = BandStepText = Format(TuneSettings.Default.EffectEqBandStep);
            _savedLineLimit = SelectedLineLimit = TuneSettings.Default.LyricLineLimit;
        }

        /// <summary>Formats a stored number so it can be typed back unchanged.</summary>
        private static string Format(double value) =>
            value.ToString("0.###", CultureInfo.InvariantCulture);

        /// <summary>Reads a number the user typed, in either separator style.</summary>
        private static bool TryRead(string? text, out double value) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) ||
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

        /// <summary>True when what was typed no longer matches what is stored.</summary>
        private static bool TextDiffers(string? text, string saved) =>
            !TryRead(text, out double typed) ||
            !TryRead(saved, out double stored) ||
            Math.Abs(typed - stored) > 1e-9;

        partial void OnSelectedLineLimitChanged(int value)

        {

            OnPropertyChanged(nameof(SelectedLineLimitIndex));

        }


        partial void OnSelectedCategoryIndexChanged(int value)

        {
            OnPropertyChanged(nameof(IsGeneralSelected));
            OnPropertyChanged(nameof(IsAudioSelected));
            OnPropertyChanged(nameof(IsEffectSelected));
            OnPropertyChanged(nameof(IsLyricSelected));
            OnPropertyChanged(nameof(IsAboutSelected));
            OnPropertyChanged(nameof(IsPluginsSelected));
            OnPropertyChanged(nameof(IsDeveloperToolsSelected));
            OnPropertyChanged(nameof(IsSaveVisible));
        }

        private void OnDeveloperToolsChanged(object? sender, EventArgs e)
        {
            OnPropertyChanged(nameof(McpEndpoint));
            OnPropertyChanged(nameof(McpClientConfig));
            OnPropertyChanged(nameof(IsDebugEnabled));
            OnPropertyChanged(nameof(DebugStatusText));
        }

        private void OnMcpStateChanged(object? sender, EventArgs e)
        {
            void Refresh()
            {
                OnPropertyChanged(nameof(McpServerStatus));
                OnPropertyChanged(nameof(McpEndpoint));
                OnPropertyChanged(nameof(McpClientConfig));
            }

            if (Application.Current?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
                dispatcher.BeginInvoke(Refresh);
            else
                Refresh();
        }

        partial void OnBandMinimumTextChanged(string value) => RefreshSaveState();

        partial void OnBandMaximumTextChanged(string value) => RefreshSaveState();

        partial void OnBandStepTextChanged(string value) => RefreshSaveState();

        partial void OnSelectedLanguageChanged(LanguageOption value) => RefreshSaveState();

        partial void OnSelectedAudioApiChanged(AudioApiOption value) => RefreshSaveState();

        private bool HasChanges() =>
            !string.Equals(_savedLanguage, SelectedLanguage.Value, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(_savedAudioApi, SelectedAudioApi.Value, StringComparison.OrdinalIgnoreCase) ||
            TextDiffers(BandMinimumText, _savedBandMinimum) ||
            TextDiffers(BandMaximumText, _savedBandMaximum) ||
            TextDiffers(BandStepText, _savedBandStep) ||
            SelectedLineLimit != _savedLineLimit ||
            !string.Equals(SelectedSecondaryLyric, _savedSecondaryLyric, StringComparison.OrdinalIgnoreCase) ;

        private void RefreshSaveState()
        {
            if (HasChanges())
            {
                // A new change makes an earlier confirmation stale.
                SaveHint = string.Empty;
            }

            OnPropertyChanged(nameof(IsSaveDisabled));
            SaveCommand.NotifyCanExecuteChanged();
        }

        // ==== Commands for UI Binding ====

        [RelayCommand(CanExecute = nameof(HasChanges))]
        private void Save()
        {
            TuneSettings.Default.Language = SelectedLanguage.Value;
            TuneSettings.Default.AudioApi = SelectedAudioApi.Value;

            // An unusable range is ignored, the stored one stays in force.
            if (TryRead(BandMinimumText, out double minimum) &&
                TryRead(BandMaximumText, out double maximum) &&
                TryRead(BandStepText, out double step) &&
                minimum < maximum && step > 0)
            {
                TuneSettings.Default.EffectEqBandMinimum = minimum;
                TuneSettings.Default.EffectEqBandMaximum = maximum;
                TuneSettings.Default.EffectEqBandStep = step;
            }

            TuneSettings.Default.LyricLineLimit = SelectedLineLimit;

            TuneSettings.Default.SecondaryLyric = SelectedSecondaryLyric;
            _savedSecondaryLyric = SelectedSecondaryLyric;

            _musicLyric.SecondaryIsThirdLine =
                string.Equals(SelectedSecondaryLyric, "third", StringComparison.OrdinalIgnoreCase);

            _musicLyric.LineLimit = SelectedLineLimit;

            TuneSettings.Default.Save();



            _savedLanguage = SelectedLanguage.Value;
            _savedAudioApi = SelectedAudioApi.Value;
            _savedBandMinimum = BandMinimumText = Format(TuneSettings.Default.EffectEqBandMinimum);
            _savedBandMaximum = BandMaximumText = Format(TuneSettings.Default.EffectEqBandMaximum);
            _savedBandStep = BandStepText = Format(TuneSettings.Default.EffectEqBandStep);
            _savedLineLimit = SelectedLineLimit = TuneSettings.Default.LyricLineLimit;

            SaveHint = LangStrings.Saved;
            RefreshSaveState();
        }

        [RelayCommand]
        private void NavigateToMain() =>
            WeakReferenceMessenger.Default.Send(new NavigationMessage(PageKind.Main));

        /// <summary>Chooses a package from disk and installs it into the live ExtendView panel.</summary>
        [RelayCommand]
        private void InstallPlugin()
        {
            string? packagePath = _fileDialogService.OpenPluginPackage();
            if (string.IsNullOrWhiteSpace(packagePath))
                return;

            ExtendViewPluginOperationResult result = _pluginManager.InstallNativePackage(packagePath);
            PluginStatusMessage = result.Message;

            if (result.Succeeded && result.PluginId != null)
            {
                SelectedPlugin = InstalledPlugins.FirstOrDefault(plugin =>
                    string.Equals(plugin.Id, result.PluginId, StringComparison.Ordinal));
            }
        }

        /// <summary>Removes the selected package from the live panel and from the plugin store.</summary>
        [RelayCommand(CanExecute = nameof(CanUninstallPlugin))]
        private void UninstallPlugin()
        {
            ExtendViewPluginInfo? selected = SelectedPlugin;
            if (selected == null)
                return;

            string pluginId = selected.Id;
            ExtendViewPluginOperationResult result = _pluginManager.UninstallPackage(pluginId);
            PluginStatusMessage = result.Message;

            SelectedPlugin = InstalledPlugins.FirstOrDefault(plugin =>
                string.Equals(plugin.Id, pluginId, StringComparison.Ordinal))
                ?? InstalledPlugins.FirstOrDefault();
        }

        /// <summary>Enables or disables the selected package while keeping its files installed.</summary>
        [RelayCommand(CanExecute = nameof(CanUninstallPlugin))]
        private void ToggleSelectedPlugin()
        {
            ExtendViewPluginInfo? selected = SelectedPlugin;
            if (selected == null)
                return;

            ExtendViewPluginOperationResult result = selected.IsEnabled
                ? _pluginManager.DisablePackage(selected.Id)
                : _pluginManager.EnablePackage(selected.Id);
            PluginStatusMessage = result.Message;
            SelectedPlugin = InstalledPlugins.FirstOrDefault(plugin =>
                string.Equals(plugin.Id, selected.Id, StringComparison.Ordinal))
                ?? InstalledPlugins.FirstOrDefault();
        }

        /// <summary>Chooses the developer tools subpage for importing WebView2 packages.</summary>
        [RelayCommand]
        private void ShowWebImport() => SelectedDeveloperSectionIndex = 0;

        /// <summary>Chooses the developer tools subpage for MCP configuration.</summary>
        [RelayCommand]
        private void ShowLlmSupport() => SelectedDeveloperSectionIndex = 1;

        /// <summary>Chooses the developer tools subpage for the single debugging toggle.</summary>
        [RelayCommand]
        private void ShowDebug() => SelectedDeveloperSectionIndex = 2;

        /// <summary>Uses the dedicated picker and installs only a WebView2 plugin archive.</summary>
        [RelayCommand]
        private void ImportWebPlugin()
        {
            string? packagePath = _fileDialogService.OpenWebPluginPackage();
            if (string.IsNullOrWhiteSpace(packagePath))
                return;

            ExtendViewPluginOperationResult result = _pluginManager.InstallWebPackage(packagePath);
            WebImportStatusMessage = result.Message;

            if (result.Succeeded && result.PluginId != null)
            {
                SelectedPlugin = InstalledPlugins.FirstOrDefault(plugin =>
                    string.Equals(plugin.Id, result.PluginId, StringComparison.Ordinal));
            }
        }

        /// <summary>Validates and applies the draft MCP enabled state and loopback port.</summary>
        [RelayCommand]
        private void ApplyMcpSettings()
        {
            if (!int.TryParse(McpPortText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int port) ||
                port is < 1024 or > 65535)
            {
                McpActionMessage = "Port must be an integer from 1024 to 65535.";
                return;
            }

            try
            {
                _developerTools.SetMcpConfiguration(McpEnabledDraft, port);
                McpActionMessage = McpEnabledDraft ? "MCP configuration applied." : "MCP server stopped.";
                OnPropertyChanged(nameof(McpEndpoint));
                OnPropertyChanged(nameof(McpClientConfig));
                OnPropertyChanged(nameof(McpServerStatus));
            }
            catch (Exception ex)
            {
                McpEnabledDraft = _developerTools.IsMcpEnabled;
                McpActionMessage = ex.Message;
            }
        }

        /// <summary>Copies the MCP client JSON snippet shown on the LLM support page.</summary>
        [RelayCommand]
        private void CopyMcpConfig()
        {
            try
            {
                Clipboard.SetText(McpClientConfig);
                McpActionMessage = "Client configuration copied.";
            }
            catch (Exception ex)
            {
                McpActionMessage = "Clipboard unavailable: " + ex.Message;
            }
        }
    }

    /// <summary>One selectable language.</summary>
    public sealed record LanguageOption(string Value, string DisplayName)
    {
        public override string ToString() => DisplayName;
    }

    /// <summary>One selectable audio output API.</summary>
    public sealed record AudioApiOption(string Value, string DisplayName)
    {
        public override string ToString() => DisplayName;
    }
}
