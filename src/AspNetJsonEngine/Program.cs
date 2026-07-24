using AspNetJsonEngine.Data;
using AspNetJsonEngine.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllersWithViews();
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
app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}");
app.Run();

public partial class Program;
