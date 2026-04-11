using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace ImageRetrievalSystem.Server;

public sealed class TCPListener
{
    private readonly TcpListener _listener;
    private readonly PacketHandler _packetHandler;
    private readonly Authenticator _authenticator;
    private readonly Logger _logger;
    private readonly ConcurrentDictionary<string, ClientConnection> _connections = new(StringComparer.Ordinal);

    public TCPListener(
        IPEndPoint endPoint,
        PacketHandler? packetHandler = null,
        Authenticator? authenticator = null,
        Logger? logger = null)
    {
        _listener = new TcpListener(endPoint);
        _packetHandler = packetHandler ?? new PacketHandler();
        _authenticator = authenticator ?? new Authenticator();
        _logger = logger ?? new Logger();
    }

    public event Func<ClientConnection, SearchRequest, CancellationToken, Task<SearchResponse>>? SearchRequested;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        _listener.Start();
        _logger.Info($"Server listening on {_listener.LocalEndpoint}.");

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var tcpClient = await _listener.AcceptTcpClientAsync(cancellationToken);
                _ = Task.Run(() => HandleClientAsync(tcpClient, cancellationToken), cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            _logger.Info("TCP listener cancellation requested.");
        }
        finally
        {
            Stop();
        }
    }

    public void Stop()
    {
        foreach (var connection in _connections.Values)
        {
            connection.Dispose();
        }

        _connections.Clear();
        _listener.Stop();
        _logger.Info("Server stopped.");
    }

    private async Task HandleClientAsync(TcpClient tcpClient, CancellationToken cancellationToken)
    {
        var connectionId = Guid.NewGuid().ToString("N");
        using var stream = tcpClient.GetStream();
        var connection = new ClientConnection(connectionId, tcpClient, stream, new StateMachine());
        _connections[connectionId] = connection;

        _logger.Info($"Client connected: {connectionId}");

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var packet = await _packetHandler.ReceiveAsync(stream, cancellationToken);
                if (packet is null)
                {
                    break;
                }

                await ProcessPacketAsync(connection, packet, cancellationToken);
            }
        }
        catch (IOException ex)
        {
            _logger.Warn($"Client {connectionId} disconnected unexpectedly: {ex.Message}");
        }
        catch (Exception ex)
        {
            _logger.Error($"Unhandled error for client {connectionId}.", ex);
            await TrySendErrorAsync(connection, "Internal server error.", cancellationToken);
        }
        finally
        {
            connection.StateMachine.TransitionTo(ClientState.Closed);
            _connections.TryRemove(connectionId, out _);
            connection.Dispose();
            _logger.Info($"Client disconnected: {connectionId}");
        }
    }

    private async Task ProcessPacketAsync(ClientConnection connection, PacketEnvelope packet, CancellationToken cancellationToken)
    {
        switch (packet.Type)
        {
            case PacketType.AuthRequest:
                await HandleAuthAsync(connection, packet, cancellationToken);
                return;
            case PacketType.Ping:
                await _packetHandler.SendAsync(
                    connection.Stream,
                    new PacketEnvelope(PacketType.Ping, connection.Token, packet.Payload, packet.CorrelationId),
                    cancellationToken);
                return;
            case PacketType.SearchRequest:
                await HandleSearchAsync(connection, packet, cancellationToken);
                return;
            default:
                await TrySendErrorAsync(connection, $"Unsupported packet type: {packet.Type}", cancellationToken);
                return;
        }
    }

    private async Task HandleAuthAsync(ClientConnection connection, PacketEnvelope packet, CancellationToken cancellationToken)
    {
        connection.StateMachine.TransitionTo(ClientState.Authenticating);

        var request = _packetHandler.DeserializePayload<AuthRequest>(packet)
            ?? throw new InvalidDataException("Auth packet missing payload.");

        var result = _authenticator.Authenticate(request.Username, request.Password);
        if (result.IsAuthenticated && result.Session is not null)
        {
            connection.Token = result.Session.Token;
            connection.Username = result.Session.Username;
            connection.StateMachine.TransitionTo(ClientState.Authenticated);
        }
        else
        {
            connection.StateMachine.TransitionTo(ClientState.Connected);
        }

        await _packetHandler.SendAsync(
            connection.Stream,
            new PacketEnvelope(
                PacketType.AuthResponse,
                connection.Token,
                _packetHandler.SerializePayload(new AuthResponse(result.IsAuthenticated, result.Message, result.Session?.Token)),
                packet.CorrelationId),
            cancellationToken);
    }

    private async Task HandleSearchAsync(ClientConnection connection, PacketEnvelope packet, CancellationToken cancellationToken)
    {
        connection.StateMachine.EnsureState(ClientState.Authenticated, ClientState.SendingImage);

        if (!_authenticator.ValidateToken(packet.Token, out _))
        {
            await TrySendErrorAsync(connection, "Invalid or expired token.", cancellationToken);
            return;
        }

        var request = _packetHandler.DeserializePayload<SearchRequest>(packet)
            ?? throw new InvalidDataException("Search packet missing payload.");

        if (SearchRequested is null)
        {
            await _packetHandler.SendAsync(
                connection.Stream,
                new PacketEnvelope(
                    PacketType.SearchResponse,
                    connection.Token,
                    _packetHandler.SerializePayload(new SearchResponse(request.Query, Array.Empty<string>())),
                    packet.CorrelationId),
                cancellationToken);
            return;
        }

        var response = await SearchRequested(connection, request, cancellationToken);
        await _packetHandler.SendAsync(
            connection.Stream,
            new PacketEnvelope(
                PacketType.SearchResponse,
                connection.Token,
                _packetHandler.SerializePayload(response),
                packet.CorrelationId),
            cancellationToken);
    }

    private Task TrySendErrorAsync(ClientConnection connection, string message, CancellationToken cancellationToken)
    {
        return _packetHandler.SendAsync(
            connection.Stream,
            new PacketEnvelope(PacketType.Error, connection.Token, _packetHandler.SerializePayload(new ErrorPacket(message))),
            cancellationToken);
    }
}

public sealed class ClientConnection : IDisposable
{
    public ClientConnection(string connectionId, TcpClient client, NetworkStream stream, StateMachine stateMachine)
    {
        ConnectionId = connectionId;
        Client = client;
        Stream = stream;
        StateMachine = stateMachine;
    }

    public string ConnectionId { get; }

    public TcpClient Client { get; }

    public NetworkStream Stream { get; }

    public StateMachine StateMachine { get; }

    public string? Username { get; set; }

    public string? Token { get; set; }

    public void Dispose()
    {
        Stream.Dispose();
        Client.Dispose();
    }
}
