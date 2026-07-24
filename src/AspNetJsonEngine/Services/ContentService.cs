using AspNetJsonEngine.Data;
using AspNetJsonEngine.Models;
using Microsoft.EntityFrameworkCore;

namespace AspNetJsonEngine.Services;
public sealed class ContentService(ContentDbContext db, IUrlPatternMatcher matcher) : IContentService
{
    public async Task<IReadOnlyList<HtmlWidget>> GetWidgetsAsync(string zone, string path)
    {
        var candidates = await db.HtmlWidgets.AsNoTracking().Where(x => x.Zone == zone)
            .OrderBy(x => x.SortOrder).ThenBy(x => x.Id).ToListAsync();
        return candidates.Where(x => matcher.IsMatch(path, x.UrlPatterns)).ToList();
    }
    public async Task<SeoRecord?> GetSeoAsync(string path) => (await db.SeoRecords.AsNoTracking().OrderBy(x => x.SortOrder).ThenBy(x => x.Id).ToListAsync())
        .FirstOrDefault(x => matcher.IsMatch(path, x.UrlPatterns));
}
