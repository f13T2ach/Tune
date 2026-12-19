using System.Reflection;
using Tune.ExtendView.Contracts;
using Tune.ViewModel;
using Xunit;

namespace Tune.Tests.ExtendView.Hosting
{
    /// <summary>Guards the main view model and host binary from regaining concrete ExtendView dependencies.</summary>
    public class MainViewModelDecouplingTests
    {
        #region ==== Boundaries ====

        /// <summary>Proves the main view model constructor accepts no concrete presenter or plugin type.</summary>
        [Fact]
        public void Constructor_WithExtendViewRemoved_HasNoPresenterOrPluginParameters()
        {
            Type[] parameterTypes = Assert.Single(typeof(MainViewModel).GetConstructors())
                .GetParameters()
                .Select(parameter => parameter.ParameterType)
                .ToArray();

            Assert.DoesNotContain(parameterTypes, type => type.Name.Contains("Wheel", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(parameterTypes, type => type == typeof(Tune.Client.Presenters.AudioLevelPresenter));
            Assert.DoesNotContain(parameterTypes, type =>
                type.Namespace?.StartsWith("Tune.ExtendView", StringComparison.Ordinal) == true ||
                type.Namespace?.StartsWith("Tune.Plugins", StringComparison.Ordinal) == true);
        }

        /// <summary>Proves the main view model exposes no Wheel or AudioLevel binding surface for plugins.</summary>
        [Fact]
        public void PublicProperties_OnMainViewModel_ContainNoExtendViewBindings()
        {
            string[] properties = typeof(MainViewModel)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(property => property.Name)
                .ToArray();

            Assert.DoesNotContain("Wheel", properties);
            Assert.DoesNotContain("AudioLevel", properties);
        }

        /// <summary>Proves the host shares only contracts and the generic widget toolkit but references no bundled plugin.</summary>
        [Fact]
        public void AssemblyReferences_OfHost_ExcludeBundledImplementations()
        {
            string[] references = typeof(MainViewModel).Assembly
                .GetReferencedAssemblies()
                .Select(reference => reference.Name ?? string.Empty)
                .ToArray();

            Assert.Contains("Tune.ExtendView.Contracts", references);
            Assert.DoesNotContain(references, name => name.StartsWith("Tune.Plugins.", StringComparison.Ordinal));
        }

        #endregion
    }
}
