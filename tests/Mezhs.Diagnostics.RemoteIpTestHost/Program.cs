using System.Net;
using Mezhs;
using Mezhs.Configuration;

MezhsOptions.Initialize(new ConfigSource(args[1]));
var builder = WebApplication.CreateBuilder(args);
builder.AddMezhsApi();
var app = builder.Build();
app.UseMezhsApi();

// Exercise the actual shared route with a synthetic non-loopback peer address.
// This avoids relying on the developer machine's inbound firewall settings.
app.Use((context, next) =>
{
    context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.123");
    return next();
});
app.MapMezhsApi();
await app.RunAsync();
