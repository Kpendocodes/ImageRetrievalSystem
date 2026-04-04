using ImageRetrievalSystem.Server;

namespace Server.Tests;

public sealed class StateMachineTests
{
    [Fact]
    public void HandleCommand_ReadyFlow_TransitionsAcrossRequiredStates()
    {
        var sm = new StateMachine();

        var auth = sm.HandleCommand(ServerCommand.SetAuthenticated);
        var ready = sm.HandleCommand(ServerCommand.SetReady);
        var start = sm.HandleCommand(ServerCommand.StartImageTransfer);
        var complete = sm.HandleCommand(ServerCommand.CompleteImageTransfer);

        Assert.True(auth.Success);
        Assert.True(ready.Success);
        Assert.True(start.Success);
        Assert.True(complete.Success);
        Assert.Equal(ClientState.Ready, sm.CurrentState);
    }

    [Fact]
    public void HandleCommand_InvalidTransition_ReturnsFailure()
    {
        var sm = new StateMachine();

        var result = sm.HandleCommand(ServerCommand.StartImageTransfer);

        Assert.False(result.Success);
        Assert.Equal(ClientState.Idle, sm.CurrentState);
    }
}
