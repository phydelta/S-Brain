using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.JSInterop;
using Phydelta.Ph4Blazor;

namespace SBrain.Service.Components.Editing;

/// <summary>Borrador de un editor, con la versión de la que partió: al recuperarlo, el choque se detecta igual (UI-039).</summary>
/// <param name="Original">Texto guardado en <paramref name="Base"/>, la base común de una combinación.</param>
public sealed record EditorDraft(string Base, string Original, string Text, string Description, DateTimeOffset SavedAt);

public sealed partial class UnsavedChanges
{
    internal const string ModulePath = "./Components/Editing/UnsavedChanges.razor.js";
    internal const string ReadMethod = "read", WriteMethod = "write", RemoveMethod = "remove";
    private const int MaxDraftBytes = 8 * 1024 * 1024;
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1);

    private IJSObjectReference? _module;
    private CancellationTokenSource? _pending;
    private EditorDraft? _found;
    private EditorDraft? _written;
    private string? _key;
    private bool _stored, _read;

    /// <summary>Identifica lo que se edita dentro de este navegador.</summary>
    [Parameter, EditorRequired] public string Key { get; set; } = "";

    /// <summary>Lo que se está editando; <c>null</c> si no hay cambios sin guardar.</summary>
    [Parameter] public EditorDraft? Draft { get; set; }

    [Parameter] public EventCallback<EditorDraft> OnRestore { get; set; }

    private bool Dirty => Draft is not null;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_key != Key)
        {
            _pending?.Cancel();
            (_key, _found, _written, _stored, _read) = (Key, null, null, false, false);
            try
            {
                _module ??= await JS.InvokeAsync<IJSObjectReference>("import", ModulePath);
            }
            catch (JSDisconnectedException)
            {
                return;
            }
            var found = await ReadAsync();
            _read = true;
            (_found, _stored) = found is not null && found.Text != Draft?.Text ? (found, false) : (null, found is not null);
            if (found is not null || Draft is not null)
            {
                StateHasChanged();
            }
        }
        else if (!_read || _found is not null)
        {
            // Hasta que el propietario decida qué hacer con el borrador encontrado, no se sustituye ni se borra.
        }
        else if (Draft is { } draft && !Same(draft, _written))
        {
            await ScheduleAsync(draft);
        }
        else if (Draft is null && (_stored || _written is not null))
        {
            await ClearAsync();
        }
    }

    private static bool Same(EditorDraft draft, EditorDraft? other) => other is not null && draft.Text == other.Text &&
        draft.Description == other.Description && draft.Base == other.Base;

    private async Task ScheduleAsync(EditorDraft draft)
    {
        _written = draft;
        _pending?.Cancel();
        _pending?.Dispose();
        var source = _pending = new CancellationTokenSource();
        try
        {
            await Task.Delay(Pause, source.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        await WriteAsync(draft);
    }

    private async Task WriteAsync(EditorDraft draft)
    {
        if (_module is null)
        {
            return;
        }
        _stored = true;
        try
        {
            await _module.InvokeAsync<bool>(WriteMethod, _key, JsonSerializer.Serialize(draft));
        }
        catch (JSDisconnectedException)
        {
            // La página se ha cerrado: queda el último borrador guardado.
        }
    }

    private async Task<EditorDraft?> ReadAsync()
    {
        try
        {
            await using var reference = await _module!.InvokeAsync<IJSStreamReference>(ReadMethod, _key);
            if (reference is null || reference.Length > MaxDraftBytes)
            {
                return null;
            }
            await using var stream = await reference.OpenReadStreamAsync(MaxDraftBytes);
            return await JsonSerializer.DeserializeAsync<EditorDraft>(stream) is { Text: not null, Base: not null, Original: not null } draft
                ? draft with { Description = draft.Description ?? "" } : null;
        }
        catch (Exception error) when (error is JsonException or JSDisconnectedException)
        {
            return null;
        }
    }

    private async Task RestoreAsync()
    {
        if (_found is { } found)
        {
            (_found, _stored) = (null, true);
            await OnRestore.InvokeAsync(found);
        }
    }

    /// <summary>Borra el borrador guardado.</summary>
    private async Task ClearAsync()
    {
        _pending?.Cancel();
        (_found, _written, _stored) = (null, null, false);
        try
        {
            if (_module is not null)
            {
                await _module.InvokeVoidAsync(RemoveMethod, _key);
            }
        }
        catch (JSDisconnectedException)
        {
        }
    }

    private async Task ConfirmLeaveAsync(LocationChangingContext context)
    {
        if (Draft is not { } draft)
        {
            return;
        }
        var leave = await Confirm.ConfirmAsync(new ConfirmOptions
        {
            Title = Text["Leave_Title"].Value,
            Message = Text["Leave_Message"].Value,
            ConfirmText = Text["Leave_Confirm"].Value,
            CancelText = Text["Leave_Stay"].Value,
            Color = Color.Warning
        });
        if (!leave)
        {
            context.PreventNavigation();
            return;
        }
        _pending?.Cancel();
        await WriteAsync(draft);
    }

    public async ValueTask DisposeAsync()
    {
        _pending?.Cancel();
        _pending?.Dispose();
        try
        {
            if (_module is not null)
            {
                await _module.DisposeAsync();
            }
        }
        catch (JSDisconnectedException)
        {
        }
    }
}
