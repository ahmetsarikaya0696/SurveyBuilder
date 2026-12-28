using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using SurveyBuilder.Mvc.Controllers;

namespace SurveyBuilder.Hosting;

// Keep the host's named policies on browser-facing actions, including actions that do not call a service.
internal sealed class SurveyHostPolicies(SurveyHostingOptions options) : IControllerModelConvention
{
    public void Apply(ControllerModel controller)
    {
        var type = controller.ControllerType.AsType();
        var name = typeof(SurveyBuilder.Client.ISurveyManagementController).IsAssignableFrom(type) || type == typeof(SurveyBuilderController) || type == typeof(SurveyAssignmentsController) ? options.Management :
            type == typeof(SurveyRulesController) ? options.Rules :
            type == typeof(SurveyResponseController) || type == typeof(SurveyFileController) ? options.Respondent :
            type == typeof(SurveyPlatformController) ? options.Platform : null;
        if (name == null) return;
        foreach (var selector in controller.Selectors)
            selector.EndpointMetadata.Add(new AuthorizeAttribute(name));
    }
}
