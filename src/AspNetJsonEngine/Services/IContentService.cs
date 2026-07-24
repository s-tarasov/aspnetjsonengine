using AspNetJsonEngine.Models;
namespace AspNetJsonEngine.Services;
public interface IContentService { Task<IReadOnlyList<HtmlWidget>> GetWidgetsAsync(string zone, string path); Task<SeoRecord?> GetSeoAsync(string path); }
