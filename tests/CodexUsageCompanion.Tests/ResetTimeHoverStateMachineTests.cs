using CodexUsageCompanion.Usage;
using Xunit;

namespace CodexUsageCompanion.Tests;

public sealed class ResetTimeHoverStateMachineTests
{
    [Fact]
    public void Enter_RevealsAt500ms_AndLeaveRestoresAt2000ms()
    {
        var machine = new ResetTimeHoverStateMachine();

        Assert.Equal(
            new ResetTimeHoverDecision(ResetTimeDisplayMode.Date, Ms(500)),
            machine.UpdateContext(true, true, true, Ms(0)));
        Assert.Equal(ResetTimeDisplayMode.Date, machine.Advance(Ms(499)).Target);
        Assert.Equal(ResetTimeDisplayMode.Time, machine.Advance(Ms(500)).Target);
        Assert.Null(machine.Current.Deadline);

        machine.UpdateContext(true, true, false, Ms(800));
        Assert.Equal(Ms(2800), machine.Current.Deadline);
        Assert.Equal(ResetTimeDisplayMode.Time, machine.Advance(Ms(2799)).Target);
        Assert.Equal(ResetTimeDisplayMode.Date, machine.Advance(Ms(2800)).Target);
        Assert.Null(machine.Current.Deadline);
    }

    [Fact]
    public void Reenter_CancelsOldReturn_AndOldTickCannotUndoNewDeadline()
    {
        var machine = new ResetTimeHoverStateMachine();

        machine.UpdateContext(true, true, true, Ms(0));
        machine.Advance(Ms(500));
        machine.UpdateContext(true, true, false, Ms(600));
        machine.UpdateContext(true, true, true, Ms(1800));

        Assert.Equal(ResetTimeDisplayMode.Time, machine.Current.Target);
        Assert.Null(machine.Current.Deadline);

        machine.UpdateContext(true, true, false, Ms(2200));
        Assert.Equal(Ms(4200), machine.Current.Deadline);
        Assert.Equal(ResetTimeDisplayMode.Time, machine.Advance(Ms(2600)).Target);
        Assert.Equal(Ms(4200), machine.Current.Deadline);
        Assert.Equal(ResetTimeDisplayMode.Date, machine.Advance(Ms(4200)).Target);
    }

    [Fact]
    public void LeaveBeforeDwell_CancelsWithoutReturnDelay()
    {
        var machine = new ResetTimeHoverStateMachine();

        machine.UpdateContext(true, true, true, Ms(0));
        machine.UpdateContext(true, true, false, Ms(499));

        Assert.Equal(ResetTimeDisplayMode.Date, machine.Advance(Ms(500)).Target);
        Assert.Null(machine.Current.Deadline);
        Assert.Equal(ResetTimeDisplayMode.Date, machine.Advance(Ms(10000)).Target);
    }

    [Fact]
    public void RepeatedInsideUpdates_DoNotRestartDwell()
    {
        var machine = new ResetTimeHoverStateMachine();

        machine.UpdateContext(true, true, true, Ms(0));
        Assert.Equal(Ms(500), machine.UpdateContext(true, true, true, Ms(200)).Deadline);
        Assert.Equal(Ms(500), machine.UpdateContext(true, true, true, Ms(400)).Deadline);
        Assert.Equal(ResetTimeDisplayMode.Time, machine.Advance(Ms(500)).Target);
    }

    [Fact]
    public void RepeatedOutsideUpdates_DoNotRestartReturn()
    {
        var machine = new ResetTimeHoverStateMachine();

        machine.UpdateContext(true, true, true, Ms(0));
        machine.Advance(Ms(500));
        machine.UpdateContext(true, true, false, Ms(600));

        Assert.Equal(Ms(2600), machine.UpdateContext(true, true, false, Ms(900)).Deadline);
        Assert.Equal(Ms(2600), machine.Current.Deadline);
    }

    [Fact]
    public void TimeUnderPointer_HasNoDeadline()
    {
        var machine = new ResetTimeHoverStateMachine();

        machine.UpdateContext(true, true, true, Ms(0));
        machine.Advance(Ms(500));

        Assert.Equal(ResetTimeDisplayMode.Time, machine.Advance(Ms(3600000)).Target);
        Assert.Null(machine.Current.Deadline);
    }

    [Fact]
    public void LeaveAtDwellDeadline_SettlesRevealBeforeReturn()
    {
        var machine = new ResetTimeHoverStateMachine();

        machine.UpdateContext(true, true, true, Ms(0));
        Assert.Equal(
            new ResetTimeHoverDecision(ResetTimeDisplayMode.Time, Ms(2500)),
            machine.UpdateContext(true, true, false, Ms(500)));
    }

    [Fact]
    public void ShortReentry_StartsANewFullDwell()
    {
        var machine = new ResetTimeHoverStateMachine();

        machine.UpdateContext(true, true, true, Ms(0));
        machine.UpdateContext(true, true, false, Ms(300));
        Assert.Equal(
            new ResetTimeHoverDecision(ResetTimeDisplayMode.Date, Ms(900)),
            machine.UpdateContext(true, true, true, Ms(400)));
        Assert.Equal(ResetTimeDisplayMode.Date, machine.Advance(Ms(500)).Target);
        Assert.Equal(ResetTimeDisplayMode.Time, machine.Advance(Ms(900)).Target);
    }

    [Fact]
    public void UnknownData_NeverSchedules()
    {
        var machine = new ResetTimeHoverStateMachine();

        Assert.Equal(
            new ResetTimeHoverDecision(ResetTimeDisplayMode.Date, null),
            machine.UpdateContext(false, true, true, Ms(0)));
        Assert.Equal(
            new ResetTimeHoverDecision(ResetTimeDisplayMode.Date, null),
            machine.Advance(Ms(10000)));
    }

    [Fact]
    public void UnknownBecomesKnownUnderPointer_StartsNewDwell()
    {
        var machine = new ResetTimeHoverStateMachine();

        machine.UpdateContext(false, true, true, Ms(0));

        Assert.Equal(
            new ResetTimeHoverDecision(ResetTimeDisplayMode.Date, Ms(1500)),
            machine.UpdateContext(true, true, true, Ms(1000)));
    }

    [Fact]
    public void DataLoss_CancelsTimeAndDeadline()
    {
        var machine = new ResetTimeHoverStateMachine();

        machine.UpdateContext(true, true, true, Ms(0));
        machine.Advance(Ms(500));
        machine.UpdateContext(true, true, false, Ms(600));

        Assert.Equal(
            new ResetTimeHoverDecision(ResetTimeDisplayMode.Date, null),
            machine.UpdateContext(false, true, false, Ms(700)));
        Assert.Equal(ResetTimeDisplayMode.Date, machine.Advance(Ms(2600)).Target);
    }

    [Fact]
    public void HiddenState_ResetsAndReopenStartsFreshDwell()
    {
        var machine = new ResetTimeHoverStateMachine();

        machine.UpdateContext(true, true, true, Ms(0));
        machine.Advance(Ms(500));
        machine.UpdateContext(true, false, true, Ms(700));

        Assert.Equal(
            new ResetTimeHoverDecision(ResetTimeDisplayMode.Date, Ms(1500)),
            machine.UpdateContext(true, true, true, Ms(1000)));
    }

    [Fact]
    public void SameKnownSnapshot_DoesNotChangeMode()
    {
        var machine = new ResetTimeHoverStateMachine();

        machine.UpdateContext(true, true, true, Ms(0));
        machine.Advance(Ms(500));

        Assert.Equal(
            new ResetTimeHoverDecision(ResetTimeDisplayMode.Time, null),
            machine.UpdateContext(true, true, true, Ms(900)));
    }

    [Fact]
    public void Reset_IsIdempotentAndRejectsOldTicks()
    {
        var machine = new ResetTimeHoverStateMachine();

        machine.UpdateContext(true, true, true, Ms(0));
        machine.Reset();

        Assert.Equal(
            new ResetTimeHoverDecision(ResetTimeDisplayMode.Date, null),
            machine.Reset());
        Assert.Equal(
            new ResetTimeHoverDecision(ResetTimeDisplayMode.Date, null),
            machine.Advance(Ms(10000)));
    }

    private static TimeSpan Ms(double value) => TimeSpan.FromMilliseconds(value);
}
