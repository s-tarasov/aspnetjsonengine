using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapPost("/render", (string page, JsonElement model) =>
{
    var html = $"<html><json>{model.GetRawText()}</json></html>";
    return Results.Content(html, "text/html; charset=utf-8");
});

app.Run();

public partial class Program;
