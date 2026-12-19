using System.IO;
using Tune.ExtendView.Hosting;
using Xunit;

namespace Tune.Tests.ExtendView.Hosting
{
    /// <summary>Checks package metadata validation before any plugin code is loaded.</summary>
    public class ExtendViewManifestTests
    {
        #region ==== Success ====

        /// <summary>Proves a complete manifest is parsed into the values used for ordering and activation.</summary>
        [Fact]
        public void Parse_WithValidDocument_ReturnsValidatedMetadata()
        {
            ExtendViewManifest manifest = ExtendViewManifest.Parse("""
                {
                  "id": "tune.example.scope",
                  "name": "Scope",
                  "version": "2.1.0",
                  "description": "Example",
                  "author": "Tune",
                  "apiVersion": 1,
                  "entryAssembly": "Scope.dll",
                  "entryType": "Example.ScopePlugin",
                  "page": { "title": "SCOPE", "order": 40 }
                }
                """);

            Assert.Equal("tune.example.scope", manifest.Id);
            Assert.Equal("Scope", manifest.Name);
            Assert.Equal("2.1.0", manifest.Version);
            Assert.Equal("SCOPE", manifest.PageTitle);
            Assert.Equal(40, manifest.Order);
            Assert.Equal("Scope.dll", manifest.EntryAssembly);
        }

        /// <summary>Proves description and author are optional for a minimal third-party manifest.</summary>
        [Fact]
        public void Parse_WithoutOptionalText_DefaultsToEmptyFields()
        {
            ExtendViewManifest manifest = ExtendViewManifest.Parse("""
                {
                  "id": "tune.example.minimal",
                  "name": "Minimal",
                  "version": "1.0.0",
                  "apiVersion": 1,
                  "entryAssembly": "Minimal.dll",
                  "entryType": "Example.MinimalPlugin",
                  "page": { "title": "MINIMAL", "order": 0 }
                }
                """);

            Assert.Equal(string.Empty, manifest.Description);
            Assert.Equal(string.Empty, manifest.Author);
        }

        /// <summary>Proves a WebView2 manifest exposes its entry document and optional application pages.</summary>
        [Fact]
        public void Parse_WithWebPackage_ReturnsEntryAndApplicationPages()
        {
            ExtendViewManifest manifest = ExtendViewManifest.Parse("""
                {
                  "id": "tune.web.example",
                  "name": "Example Web Plugin",
                  "version": "1.2.0",
                  "apiVersion": 1,
                  "type": "web",
                  "web": {
                    "entry": "web/index.html",
                    "pages": [
                      { "id": "console", "title": "WEB CONSOLE", "entry": "web/console.html" }
                    ]
                  },
                  "page": { "title": "EXAMPLE WEB", "order": 50 }
                }
                """);

            Assert.Equal(ExtendViewPluginKind.WebView2, manifest.Kind);
            Assert.NotNull(manifest.Web);
            Assert.Equal("web/index.html", manifest.Web.Entry);
            ExtendViewWebPageManifest page = Assert.Single(manifest.Web.ApplicationPages);
            Assert.Equal("console", page.Id);
            Assert.Equal("web/console.html", page.Entry);
            Assert.Equal(string.Empty, manifest.EntryAssembly);
        }

        #endregion

        #region ==== Failure ====

        /// <summary>Proves an uppercase identifier cannot become an unsafe arbitrary folder name.</summary>
        [Theory]
        [InlineData("Tune.Upper")]
        [InlineData("../escape")]
        [InlineData("-leading")]
        [InlineData("contains space")]
        public void Parse_WithInvalidId_RejectsManifest(string id)
        {
            string json = $$"""
                {
                  "id": "{{id}}",
                  "name": "Bad",
                  "version": "1.0.0",
                  "apiVersion": 1,
                  "entryAssembly": "Bad.dll",
                  "entryType": "Bad.Plugin",
                  "page": { "title": "BAD", "order": 0 }
                }
                """;

            Assert.Throws<InvalidDataException>(() => ExtendViewManifest.Parse(json));
        }

        /// <summary>Proves the loader refuses an archive whose entry DLL escapes the package root.</summary>
        [Fact]
        public void Parse_WithNestedEntryAssembly_RejectsManifest()
        {
            string json = """
                {
                  "id": "tune.example.escape",
                  "name": "Escape",
                  "version": "1.0.0",
                  "apiVersion": 1,
                  "entryAssembly": "../Escape.dll",
                  "entryType": "Example.EscapePlugin",
                  "page": { "title": "ESCAPE", "order": 0 }
                }
                """;

            Assert.Throws<InvalidDataException>(() => ExtendViewManifest.Parse(json));
        }

        /// <summary>Proves malformed JSON produces a domain validation failure rather than escaping raw.</summary>
        [Fact]
        public void Parse_WithMalformedJson_RejectsManifest()
        {
            Assert.Throws<InvalidDataException>(() => ExtendViewManifest.Parse("{ not-json"));
        }

        /// <summary>Proves a web entry cannot traverse out of its installed package.</summary>
        [Theory]
        [InlineData("../outside.html")]
        [InlineData("/absolute.html")]
        [InlineData("web/../../outside.html")]
        [InlineData("web/not-markup.txt")]
        public void Parse_WithUnsafeWebEntry_RejectsManifest(string entry)
        {
            string json = $$"""
                {
                  "id": "tune.web.unsafe",
                  "name": "Unsafe",
                  "version": "1.0.0",
                  "apiVersion": 1,
                  "type": "web",
                  "web": { "entry": "{{entry}}" },
                  "page": { "title": "UNSAFE", "order": 1 }
                }
                """;

            Assert.Throws<InvalidDataException>(() => ExtendViewManifest.Parse(json));
        }

        /// <summary>Proves duplicate web application page ids are rejected before activation.</summary>
        [Fact]
        public void Parse_WithDuplicateWebPages_RejectsManifest()
        {
            string json = """
                {
                  "id": "tune.web.duplicate",
                  "name": "Duplicate",
                  "version": "1.0.0",
                  "apiVersion": 1,
                  "type": "web",
                  "web": {
                    "entry": "index.html",
                    "pages": [
                      { "id": "console", "title": "One", "entry": "one.html" },
                      { "id": "console", "title": "Two", "entry": "two.html" }
                    ]
                  },
                  "page": { "title": "DUPLICATE", "order": 1 }
                }
                """;

            Assert.Throws<InvalidDataException>(() => ExtendViewManifest.Parse(json));
        }

        #endregion
    }
}
