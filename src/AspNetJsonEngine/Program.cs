using AspNetJsonEngine.Data;
using AspNetJsonEngine.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorPages();
builder.Services.AddDbContext<ContentDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("Content") ?? "Data Source=content.db"));
builder.Services.AddScoped<IUrlPatternMatcher, UrlPatternMatcher>();
builder.Services.AddScoped<IContentService, ContentService>();

var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ContentDbContext>();
    db.Database.Migrate();
    await ContentSeeder.SeedAsync(db);
}

app.UseStaticFiles();
app.UseRouting();
app.MapRazorPages();
app.Run();

public partial class Program;
