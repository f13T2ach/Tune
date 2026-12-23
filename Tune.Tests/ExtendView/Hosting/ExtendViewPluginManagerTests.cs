using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using Tune.ExtendView.Contracts;
using Tune.Components.Content;
using Tune.ExtendView.Hosting;
using Tune.Plugins.JogWheel;
using Tune.Plugins.Loudness;
using Xunit;

namespace Tune.Tests.ExtendView.Hosting
{
    /// <summary>Exercises real package loading, hot installation, removal, and restart persistence.</summary>
    public class ExtendViewPluginManagerTests
    {
        private static string Bundled => Path.Combine(AppContext.BaseDirectory, "BundledPlugins");

        private static string SampleWeb => Path.Combine(AppContext.BaseDirectory, "SampleWebPlugins");

        #region ==== Success ====

        /// <summary>Proves a brand-new store activates the three bundled packages with isolated view models.</summary>
        [Fact]
        public void FirstRun_WithBundledPackages_LoadsThreeOwnedPagesInOrder()
        {
            StaRunner.Run(() =>
            {
                using var temp = new TemporaryPluginStore();
                using var manager = new ExtendViewPluginManager(temp.Store, Bundled, new FakeExtendViewContext());

                Assert.Equal(3, manager.ActivePages.Count);
                Assert.Equal(
                    new[]
                    {
                        "tune.extendview.jogwheel",
                        "tune.extendview.loudness",
                        "tune.extendview.spectrum"
                    },
                    manager.ActivePages.Select(page => page.PluginId));
                Assert.Equal(
                    new[] { "DDJ-1000 WHEEL", "PEAK METER", "SPECTRUM" },
                    manager.ActivePages.Select(page => page.Title));
                object? wheelContext = manager.ActivePages[0].View.DataContext;
                object? loudnessContext = manager.ActivePages[1].View.DataContext;
                Assert.NotNull(wheelContext);
                Assert.NotNull(loudnessContext);
                Assert.Equal(typeof(WheelPresenter).FullName, wheelContext.GetType().FullName);
                Assert.Equal(typeof(LoudnessViewModel).FullName, loudnessContext.GetType().FullName);
                Assert.NotSame(typeof(WheelPresenter).Assembly, wheelContext.GetType().Assembly);
                Assert.NotSame(typeof(LoudnessViewModel).Assembly, loudnessContext.GetType().Assembly);
                Assert.IsType<FakeLevels>(manager.ActivePages[2].View.DataContext);
                Assert.All(manager.InstalledPlugins, plugin =>
                {
                    Assert.True(plugin.IsLoaded);
                    Assert.True(plugin.IsEnabled);
                    Assert.Equal(ExtendViewPluginKind.Native, plugin.Kind);
                    Assert.Null(plugin.Error);
                });
                Assert.Empty(manager.ActivePages[0].ApplicationPages);
                ExtendViewApplicationPage workbench = Assert.Single(manager.ActivePages[1].ApplicationPages);
                Assert.Equal("workbench", workbench.Id);
                Assert.Equal("PEAK METER LAB", workbench.Title);
                Assert.True(manager.InstalledPlugins[1].HasApplicationPages);
                Assert.True(File.Exists(Path.Combine(temp.Store, ".initialized")));
            });
        }

        /// <summary>Proves installing a package adds its page immediately with no host registration.</summary>
        [Fact]
        public void InstallPackage_AfterUninstall_RestoresThePageAtRuntime()
        {
            StaRunner.Run(() =>
            {
                using var temp = new TemporaryPluginStore();
                using var manager = new ExtendViewPluginManager(temp.Store, Bundled, new FakeExtendViewContext());
                string spectrumPackage = Path.Combine(Bundled, "tune.extendview.spectrum-1.0.0.tuneplugin");
                ExtendViewPluginOperationResult removed = manager.UninstallPackage("tune.extendview.spectrum");

                Assert.True(removed.Succeeded, removed.Message);
                Assert.Equal(2, manager.ActivePages.Count);
                Assert.False(Directory.Exists(Path.Combine(temp.Store, "tune.extendview.spectrum")));

                var changed = new List<string?>();
                manager.PagesChanged += (_, _) => changed.Add(manager.ActivePages.LastOrDefault()?.PluginId);
                ExtendViewPluginOperationResult installed = manager.InstallPackage(spectrumPackage);

                Assert.True(installed.Succeeded, installed.Message);
                Assert.Equal("tune.extendview.spectrum", installed.PluginId);
                Assert.Equal(3, manager.ActivePages.Count);
                Assert.Equal("tune.extendview.spectrum", manager.ActivePages[2].PluginId);
                Assert.Equal(new[] { "tune.extendview.spectrum" }, changed);
                Assert.True(File.Exists(Path.Combine(temp.Store, "tune.extendview.spectrum", "plugin.json")));
            });
        }

        /// <summary>Proves the host switcher follows runtime removals and preserves an unrelated current page.</summary>
        [Fact]
        public void Host_WhenPackagesChange_DetachesRemovedViewAndKeepsCurrentPlugin()
        {
            StaRunner.Run(() =>
            {
                using var temp = new TemporaryPluginStore();
                using var manager = new ExtendViewPluginManager(temp.Store, Bundled, new FakeExtendViewContext());
                var host = new ExtendViewHost();
                host.Attach(manager);
                var switcher = Assert.IsType<PanelSwitcher>(host.Content);
                switcher.CurrentIndex = 2;
                object spectrumView = switcher.Pages[2];
                object removedView = switcher.Pages[1];

                ExtendViewPluginOperationResult removed = manager.UninstallPackage("tune.extendview.loudness");

                Assert.True(removed.Succeeded, removed.Message);
                Assert.Equal(2, switcher.Pages.Count);
                Assert.Equal(1, switcher.CurrentIndex);
                Assert.Same(spectrumView, switcher.Pages[1]);
                Assert.Equal("SPECTRUM", PanelSwitcher.GetPageTitle((System.Windows.DependencyObject)spectrumView));
                Assert.DoesNotContain(switcher.Pages, page => ReferenceEquals(page, removedView));

                switcher.CurrentIndex = 1;
                manager.UninstallPackage("tune.extendview.spectrum");

                Assert.Single(switcher.Pages);
                Assert.Equal(0, switcher.CurrentIndex);
                Assert.Equal("DDJ-1000 WHEEL", PanelSwitcher.GetPageTitle((System.Windows.DependencyObject)switcher.Pages[0]));
            });
        }

        /// <summary>Proves an uninstall is persistent and a removed plugin can be installed again from its archive.</summary>
        [Fact]
        public void Restart_AfterUninstall_DoesNotReseedAndCanReinstallTheArchive()
        {
            using var temp = new TemporaryPluginStore();

            StaRunner.Run(() =>
            {
                using var manager = new ExtendViewPluginManager(temp.Store, Bundled, new FakeExtendViewContext());
                ExtendViewPluginOperationResult jog = manager.UninstallPackage("tune.extendview.jogwheel");
                Assert.True(jog.Succeeded, jog.Message);
                ExtendViewPluginOperationResult loudness = manager.UninstallPackage("tune.extendview.loudness");
                Assert.True(loudness.Succeeded, loudness.Message);
                ExtendViewPluginOperationResult spectrum = manager.UninstallPackage("tune.extendview.spectrum");
                Assert.True(spectrum.Succeeded, spectrum.Message);
                Assert.Empty(manager.ActivePages);
                Assert.Empty(manager.InstalledPlugins);
            });

            StaRunner.Run(() =>
            {
                using var manager = new ExtendViewPluginManager(temp.Store, Bundled, new FakeExtendViewContext());
                Assert.Empty(manager.ActivePages);

                string archive = Path.Combine(Bundled, "tune.extendview.jogwheel-1.0.0.tuneplugin");
                ExtendViewPluginOperationResult installed = manager.InstallPackage(archive);

                Assert.True(installed.Succeeded, installed.Message);
                Assert.Single(manager.ActivePages);
                Assert.Equal("DDJ-1000 WHEEL", manager.ActivePages[0].Title);
            });

            StaRunner.Run(() =>
            {
                using var manager = new ExtendViewPluginManager(temp.Store, Bundled, new FakeExtendViewContext());
                Assert.Single(manager.ActivePages);
                Assert.Equal("tune.extendview.jogwheel", manager.ActivePages[0].PluginId);
            });
        }

        /// <summary>Proves disabling persists without deleting files, enabling restores the page, and reload replaces its view.</summary>
        [Fact]
        public void Lifecycle_DisableEnableAndReload_KeepPackageFilesAndRefreshPages()
        {
            using var temp = new TemporaryPluginStore();

            StaRunner.Run(() =>
            {
                using var manager = new ExtendViewPluginManager(temp.Store, Bundled, new FakeExtendViewContext());
                ExtendViewPluginOperationResult disabled = manager.DisablePackage("tune.extendview.spectrum");

                Assert.True(disabled.Succeeded, disabled.Message);
                Assert.Equal(2, manager.ActivePages.Count);
                Assert.True(File.Exists(Path.Combine(temp.Store, "tune.extendview.spectrum", ".disabled")));
                ExtendViewPluginInfo spectrum = manager.InstalledPlugins.Single(plugin => plugin.Id == "tune.extendview.spectrum");
                Assert.False(spectrum.IsEnabled);
                Assert.False(spectrum.IsLoaded);
                Assert.Equal("Disabled", spectrum.StateLabel);
            });

            StaRunner.Run(() =>
            {
                using var manager = new ExtendViewPluginManager(temp.Store, Bundled, new FakeExtendViewContext());
                Assert.Equal(2, manager.ActivePages.Count);
                ExtendViewPluginOperationResult enabled = manager.EnablePackage("tune.extendview.spectrum");

                Assert.True(enabled.Succeeded, enabled.Message);
                Assert.Equal(3, manager.ActivePages.Count);
                Assert.False(File.Exists(Path.Combine(temp.Store, "tune.extendview.spectrum", ".disabled")));

                object oldView = manager.ActivePages[1].View;
                ExtendViewPluginOperationResult reloaded = manager.ReloadPackage("tune.extendview.loudness");

                Assert.True(reloaded.Succeeded, reloaded.Message);
                Assert.NotSame(oldView, manager.ActivePages[1].View);
                Assert.Single(manager.ActivePages[1].ApplicationPages);
            });
        }

        /// <summary>Proves a WebView2 package installs through the same lifecycle and exposes its app pages to the host.</summary>
        [Fact]
        public void WebPackage_WithRenderer_InstallsReloadsAndUninstallsLikeNative()
        {
            StaRunner.Run(() =>
            {
                using var temp = new TemporaryPluginStore();
                var renderer = new FakeWebViewPluginRenderer();
                using var manager = new ExtendViewPluginManager(temp.Store, string.Empty, new FakeExtendViewContext(), renderer);
                string archive = Directory.GetFiles(SampleWeb, "*.zip").Single();

                ExtendViewPluginOperationResult installed = manager.InstallWebPackage(archive);

                Assert.True(installed.Succeeded, installed.Message);
                ExtendViewRuntimePage page = Assert.Single(manager.ActivePages);
                Assert.Equal("tune.web.livestage", page.PluginId);
                Assert.Equal("LIVE STAGE", page.Title);
                Assert.Equal(40, page.Order);
                ExtendViewApplicationPage console = Assert.Single(page.ApplicationPages);
                Assert.Equal("console", console.Id);
                Assert.Equal("WEB CONSOLE", console.Title);
                ExtendViewPluginInfo info = Assert.Single(manager.InstalledPlugins);
                Assert.Equal(ExtendViewPluginKind.WebView2, info.Kind);
                Assert.Equal("WebView2", info.KindLabel);
                Assert.True(info.HasApplicationPages);
                Assert.Equal(Path.Combine(temp.Store, "tune.web.livestage"), renderer.Requests[0].PackageDirectory);
                Assert.True(File.Exists(Path.Combine(temp.Store, "tune.web.livestage", "web", "console.html")));

                Assert.False(manager.InstallNativePackage(archive).Succeeded);
                Assert.False(manager.InstallWebPackage(Path.Combine(Bundled, "tune.extendview.spectrum-1.0.0.tuneplugin")).Succeeded);

                Assert.True(manager.DisablePackage("tune.web.livestage").Succeeded);
                Assert.Empty(manager.ActivePages);
                Assert.True(manager.EnablePackage("tune.web.livestage").Succeeded);
                Assert.Single(manager.ActivePages);
                Assert.Equal(2, renderer.Requests.Count);
                Assert.True(manager.ReloadPackage("tune.web.livestage").Succeeded);
                Assert.Equal(3, renderer.Requests.Count);
                Assert.True(manager.UninstallPackage("tune.web.livestage").Succeeded);
                Assert.Empty(manager.InstalledPlugins);
                Assert.False(Directory.Exists(Path.Combine(temp.Store, "tune.web.livestage")));
            });
        }

        /// <summary>Proves pager chrome stays host-owned while the native plugin places its own application action below it.</summary>
        [Fact]
        public void Host_WithApplicationPage_KeepsPagerChromeFreeOfPluginButtons()
        {
            StaRunner.Run(() =>
            {
                using var temp = new TemporaryPluginStore();
                using var manager = new ExtendViewPluginManager(temp.Store, Bundled, new FakeExtendViewContext());
                var host = new ExtendViewHost();
                host.Attach(manager);
                var switcher = Assert.IsType<PanelSwitcher>(host.Content);
                switcher.CurrentIndex = 1;

                Button[] pagerButtons = Descendants(switcher).OfType<Button>().ToArray();
                Assert.Equal(2, pagerButtons.Length);
                Assert.DoesNotContain(pagerButtons, button => Equals(button.Content, "PEAK METER LAB"));
                var header = Assert.IsType<TextBlock>(switcher.FindName("PART_Header"));
                var presenter = Assert.IsType<ContentPresenter>(switcher.FindName("PART_Presenter"));
                Assert.All(pagerButtons, button => Assert.Equal(Grid.GetRow(header), Grid.GetRow(button)));
                Assert.NotEqual(Grid.GetRow(presenter), Grid.GetRow(pagerButtons[0]));
                Assert.Single(manager.ActivePages[1].ApplicationPages);

                string[] labels = Descendants((DependencyObject)manager.ActivePages[1].View)
                    .Where(element => element.GetType().Name == "LampButton")
                    .Select(element => element.GetType().GetProperty("Text")?.GetValue(element) as string ?? string.Empty)
                    .ToArray();
                Assert.Contains("LAB", labels);
            });
        }

        /// <summary>Disabling the shown plugin removes its page from the switcher while keeping it installed for re-enable.</summary>
        [Fact]
        public void Host_WhenCurrentPageIsDisabled_HidesPageImmediatelyAndRestoresItOnEnable()
        {
            StaRunner.Run(() =>
            {
                using var temp = new TemporaryPluginStore();
                using var manager = new ExtendViewPluginManager(temp.Store, Bundled, new FakeExtendViewContext());
                var host = new ExtendViewHost();
                host.Attach(manager);
                var switcher = Assert.IsType<PanelSwitcher>(host.Content);
                var header = Assert.IsType<TextBlock>(switcher.FindName("PART_Header"));
                var presenter = Assert.IsType<ContentPresenter>(switcher.FindName("PART_Presenter"));
                switcher.CurrentIndex = 1;
                object loudnessView = manager.ActivePages[1].View;

                ExtendViewPluginOperationResult disabled = manager.DisablePackage("tune.extendview.loudness");

                Assert.True(disabled.Succeeded, disabled.Message);
                Assert.Equal(2, manager.ActivePages.Count);
                Assert.Equal(2, switcher.Pages.Count);
                Assert.DoesNotContain(loudnessView, switcher.Pages);
                Assert.NotSame(loudnessView, presenter.Content);
                Assert.Equal("SPECTRUM 2/2", header.Text);
                ExtendViewPluginInfo info = Assert.Single(manager.InstalledPlugins, plugin => plugin.Id == "tune.extendview.loudness");
                Assert.False(info.IsEnabled);
                Assert.False(info.IsLoaded);
                Assert.Equal("Disabled", info.StateLabel);
                Assert.True(Directory.Exists(Path.Combine(temp.Store, "tune.extendview.loudness")));

                ExtendViewPluginOperationResult enabled = manager.EnablePackage("tune.extendview.loudness");

                Assert.True(enabled.Succeeded, enabled.Message);
                Assert.Equal(3, manager.ActivePages.Count);
                Assert.Equal(3, switcher.Pages.Count);
                Assert.Equal("SPECTRUM 3/3", header.Text);
                Assert.Contains(switcher.Pages, page => ReferenceEquals(page, manager.ActivePages[1].View));
            });
        }

        private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            yield return root;
            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                if (child is not DependencyObject dependencyObject)
                    continue;

                foreach (DependencyObject descendant in Descendants(dependencyObject))
                    yield return descendant;
            }
        }

        #endregion

        #region ==== Failure ====

        /// <summary>Proves a duplicate id is refused without disturbing the active page.</summary>
        [Fact]
        public void InstallPackage_WhenAlreadyInstalled_LeavesExistingPluginUntouched()
        {
            StaRunner.Run(() =>
            {
                using var temp = new TemporaryPluginStore();
                using var manager = new ExtendViewPluginManager(temp.Store, Bundled, new FakeExtendViewContext());
                object originalView = manager.ActivePages[0].View;
                string archive = Path.Combine(Bundled, "tune.extendview.jogwheel-1.0.0.tuneplugin");

                ExtendViewPluginOperationResult result = manager.InstallPackage(archive);

                Assert.False(result.Succeeded);
                Assert.Contains("already installed", result.Message, StringComparison.OrdinalIgnoreCase);
                Assert.Equal(3, manager.ActivePages.Count);
                Assert.Same(originalView, manager.ActivePages[0].View);
            });
        }

        /// <summary>Proves a traversal entry is rejected before anything is written outside staging.</summary>
        [Fact]
        public void InstallPackage_WithTraversalEntry_RejectsArchiveAndWritesNothingOutsideStore()
        {
            using var temp = new TemporaryPluginStore();
            Directory.CreateDirectory(temp.Store);
            string package = Path.Combine(temp.Root, "unsafe.tuneplugin");
            WriteArchive(package, ValidManifest("tune.test.unsafe"), ("../escaped.txt", "escaped"));

            ExtendViewPluginOperationResult result = StaRunner.Run(() =>
            {
                using var manager = new ExtendViewPluginManager(temp.Store, string.Empty, new FakeExtendViewContext());
                return manager.InstallPackage(package);
            });

            Assert.False(result.Succeeded);
            Assert.Contains("Unsafe path", result.Message);
            Assert.False(File.Exists(Path.Combine(temp.Root, "escaped.txt")));
            Assert.False(File.Exists(Path.Combine(temp.Store, "escaped.txt")));
            Assert.Empty(Directory.GetDirectories(temp.Store));
        }

        /// <summary>Proves a package targeting another API version is refused with an actionable reason.</summary>
        [Fact]
        public void InstallPackage_WithUnsupportedApiVersion_ReportsContractMismatch()
        {
            using var temp = new TemporaryPluginStore();
            Directory.CreateDirectory(temp.Store);
            string package = Path.Combine(temp.Root, "future.tuneplugin");
            string manifest = ValidManifest("tune.test.future").Replace("\"apiVersion\": 1", "\"apiVersion\": 99");
            WriteArchive(package, manifest);

            ExtendViewPluginOperationResult result = StaRunner.Run(() =>
            {
                using var manager = new ExtendViewPluginManager(temp.Store, string.Empty, new FakeExtendViewContext());
                return manager.InstallPackage(package);
            });

            Assert.False(result.Succeeded);
            Assert.Contains("API 99", result.Message);
            Assert.Contains("API 1", result.Message);
        }

        /// <summary>Proves a structurally valid package with no entry assembly fails activation cleanly.</summary>
        [Fact]
        public void InstallPackage_WithMissingEntryAssembly_RollsBackStoreEntry()
        {
            using var temp = new TemporaryPluginStore();
            Directory.CreateDirectory(temp.Store);
            string package = Path.Combine(temp.Root, "missing.tuneplugin");
            WriteArchive(package, ValidManifest("tune.test.missing"), ("Assets/", string.Empty));

            ExtendViewPluginOperationResult result = StaRunner.Run(() =>
            {
                using var manager = new ExtendViewPluginManager(temp.Store, string.Empty, new FakeExtendViewContext());
                return manager.InstallPackage(package);
            });

            Assert.False(result.Succeeded);
            Assert.Contains("missing from the package", result.Message);
            Assert.False(Directory.Exists(Path.Combine(temp.Store, "tune.test.missing")));
            Assert.Empty(Directory.GetDirectories(temp.Store));
        }

        /// <summary>Proves a WebView2 package is refused atomically when no renderer is available.</summary>
        [Fact]
        public void InstallWebPackage_WithoutRenderer_RejectsAndLeavesStoreEmpty()
        {
            StaRunner.Run(() =>
            {
                using var temp = new TemporaryPluginStore();
                using var manager = new ExtendViewPluginManager(temp.Store, string.Empty, new FakeExtendViewContext());
                string archive = Directory.GetFiles(SampleWeb, "*.zip").Single();

                ExtendViewPluginOperationResult result = manager.InstallWebPackage(archive);

                Assert.False(result.Succeeded);
                Assert.Contains("not available", result.Message, StringComparison.OrdinalIgnoreCase);
                Assert.Empty(manager.InstalledPlugins);
                Assert.Empty(Directory.GetDirectories(temp.Store));
            });
        }

        /// <summary>Proves web plugins are zip archives and native binary plugins keep their dedicated extension.</summary>
        [Fact]
        public void InstallPackage_WithWrongExtensionForItsKind_RejectsWithoutChangingStore()
        {
            StaRunner.Run(() =>
            {
                using var temp = new TemporaryPluginStore();
                using var manager = new ExtendViewPluginManager(
                    temp.Store, string.Empty, new FakeExtendViewContext(), new FakeWebViewPluginRenderer());
                string webWithBinarySuffix = Path.Combine(temp.Root, "misnamed.tunewebplugin");
                string nativeWithZipSuffix = Path.Combine(temp.Root, "misnamed.zip");
                File.Copy(Directory.GetFiles(SampleWeb, "*.zip").Single(), webWithBinarySuffix);
                File.Copy(Path.Combine(Bundled, "tune.extendview.spectrum-1.0.0.tuneplugin"), nativeWithZipSuffix);

                ExtendViewPluginOperationResult web = manager.InstallPackage(webWithBinarySuffix);
                ExtendViewPluginOperationResult native = manager.InstallPackage(nativeWithZipSuffix);

                Assert.False(web.Succeeded);
                Assert.Contains(".zip", web.Message, StringComparison.OrdinalIgnoreCase);
                Assert.False(native.Succeeded);
                Assert.Contains(".tuneplugin", native.Message, StringComparison.OrdinalIgnoreCase);
                Assert.Empty(manager.InstalledPlugins);
                Assert.Empty(Directory.GetDirectories(temp.Store));
            });
        }

        #endregion

        #region ==== Helpers ====

        private static string ValidManifest(string id) => $$"""
            {
              "id": "{{id}}",
              "name": "Test plugin",
              "version": "1.0.0",
              "description": "Fixture",
              "author": "Tests",
              "apiVersion": 1,
              "entryAssembly": "Missing.dll",
              "entryType": "Tests.Missing.Plugin",
              "page": { "title": "TEST", "order": 1 }
            }
            """;

        private static void WriteArchive(string path, string manifest, params (string Name, string Content)[] extraEntries)
        {
            using FileStream stream = File.Create(path);
            using ZipArchive archive = new(stream, ZipArchiveMode.Create);
            WriteEntry(archive, "plugin.json", manifest);

            foreach ((string name, string content) in extraEntries)
                WriteEntry(archive, name, content);
        }

        private static void WriteEntry(ZipArchive archive, string name, string content)
        {
            ZipArchiveEntry entry = archive.CreateEntry(name);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(content);
        }

        #endregion
    }
}
