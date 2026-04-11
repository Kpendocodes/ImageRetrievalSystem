using System.Net;
using System.Net.Sockets;

namespace ImageRetrievalSystem.Tests;

public static class TestSocketHelper
{
    public static async Task<ConnectedTcpPair> CreateConnectedPairAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var client = new TcpClient();
        var connectTask = client.ConnectAsync(IPAddress.Loopback, port);
        var server = await listener.AcceptTcpClientAsync();
        await connectTask;

        listener.Stop();

        return new ConnectedTcpPair(client, server);
    }

    public static int GetFreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}

public sealed class ConnectedTcpPair : IAsyncDisposable
{
    public ConnectedTcpPair(TcpClient client, TcpClient server)
    {
        Client = client;
        Server = server;
    }

    public TcpClient Client { get; }
    public TcpClient Server { get; }

    public NetworkStream ClientStream => Client.GetStream();
    public NetworkStream ServerStream => Server.GetStream();

    public ValueTask DisposeAsync()
    {
        Client.Dispose();
        Server.Dispose();
        return ValueTask.CompletedTask;
    }
}
