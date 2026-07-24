using AspNetJsonEngine.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

#nullable disable
namespace AspNetJsonEngine.Migrations;
[DbContext(typeof(ContentDbContext))]
partial class ContentDbContextModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity("AspNetJsonEngine.Models.HtmlWidget", b => { b.Property<int>("Id").ValueGeneratedOnAdd().HasColumnType("INTEGER"); b.Property<string>("Html").IsRequired().HasColumnType("TEXT"); b.Property<int>("SortOrder").HasColumnType("INTEGER"); b.Property<string>("UrlPatterns").IsRequired().HasMaxLength(1000).HasColumnType("TEXT"); b.Property<string>("Zone").IsRequired().HasMaxLength(40).HasColumnType("TEXT"); b.HasKey("Id"); b.ToTable("htmlWidgets"); });
        modelBuilder.Entity("AspNetJsonEngine.Models.SeoRecord", b => { b.Property<int>("Id").ValueGeneratedOnAdd().HasColumnType("INTEGER"); b.Property<string>("Description").HasMaxLength(500).HasColumnType("TEXT"); b.Property<int>("SortOrder").HasColumnType("INTEGER"); b.Property<string>("Title").IsRequired().HasMaxLength(200).HasColumnType("TEXT"); b.Property<string>("UrlPatterns").IsRequired().HasMaxLength(1000).HasColumnType("TEXT"); b.HasKey("Id"); b.ToTable("seoRecords"); });
    }
}
