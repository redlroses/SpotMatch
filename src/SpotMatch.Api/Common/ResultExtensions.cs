namespace SpotMatch.Api.Common;

public static class ResultExtensions
{
    public static IResult ToProblemResult(this Error error)
    {
        var statusCode = error.Type switch
        {
            ErrorType.Validation => StatusCodes.Status400BadRequest,
            ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
            ErrorType.Forbidden => StatusCodes.Status403Forbidden,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        return TypedResults.Problem(
            detail: error.Message,
            statusCode: statusCode,
            title: error.Code,
            extensions: new Dictionary<string, object?> { ["code"] = error.Code });
    }

    public static IResult ToHttpResult<T>(this Result<T> result, Func<T, IResult>? onSuccess = null)
    {
        if (!result.IsSuccess)
        {
            return result.Error!.ToProblemResult();
        }

        return onSuccess is not null
            ? onSuccess(result.Value!)
            : TypedResults.Ok(result.Value);
    }
}
