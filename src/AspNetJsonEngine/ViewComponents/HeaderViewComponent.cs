using AspNetJsonEngine.Rendering;
using Microsoft.AspNetCore.Mvc;

namespace AspNetJsonEngine.ViewComponents;

public sealed class HeaderViewComponent(IRenderExecutionContext renderExecutionContext)
    : ViewComponent
{
    public IViewComponentResult Invoke(WidgetZoneViewModel model)
    {
        renderExecutionContext.CancellationToken.ThrowIfCancellationRequested();
        return View(model);
    }
}
