using Microsoft.Extensions.FileProviders;
using Web;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<TcpProtocolClient>();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

var repoRoot = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, ".."));
var dataDir = Path.Combine(repoRoot, "data");
Directory.CreateDirectory(dataDir);

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(dataDir),
    RequestPath = "/data"
});

app.MapGet("/api/health", () => Results.Ok(new { status = "ok", utc = DateTimeOffset.UtcNow }));

app.MapGet("/api/client/status", (TcpProtocolClient client) =>
{
    return Results.Ok(client.GetStatus());
});

app.MapPost("/api/client/connect", async (ConnectRequest request, TcpProtocolClient client, CancellationToken cancellationToken) =>
{
    var host = string.IsNullOrWhiteSpace(request.Host) ? "127.0.0.1" : request.Host.Trim();
    var port = request.Port is <= 0 or > 65535 ? 5051 : request.Port;
    var result = await client.ConnectAsync(host, port, cancellationToken);
    return result.Success ? Results.Ok(result) : Results.BadRequest(result);
});

app.MapPost("/api/client/disconnect", async (TcpProtocolClient client, CancellationToken cancellationToken) =>
{
    var result = await client.DisconnectAsync(cancellationToken);
    return Results.Ok(result);
});

app.MapPost("/api/client/login", async (LoginRequest request, TcpProtocolClient client, CancellationToken cancellationToken) =>
{
    var result = await client.LoginAsync(request.Username, request.Password, cancellationToken);
    return result.Success ? Results.Ok(result) : Results.BadRequest(result);
});

app.MapPost("/api/client/state", async (SetStateApiRequest request, TcpProtocolClient client, CancellationToken cancellationToken) =>
{
    var result = await client.SetStateAsync(request.TargetState, cancellationToken);
    return result.Success ? Results.Ok(result) : Results.BadRequest(result);
});

app.MapPost("/api/client/request-image", async (
    RequestImageApiRequest request,
    TcpProtocolClient client,
    CancellationToken cancellationToken) =>
{
    var result = await client.RequestImageAsync(request.ImageName ?? string.Empty, dataDir, cancellationToken);
    return result.Success ? Results.Ok(result) : Results.BadRequest(result);
});

app.Run();

public sealed record ConnectRequest(string Host = "127.0.0.1", int Port = 5051);

public sealed record LoginRequest(string Username, string Password);

public sealed record SetStateApiRequest(string TargetState);

public sealed record RequestImageApiRequest(string? ImageName);
