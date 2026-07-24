using Microsoft.AspNetCore.Mvc;

namespace AspNetJsonEngine.Controllers;

public sealed class HomeController : Controller
{
    [HttpGet("/")]
    public IActionResult Index() => View();

    [HttpGet("/about")]
    public IActionResult About() => View();

    [HttpGet("/contacts")]
    public IActionResult Contacts() => View();
}
