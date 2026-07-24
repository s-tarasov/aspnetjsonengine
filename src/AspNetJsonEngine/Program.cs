using AspNetJsonEngine.Data;
using AspNetJsonEngine.Rendering;
using AspNetJsonEngine.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllersWithViews();
builder.Services.AddProblemDetails();
builder.Services.AddDbContext<ContentDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("Content") ?? "Data Source=content.db"));
builder.Services.AddScoped<IUrlPatternMatcher, UrlPatternMatcher>();
builder.Services.AddScoped<IContentService, ContentService>();
builder.Services.AddOptions<RenderApiOptions>()
    .Bind(builder.Configuration.GetSection(RenderApiOptions.SectionName))
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<RenderApiOptions>, RenderApiOptionsValidator>();
builder.Services.AddScoped<RenderExecutionContext>();
builder.Services.AddScoped<IRenderExecutionContext>(services =>
    services.GetRequiredService<RenderExecutionContext>());
builder.Services.AddScoped<IPageZonePlanFactory, PageZonePlanFactory>();
builder.Services.AddScoped<IRazorZoneRenderer, RazorZoneRenderer>();
builder.Services.AddScoped<IRenderApiResultExecutor, RenderApiResultExecutor>();
builder.Services.AddHttpClient<IRenderApiClient, RenderApiClient>((services, client) =>
    {
        var options = services.GetRequiredService<IOptions<RenderApiOptions>>().Value;
        client.BaseAddress = new Uri(options.BaseAddress, UriKind.Absolute);
        client.Timeout = Timeout.InfiniteTimeSpan;
    })
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false
    });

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
