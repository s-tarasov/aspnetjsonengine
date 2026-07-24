using AspNetJsonEngine.Rendering;
using Microsoft.AspNetCore.Mvc;

namespace AspNetJsonEngine.Controllers;

public sealed class HomeController : Controller
{
    [HttpGet("/")]
    public IActionResult Index() => Render("home", "Главная");

    [HttpGet("/about")]
    public IActionResult About() => Render("about", "О нас");

    [HttpGet("/contacts")]
    public IActionResult Contacts() => Render("contacts", "Контакты");

    private static RenderApiResult<EmptyPageData> Render(string pageName, string defaultTitle) => new()
    {
        PageName = pageName,
        Data = default,
        JsonTypeInfo = RenderJsonContext.Default.EmptyPageData,
        DefaultTitle = defaultTitle
    };
}
