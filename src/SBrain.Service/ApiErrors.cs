namespace SBrain.Service;

internal static class ApiErrors
{
    internal static int Status(string code) => code switch
    {
        "invalid-arguments" or "validation-failed" => StatusCodes.Status400BadRequest,
        "unauthorized" => StatusCodes.Status401Unauthorized,
        "not-allowed" => StatusCodes.Status403Forbidden,
        "vault-not-found" or "not-found" => StatusCodes.Status404NotFound,
        "confirmation-invalid" => StatusCodes.Status409Conflict,
        "too-large" => StatusCodes.Status413PayloadTooLarge,
        "no-text" or "lfs-object-unavailable" => StatusCodes.Status422UnprocessableEntity,
        "vault-unavailable" or "validator-unavailable" or "index-unavailable" => StatusCodes.Status503ServiceUnavailable,
        "storage-full" => StatusCodes.Status507InsufficientStorage,
        "internal" => StatusCodes.Status500InternalServerError,
        _ => throw new ArgumentOutOfRangeException(nameof(code), "El código no pertenece al catálogo de la API.")
    };

    internal static IResult Result(string code, string message, object? details = null) =>
        Results.Json(new ApiErrorResponse(new(code, message, details)), statusCode: Status(code));
}

internal sealed record ApiErrorResponse(ApiError Error);
internal sealed record ApiError(string Code, string Message, object? Details = null);
