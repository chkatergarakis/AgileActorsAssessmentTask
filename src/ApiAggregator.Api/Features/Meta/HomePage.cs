namespace ApiAggregator.Api.Features.Meta;

/// <summary>
/// Builds the minimal landing page served at <c>GET /</c> from the <c>HomePage.html</c> template.
/// The page is a browser-friendly first impression for a reviewer who opens the base URL: service
/// name, version, and links to the OpenAPI document, the health probe, and the four API endpoints.
/// The markup lives in <c>HomePage.html</c> (copied next to the assembly at build time) so it reads
/// and edits as plain HTML; this class only fills the two startup-known placeholders.
/// </summary>
public static class HomePage
{
    /// <summary>The route of the OpenAPI document mapped by <c>app.MapOpenApi()</c> (dev-only).</summary>
    public const string OpenApiDocumentPath = "/openapi/v1.json";

    /// <summary>Location of the template relative to the content root (preserved on copy-to-output).</summary>
    private static readonly string TemplatePath = Path.Combine("Features", "Meta", "HomePage.html");

    /// <summary>
    /// Reads the template and fills it. <paramref name="openApiAvailable"/> reflects whether the
    /// OpenAPI document is actually mapped in the current environment (it is dev-only), so the page
    /// never advertises a link that 404s. Intended to run once at startup (the inputs do not vary
    /// per request), so the rendered string can be cached by the caller.
    /// </summary>
    public static string Render(string contentRootPath, string version, bool openApiAvailable)
    {
        var template = File.ReadAllText(Path.Combine(contentRootPath, TemplatePath));

        var openApiRow = openApiAvailable
            ? $"<li><a href=\"{OpenApiDocumentPath}\">OpenAPI document</a> <span class=\"muted\">(JSON)</span></li>"
            : "<li>OpenAPI document <span class=\"muted\">(available in the Development environment)</span></li>";

        return template
            .Replace("{{version}}", version)
            .Replace("{{openApiRow}}", openApiRow);
    }
}
