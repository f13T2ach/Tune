using Microsoft.Extensions.DependencyInjection;
using System.Windows;
using Tune.Appearance;
using Tune.Assets.Localization;
using Tune.Client.Controllers;
using Tune.Client.ExtendView;
using Tune.Client.Logger;
using Tune.Client.Presenters;
using Tune.DeveloperTools;
using Tune.DeveloperTools.Mcp;
using Tune.Engine;
using Tune.Engine.Effects;
using Tune.ExtendView.Contracts;
using Tune.ExtendView.Hosting;
using Tune.ExtendView.WebHosting;
using Tune.Helpers;
using Tune.Helpers.Localization;
using Tune.Persistence.PlaylistStorage;
using Tune.Services;
using Tune.Services.FileDialog;
using Tune.Services.Interfaces;
using Tune.Analysis;
using Tune.Utils.FileUtils;
using Tune.ViewModel;

namespace Tune
{
    public partial class App : Application
    {
        public static ServiceProvider? Services { get; private set; }

        public App()
        {
            // Has to run before the first dispatcher operation: the dispatcher restores the
            // culture it captured earlier, which would undo this call if it ran any later.
            LocalizationManager.ApplySavedLanguage();
        }

        protected override async void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            try
            {
                // Work environment init
                EnvironmentUtils.InitEnvironment();

                // DI build up
                var services = new ServiceCollection();
                services.AddSingleton<IFileDialogService, FileDialogService>();
                services.AddSingleton<IAudioPlayerEngine, AudioPlayerEngine>();
                services.AddSingleton<ITimeService, TimeService>();
                services.AddSingleton<IAudioDeviceService, AudioDeviceService>();

                // Sound effect processor: owns the volume and every effect parameter
                services.AddSingleton<IAudioEffectParameterStore, TuneSettingsParameterStore>();
                services.AddSingleton<IAudioEffectChain, AudioEffectChain>();
                services.AddSingleton<Tune.Persistence.EqualizerStorage.EqualizerPresetStore>();

                services.AddSingleton<PlayerController>();
                services.AddSingleton<ListController>();
                services.AddSingleton<MusicDisplayPresenter>();
                services.AddSingleton<MusicLyricPresenter>();
                services.AddSingleton<AudioLevelPresenter>();
                services.AddSingleton<Tune.Client.Tasks.TaskRegister>();

                // Narrow adapters are the only objects crossing into the ExtendView plugin boundary.
                services.AddSingleton<IAudioLevels>(sp => sp.GetRequiredService<AudioLevelPresenter>());
                services.AddSingleton<AudioOutputLimiterService>();
                services.AddSingleton<IAudioOutputLimiter>(sp => sp.GetRequiredService<AudioOutputLimiterService>());
                services.AddSingleton<PlaybackStatusService>();
                services.AddSingleton<IPlaybackStatus>(sp => sp.GetRequiredService<PlaybackStatusService>());
                services.AddSingleton<PluginNavigationService>();
                services.AddSingleton<IPluginNavigationFactory>(sp => sp.GetRequiredService<PluginNavigationService>());
                services.AddSingleton<AudioAnalysisService>();
                services.AddSingleton<IAudioAnalysisSessionFactory>(sp => sp.GetRequiredService<AudioAnalysisService>());
                services.AddSingleton<ExtendViewContext>();
                services.AddSingleton<IExtendViewContext>(sp => sp.GetRequiredService<ExtendViewContext>());

                services.AddSingleton(new DeveloperToolsOptionsStore(DeveloperToolsOptionsStore.DefaultFilePath));
                services.AddSingleton<DeveloperToolsService>();
                services.AddSingleton<IUiDispatcher, WpfUiDispatcher>();
                services.AddSingleton<TuneMcpTools>();
                services.AddSingleton<McpServerController>();
                services.AddSingleton<WebView2EnvironmentProvider>();
                services.AddSingleton<WebView2DebugService>();
                services.AddSingleton<IWebViewPluginRenderer, WebView2PluginRenderer>();
                services.AddSingleton(sp => new ExtendViewPluginManager(
                    ExtendViewPluginManager.GetDefaultStoreDirectory(),
                    ExtendViewPluginManager.GetDefaultBundledDirectory(),
                    sp.GetRequiredService<IExtendViewContext>(),
                    sp.GetRequiredService<IWebViewPluginRenderer>()));

                services.AddSingleton<MusicPlaybackController>();

                // Shared viewmodels & windows
                services.AddSingleton<Main>();
                services.AddSingleton<CurrentPlaylist>();
                services.AddSingleton<SoundEffect>();
                services.AddSingleton<PlaylistsPage>();
                services.AddSingleton<SettingsPage>();
                services.AddSingleton<Tune.Appearance.SoundEffectTools.EqualizerPage>();

                services.AddSingleton<PlaylistsPageViewModel>();
                services.AddSingleton<SettingsPageViewModel>();
                services.AddSingleton<EqualizerPageViewModel>();
                services.AddSingleton<PlayerBarViewModel>();
                services.AddSingleton<MainViewModel>();
                services.AddTransient<CurrentPlaylistViewModel>();
                services.AddTransient<SoundEffectViewModel>();
                Services = services.BuildServiceProvider();

                // Bring back the equalizer scheme the player was left on, so the main page
                // shows it before any equalizer page has been opened. The kind is read from
                // the state and dispatched here, which keeps the two kinds alternatives and
                // leaves the graphic equalizer free to take over later.
                var presetStore = Services.GetRequiredService<Tune.Persistence.EqualizerStorage.EqualizerPresetStore>();
                var lastPreset = presetStore.Find(Tune.Helpers.UiState.UiStateStore.Get(EqualizerScheme.SchemeKey));

                if (lastPreset != null)
                {
                    Tune.Engine.Effects.EqualizerSchemeKind kind = EqualizerScheme.StoredKind();

                    // An older state file has no kind yet; the ten band one is the only
                    // equalizer that could have written it.
                    if (kind == Tune.Engine.Effects.EqualizerSchemeKind.None)
                        kind = Tune.Engine.Effects.EqualizerSchemeKind.TenBand;

                    if (kind == Tune.Engine.Effects.EqualizerSchemeKind.TenBand)
                    {
                        Services.GetRequiredService<IAudioEffectChain>().TenBand.ApplyGains(lastPreset.Gains);
                        EqualizerScheme.Current.Set(kind, lastPreset.Name);
                    }
                }

                // The lyric line limit is settled once at startup, the same way the language is.

                Services.GetRequiredService<MusicLyricPresenter>().LineLimit = Tune.Local.TuneSettings.Default.LyricLineLimit;

                // A secondary lyric of "third" shows the reading; anything else shows the translation.
                Services.GetRequiredService<MusicLyricPresenter>().SecondaryIsThirdLine =
                    string.Equals(Tune.Local.TuneSettings.Default.SecondaryLyric, "third", StringComparison.OrdinalIgnoreCase);

                // The meters read the level of the chain, which is the end of the audio path.
                Services.GetRequiredService<AudioLevelPresenter>()
                    .Attach(Services.GetRequiredService<IAudioPlayerEngine>());

                // Push the stored limiter values into the effect chain before any plugin is loaded.
                Services.GetRequiredService<AudioOutputLimiterService>();

                // Surface bundled-package activation failures in the regular application log.
                foreach (string error in Services.GetRequiredService<ExtendViewPluginManager>().StartupErrors)
                    LoggerHelper.LogError("ExtendView startup: " + error, null, nameof(OnStartup));

                // Start the loopback MCP endpoint when the developer enabled it in a previous run.
                await Services.GetRequiredService<McpServerController>().ApplySettingsAsync();


                // Register loadable services
                var provider = new PlaylistProvider();
                var playlistService = new PlaylistService(provider);
                LoadableServicesManager.Register(playlistService);

                // load every background services
                await LoadableServicesManager.LoadAllAsync();

                //throw new Exception("test");
            }
            catch (Exception ex)
            {

                MessageBox.Show(string.Format(LangStrings.StartupFailed, LoggerInstance.Instance.LogFilePath), "Tune", MessageBoxButton.OK, MessageBoxImage.Error);
                LoggerHelper.LogError("Failed at starting up.", ex, nameof(OnStartup));
                Shutdown();
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                // Dispose browser controls before removing the per-process WebView2 profile.
                Services?.GetRequiredService<ExtendViewPluginManager>().Dispose();
                Services?.GetRequiredService<AudioAnalysisService>().Dispose();
                Services?.GetRequiredService<WebView2EnvironmentProvider>().Dispose();
            }
            catch
            {
                // Shutdown cleanup is best effort and must not block the remaining process exit.
            }

            try
            {
                Task.Run(async () =>
                {
                    if (Services != null)
                        await Services.GetRequiredService<McpServerController>().DisposeAsync();
                }).Wait(TimeSpan.FromSeconds(2));
            }
            catch
            {
                // Process shutdown still closes the Kestrel socket if graceful disposal times out.
            }

            Services?.GetRequiredService<IAudioPlayerEngine>()?.Unload();
            // LoadableServicesManager.
            base.OnExit(e);
        }
    }
}
