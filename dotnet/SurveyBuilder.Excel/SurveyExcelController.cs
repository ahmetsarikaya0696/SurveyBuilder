using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using SurveyBuilder.Client;

namespace SurveyBuilder.Excel;

public static class SurveyExcelRegistration
{
    /// <summary>Register after the host's SurveyBuilder MVC integration.</summary>
    public static IMvcBuilder AddSurveyBuilderExcel(this IServiceCollection services)
    {
        services.AddDataProtection();
        return services.AddControllersWithViews().AddApplicationPart(typeof(SurveyExcelController).Assembly);
    }
}

public sealed record SurveyImportPage(SurveyImportPreview? Preview = null, string? Ticket = null);

[Authorize(Policy = "SurveyBuilderAdmin")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("survey-builder")]
public sealed class SurveyExcelController(ISurveyOperations client, IDataProtectionProvider protection)
    : Controller, ISurveyManagementController
{
    private const string ContentTypeXlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private const string ImportView = "~/Views/SurveyExcel/Import.cshtml";
    private sealed record Draft(string Title, JsonElement Schema);

    // Confirm only what was previewed. No workbook or unsigned definition is posted back to the service.
    private ITimeLimitedDataProtector Tickets()
    {
        // Include custom subject/tenant claim types mapped by the host. Never send the claims with the ticket.
        var identity = User.Identities.Where(i => i.IsAuthenticated).SelectMany(i => i.Claims)
            .OrderBy(c => c.Type, StringComparer.Ordinal).ThenBy(c => c.Value, StringComparer.Ordinal)
            .ThenBy(c => c.Issuer, StringComparer.Ordinal).Select(c => new { c.Type, c.Value, c.Issuer });
        return protection.CreateProtector("SurveyBuilder.Excel.Import.v1",
            JsonSerializer.Serialize(identity)).ToTimeLimitedDataProtector();
    }

    [HttpGet("excel/import")]
    public IActionResult Import() => View(ImportView, new SurveyImportPage());

    [HttpGet("excel/template")]
    public IActionResult Template(CancellationToken ct)
    {
        var schema = JsonSerializer.SerializeToElement(new
        {
            display = "form",
            steps = new[] { new { key = "general", title = "Genel bilgiler", fields = new[] { "answer", "priorities" } } },
            components = new object[]
            {
                new { key = "answer", type = "textfield", input = true, label = "Yanıtınız", validate = new { required = true } },
                new
                {
                    key = "priorities", type = "selectboxes", input = true, label = "Hangi alanlarda iyileştirme bekliyorsunuz?",
                    help = "Son hizmet deneyiminizi düşünün.",
                    values = new[]
                    {
                        new { value = "speed", label = "Hız" }, new { value = "access", label = "Erişilebilirlik" },
                        new { value = "support", label = "Destek" }, new { value = "none", label = "Hiçbiri" }
                    },
                    validate = new { minSelections = 1, maxSelections = 2, exclusiveValue = "none" }
                }
            }
        });
        return File(SurveyWorkbook.Export("Örnek anket", schema, ct), ContentTypeXlsx, "Anket-Sablonu.xlsx");
    }

    [HttpPost("excel/preview")]
    [RequestSizeLimit(SurveyWorkbook.MaxBytes + 65536)]
    [RequestFormLimits(MultipartBodyLengthLimit = SurveyWorkbook.MaxBytes)]
    public IActionResult Preview(IFormFile? workbook, CancellationToken ct)
    {
        if (!ModelState.IsValid || workbook is not { Length: > 0 and <= SurveyWorkbook.MaxBytes } ||
            !string.Equals(Path.GetExtension(workbook.FileName), ".xlsx", StringComparison.OrdinalIgnoreCase))
            return BadRequest("En fazla 2 MiB boyutunda bir .xlsx dosyası seçin.");
        using var stream = workbook.OpenReadStream();
        var preview = SurveyWorkbook.Preview(stream, ct);
        if (!preview.IsValid)
        {
            Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
            return View(ImportView, new SurveyImportPage(preview));
        }
        var ticket = Tickets().Protect(JsonSerializer.Serialize(new Draft(preview.Title, preview.Schema)), TimeSpan.FromMinutes(15));
        return View(ImportView, new SurveyImportPage(preview, ticket));
    }

    [HttpPost("excel/confirm")]
    [RequestSizeLimit(2 * 1024 * 1024)]
    public async Task<IActionResult> Confirm([FromForm] string? ticket, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(ticket)) return BadRequest();
        try
        {
            var model = JsonSerializer.Deserialize<Draft>(Tickets().Unprotect(ticket));
            if (model == null) return BadRequest();
            SurveyContract.ValidateSchema(model.Schema, ct);
            var saved = await client.CreateAsync(model.Title, model.Schema, ct);
            return RedirectToAction("Edit", "SurveyBuilder", new { id = saved.Id });
        }
        catch (CryptographicException) { return BadRequest("Önizleme geçersiz veya süresi doldu. Dosyayı yeniden seçin."); }
        catch (SurveySessionException) { return Unauthorized(); }
        catch (SurveyApiException error) { return StatusCode((int)error.StatusCode!.Value); }
    }

    [HttpGet("excel/{id:guid}/{versionId:guid}")]
    public async Task<IActionResult> Export(Guid id, Guid versionId, CancellationToken ct)
    {
        try
        {
            var survey = await client.GetAsync(id, ct);
            var version = survey.Versions.SingleOrDefault(v => v.Id == versionId);
            if (version == null) return NotFound();
            return File(SurveyWorkbook.Export(version.Title, version.Schema, ct), ContentTypeXlsx, $"anket-{id:N}-v{version.Number}.xlsx");
        }
        catch (SurveySessionException) { return Unauthorized(); }
        catch (SurveyApiException error) { return StatusCode((int)error.StatusCode!.Value); }
    }
}
