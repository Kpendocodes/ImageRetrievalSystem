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
    private readonly ImageSender _imageSender;
    private readonly ConcurrentDictionary<string, ClientConnection> _connections = new(StringComparer.Ordinal);

    public TCPListener(
        IPEndPoint endPoint,
        PacketHandler? packetHandler = null,
        Authenticator? authenticator = null,
        Logger? logger = null,
        ImageSender? imageSender = null)
    {
        _listener = new TcpListener(endPoint);
        _packetHandler = packetHandler ?? new PacketHandler();
        _authenticator = authenticator ?? new Authenticator();
        _logger = logger ?? new Logger();
        _imageSender = imageSender ?? new ImageSender(_packetHandler);
    }

    public event Func<ClientConnection, SearchRequest, CancellationToken, Task<SearchResponse>>? SearchRequested;
    public event Func<ClientConnection, ImageRequest, CancellationToken, Task<ImageTransferDescriptor?>>? ImageRequested;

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
            case PacketType.StateCommandRequest:
                await HandleStateCommandAsync(connection, packet, cancellationToken);
                return;
            case PacketType.Ping:
                await HandlePingAsync(connection, packet, cancellationToken);
                return;
            case PacketType.SearchRequest:
                await HandleSearchAsync(connection, packet, cancellationToken);
                return;
            case PacketType.ImageRequest:
                await HandleImageRequestAsync(connection, packet, cancellationToken);
                return;
            default:
                await TrySendErrorAsync(connection, $"Unsupported packet type: {packet.Type}", cancellationToken);
                return;
        }
    }

    private async Task HandleAuthAsync(ClientConnection connection, PacketEnvelope packet, CancellationToken cancellationToken)
    {
        var request = _packetHandler.DeserializePayload<AuthRequest>(packet)
            ?? throw new InvalidDataException("Auth packet missing payload.");

        var result = _authenticator.Authenticate(request.Username, request.Password);
        if (result.IsAuthenticated && result.Session is not null)
        {
            connection.Token = result.Session.Token;
            connection.Username = result.Session.Username;
        }
        else
        {
            connection.Token = null;
            connection.Username = null;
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

    private async Task HandlePingAsync(ClientConnection connection, PacketEnvelope packet, CancellationToken cancellationToken)
    {
        if (!await EnsureAuthenticatedConnectionAsync(connection, packet, cancellationToken))
        {
            return;
        }

        await _packetHandler.SendAsync(
            connection.Stream,
            new PacketEnvelope(PacketType.Ping, connection.Token, packet.Payload, packet.CorrelationId),
            cancellationToken);
    }

    private async Task HandleStateCommandAsync(ClientConnection connection, PacketEnvelope packet, CancellationToken cancellationToken)
    {
        if (!await EnsureAuthenticatedConnectionAsync(connection, packet, cancellationToken))
        {
            return;
        }

        var request = _packetHandler.DeserializePayload<StateCommandRequest>(packet)
            ?? throw new InvalidDataException("State command packet missing payload.");

        if (!TryMapCommandToState(request.Command, out var nextState))
        {
            await _packetHandler.SendAsync(
                connection.Stream,
                new PacketEnvelope(
                    PacketType.StateCommandResponse,
                    connection.Token,
                    _packetHandler.SerializePayload(new StateCommandResponse(
                        false,
                        $"Unsupported state command: {request.Command}",
                        connection.StateMachine.CurrentState.ToString())),
                    packet.CorrelationId),
                cancellationToken);
            return;
        }

        var transitioned = connection.StateMachine.TransitionTo(nextState);
        await _packetHandler.SendAsync(
            connection.Stream,
            new PacketEnvelope(
                PacketType.StateCommandResponse,
                connection.Token,
                _packetHandler.SerializePayload(new StateCommandResponse(
                    transitioned,
                    transitioned
                        ? $"State changed to {connection.StateMachine.CurrentState}."
                        : $"Invalid state transition from {connection.StateMachine.CurrentState} to {nextState}.",
                    connection.StateMachine.CurrentState.ToString())),
                packet.CorrelationId),
            cancellationToken);
    }

    private async Task HandleSearchAsync(ClientConnection connection, PacketEnvelope packet, CancellationToken cancellationToken)
    {
        if (!await EnsureAuthenticatedConnectionAsync(connection, packet, cancellationToken))
        {
            return;
        }

        if (!connection.StateMachine.IsInState(ClientState.Authenticated, ClientState.SendingImage))
        {
            await TrySendErrorAsync(
                connection,
                $"Search is not allowed in state {connection.StateMachine.CurrentState}. Send a state command first.",
                cancellationToken);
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

    private async Task HandleImageRequestAsync(ClientConnection connection, PacketEnvelope packet, CancellationToken cancellationToken)
    {
        if (!await EnsureAuthenticatedConnectionAsync(connection, packet, cancellationToken))
        {
            return;
        }

        if (!connection.StateMachine.IsInState(ClientState.SendingImage))
        {
            await TrySendErrorAsync(
                connection,
                $"Image transfer is not allowed in state {connection.StateMachine.CurrentState}. Send 'state sendimage' first.",
                cancellationToken);
            return;
        }

        var request = _packetHandler.DeserializePayload<ImageRequest>(packet)
            ?? throw new InvalidDataException("Image request packet missing payload.");

        if (ImageRequested is null)
        {
            await TrySendErrorAsync(connection, "No image provider is configured.", cancellationToken);
            return;
        }

        var transfer = await ImageRequested(connection, request, cancellationToken);
        if (transfer is null)
        {
            await TrySendErrorAsync(
                connection,
                "Requested image is unavailable. It must be a .jpg/.jpeg file of at least 1 MB.",
                cancellationToken);
            return;
        }

        using (transfer.ImageStream)
        {
            await _imageSender.SendImageAsync(
                transfer.ImageStream,
                transfer.ImageName,
                transfer.ContentType,
                connection,
                packet.CorrelationId,
                cancellationToken);
        }
    }

    private Task TrySendErrorAsync(ClientConnection connection, string message, CancellationToken cancellationToken)
    {
        return _packetHandler.SendAsync(
            connection.Stream,
            new PacketEnvelope(PacketType.Error, connection.Token, _packetHandler.SerializePayload(new ErrorPacket(message))),
            cancellationToken);
    }

    private async Task<bool> EnsureAuthenticatedConnectionAsync(
        ClientConnection connection,
        PacketEnvelope packet,
        CancellationToken cancellationToken)
    {
        if (!_authenticator.ValidateToken(packet.Token, out _))
        {
            await TrySendErrorAsync(connection, "Invalid or expired token.", cancellationToken);
            return false;
        }

        if (string.IsNullOrWhiteSpace(connection.Token) ||
            !string.Equals(connection.Token, packet.Token, StringComparison.Ordinal))
        {
            await TrySendErrorAsync(connection, "Token does not belong to this connection.", cancellationToken);
            return false;
        }

        return true;
    }

    private static bool TryMapCommandToState(string? command, out ClientState nextState)
    {
        switch (command?.Trim().ToLowerInvariant())
        {
            case "activate":
            case "ready":
            case "authenticated":
                nextState = ClientState.Authenticated;
                return true;
            case "sendimage":
            case "sendingimage":
            case "startimage":
            case "starttransfer":
                nextState = ClientState.SendingImage;
                return true;
            case "reset":
            case "connected":
                nextState = ClientState.Connected;
                return true;
            case "close":
            case "disconnect":
                nextState = ClientState.Closed;
                return true;
            default:
                nextState = default;
                return false;
        }
    }
}

public sealed record ImageTransferDescriptor(string ImageName, string ContentType, Stream ImageStream);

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
