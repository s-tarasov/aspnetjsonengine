using AspNetJsonEngine.Data;
using AspNetJsonEngine.Models;
using AspNetJsonEngine.Services;
using Microsoft.EntityFrameworkCore;

namespace AspNetJsonEngine.Tests;
public class ContentServiceTests
{
    [Fact]
    public async Task Returns_matching_widgets_once_in_sort_order_and_first_matching_seo()
    {
        var options = new DbContextOptionsBuilder<ContentDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new ContentDbContext(options);
        db.HtmlWidgets.AddRange(
            new HtmlWidget { Id = 3, Zone = "Header", UrlPatterns = "*;/about", Html = "both", SortOrder = 10 },
            new HtmlWidget { Id = 2, Zone = "Header", UrlPatterns = "/about", Html = "first", SortOrder = 5 },
            new HtmlWidget { Id = 1, Zone = "AfterContent", UrlPatterns = "/about", Html = "other-zone", SortOrder = 1 });
        db.SeoRecords.AddRange(
            new SeoRecord { Id = 2, UrlPatterns = "/about", Title = "second", SortOrder = 10 },
            new SeoRecord { Id = 1, UrlPatterns = "*", Title = "first", SortOrder = 10 });
        await db.SaveChangesAsync();
        var service = new ContentService(db, new UrlPatternMatcher());
        var widgets = await service.GetWidgetsAsync("Header", "/about");
        var seo = await service.GetSeoAsync("/about");
        Assert.Equal(["first", "both"], widgets.Select(x => x.Html));
        Assert.Equal("first", seo!.Title);
    }
}
