using AspNetJsonEngine.Models;
using Microsoft.EntityFrameworkCore;

namespace AspNetJsonEngine.Data;
public static class ContentSeeder
{
    public static async Task SeedAsync(ContentDbContext db)
    {
        if (await db.HtmlWidgets.AnyAsync() || await db.SeoRecords.AnyAsync()) return;
        db.HtmlWidgets.AddRange(
            new HtmlWidget { Zone = "Header", UrlPatterns = "*", Html = "<div class=\"widget common\">Общее объявление</div>", SortOrder = 10 },
            new HtmlWidget { Zone = "Header", UrlPatterns = "/about", Html = "<div class=\"widget about\">Виджет «О нас»</div>", SortOrder = 20 },
            new HtmlWidget { Zone = "AfterContent", UrlPatterns = "/contacts", Html = "<div class=\"widget contacts\">Как нас найти</div>", SortOrder = 10 });
        db.SeoRecords.AddRange(
            new SeoRecord { UrlPatterns = "/", Title = "Главная — Json Engine", Description = "Главная страница Json Engine", SortOrder = 10 },
            new SeoRecord { UrlPatterns = "/about", Title = "О нас — Json Engine", Description = "Информация о Json Engine", SortOrder = 10 },
            new SeoRecord { UrlPatterns = "/contacts", Title = "Контакты — Json Engine", Description = "Контактная информация Json Engine", SortOrder = 10 });
        await db.SaveChangesAsync();
    }
}
