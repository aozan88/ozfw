using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using OzFw.Modular.Web;

namespace OzFw.Modular.Modules;

/// <summary>
/// Varsayılan sağlayıcı yalnızca public controller'ları bulur. Modül controller'ları, iç servislerini kurucuda
/// alabilsinler diye internal olabilir (modül sınırı: dışarıya yalnızca Contracts açılır).
/// </summary>
internal sealed class InternalControllerFeatureProvider : ControllerFeatureProvider
{
    protected override bool IsController(TypeInfo typeInfo) =>
        typeInfo.IsClass
        && !typeInfo.IsAbstract
        && !typeInfo.ContainsGenericParameters
        && !typeInfo.IsDefined(typeof(NonControllerAttribute))
        && typeof(ControllerBase).IsAssignableFrom(typeInfo)
        && typeInfo.Name.EndsWith("Controller", StringComparison.Ordinal);
}

/// <summary>Modülün <see cref="IOzFwModule.RoutePrefix"/>'ini o modülün controller route'larının başına ekler.</summary>
internal sealed class ModuleRoutePrefixConvention(IReadOnlyList<IOzFwModule> modules) : IApplicationModelConvention
{
    public void Apply(ApplicationModel application)
    {
        foreach (var controller in application.Controllers)
        {
            var prefix = modules.FirstOrDefault(m => m.Assembly == controller.ControllerType.Assembly)?.RoutePrefix;
            if (string.IsNullOrWhiteSpace(prefix))
            {
                continue;
            }

            var prefixModel = new AttributeRouteModel(new RouteAttribute(prefix.Trim('/')));
            foreach (var selector in controller.Selectors)
            {
                selector.AttributeRouteModel = selector.AttributeRouteModel is null
                    ? AttributeRouteModel.CombineAttributeRouteModel(prefixModel, new AttributeRouteModel(new RouteAttribute("[controller]")))
                    : AttributeRouteModel.CombineAttributeRouteModel(prefixModel, selector.AttributeRouteModel);
            }
        }
    }
}

/// <summary>Kapalı modülün controller uçları 404 döner. Çekirdek modüller kapatılamaz.</summary>
internal sealed class ModuleEnabledFilter(ModuleRegistry registry, IModuleStateProvider moduleState) : IActionFilter
{
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (context.ActionDescriptor is not ControllerActionDescriptor action)
        {
            return;
        }

        var module = registry.FindByAssembly(action.ControllerTypeInfo.Assembly);
        if (module is { IsCore: false } && !moduleState.IsEnabled(module.Name))
        {
            context.Result = new NotFoundObjectResult(ApiResponse.Fail($"'{module.Name}' modülü kapalı."));
        }
    }

    public void OnActionExecuted(ActionExecutedContext context)
    {
    }
}
