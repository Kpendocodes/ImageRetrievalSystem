using System;

namespace ImageRetrievalSystem.Server;

public enum ClientState
{
    Idle,
    Authenticated,
    Ready,
    SendingImage,
    Closed
}

public enum ServerCommand
{
    SetAuthenticated,
    SetReady,
    StartImageTransfer,
    CompleteImageTransfer,
    ResetToIdle,
    Close
}

public sealed record StateCommandResult(bool Success, ClientState CurrentState, string Message);

public sealed class StateMachine
{
    private readonly object _sync = new();

    public StateMachine()
    {
        CurrentState = ClientState.Idle;
    }

    public ClientState CurrentState { get; private set; }

    public DateTimeOffset LastUpdatedUtc { get; private set; } = DateTimeOffset.UtcNow;

    public StateCommandResult HandleCommand(ServerCommand command)
    {
        lock (_sync)
        {
            return command switch
            {
                ServerCommand.SetAuthenticated => TransitionTo(ClientState.Authenticated, "State set to AUTHENTICATED."),
                ServerCommand.SetReady => TransitionTo(ClientState.Ready, "State set to READY."),
                ServerCommand.StartImageTransfer => TransitionTo(ClientState.SendingImage, "State set to SENDING_IMAGE."),
                ServerCommand.CompleteImageTransfer => TransitionTo(ClientState.Ready, "Image transfer complete; state set to READY."),
                ServerCommand.ResetToIdle => TransitionTo(ClientState.Idle, "State reset to IDLE."),
                ServerCommand.Close => TransitionTo(ClientState.Closed, "Connection closed."),
                _ => new StateCommandResult(false, CurrentState, $"Unsupported command: {command}")
            };
        }
    }

    public void EnsureState(params ClientState[] allowedStates)
    {
        lock (_sync)
        {
            foreach (var state in allowedStates)
            {
                if (CurrentState == state)
                {
                    return;
                }
            }
        }

        throw new InvalidOperationException(
            $"Invalid client state. Current state: {CurrentState}. Allowed states: {string.Join(", ", allowedStates)}");
    }

    private StateCommandResult TransitionTo(ClientState nextState, string successMessage)
    {
        if (CurrentState == nextState)
        {
            return new StateCommandResult(true, CurrentState, $"State already {CurrentState.ToString().ToUpperInvariant()}.");
        }

        if (!IsValidTransition(CurrentState, nextState))
        {
            return new StateCommandResult(
                false,
                CurrentState,
                $"Invalid state transition from {CurrentState.ToString().ToUpperInvariant()} to {nextState.ToString().ToUpperInvariant()}.");
        }

        CurrentState = nextState;
        LastUpdatedUtc = DateTimeOffset.UtcNow;
        return new StateCommandResult(true, CurrentState, successMessage);
    }

    private static bool IsValidTransition(ClientState currentState, ClientState nextState)
    {
        if (currentState == nextState)
        {
            return true;
        }

        return currentState switch
        {
            ClientState.Idle => nextState is ClientState.Authenticated or ClientState.Closed,
            ClientState.Authenticated => nextState is ClientState.Ready or ClientState.Idle or ClientState.Closed,
            ClientState.Ready => nextState is ClientState.SendingImage or ClientState.Authenticated or ClientState.Closed,
            ClientState.SendingImage => nextState is ClientState.Ready or ClientState.Closed,
            ClientState.Closed => false,
            _ => false
        };
    }
}
