using ImageRetrievalSystem.Server;
using Xunit;

namespace ImageRetrievalSystem.Tests;

public class StateMachineTests
{
    [Fact]
    public void NewStateMachine_StartsInConnectedState()
    {
        var sm = new StateMachine();

        Assert.Equal(ClientState.Connected, sm.CurrentState);
    }

    [Fact]
    public void Transition_ConnectedToAuthenticating_Succeeds()
    {
        var sm = new StateMachine();

        var ok = sm.TransitionTo(ClientState.Authenticating);

        Assert.True(ok);
        Assert.Equal(ClientState.Authenticating, sm.CurrentState);
    }

    [Fact]
    public void Transition_AuthenticatingToAuthenticated_Succeeds()
    {
        var sm = new StateMachine();
        sm.TransitionTo(ClientState.Authenticating);

        var ok = sm.TransitionTo(ClientState.Authenticated);

        Assert.True(ok);
        Assert.Equal(ClientState.Authenticated, sm.CurrentState);
    }

    [Fact]
    public void Transition_AuthenticatedToSendingImage_Succeeds()
    {
        var sm = new StateMachine();
        sm.TransitionTo(ClientState.Authenticating);
        sm.TransitionTo(ClientState.Authenticated);

        var ok = sm.TransitionTo(ClientState.SendingImage);

        Assert.True(ok);
        Assert.Equal(ClientState.SendingImage, sm.CurrentState);
    }

    [Fact]
    public void Transition_ConnectedToAuthenticated_Fails()
    {
        var sm = new StateMachine();

        var ok = sm.TransitionTo(ClientState.Authenticated);

        Assert.False(ok);
        Assert.Equal(ClientState.Connected, sm.CurrentState);
    }

    [Fact]
    public void Transition_ClosedToAnyOtherState_Fails()
    {
        var sm = new StateMachine();
        sm.TransitionTo(ClientState.Closed);

        var ok = sm.TransitionTo(ClientState.Connected);

        Assert.False(ok);
        Assert.Equal(ClientState.Closed, sm.CurrentState);
    }

    [Fact]
    public void EnsureState_WhenAllowed_DoesNotThrow()
    {
        var sm = new StateMachine();

        var ex = Record.Exception(() => sm.EnsureState(ClientState.Connected, ClientState.Authenticated));

        Assert.Null(ex);
    }

    [Fact]
    public void EnsureState_WhenNotAllowed_ThrowsInvalidOperationException()
    {
        var sm = new StateMachine();

        Assert.Throws<InvalidOperationException>(() =>
            sm.EnsureState(ClientState.Authenticated, ClientState.SendingImage));
    }

    [Fact]
    public void TransitionTo_SameState_IsAllowed()
    {
        var sm = new StateMachine();

        var ok = sm.TransitionTo(ClientState.Connected);

        Assert.True(ok);
        Assert.Equal(ClientState.Connected, sm.CurrentState);
    }
}
