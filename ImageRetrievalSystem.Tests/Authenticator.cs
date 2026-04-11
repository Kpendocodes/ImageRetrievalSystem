using System;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace ImageRetrievalSystem.Server;

public sealed class Authenticator
{
    private readonly ConcurrentDictionary<string, string> _users = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, AuthSession> _sessions = new(StringComparer.Ordinal);

    public Authenticator()
    {
    }

    public Authenticator(params (string Username, string Password)[] seedUsers)
    {
        foreach (var (username, password) in seedUsers)
        {
            Register(username, password);
        }
    }

    public void Register(string username, string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        _users[username] = Hash(password);
    }

    public AuthResult Authenticate(string username, string password)
    {
        if (!_users.TryGetValue(username, out var expectedHash))
        {
            return AuthResult.Failed("Invalid username or password.");
        }

        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expectedHash),
                Encoding.UTF8.GetBytes(Hash(password))))
        {
            return AuthResult.Failed("Invalid username or password.");
        }

        var token = Guid.NewGuid().ToString("N");
        var session = new AuthSession(username, token, DateTimeOffset.UtcNow);
        _sessions[token] = session;
        return AuthResult.Succeeded(session);
    }

    public bool ValidateToken(string? token, out AuthSession? session)
    {
        session = null;

        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        return _sessions.TryGetValue(token, out session);
    }

    public bool RevokeToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        return _sessions.TryRemove(token, out _);
    }

    private static string Hash(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes);
    }
}

public sealed record AuthSession(string Username, string Token, DateTimeOffset IssuedAtUtc);

public sealed record AuthResult(bool IsAuthenticated, string Message, AuthSession? Session)
{
    public static AuthResult Succeeded(AuthSession session) => new(true, "Authenticated.", session);

    public static AuthResult Failed(string message) => new(false, message, null);
}
