using System.Net.Sockets;
using System.Text.RegularExpressions;
using ImageRetrievalSystem.Server;

namespace Web;

public sealed class TcpProtocolClient : IAsyncDisposable
{
    private readonly PacketHandler _packetHandler = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly PacketAuditLogger _packetAuditLogger;

    private TcpClient? _client;
    private NetworkStream? _stream;
    private string? _token;
    private string? _username;
    private string _currentState = "IDLE";

    public TcpProtocolClient(IWebHostEnvironment environment)
    {
        var repoRoot = Path.GetFullPath(Path.Combine(environment.ContentRootPath, ".."));
        var logDir = Path.Combine(repoRoot, "logs");
        Directory.CreateDirectory(logDir);

        var packetLogPath = Path.Combine(logDir, "client_packets.log");
        _packetAuditLogger = new PacketAuditLogger("Client", packetLogPath);
        _packetHandler.PacketObserved += _packetAuditLogger.Log;
    }

    public ClientStatusSnapshot GetStatus()
    {
        return new ClientStatusSnapshot(
            IsConnected: IsConnected(),
            IsAuthenticated: !string.IsNullOrWhiteSpace(_token),
            CurrentState: _currentState,
            Username: _username,
            Endpoint: _client?.Client?.RemoteEndPoint?.ToString());
    }

    public async Task<OperationResult> ConnectAsync(string host, int port, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return OperationResult.Failure("Host is required.");
        }

        if (port is <= 0 or > 65535)
        {
            return OperationResult.Failure("Port must be between 1 and 65535.");
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            await DisconnectInternalAsync();

            var client = new TcpClient();
            await client.ConnectAsync(host.Trim(), port, cancellationToken);

            _client = client;
            _stream = client.GetStream();
            _token = null;
            _username = null;
            _currentState = "IDLE";

            return OperationResult.SuccessResult($"Connected to {host}:{port}.");
        }
        catch (Exception ex)
        {
            await DisconnectInternalAsync();
            return OperationResult.Failure($"Connect failed: {ex.Message}");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<OperationResult> DisconnectAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await DisconnectInternalAsync();
            return OperationResult.SuccessResult("Disconnected.");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<OperationResult> LoginAsync(string username, string password, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            return OperationResult.Failure("Username and password are required.");
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!IsConnected())
            {
                return OperationResult.Failure("Client is not connected.");
            }

            var request = new PacketEnvelope(
                PacketType.AuthRequest,
                token: null,
                payload: _packetHandler.SerializePayload(new AuthRequest(username.Trim(), password)),
                correlationId: Guid.NewGuid().ToString("N"));

            var response = await SendAndReceiveSingleAsync(request, cancellationToken);
            if (response.Type == PacketType.Error)
            {
                var error = _packetHandler.DeserializePayload<ErrorPacket>(response);
                return OperationResult.Failure(error?.Message ?? "Authentication failed.");
            }

            if (response.Type != PacketType.AuthResponse)
            {
                return OperationResult.Failure($"Unexpected response type: {response.Type}");
            }

            var auth = _packetHandler.DeserializePayload<AuthResponse>(response)
                ?? new AuthResponse(false, "Invalid authentication response.", null);

            if (!auth.Success || string.IsNullOrWhiteSpace(auth.Token))
            {
                _token = null;
                _username = null;
                _currentState = "IDLE";
                return OperationResult.Failure(auth.Message);
            }

            _token = auth.Token;
            _username = username.Trim();
            _currentState = "IDLE";
            return OperationResult.SuccessResult("Authentication successful.");
        }
        catch (Exception ex)
        {
            return OperationResult.Failure($"Login failed: {ex.Message}");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<OperationResult> SetStateAsync(string targetState, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(targetState))
        {
            return OperationResult.Failure("Target state is required.");
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!IsConnected())
            {
                return OperationResult.Failure("Client is not connected.");
            }

            if (string.IsNullOrWhiteSpace(_token))
            {
                return OperationResult.Failure("Authenticate first before changing server state.");
            }

            var request = new PacketEnvelope(
                PacketType.SetStateRequest,
                token: _token,
                payload: _packetHandler.SerializePayload(new SetStateRequest(targetState.Trim())),
                correlationId: Guid.NewGuid().ToString("N"));

            var response = await SendAndReceiveSingleAsync(request, cancellationToken);
            if (response.Type == PacketType.Error)
            {
                var error = _packetHandler.DeserializePayload<ErrorPacket>(response);
                return OperationResult.Failure(error?.Message ?? "Set state failed.");
            }

            if (response.Type != PacketType.SetStateResponse)
            {
                return OperationResult.Failure($"Unexpected response type: {response.Type}");
            }

            var state = _packetHandler.DeserializePayload<SetStateResponse>(response)
                ?? new SetStateResponse(false, "Invalid state response.", _currentState);

            _currentState = state.CurrentState;
            return state.Success
                ? OperationResult.SuccessResult(state.Message)
                : OperationResult.Failure(state.Message);
        }
        catch (Exception ex)
        {
            return OperationResult.Failure($"Set state failed: {ex.Message}");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ImageRequestResult> RequestImageAsync(
        string imageName,
        string dataDirectory,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!IsConnected())
            {
                return ImageRequestResult.Failure("Client is not connected.");
            }

            if (string.IsNullOrWhiteSpace(_token))
            {
                return ImageRequestResult.Failure("Authenticate first before requesting images.");
            }

            if (!string.Equals(_currentState, "READY", StringComparison.OrdinalIgnoreCase))
            {
                return ImageRequestResult.Failure("Server state must be READY before requesting an image.");
            }

            var request = new PacketEnvelope(
                PacketType.RequestImage,
                token: _token,
                payload: _packetHandler.SerializePayload(new ImageRequestPacket(imageName ?? string.Empty)),
                correlationId: Guid.NewGuid().ToString("N"));

            await _packetHandler.SendAsync(GetStream(), request, cancellationToken);

            var start = await ReceiveRequiredAsync(PacketType.ImageStart, cancellationToken);
            var startPayload = _packetHandler.DeserializePayload<ImageStartPacket>(start)
                ?? throw new InvalidDataException("ImageStart payload missing.");

            using var outputStream = new MemoryStream();
            var expectedSequence = 0u;
            var sawLastChunkFlag = false;

            while (true)
            {
                var packet = await ReceiveRequiredAsync(cancellationToken);
                if (packet.Type == PacketType.Error)
                {
                    var error = _packetHandler.DeserializePayload<ErrorPacket>(packet);
                    return ImageRequestResult.Failure(error?.Message ?? "Image request failed.");
                }

                if (packet.Type == PacketType.ImageChunk)
                {
                    if (packet.SequenceNumber != expectedSequence)
                    {
                        return ImageRequestResult.Failure(
                            $"Out-of-order chunk received. Expected sequence {expectedSequence}, got {packet.SequenceNumber}.");
                    }

                    if (packet.Flags.HasFlag(PacketFlags.LastChunk))
                    {
                        sawLastChunkFlag = true;
                    }

                    var chunk = _packetHandler.DeserializePayload<ImageChunkPacket>(packet)
                        ?? throw new InvalidDataException("ImageChunk payload missing.");

                    byte[] chunkBytes;
                    try
                    {
                        chunkBytes = Convert.FromBase64String(chunk.Data);
                    }
                    catch (FormatException)
                    {
                        return ImageRequestResult.Failure("Invalid chunk data encoding.");
                    }

                    await outputStream.WriteAsync(chunkBytes, cancellationToken);
                    expectedSequence++;
                    continue;
                }

                if (packet.Type == PacketType.ImageComplete)
                {
                    break;
                }

                return ImageRequestResult.Failure($"Unexpected packet while receiving image: {packet.Type}");
            }

            if (startPayload.Length >= 0 && outputStream.Length != startPayload.Length)
            {
                return ImageRequestResult.Failure(
                    $"Image size mismatch. Declared: {startPayload.Length} bytes, received: {outputStream.Length} bytes.");
            }

            if (outputStream.Length > 0 && !sawLastChunkFlag)
            {
                return ImageRequestResult.Failure("Transfer completed without a LAST_CHUNK flag.");
            }

            var clientDir = Path.Combine(dataDirectory, "client");
            Directory.CreateDirectory(clientDir);
            var savedFileName = BuildOutputFileName(startPayload.ImageName);
            var savedPath = Path.Combine(clientDir, savedFileName);
            await File.WriteAllBytesAsync(savedPath, outputStream.ToArray(), cancellationToken);

            var url = "/data/client/" + Uri.EscapeDataString(savedFileName);
            return ImageRequestResult.SuccessResult(
                "Image transfer completed.",
                url,
                outputStream.Length,
                outputStream.Length >= 1024 * 1024);
        }
        catch (Exception ex)
        {
            return ImageRequestResult.Failure($"Image request failed: {ex.Message}");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await DisconnectInternalAsync();
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }

    private async Task DisconnectInternalAsync()
    {
        if (_stream is not null)
        {
            await _stream.DisposeAsync();
            _stream = null;
        }

        _client?.Dispose();
        _client = null;
        _token = null;
        _username = null;
        _currentState = "IDLE";
    }

    private bool IsConnected()
    {
        return _client is { Connected: true } && _stream is not null;
    }

    private NetworkStream GetStream()
    {
        return _stream ?? throw new InvalidOperationException("No active network stream.");
    }

    private async Task<PacketEnvelope> SendAndReceiveSingleAsync(PacketEnvelope request, CancellationToken cancellationToken)
    {
        await _packetHandler.SendAsync(GetStream(), request, cancellationToken);
        return await ReceiveRequiredAsync(cancellationToken);
    }

    private async Task<PacketEnvelope> ReceiveRequiredAsync(PacketType expectedType, CancellationToken cancellationToken)
    {
        var packet = await ReceiveRequiredAsync(cancellationToken);
        if (packet.Type == expectedType || packet.Type == PacketType.Error)
        {
            return packet;
        }

        throw new InvalidDataException($"Unexpected packet type. Expected {expectedType}, got {packet.Type}.");
    }

    private async Task<PacketEnvelope> ReceiveRequiredAsync(CancellationToken cancellationToken)
    {
        var packet = await _packetHandler.ReceiveAsync(GetStream(), cancellationToken);
        return packet ?? throw new IOException("Connection closed by server.");
    }

    private static string BuildOutputFileName(string imageName)
    {
        var fallback = "received_image.jpg";
        var safeName = string.IsNullOrWhiteSpace(imageName) ? fallback : Path.GetFileName(imageName);
        safeName = Regex.Replace(safeName, @"[^A-Za-z0-9._-]", "_");
        if (string.IsNullOrWhiteSpace(safeName))
        {
            safeName = fallback;
        }

        return $"{DateTimeOffset.UtcNow:yyyyMMdd_HHmmssfff}_{safeName}";
    }
}

public sealed record ClientStatusSnapshot(
    bool IsConnected,
    bool IsAuthenticated,
    string CurrentState,
    string? Username,
    string? Endpoint);

public sealed record OperationResult(bool Success, string Message)
{
    public static OperationResult SuccessResult(string message) => new(true, message);

    public static OperationResult Failure(string message) => new(false, message);
}

public sealed record ImageRequestResult(bool Success, string Message, string? ImageUrl, long BytesReceived, bool MeetsLargeTransferRequirement)
{
    public static ImageRequestResult SuccessResult(string message, string imageUrl, long bytesReceived, bool meetsLargeTransferRequirement)
    {
        return new ImageRequestResult(true, message, imageUrl, bytesReceived, meetsLargeTransferRequirement);
    }

    public static ImageRequestResult Failure(string message)
    {
        return new ImageRequestResult(false, message, null, 0, false);
    }
}
