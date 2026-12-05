using Markdig;
using Markdig.Renderers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace CloudCostCalculator.Server.Legal;

/// <summary>
/// Imprint and privacy policy. The texts contain the operator's personal details, so they are not part of the
/// Git repository: they live as Markdown files in the data directory (legal/imprint.md, legal/privacy.md)
/// and are edited on /admin/legal.
/// </summary>
public sealed class LegalStore
{
    public static readonly IReadOnlyList<string> Pages = ["imprint", "privacy"];
    public const int MaxLength = 50_000;

    // Raw HTML in the Markdown is shown as text, never rendered - only Markdown formatting is allowed.
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAutoLinks()
        .UsePipeTables()
        .DisableHtml()
        .Build();

    private readonly string _dir;
    private readonly object _lock = new();
    private readonly Dictionary<string, string?> _htmlCache = new();

    public LegalStore(string dataDir)
    {
        _dir = Path.Combine(dataDir, "legal");
        Directory.CreateDirectory(_dir);
    }

    public static bool IsKnown(string page) => Pages.Contains(page);

    /// <summary>The Markdown source, or null when the page has not been set up yet.</summary>
    public string? GetMarkdown(string page)
    {
        var path = PathOf(page);
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    /// <summary>The page as HTML for the public app, or null when it has not been set up yet.</summary>
    public string? GetHtml(string page)
    {
        lock (_lock)
        {
            if (_htmlCache.TryGetValue(page, out var cached)) return cached;
            var markdown = GetMarkdown(page);
            var html = string.IsNullOrWhiteSpace(markdown) ? null : Render(markdown);
            _htmlCache[page] = html;
            return html;
        }
    }

    /// <summary>Saves the text. An empty text deletes the file, so the page shows "not set up" again.</summary>
    public void Save(string page, string markdown)
    {
        var path = PathOf(page);
        lock (_lock)
        {
            if (string.IsNullOrWhiteSpace(markdown))
            {
                File.Delete(path);
            }
            else
            {
                // Write to a temp file first, so a crash never leaves a half-written page.
                var temp = path + ".tmp";
                File.WriteAllText(temp, markdown.ReplaceLineEndings("\n"));
                File.Move(temp, path, overwrite: true);
            }
            _htmlCache.Remove(page);
        }
    }

    private string PathOf(string page) =>
        IsKnown(page) ? Path.Combine(_dir, page + ".md") : throw new ArgumentException("Unknown page.", nameof(page));

    private static string Render(string markdown)
    {
        var document = Markdown.Parse(markdown, Pipeline);

        // Only allow harmless link targets (no javascript: and the like).
        foreach (var link in document.Descendants<LinkInline>())
            if (!IsSafeUrl(link.Url)) link.Url = "";
        foreach (var link in document.Descendants<AutolinkInline>())
            if (!IsSafeUrl(link.Url)) link.Url = "";

        using var writer = new StringWriter();
        var renderer = new HtmlRenderer(writer);
        Pipeline.Setup(renderer);
        renderer.Render(document);
        return writer.ToString();
    }

    private static bool IsSafeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return true;
        var u = url.Trim().ToLowerInvariant();
        return u.StartsWith("http://") || u.StartsWith("https://") || u.StartsWith("mailto:") || u.StartsWith("tel:")
               || !u.Contains(':');   // relative links like "/calc/" or "#top"
    }
}
