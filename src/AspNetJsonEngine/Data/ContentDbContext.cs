using AspNetJsonEngine.Models;
using Microsoft.EntityFrameworkCore;

namespace AspNetJsonEngine.Data;

public sealed class ContentDbContext(DbContextOptions<ContentDbContext> options) : DbContext(options)
{
    public DbSet<HtmlWidget> HtmlWidgets => Set<HtmlWidget>();
    public DbSet<SeoRecord> SeoRecords => Set<SeoRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<HtmlWidget>().ToTable("htmlWidgets");
        modelBuilder.Entity<HtmlWidget>().Property(x => x.Zone).HasMaxLength(40).IsRequired();
        modelBuilder.Entity<HtmlWidget>().Property(x => x.UrlPatterns).HasMaxLength(1000).IsRequired();
        modelBuilder.Entity<HtmlWidget>().Property(x => x.Html).IsRequired();
        modelBuilder.Entity<SeoRecord>().ToTable("seoRecords");
        modelBuilder.Entity<SeoRecord>().Property(x => x.UrlPatterns).HasMaxLength(1000).IsRequired();
        modelBuilder.Entity<SeoRecord>().Property(x => x.Title).HasMaxLength(200).IsRequired();
        modelBuilder.Entity<SeoRecord>().Property(x => x.Description).HasMaxLength(500);
    }
}
