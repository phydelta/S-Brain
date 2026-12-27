using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;
using Phydelta.Ph4Blazor;
using Phydelta.Ph4Blazor.Integrations.CodeEditor;

namespace SBrain.Service.Components.Editing;

public sealed partial class PageEditor
{
    /// <summary>Espera del editor antes de enviar el texto. El guardado con el teclado espera un poco más para no
    /// perder lo último que se escribió.</summary>
    internal static readonly TimeSpan EditorDebounce = TimeSpan.FromMilliseconds(150);
    private const int PreviewDebounce = 250;

    private CodeEditor? _editor;
    private CancellationTokenSource? _previewCts;
    private string _loadedKey = "";
    private PageOpen? _open;
    private bool _creating;
    private string _slug = "";
    private string _folder = "wiki";
    private string _text = "";
    private string _saved = "";
    private string _original = "";
    private string _base = "";
    private string _description = "";
    private bool _saving;
    private FrontmatterDraft _draft = new();
    private bool _formAvailable = true;
    private string? _formProblem;
    private EditorOptions _options = EditorOptions.Empty;
    private IReadOnlyList<EditorIssue> _issues = [];
    private IReadOnlyList<CodeDiagnostic> _margin = [];
    private IReadOnlyList<string> _errors = [];
    private RenderedPage? _preview;
    private string _previewLanguage = "es";
    private bool _conflict;
    private string? _conflictCurrent;
    private string _conflictBase = "";
    private string? _restored;

    [Inject] private PageEditing Editing { get; set; } = null!;
    [Inject] private IShellData ShellData { get; set; } = null!;
    [Inject] private IStringLocalizer<EditingTexts> Text { get; set; } = null!;
    [Inject] private IStringLocalizer<ReadingTexts> ReadingText { get; set; } = null!;
    [Inject] private IStringLocalizer<ShellTexts> ShellText { get; set; } = null!;
    [Inject] private ToastService Toasts { get; set; } = null!;
    [Inject] private ConfirmService Confirm { get; set; } = null!;

    [Parameter, EditorRequired] public string Vault { get; set; } = "";
    [Parameter, EditorRequired] public string Slug { get; set; } = "";

    /// <summary>Solo en modo creación (UI-038): carpeta de <c>wiki/</c>, tipo y título con los que se abre la página nueva.
    /// Si faltan (un enlace roto de la lectura solo trae el slug) se proponen valores por defecto.</summary>
    [Parameter] public string? Folder { get; set; }
    [Parameter] public string? Type { get; set; }
    [Parameter] public string? Title { get; set; }

    /// <summary>Commit de una versión anterior con cuyo texto se abre el editor (UI-025). Guardarla es una edición normal.</summary>
    [Parameter] public string? Version { get; set; }

    /// <summary>Cambios sin guardar (UI-041); una página nueva lo es desde que se escribe algo.</summary>
    private EditorDraft? Draft => _text == _saved && _description.Length == 0 ? null
        : new(_base, _original, _text, _description, DateTimeOffset.UtcNow);

    protected override void OnParametersSet()
    {
        var key = string.Join('\n', Vault, Slug, Folder, Type, Title, Version);
        if (key == _loadedKey)
        {
            return;
        }
        _loadedKey = key;
        Load();
    }

    private void Load()
    {
        _slug = Slug;
        _open = Editing.Open(Vault, Slug);
        _conflict = false;
        _errors = [];
        _issues = [];
        _margin = [];
        _description = "";
        if (_open.Status == PageOpenStatus.VaultMissing)
        {
            return;
        }
        _creating = _open.Status == PageOpenStatus.New;
        _base = _open.Base;
        if (_creating)
        {
            _folder = NewPagePlan.NormalizeFolder(Folder);
            var type = Type is not null && FrontmatterDraft.Types.Contains(Type) ? Type : "concept";
            _text = FrontmatterText.NewPage(type, string.IsNullOrWhiteSpace(Title) ? ProposeTitle(Slug) : Title.Trim());
        }
        else
        {
            _folder = _open.Folder;
            _text = _open.Markdown;
        }
        _saved = _original = _text;
        _restored = null;
        if (!_creating && Version is not null && Editing.OpenVersion(Vault, Slug, Version) is { } version)
        {
            (_text, _restored) = (version.Text, SourceRows.Date(version.Date));
        }
        _options = Editing.Options(Vault, Slug);
        ReadDraft();
        _preview = ComputePreview();
    }

    /// <summary>Título propuesto para una página que se abre por un enlace roto: el slug con espacios y mayúscula inicial.</summary>
    private static string ProposeTitle(string slug)
    {
        var words = slug.Replace('-', ' ');
        return words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words[1..];
    }

    private void ReadDraft()
    {
        var read = FrontmatterText.Read(_text, Vault);
        // Si el YAML no se puede leer, el formulario conserva sus últimos valores pero se deshabilita: manda el texto.
        if (read.Available)
        {
            _draft = read.Draft;
        }
        _formAvailable = read.Available;
        _formProblem = read.Problem;
    }

    private EditorRequest Request() => new(Vault, _slug, _creating, _folder, _text, _base, _description);

    private RenderedPage? ComputePreview()
    {
        try
        {
            var unavailable = ShellData.Vaults().Where(vault => !vault.Available).Select(vault => vault.Name)
                .ToHashSet(StringComparer.Ordinal);
            _previewLanguage = _draft.Language ?? "es";
            return Editing.Preview(Request(), unavailable, key => ReadingText[key].Value);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Vista previa en vivo (UI-033, DIAG-020): se recalcula cuando se deja de escribir un momento.</summary>
    private async Task SchedulePreviewAsync()
    {
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        var source = _previewCts = new CancellationTokenSource();
        try
        {
            await Task.Delay(PreviewDebounce, source.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        _preview = ComputePreview();
    }

    private Task TextChangedAsync(string value)
    {
        if (value == _text)
        {
            return Task.CompletedTask;
        }
        _text = ImageIntake.OutOfFrontmatter(value);
        ReadDraft();
        return SchedulePreviewAsync();
    }

    /// <summary>El propietario cambió un campo: se reescribe solo el bloque de frontmatter (FM-022) y el cuerpo queda
    /// como estaba (UI-032).</summary>
    private Task FormChangedAsync(FrontmatterDraft draft)
    {
        _draft = draft;
        _text = FrontmatterText.Apply(_text, draft);
        return SchedulePreviewAsync();
    }

    private Task<IEnumerable<CodeCompletionItem>> SuggestAsync(CodeCompletionContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IEnumerable<CodeCompletionItem>>(Editing.Suggest(Vault, _slug, _text, context));

    private async Task FormatAsync(MarkdownFormatKind kind)
    {
        if (_editor is null)
        {
            return;
        }
        var format = MarkdownFormat.For(kind);
        if (format.Insert is { } insert)
        {
            await _editor.InsertAsync(insert);
        }
        else
        {
            await _editor.WrapSelectionAsync(format.Before!, format.After!);
        }
    }

    private async Task InsertImageAsync(string embed)
    {
        if (_editor is not null)
        {
            await _editor.InsertAsync(embed);
        }
    }

    /// <summary>Recupera el borrador del navegador con la versión de la que partió: si la página ha cambiado, al guardar se
    /// ofrece la combinación (UI-040).</summary>
    private void RestoreDraft(EditorDraft draft)
    {
        (_base, _original, _text, _description) = (draft.Base, draft.Original, draft.Text, draft.Description);
        ReadDraft();
        _preview = ComputePreview();
    }

    private async Task GoToAsync(EditorIssue issue)
    {
        if (_editor is not null && issue.Line is { } line)
        {
            await _editor.GoToLineAsync(line, issue.Column ?? 1);
        }
    }

    private void ShowIssues(IReadOnlyList<EditorIssue> issues)
    {
        _issues = issues;
        _margin = EditorIssues.ToMargin(issues, Text);
    }

    /// <summary>Valida sin guardar con la misma preparación que el guardado (UI-037).</summary>
    private Task ValidateAsync()
    {
        _errors = [];
        var result = Editing.Validate(Request());
        ShowIssues(result.Issues);
        var errors = result.Issues.Count(issue => issue.Severity == EditorIssueSeverity.Error);
        if (errors == 0)
        {
            Toasts.Show(Text["Validate_Ok"].Value, new ToastOptions { Color = Color.Success });
        }
        else
        {
            Toasts.Show(string.Format(Text["Validate_Errors"].Value, errors), new ToastOptions { Color = Color.Danger });
        }
        return Task.CompletedTask;
    }

    private async Task SaveFromKeyboardAsync()
    {
        // El editor envía el texto tras una pausa: se espera a que llegue lo último que se escribió.
        await Task.Delay(EditorDebounce + TimeSpan.FromMilliseconds(150));
        await SaveAsync();
    }

    private async Task SaveAsync()
    {
        if (_saving || _conflict || _open is null)
        {
            return;
        }
        _saving = true;
        _errors = [];
        try
        {
            // Lo que se escriba mientras se guarda sigue siendo un cambio sin guardar.
            var sent = Request();
            var result = await Editing.SaveAsync(sent, CancellationToken.None);
            switch (result.Outcome)
            {
                case EditorSaveOutcome.Saved or EditorSaveOutcome.Unchanged:
                    _base = result.Revision ?? _base;
                    _saved = _original = result.SavedText ?? sent.Text;
                    if (_text == sent.Text)
                    {
                        // Lo guardado es la forma canónica (FM-022): el editor pasa a mostrarla.
                        _text = _saved;
                        ReadDraft();
                    }
                    (_creating, _restored) = (false, null);
                    _description = _description == sent.Description ? "" : _description;
                    ShowIssues(result.Issues);
                    _preview = ComputePreview();
                    Toasts.Show(Text[result.Outcome == EditorSaveOutcome.Saved ? "Save_Ok" : "Save_Unchanged"].Value,
                        new ToastOptions { Color = result.Outcome == EditorSaveOutcome.Saved ? Color.Success : Color.Info });
                    break;
                case EditorSaveOutcome.Invalid:
                    ShowIssues(result.Issues);
                    Toasts.Show(Text["Save_Invalid"].Value, new ToastOptions { Color = Color.Danger });
                    break;
                case EditorSaveOutcome.Stale:
                    // UI-039, UI-040: no se sobrescribe. La base no avanza hasta que el propietario elige.
                    _conflict = true;
                    _conflictCurrent = result.CurrentText;
                    _conflictBase = result.CurrentBase ?? _base;
                    break;
                default:
                    _errors = result.Errors ?? [];
                    Toasts.Show(Text["Save_Failed"].Value, new ToastOptions { Color = Color.Danger });
                    break;
            }
        }
        finally
        {
            _saving = false;
        }
    }

    /// <summary>El propietario eligió su versión, la actual o la combinación: vuelve al editor y la base pasa a ser la
    /// versión actual. Guardar es una decisión aparte.</summary>
    private Task ResolveConflictAsync(string text)
    {
        _text = text;
        _base = _conflictBase;
        _original = _saved = _conflictCurrent ?? _saved;
        _conflict = false;
        ReadDraft();
        _preview = ComputePreview();
        Toasts.Show(Text["Merge_Resolved"].Value, new ToastOptions { Color = Color.Info });
        return Task.CompletedTask;
    }

    /// <summary>La página se borró o se renombró: el texto del propietario se guarda como página nueva.</summary>
    private Task SaveAsNewAsync()
    {
        _creating = true;
        _base = _conflictBase;
        // «Descartar» vuelve al borrador de este momento, nunca a vacío; sigue sin guardarse hasta pulsar Guardar.
        _original = _saved = _text;
        _conflict = false;
        Toasts.Show(Text["Merge_AsNew"].Value, new ToastOptions { Color = Color.Info });
        return Task.CompletedTask;
    }

    private async Task DiscardAsync()
    {
        var confirmed = await Confirm.ConfirmAsync(new ConfirmOptions
        {
            Title = Text["Discard_Title"].Value,
            Message = Text["Discard_Message"].Value,
            ConfirmText = Text["Discard_Confirm"].Value,
            CancelText = Text["Cancel"].Value,
            Color = Color.Danger
        });
        if (!confirmed)
        {
            return;
        }
        _text = _saved;
        (_restored, _description) = (null, "");
        _errors = [];
        ShowIssues([]);
        ReadDraft();
        _preview = ComputePreview();
    }

    public ValueTask DisposeAsync()
    {
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        return ValueTask.CompletedTask;
    }
}
