using Microsoft.Extensions.Localization;
using Phydelta.Ph4Blazor;

namespace SBrain.Service.Components.Reading;

internal static class ReviewToast
{
    /// <summary>Avisa de cómo ha ido la marca de revisión.</summary>
    internal static void ShowReview(this ToastService toasts, IStringLocalizer<ReadingTexts> text, OwnerWriteResult result) =>
        toasts.Show(result.Done ? text["Review_Done"].Value
                : text[result.Stale ? "Review_Stale" : "Review_Failed"].Value + " " + string.Join(' ', result.Errors),
            new ToastOptions { Color = result.Done ? Color.Success : Color.Danger });
}
