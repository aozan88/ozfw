using Microsoft.AspNetCore.Http;

namespace OzFw.Modular.Web;

/// <summary>Tüm uçların yanıt zarfı. Errors: alan bazlı doğrulama mesajları.</summary>
public sealed record ApiResponse<T>(bool Success, T? Data, string? Message, IReadOnlyDictionary<string, string[]>? Errors = null);

public static class ApiResponse
{
    public static ApiResponse<T> Ok<T>(T data, string? message = null) => new(true, data, message);

    public static ApiResponse<object> Fail(string message, IReadOnlyDictionary<string, string[]>? errors = null) =>
        new(false, null, message, errors);

    /// <summary><see cref="ErrorType"/> → HTTP durum kodu (controller ve minimal uçlar aynı eşlemeyi kullanır).</summary>
    public static int StatusCodeFor(ErrorType type) => type switch
    {
        ErrorType.Validation => StatusCodes.Status400BadRequest,
        ErrorType.NotFound => StatusCodes.Status404NotFound,
        ErrorType.Conflict => StatusCodes.Status409Conflict,
        ErrorType.Forbidden => StatusCodes.Status403Forbidden,
        _ => StatusCodes.Status422UnprocessableEntity,
    };
}
