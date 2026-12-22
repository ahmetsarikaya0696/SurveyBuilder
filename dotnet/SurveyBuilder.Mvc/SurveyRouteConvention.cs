using Microsoft.AspNetCore.Mvc.ApplicationModels;
using SurveyBuilder.Client;
using SurveyBuilder.Mvc.Controllers;

namespace SurveyBuilder.Mvc;

internal sealed class SurveyRouteConvention(SurveyRoutes routes) : IControllerModelConvention
{
    public void Apply(ControllerModel controller)
    {
        var type = controller.ControllerType.AsType();
        var prefix = type == typeof(SurveyBuilderController) || type == typeof(SurveyRulesController)
            ? routes.Builder : type == typeof(SurveyPlatformController) ? routes.Platform
            : type == typeof(SurveyResponseController) ? routes.Response : null;
        if (prefix is null) return;
        foreach (var selector in controller.Selectors)
            if (selector.AttributeRouteModel is { } route) route.Template = prefix;
    }
}
