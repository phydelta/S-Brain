using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Phydelta.Ph4Blazor;

namespace SBrain.Service.Components.Shell;

public sealed partial class ShellNavigation
{
    internal const string ModulePath = "./Components/Shell/ShellNavigation.razor.js";
    internal const string RevealMethod = "reveal";

    private readonly Dictionary<string, (CatalogNode Node, CatalogNode[] Folders)> _pages = new(StringComparer.Ordinal);
    private IReadOnlyList<CatalogNode> _tree = [];
    private IReadOnlyCollection<CatalogNode> _expanded = [];
    private IReadOnlyList<RecentPage> _recent = [];
    private CatalogNode? _current;
    private string? _vault;
    private (string? Vault, string? Slug) _opened, _seen;
    private ElementReference _nav;
    private IJSObjectReference? _module;

    [CascadingParameter] private Ph4LayoutContext? Layout { get; set; }

    /// <summary>Vault actual, si está disponible.</summary>
    [Parameter] public string? Vault { get; set; }

    /// <summary>Ruta de la vista actual, relativa a la base de la aplicación.</summary>
    [Parameter, EditorRequired] public string Path { get; set; } = "";

    [Parameter] public VaultPending? Pending { get; set; }

    /// <summary>Las tres últimas páginas vistas del vault que aún existen, sin contar la abierta (UI-062).</summary>
    private CatalogNode[] Recents => _recent.Where(page => page.Vault == Vault && page.Slug != _opened.Slug && _pages.ContainsKey(page.Slug))
        .Take(3).Select(page => _pages[page.Slug].Node).ToArray();

    protected override void OnParametersSet()
    {
        var tree = Vault is null ? [] : Data.Tree(Vault);
        if (!ReferenceEquals(tree, _tree) || Vault != _vault)
        {
            // El contenido ha cambiado y los nodos son otros: se conservan abiertas las carpetas por su ruta.
            var open = Vault == _vault ? Folders(_tree, "").Where(folder => _expanded.Contains(folder.Node)).Select(folder => folder.Path).ToHashSet() : [];
            (_tree, _vault) = (tree, Vault);
            _pages.Clear();
            Index(tree, []);
            _expanded = Folders(tree, "").Where(folder => open.Contains(folder.Path)).Select(folder => folder.Node).ToArray();
        }
        var page = ShellRoutes.CurrentPage(Path);
        var found = page is { } shown && shown.Vault == Vault && _pages.TryGetValue(shown.Slug, out var entry) ? entry : default;
        _current = found.Node;
        var opened = (Vault, _current?.Slug);
        if (opened != _opened)
        {
            _opened = opened;
            if (_current is not null)
            {
                _expanded = _expanded.Union(found.Folders).ToArray();
            }
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_seen == _opened)
        {
            return;
        }
        var opened = _seen = _opened;
        if (opened is { Vault: { } vault, Slug: { } slug })
        {
            await Recent.AddAsync(new(vault, slug), Navigation.BaseUri.StartsWith("https:", StringComparison.OrdinalIgnoreCase));
        }
        _recent = await Recent.ReadAsync();
        StateHasChanged();
        if (opened.Slug is not null)
        {
            try
            {
                _module ??= await JS.InvokeAsync<IJSObjectReference>("import", ModulePath);
                await _module.InvokeVoidAsync(RevealMethod, _nav);
            }
            catch (JSDisconnectedException)
            {
                // La página se ha cerrado.
            }
        }
    }

    private void ExpandedChanged(IReadOnlyCollection<CatalogNode> expanded) => _expanded = expanded;

    private void Index(IEnumerable<CatalogNode> nodes, CatalogNode[] folders)
    {
        foreach (var node in nodes)
        {
            if (node.Slug is { } slug)
            {
                _pages.TryAdd(slug, (node, folders));
            }
            else
            {
                Index(node.Children, [.. folders, node]);
            }
        }
    }

    private static IEnumerable<(string Path, CatalogNode Node)> Folders(IEnumerable<CatalogNode> nodes, string parent) =>
        nodes.Where(node => node.IsFolder).SelectMany(node => Folders(node.Children, $"{parent}/{node.Name}").Prepend(($"{parent}/{node.Name}", node)));

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_module is not null)
            {
                await _module.DisposeAsync();
            }
        }
        catch (JSDisconnectedException)
        {
            // El navegador ya ha soltado el módulo.
        }
    }
}
