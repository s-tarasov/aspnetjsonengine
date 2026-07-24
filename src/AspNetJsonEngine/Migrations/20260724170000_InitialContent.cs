using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;

#nullable disable
namespace AspNetJsonEngine.Migrations;
[DbContext(typeof(Data.ContentDbContext))]
[Migration("20260724170000_InitialContent")]
public partial class InitialContent : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(name: "htmlWidgets", columns: table => new
        {
            Id = table.Column<int>(nullable: false).Annotation("Sqlite:Autoincrement", true),
            Zone = table.Column<string>(maxLength: 40, nullable: false), UrlPatterns = table.Column<string>(maxLength: 1000, nullable: false),
            Html = table.Column<string>(nullable: false), SortOrder = table.Column<int>(nullable: false)
        }, constraints: table => table.PrimaryKey("PK_htmlWidgets", x => x.Id));
        migrationBuilder.CreateTable(name: "seoRecords", columns: table => new
        {
            Id = table.Column<int>(nullable: false).Annotation("Sqlite:Autoincrement", true), UrlPatterns = table.Column<string>(maxLength: 1000, nullable: false),
            Title = table.Column<string>(maxLength: 200, nullable: false), Description = table.Column<string>(maxLength: 500, nullable: true), SortOrder = table.Column<int>(nullable: false)
        }, constraints: table => table.PrimaryKey("PK_seoRecords", x => x.Id));
    }
    protected override void Down(MigrationBuilder migrationBuilder) { migrationBuilder.DropTable("htmlWidgets"); migrationBuilder.DropTable("seoRecords"); }
}
