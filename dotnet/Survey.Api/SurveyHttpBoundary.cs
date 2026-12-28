using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Survey.Core;

namespace Survey.Api;

/// <summary>Bounds request bodies before JSON parsing and maps known domain failures to HTTP problems.</summary>
public sealed class SurveyHttpBoundary(RequestDelegate next, ILogger<SurveyHttpBoundary> logger)
{
    private const int MaxBodyBytes = 300 * 1024;

    /// <summary>Runs a bounded API request; unexpected failures never expose database or stack details.</summary>
    public async Task InvokeAsync(HttpContext context)
    {
        // Use the server-generated trace identity; never echo an untrusted correlation header.
        context.Response.Headers["X-Correlation-ID"] = context.TraceIdentifier;
        context.Response.Headers.CacheControl = "no-store";
        try
        {
            var limit = context.GetEndpoint()?.Metadata.GetMetadata<SurveyFileUploadEndpoint>() is null
                ? MaxBodyBytes : Survey.Persistence.SurveyFilePolicy.MaxBytes;
            if (HttpMethods.IsPost(context.Request.Method) || HttpMethods.IsPut(context.Request.Method))
            {
                if (context.Request.ContentLength > limit) { await Problem(context, 413, "Request body too large."); return; }
                var original = context.Request.Body;
                await using var bounded = new MemoryStream();
                var buffer = new byte[8192];
                int length;
                while ((length = await original.ReadAsync(buffer, context.RequestAborted)) > 0)
                {
                    if (bounded.Length + length > limit) { await Problem(context, 413, "Request body too large."); return; }
                    await bounded.WriteAsync(buffer.AsMemory(0, length), context.RequestAborted);
                }
                bounded.Position = 0;
                context.Request.Body = bounded;
                try { await next(context); } finally { context.Request.Body = original; }
            }
            else await next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
        catch (InvalidSurveyAnswersException error)
        { await Results.Json(new { issues = error.Issues }, statusCode: 422).ExecuteAsync(context); }
        catch (RuleCompilationException) { await Problem(context, 422, "Taslak kuralları güncel anket şemasıyla derlenemedi."); }
        catch (RuleRunnerUnavailableException) { await Problem(context, 503, "Validasyon çalıştırılamadı."); }
        catch (KeyNotFoundException) { await Problem(context, 404, "Resource not found."); }
        catch (Survey.Persistence.SurveyFileUnavailableException) { await Problem(context, 503, "File service unavailable."); }
        catch (SurveyStepIncompleteException)
        { await Results.Json(new { issues = new[] { new AnswerIssue("$", "STEP_INCOMPLETE") } }, statusCode: 422).ExecuteAsync(context); }
        catch (ArgumentException exception) { await Problem(context, 400, exception.Message); }
        catch (SurveyConflictException exception) { await Problem(context, 409, exception.Message); }
        catch (DbUpdateConcurrencyException) { await Problem(context, 409, "Resource changed. Reload and retry."); }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        { await Problem(context, 409, "A conflicting record already exists."); }
        catch (BadHttpRequestException exception) { await Problem(context, exception.StatusCode, "Invalid request."); }
        catch (Exception exception)
        {
            // Do not log request bodies, tokens or exception messages which can contain submitted values.
            logger.LogError("Survey request failed: {ExceptionType}; trace {TraceId}", exception.GetType().Name, context.TraceIdentifier);
            await Problem(context, 500, "An unexpected error occurred.");
        }
    }

    private static Task Problem(HttpContext context, int status, string title) =>
        Results.Problem(statusCode: status, title: title, extensions: new Dictionary<string, object?> { ["traceId"] = context.TraceIdentifier }).ExecuteAsync(context);
}
