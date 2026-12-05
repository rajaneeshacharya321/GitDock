namespace GitDock.App.Shell;

/// <summary>
/// The list of pages. The sidebar is generated from it; adding a page is one <see cref="Register"/> line.
/// A page is built the first time it is opened and kept afterwards.
/// </summary>
public sealed class PageRegistry
{
    private readonly List<PageDefinition> _definitions = new();
    private readonly Dictionary<string, PageViewModel> _open = new(StringComparer.Ordinal);

    public IReadOnlyList<PageDefinition> Pages => _definitions;

    /// <summary>Adds a page; an id used twice is a programming error.</summary>
    public PageRegistry Register(PageDefinition definition)
    {
        if (Find(definition.Id) != null)
            throw new ArgumentException($"A page with the id '{definition.Id}' is already registered.");
        _definitions.Add(definition);
        return this;
    }

    public PageDefinition? Find(string id) => _definitions.FirstOrDefault(d => d.Id == id);

    /// <summary>The pages that were already built (opened at least once).</summary>
    public IEnumerable<PageViewModel> OpenPages => _open.Values;

    /// <summary>Returns the page, building it on first use. Throws for an unknown id.</summary>
    public PageViewModel Open(string id)
    {
        if (_open.TryGetValue(id, out var page)) return page;
        var definition = Find(id) ?? throw new ArgumentException($"No page with the id '{id}'.");
        page = definition.Factory();
        _open[id] = page;
        return page;
    }

    /// <summary>The pages grouped by sidebar section, in registration order.</summary>
    public IEnumerable<IGrouping<string, PageDefinition>> Sections => _definitions.GroupBy(d => d.Section);
}
