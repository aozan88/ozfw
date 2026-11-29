using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace OzFw.Modular.Web;

/// <summary>Modül controller'larının tabanı: kimlik doğrulama zorunlu, <see cref="Result"/> → <see cref="ApiResponse{T}"/>.</summary>
[ApiController]
[Authorize]
[Produces("application/json")]
public abstract class ApiControllerBase : ControllerBase
{
    protected ActionResult<ApiResponse<T>> FromResult<T>(Result<T> result, int successStatus = StatusCodes.Status200OK) =>
        result.IsSuccess
            ? StatusCode(successStatus, ApiResponse.Ok(result.Value))
            : FromError<T>(result.Error!);

    protected ActionResult<ApiResponse<object>> FromResult(Result result, string? successMessage = null) =>
        result.IsSuccess
            ? Ok(ApiResponse.Ok<object>(new { }, successMessage))
            : FromError<object>(result.Error!);

    protected ActionResult<ApiResponse<T>> OkResponse<T>(T data) => Ok(ApiResponse.Ok(data));

    private ObjectResult FromError<T>(Error error) =>
        StatusCode(ApiResponse.StatusCodeFor(error.Type), new ApiResponse<T>(false, default, error.Message, error.Fields));
}
