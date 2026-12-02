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
        if (!KingdomEnhancedPlugin.Instance.LogSource.Lines.Any(line => line.Contains("native restart consumed")))
            throw new InvalidOperationException("Non-moving Pending cat did not acknowledge its restart");
    }
}
