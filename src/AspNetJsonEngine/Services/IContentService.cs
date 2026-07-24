using AspNetJsonEngine.Models;
namespace AspNetJsonEngine.Services;
public interface IContentService
{
    Task<IReadOnlyList<HtmlWidget>> GetWidgetsAsync(
        string zone,
        string path,
        CancellationToken cancellationToken = default);

    Task<SeoRecord?> GetSeoAsync(
        string path,
        CancellationToken cancellationToken = default);
}
