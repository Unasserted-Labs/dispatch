var builder = DistributedApplication.CreateBuilder(args);
var api = builder.AddDotnetProject("dispatch-api", "../Dispatch.Api/Dispatch.Api.csproj")
    .WithEnvironment("Dispatch__UiOrigin", "http://127.0.0.1:5174")
    .WithEnvironment("Dispatch__Port", "5288")
    .WithHttpEndpoint(port: 5288, targetPort: 5288, name: "http", isProxied: false)
    .WithHttpHealthCheck("/health");
builder.AddViteApp("dispatch-web", "../Dispatch.Web")
    .WithNpm(installCommand: "install")
    .WithEndpoint("http", endpoint => endpoint.Port = 5174)
    .WithReference(api).WaitFor(api);
builder.Build().Run();
