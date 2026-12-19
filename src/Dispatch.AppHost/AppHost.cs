using Microsoft.Extensions.Configuration;

var builder = DistributedApplication.CreateBuilder(args);

var api = builder.AddDotnetProject("dispatch-api", "../Dispatch.Api/Dispatch.Api.csproj")
    .WithEnvironment("Dispatch__UiOrigin", "http://127.0.0.1:5174")
    .WithEnvironment("Dispatch__Port", "5288")
    // The API launch profile already creates the HTTP endpoint. Keep the local OAuth callback stable.
    .WithEndpoint("http", endpoint =>
    {
        endpoint.Port = 5288;
        endpoint.TargetPort = 5288;
        endpoint.IsProxied = false;
    })
    .WithHttpHealthCheck("/health");

// Forward explicit AppHost overrides (e.g. an isolated, capture-only development instance).
foreach (var key in new[] { "Dispatch:DataDirectory", "Dispatch:NoBrowser", "Mail:LiveSendingEnabled", "Mail:ReceiveEnabled", "Mail:From" })
{
    if (builder.Configuration[key] is { } value)
        api.WithEnvironment(key.Replace(":", "__"), value);
}

builder.AddViteApp("dispatch-web", "../Dispatch.Web")
    .WithNpm(installCommand: "ci")
    .WithReference(api)
    .WithEndpoint("http", endpoint =>
    {
        endpoint.Port = 5174;
        endpoint.TargetPort = 5174;
        endpoint.IsProxied = false;
    })
    .WaitFor(api);

builder.Build().Run();
