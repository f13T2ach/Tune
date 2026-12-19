using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Tune.ExtendView.Hosting
{
    /// <summary>The validated contents of the plugin.json file at the root of a plugin package.</summary>
    public sealed record ExtendViewManifest(
        string Id,
        string Name,
        string Version,
        string Description,
        string Author,
        int ApiVersion,
        string EntryAssembly,
        string EntryType,
        string PageTitle,
        int Order)
    {
        /// <summary>The contract version this build of Tune can activate.</summary>
        public const int CurrentApiVersion = 1;

        /// <summary>The name of the manifest file inside every package.</summary>
        public const string FileName = "plugin.json";

        private static readonly Regex IdPattern =
            new("^[a-z0-9](?:[a-z0-9._-]{0,62}[a-z0-9])?$", RegexOptions.CultureInvariant);

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        /// <summary>Gets the implementation kind; manifests without a type remain native packages.</summary>
        public ExtendViewPluginKind Kind { get; init; } = ExtendViewPluginKind.Native;

        /// <summary>Gets the web entry points when this is a WebView2 plugin.</summary>
        public ExtendViewWebManifest? Web { get; init; }

        /// <summary>Parses and validates a manifest, throwing InvalidDataException when it is unusable.</summary>
        public static ExtendViewManifest Parse(string json)
        {
            ManifestDocument? document;

            try
            {
                document = JsonSerializer.Deserialize<ManifestDocument>(json, JsonOptions);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("plugin.json is not valid JSON: " + ex.Message, ex);
            }

            if (document == null)
                throw new InvalidDataException("plugin.json is empty.");

            string id = Required(document.Id, "id", 64);
            if (!IdPattern.IsMatch(id))
            {
                throw new InvalidDataException(
                    "id must use lower-case letters, digits, dots, underscores or hyphens, and may not start or end with punctuation.");
            }

            string name = Required(document.Name, "name", 100);
            string version = Required(document.Version, "version", 32);
            if (!System.Version.TryParse(version, out System.Version? parsedVersion) || parsedVersion.Major < 1)
                throw new InvalidDataException("version must be a numeric version such as 1.0.0.");

            string description = Optional(document.Description, "description", 500);
            string author = Optional(document.Author, "author", 100);

            if (document.ApiVersion != CurrentApiVersion)
            {
                throw new InvalidDataException(
                    $"The package targets ExtendView API {document.ApiVersion}; this Tune build supports API {CurrentApiVersion}.");
            }

            if (document.Page == null)
                throw new InvalidDataException("page is required.");

            string pageTitle = Required(document.Page.Title, "page.title", 64);
            int order = document.Page.Order;
            if (order < 0 || order > 100000)
                throw new InvalidDataException("page.order must be between 0 and 100000.");

            string type = document.Type?.Trim().ToLowerInvariant() ?? "native";
            if (type is "web" or "webview2")
            {
                if (document.Web == null)
                    throw new InvalidDataException("web is required for a WebView2 plugin.");

                string entry = RelativeWebEntry(document.Web.Entry, "web.entry");
                var pages = new List<ExtendViewWebPageManifest>();
                foreach (WebPageDocument page in document.Web.Pages ?? new List<WebPageDocument>())
                {
                    string pageId = Required(page.Id, "web.pages[].id", 64);
                    if (!IdPattern.IsMatch(pageId))
                        throw new InvalidDataException("web.pages[].id must use lower-case letters, digits, dots, underscores or hyphens.");
                    if (pages.Any(existing => string.Equals(existing.Id, pageId, StringComparison.Ordinal)))
                        throw new InvalidDataException($"web.pages[].id '{pageId}' is duplicated.");

                    pages.Add(new ExtendViewWebPageManifest(
                        pageId,
                        Required(page.Title, "web.pages[].title", 64),
                        RelativeWebEntry(page.Entry, "web.pages[].entry")));
                }

                return new ExtendViewManifest(
                    id,
                    name,
                    version,
                    description,
                    author,
                    document.ApiVersion,
                    string.Empty,
                    string.Empty,
                    pageTitle,
                    order)
                {
                    Kind = ExtendViewPluginKind.WebView2,
                    Web = new ExtendViewWebManifest(entry, pages)
                };
            }

            if (type != "native")
                throw new InvalidDataException($"type '{type}' is not supported; use native or web.");

            string entryAssembly = Required(document.EntryAssembly, "entryAssembly", 128);
            if (!entryAssembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(entryAssembly) != entryAssembly)
            {
                throw new InvalidDataException("entryAssembly must be a DLL file name in the package root.");
            }

            string entryType = Required(document.EntryType, "entryType", 300);
            if (!entryType.Contains('.') || entryType.Any(char.IsWhiteSpace))
                throw new InvalidDataException("entryType must be the namespace-qualified name of the plugin class.");

            return new ExtendViewManifest(
                id,
                name,
                version,
                description,
                author,
                document.ApiVersion,
                entryAssembly,
                entryType,
                pageTitle,
                order);
        }

        private static string RelativeWebEntry(string? value, string field)
        {
            string entry = Required(value, field, 240).Replace('\\', '/');
            string[] segments = entry.Split('/');

            if (entry.StartsWith('/') ||
                entry.Contains(':') ||
                segments.Any(segment => segment is ".." or "." or ""))
            {
                throw new InvalidDataException($"{field} must be a relative file inside the package.");
            }

            if (!entry.EndsWith(".html", StringComparison.OrdinalIgnoreCase) &&
                !entry.EndsWith(".htm", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"{field} must point to an HTML document.");
            }

            return entry;
        }

        private static string Required(string? value, string field, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidDataException($"{field} is required.");

            string trimmed = value.Trim();
            if (trimmed.Length > maxLength)
                throw new InvalidDataException($"{field} may not exceed {maxLength} characters.");

            return trimmed;
        }

        private static string Optional(string? value, string field, int maxLength)
        {
            string trimmed = value?.Trim() ?? string.Empty;
            if (trimmed.Length > maxLength)
                throw new InvalidDataException($"{field} may not exceed {maxLength} characters.");

            return trimmed;
        }

        private sealed class ManifestDocument
        {
            public string? Id { get; set; }

            public string? Name { get; set; }

            public string? Version { get; set; }

            public string? Description { get; set; }

            public string? Author { get; set; }

            public string? Type { get; set; }

            public int ApiVersion { get; set; }

            public string? EntryAssembly { get; set; }

            public string? EntryType { get; set; }

            public PageDocument? Page { get; set; }

            public WebDocument? Web { get; set; }
        }

        private sealed class PageDocument
        {
            public string? Title { get; set; }

            public int Order { get; set; }
        }

        private sealed class WebDocument
        {
            public string? Entry { get; set; }

            public List<WebPageDocument>? Pages { get; set; }
        }

        private sealed class WebPageDocument
        {
            public string? Id { get; set; }

            public string? Title { get; set; }

            public string? Entry { get; set; }
        }
    }
}
