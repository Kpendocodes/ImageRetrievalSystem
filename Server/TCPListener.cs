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
    private readonly ImageSender _imageSender;
    private readonly Logger _logger;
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

    public event Func<ClientConnection, ImageRequestPacket, CancellationToken, Task<ImageLookupResult>>? ImageRequested;

    public EndPoint? LocalEndpoint => _listener.LocalEndpoint;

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
            connection.StateMachine.HandleCommand(ServerCommand.Close);

            if (!string.IsNullOrWhiteSpace(connection.Token))
            {
                _authenticator.RevokeToken(connection.Token);
            }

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
            case PacketType.SetStateRequest:
                await HandleSetStateAsync(connection, packet, cancellationToken);
                return;
            case PacketType.RequestImage:
                await HandleImageRequestAsync(connection, packet, cancellationToken);
                return;
            case PacketType.Ping:
                await _packetHandler.SendAsync(
                    connection.Stream,
                    new PacketEnvelope(
                        PacketType.Ping,
                        connection.Token,
                        packet.Payload,
                        packet.CorrelationId,
                        flags: packet.Flags,
                        sequenceNumber: packet.SequenceNumber),
                    cancellationToken);
                return;
            default:
                await TrySendErrorAsync(connection, $"Unsupported packet type: {packet.Type}", cancellationToken, packet.CorrelationId);
                return;
        }
    }

    private async Task HandleAuthAsync(ClientConnection connection, PacketEnvelope packet, CancellationToken cancellationToken)
    {
        var request = _packetHandler.DeserializePayload<AuthRequest>(packet)
            ?? throw new InvalidDataException("Auth packet missing payload.");

        if (!string.IsNullOrWhiteSpace(connection.Token))
        {
            _authenticator.RevokeToken(connection.Token);
            connection.Token = null;
            connection.Username = null;
            connection.StateMachine.HandleCommand(ServerCommand.ResetToIdle);
        }

        var result = _authenticator.Authenticate(request.Username, request.Password);
        if (result.IsAuthenticated && result.Session is not null)
        {
            connection.Token = result.Session.Token;
            connection.Username = result.Session.Username;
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

    private async Task HandleSetStateAsync(ClientConnection connection, PacketEnvelope packet, CancellationToken cancellationToken)
    {
        if (!_authenticator.ValidateToken(packet.Token, out _))
        {
            await SendStateResponseAsync(connection, false, "Invalid or expired token.", packet.CorrelationId, cancellationToken);
            return;
        }

        var request = _packetHandler.DeserializePayload<SetStateRequest>(packet)
            ?? throw new InvalidDataException("SetState packet missing payload.");

        if (!Enum.TryParse<ClientState>(request.TargetState, true, out var targetState))
        {
            await SendStateResponseAsync(connection, false, $"Unknown target state: {request.TargetState}", packet.CorrelationId, cancellationToken);
            return;
        }

        var result = ApplySetStateCommand(connection.StateMachine, targetState);
        await SendStateResponseAsync(connection, result.Success, result.Message, packet.CorrelationId, cancellationToken);
    }

    private async Task HandleImageRequestAsync(ClientConnection connection, PacketEnvelope packet, CancellationToken cancellationToken)
    {
        if (!_authenticator.ValidateToken(packet.Token, out _))
        {
            await TrySendErrorAsync(connection, "Invalid or expired token.", cancellationToken, packet.CorrelationId);
            return;
        }

        try
        {
            connection.StateMachine.EnsureState(ClientState.Ready);
        }
        catch (InvalidOperationException)
        {
            await TrySendErrorAsync(connection, "Server must be in READY state before requesting image.", cancellationToken, packet.CorrelationId);
            return;
        }

        var request = _packetHandler.DeserializePayload<ImageRequestPacket>(packet)
            ?? throw new InvalidDataException("RequestImage packet missing payload.");

        if (ImageRequested is null)
        {
            await TrySendErrorAsync(connection, "No image repository handler configured.", cancellationToken, packet.CorrelationId);
            return;
        }

        var lookup = await ImageRequested(connection, request, cancellationToken);
        if (!lookup.Success || string.IsNullOrWhiteSpace(lookup.FilePath))
        {
            await TrySendErrorAsync(connection, lookup.Message, cancellationToken, packet.CorrelationId);
            return;
        }

        if (!File.Exists(lookup.FilePath))
        {
            await TrySendErrorAsync(connection, $"Image not found: {lookup.FilePath}", cancellationToken, packet.CorrelationId);
            return;
        }

        await using var imageStream = File.OpenRead(lookup.FilePath);
        var imageName = Path.GetFileName(lookup.FilePath);
        await _imageSender.SendImageAsync(imageStream, imageName, lookup.ContentType, connection, cancellationToken);
    }

    private StateCommandResult ApplySetStateCommand(StateMachine stateMachine, ClientState targetState)
    {
        return targetState switch
        {
            ClientState.Idle => stateMachine.HandleCommand(ServerCommand.ResetToIdle),
            ClientState.Authenticated => stateMachine.HandleCommand(ServerCommand.SetAuthenticated),
            ClientState.Ready => ApplyReadyTransition(stateMachine),
            _ => new StateCommandResult(
                false,
                stateMachine.CurrentState,
                $"State {targetState.ToString().ToUpperInvariant()} cannot be set directly by command.")
        };
    }

    private static StateCommandResult ApplyReadyTransition(StateMachine stateMachine)
    {
        if (stateMachine.CurrentState == ClientState.Idle)
        {
            var authResult = stateMachine.HandleCommand(ServerCommand.SetAuthenticated);
            if (!authResult.Success)
            {
                return authResult;
            }
        }

        return stateMachine.HandleCommand(ServerCommand.SetReady);
    }

    private Task SendStateResponseAsync(
        ClientConnection connection,
        bool success,
        string message,
        string? correlationId,
        CancellationToken cancellationToken)
    {
        var payload = new SetStateResponse(success, message, connection.StateMachine.CurrentState.ToString().ToUpperInvariant());
        return _packetHandler.SendAsync(
            connection.Stream,
            new PacketEnvelope(
                PacketType.SetStateResponse,
                connection.Token,
                _packetHandler.SerializePayload(payload),
                correlationId),
            cancellationToken);
    }

    private Task TrySendErrorAsync(
        ClientConnection connection,
        string message,
        CancellationToken cancellationToken,
        string? correlationId = null)
    {
        return _packetHandler.SendAsync(
            connection.Stream,
            new PacketEnvelope(
                PacketType.Error,
                connection.Token,
                _packetHandler.SerializePayload(new ErrorPacket(message)),
                correlationId),
            cancellationToken);
    }
}

public sealed record ImageLookupResult(bool Success, string Message, string? FilePath, string ContentType)
{
    public static ImageLookupResult Found(string filePath, string contentType)
    {
        return new ImageLookupResult(true, "Image found.", filePath, contentType);
    }

    public static ImageLookupResult NotFound(string message)
    {
        return new ImageLookupResult(false, message, null, "application/octet-stream");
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
