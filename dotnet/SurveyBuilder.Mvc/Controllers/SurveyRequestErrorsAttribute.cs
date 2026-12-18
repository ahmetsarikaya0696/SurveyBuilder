using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using SurveyBuilder.Client;

namespace SurveyBuilder.Mvc.Controllers;

// Yalnızca modülün denetleyicilerinde merkezi servis hatalarını HTTP durumlarına çevirir.
internal sealed class SurveyRequestErrorsAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        if (context.HttpContext.RequestAborted.IsCancellationRequested) return;
        var status = StatusFor(context.Exception);
        if (status == 0) return;
        context.Result = new StatusCodeResult(status);
        context.ExceptionHandled = true;
    }

    internal static int StatusFor(Exception error) => error switch
    {
        SurveySessionException => 401,
        SurveyApiException api => (int)api.StatusCode!.Value,
        System.Text.Json.JsonException => 502,
        HttpRequestException => 503,
        OperationCanceledException => 504,
        _ => 0
    };
}
