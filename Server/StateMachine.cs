using System;

namespace ImageRetrievalSystem.Server;

public enum ClientState
{
    Connected,
    Authenticating,
    Authenticated,
    SendingImage,
    Closed
}

public sealed class StateMachine
{
    private readonly object _sync = new();

    public StateMachine()
    {
        CurrentState = ClientState.Connected;
    }

    public ClientState CurrentState { get; private set; }

    public DateTimeOffset LastUpdatedUtc { get; private set; } = DateTimeOffset.UtcNow;

    public bool TransitionTo(ClientState nextState)
    {
        lock (_sync)
        {
            if (!IsValidTransition(CurrentState, nextState))
            {
                return false;
            }

            CurrentState = nextState;
            LastUpdatedUtc = DateTimeOffset.UtcNow;
            return true;
        }
    }

    public bool IsInState(params ClientState[] allowedStates)
    {
        lock (_sync)
        {
            foreach (var state in allowedStates)
            {
                if (CurrentState == state)
                {
                    return true;
                }
            }
        }

        return false;
    }

    public void EnsureState(params ClientState[] allowedStates)
    {
        if (IsInState(allowedStates))
        {
            return;
        }

        throw new InvalidOperationException(
            $"Invalid client state. Current state: {CurrentState}. Allowed states: {string.Join(", ", allowedStates)}");
    }

    private static bool IsValidTransition(ClientState currentState, ClientState nextState)
    {
        if (currentState == nextState)
        {
            return true;
        }

        return currentState switch
        {
            ClientState.Connected => nextState is ClientState.Authenticating or ClientState.Authenticated or ClientState.Closed,
            ClientState.Authenticating => nextState is ClientState.Connected or ClientState.Authenticated or ClientState.Closed,
            ClientState.Authenticated => nextState is ClientState.Connected or ClientState.SendingImage or ClientState.Closed,
            ClientState.SendingImage => nextState is ClientState.Connected or ClientState.Authenticated or ClientState.Closed,
            ClientState.Closed => false,
            _ => false
        };
    }
}
