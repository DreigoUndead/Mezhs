var frontendPath = Path.Combine(AppContext.BaseDirectory, "Mezhs.Web.Frontend");
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    WebRootPath = frontendPath
});

var app = builder.Build();

app.MapGet("/app-config", (IConfiguration configuration) => Results.Ok(new
{
    apiBaseUrl = configuration["Mezhs:BaseUrl"] ?? "http://127.0.0.1:5050"
}));

app.UseDefaultFiles();
app.UseStaticFiles();
app.MapFallbackToFile("index.html");

app.Run();
