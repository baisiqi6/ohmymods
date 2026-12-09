using KingdomEnhancedMod;

namespace Batch1EF;

public static class Cases
{
    public static void FarmCatPending()
    {
        var fixture = new Fixture();
        fixture.Coin(8f);
        fixture.Tick();
        var cat = fixture.Cat;
        if (!cat.fsm._executeQueuedState || cat.mover.movingToGoal)
            throw new InvalidOperationException("Expected a queued restart after Stop");

        cat.NewActivity = () => { }; // A native restart need not set a fresh movement goal yet.
        fixture.Tick();
        if (cat.fsm._executeQueuedState || cat.mover.movingToGoal)
            throw new InvalidOperationException("Expected a consumed native queue with no fresh goal");
        if (cat.ResetCalls != 1 || cat.PlayCalls != 1 || cat.Catches != 0)
            throw new InvalidOperationException("Native queue consumption repeated cleanup or advanced the old wait");

        cat.mover.SetGoal(10f, 0.6f);
        fixture.Tick();
        if (cat.mover._goalPosition != 4f)
            throw new InvalidOperationException("Patrol did not resume after native restart with no fresh goal");
    }
}
