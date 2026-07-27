using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewEngines;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace AspNetJsonEngine.Rendering;

public interface IRazorZoneRenderer
{
    Task<string> RenderAsync(
        ActionContext actionContext,
        ZoneRenderPlan zone,
        CancellationToken cancellationToken);
}

internal sealed class RazorZoneRenderer(
    ICompositeViewEngine viewEngine,
    IModelMetadataProvider metadataProvider,
    ITempDataProvider tempDataProvider) : IRazorZoneRenderer
{
    public async Task<string> RenderAsync(
        ActionContext actionContext,
        ZoneRenderPlan zone,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actionContext);
        ArgumentNullException.ThrowIfNull(zone);
        cancellationToken.ThrowIfCancellationRequested();

        var viewResult = viewEngine.GetView(
            executingFilePath: null,
            viewPath: zone.PartialPath,
            isMainPage: false);

        if (!viewResult.Success)
        {
            var searched = viewResult.SearchedLocations is null
                ? "none"
                : string.Join(", ", viewResult.SearchedLocations);
            throw new InvalidOperationException(
                $"Razor partial for zone '{zone.Name}' was not found at '{zone.PartialPath}'. " +
                $"Searched locations: {searched}.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var view = viewResult.View;
        var viewData = new ViewDataDictionary(metadataProvider, new ModelStateDictionary())
        {
            Model = zone.Model
        };
        var tempData = new TempDataDictionary(actionContext.HttpContext, tempDataProvider);
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        var viewContext = new ViewContext(
            actionContext,
            view,
            viewData,
            tempData,
            output,
            new HtmlHelperOptions());

        await view.RenderAsync(viewContext);
        cancellationToken.ThrowIfCancellationRequested();
        return output.ToString();
    }
}
