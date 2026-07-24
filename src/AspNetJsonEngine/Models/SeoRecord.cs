namespace AspNetJsonEngine.Models;
public sealed class SeoRecord { public int Id { get; set; } public string UrlPatterns { get; set; } = ""; public string Title { get; set; } = ""; public string? Description { get; set; } public int SortOrder { get; set; } }
