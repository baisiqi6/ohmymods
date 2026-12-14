using KingdomEnhancedMod;
using UnityEngine;
using DL = KingdomEnhancedMod.PatchRoles_DeadlandsPowers;

static partial class Program
{
    private static void RunFollowerMovementTests()
    {
        Test("Deadlands walking follower coasts without Walk/Run oscillation", () =>
        {
            const float leaderSpeed = 0.65f * DL.MoveScale;
            var old = SimulateFollow(leaderSpeed, initialGap: 0f, usePatch: false);
            var current = SimulateFollow(leaderSpeed, initialGap: 0f, usePatch: true);
            Console.WriteLine($"  Walk/Run transitions over 150 ticks: {old.Transitions} -> {current.Transitions}");
            Eq(true, old.Transitions is >= 34 and <= 52, "fixture reproduces the old oscillation");
            Eq(0, current.Transitions, "the patched follower stays in Walk");
            Eq(true, current.Speed > 0.95f && current.Gap < 0.4f, "the follower still keeps pace");
        });

        Test("Deadlands running follower can sustain the full catch-up boost", () =>
        {
            var result = SimulateFollow(1.4f * DL.MoveScale, initialGap: 1.25f, usePatch: true);
            Eq(DL.MoveScale, result.MinScale, "every running tick receives the full boost");
            Eq(1, result.Transitions, "enters Run once and stays there");
            Eq(true, result.Speed >= 2.1f && result.Gap < 1f, "the runner closes the gap");
        });

        Test("Deadlands follow boost uses native formation, strict and distance offsets", () =>
        {
            var objectGoal = Mover.GoalMode.Object;
            Eq(1.25f, DL.ComputeFollowerMoveScale(7.5f, 10f, -1f, 2f, Mover.OffsetMode.Formation, objectGoal),
                "formation target mirrors with facing");
            Eq(1.25f, DL.ComputeFollowerMoveScale(12.5f, 10f, -1f, 2f, Mover.OffsetMode.Strict, objectGoal),
                "strict target ignores facing");
            Eq(1f, DL.ComputeFollowerMoveScale(10f, 10f, -1f, 2f, Mover.OffsetMode.Distance, objectGoal),
                "already within allowed distance");
            Eq(1.25f, DL.ComputeFollowerMoveScale(7.5f, 10f, -1f, -2f, Mover.OffsetMode.Distance, objectGoal),
                "negative distance offset still clamps to the ordered bounds");
            Eq(1f, DL.ComputeFollowerMoveScale(11.75f, 10f, -1f, 2f, Mover.OffsetMode.Strict, objectGoal),
                "lower endpoint");
            Eq(DL.MoveScale, DL.ComputeFollowerMoveScale(12.75f, 10f, -1f, 2f, Mover.OffsetMode.Strict, objectGoal),
                "upper endpoint");
            Eq(DL.MoveScale, DL.ComputeFollowerMoveScale(10f, 10f, 1f, 0f, Mover.OffsetMode.Strict, Mover.GoalMode.Position),
                "non-object goals retain the full boost");
        });

        Test("Deadlands dynamic boost unwinds through finalizer and preserves native callback writes", () =>
        {
            var archer = NewMovingFollower();
            var mover = archer._mover;
            mover._goalObject.transform.position = new Vector3(0.5f, 0f, 0f);
            void RunFinalizer(Action nativeBody, Exception error, float expectedGoal, float expectedSpeed)
            {
                mover.goalMode = Mover.GoalMode.Object;
                mover._goalSpeed = 2f;
                mover._moveSpeed = 4f;
                object[] arguments = { default(DL.MoverBoost), mover };
                Hook(typeof(Mover_Update_DeadlandsSpeed_Patch), "Prefix", arguments);
                Eq(1.25f, ((DL.MoverBoost)arguments[0]).Scale, "actual scope scale");
                Eq(2.5f, mover._goalSpeed, "temporary goal");
                Eq(5f, mover._moveSpeed, "temporary movement");
                nativeBody();
                Hook(typeof(Mover_Update_DeadlandsSpeed_Patch), "Finalizer", arguments[0], error, mover);
                Eq(expectedGoal, mover._goalSpeed, "final goal");
                Eq(expectedSpeed, mover._moveSpeed, "final movement");
            }

            RunFinalizer(() => mover._moveSpeed = 10f, null, 2f, 8f);
            RunFinalizer(() => { }, new InvalidOperationException("native update failed"), 2f, 4f);
            RunFinalizer(() => mover.goalMode = Mover.GoalMode.Off, null, 2f, 4f);
            RunFinalizer(() => { mover.goalMode = Mover.GoalMode.Off; mover._moveSpeed = 9f; }, null, 2f, 9f);
            RunFinalizer(() => { mover._goalSpeed = 11f; mover._moveSpeed = 12f; }, null, 11f, 12f);
        });

        Test("Deadlands follower captures float32 boosts and restores both speeds exactly across frames", () =>
        {
            var archer = NewMovingFollower();
            var mover = archer._mover;
            const float nativeSpeed = 1.6f;
            int nativeBits = BitConverter.SingleToInt32Bits(nativeSpeed);
            mover._goalSpeed = mover._moveSpeed = nativeSpeed;

            foreach (float distance in new[] { 1f, 0.37f, 0.53f, 0.62f, 0.71f })
            {
                mover._goalObject.transform.position = new Vector3(distance, 0f, 0f);
                float scale = DL.ComputeFollowerMoveScale(0f, distance, 1f, 0f,
                    Mover.OffsetMode.Strict, Mover.GoalMode.Object);
                int boostedBits = BitConverter.SingleToInt32Bits(nativeSpeed * scale);
                if (distance == 1f)
                {
                    Eq(0x4019999A, boostedBits, "1.6f * 1.5f stored as float32");
                    Eq(false, (double)nativeSpeed * scale == BitConverter.Int32BitsToSingle(boostedBits),
                        "extended-precision product differs from the stored value");
                }

                foreach (var modeAfterUpdate in new[] { Mover.GoalMode.Object, Mover.GoalMode.Off })
                {
                    for (int frame = 0; frame < 100; frame++)
                    {
                        mover.goalMode = Mover.GoalMode.Object;
                        var state = default(DL.MoverBoost);
                        DL.BeforeMoverUpdate(ref state, mover);
                        Eq(true, state.Applied, "boost applied");
                        Eq(scale, state.Scale, "follower scale");
                        Eq(boostedBits, BitConverter.SingleToInt32Bits(mover._goalSpeed), "boosted mover goal bits");
                        Eq(boostedBits, BitConverter.SingleToInt32Bits(mover._moveSpeed), "boosted mover speed bits");
                        Eq(boostedBits, BitConverter.SingleToInt32Bits(state.BoostedGoalSpeed), "captured goal bits");
                        Eq(boostedBits, BitConverter.SingleToInt32Bits(state.BoostedMoveSpeed), "captured movement bits");

                        mover.goalMode = modeAfterUpdate;
                        DL.RestoreMoverBoost(state, mover);
                        Eq(nativeBits, BitConverter.SingleToInt32Bits(mover._goalSpeed), "restored goal bits");
                        Eq(nativeBits, BitConverter.SingleToInt32Bits(mover._moveSpeed), "restored movement bits");
                    }
                }
            }
        });

        Test("Deadlands rejects nonfinite speeds and overflowing boosts before writing either field", () =>
        {
            var mover = NewMovingFollower()._mover;
            mover._goalObject.transform.position = new Vector3(1f, 0f, 0f);

            foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, float.MaxValue })
            {
                foreach (var (goal, movement) in new[] { (invalid, 1.6f), (1.6f, invalid) })
                {
                    mover._goalSpeed = goal;
                    mover._moveSpeed = movement;
                    var state = default(DL.MoverBoost);
                    DL.BeforeMoverUpdate(ref state, mover);
                    Eq(false, state.Applied, "no boost scope");
                    Eq(BitConverter.SingleToInt32Bits(goal), BitConverter.SingleToInt32Bits(mover._goalSpeed), "goal untouched");
                    Eq(BitConverter.SingleToInt32Bits(movement), BitConverter.SingleToInt32Bits(mover._moveSpeed), "movement untouched");
                }
            }
        });

        Test("Deadlands near follower skips the boost scope and other movements keep full scale", () =>
        {
            var archer = NewMovingFollower();
            var mover = archer._mover;
            var state = default(DL.MoverBoost);
            DL.BeforeMoverUpdate(ref state, mover);
            Eq(false, state.Applied, "within 0.25 has no scope");
            Eq(2f, mover._goalSpeed, "untouched goal speed");
            Eq(4f, mover._moveSpeed, "untouched movement speed");

            var knight = archer._knight;
            DL.Register(knight);
            knight._mover.goalMode = Mover.GoalMode.Object;
            knight._mover._goalObject = archer.gameObject;
            DL.BeforeMoverUpdate(ref state, knight._mover);
            Eq(DL.MoveScale, state.Scale, "knight always receives full boost");
            DL.RestoreMoverBoost(state, knight._mover);

            mover._goalSpeed = 0f;
            DL.BeforeMoverUpdate(ref state, mover);
            Eq(DL.MoveScale, state.Scale, "nonpositive goal speed keeps full boost");
            DL.RestoreMoverBoost(state, mover);
            mover._goalSpeed = 2f;
            mover._goalObject = null;
            DL.BeforeMoverUpdate(ref state, mover);
            Eq(DL.MoveScale, state.Scale, "missing target keeps full boost");
            DL.RestoreMoverBoost(state, mover);
        });

        Test("Deadlands follower movement scope allocates no managed memory after warmup", () =>
        {
            var archer = NewMovingFollower();
            var mover = archer._mover;
            mover._goalObject.transform.position = new Vector3(0.5f, 0f, 0f);
            static void UpdateScope(Mover mover)
            {
                var state = default(DL.MoverBoost);
                DL.BeforeMoverUpdate(ref state, mover);
                DL.RestoreMoverBoost(state, mover);
            }

            for (int i = 0; i < 100; i++) UpdateScope(mover);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) UpdateScope(mover);
            Eq(0L, GC.GetAllocatedBytesForCurrentThread() - before, "managed fixture scope allocation");
        });
    }

    private static Archer NewMovingFollower()
    {
        var archer = Follower(NewKnight(1));
        var mover = archer._mover;
        mover.goalMode = Mover.GoalMode.Object;
        mover._goalObject = archer._knight.gameObject;
        mover._goalOffsetMode = Mover.OffsetMode.Strict;
        DL.Register(archer);
        return archer;
    }

    private static (int Transitions, float Speed, float Gap, float MinScale) SimulateFollow(
        float leaderSpeed, float initialGap, bool usePatch)
    {
        var archer = NewMovingFollower();
        var mover = archer._mover;
        mover._goalSpeed = 1.6f;
        const float dt = 0.02f;
        float x = -initialGap, velocity = 0.96f, gap = initialGap, minScale = DL.MoveScale;
        int transitions = 0;
        bool wasRunning = false;
        for (int tick = 0; tick < 150; tick++)
        {
            float goalX = tick * dt * leaderSpeed;
            mover.transform.position = new Vector3(x, 0f, 0f);
            mover._goalObject.transform.position = new Vector3(goalX, 0f, 0f);
            var state = default(DL.MoverBoost);
            if (usePatch) DL.BeforeMoverUpdate(ref state, mover);
            float requestedSpeed = usePatch ? mover._goalSpeed : mover._goalSpeed * DL.MoveScale;
            minScale = Math.Min(minScale, state.Applied ? state.Scale : 1f);

            gap = goalX - x;
            float distance = MathF.Abs(gap);
            float desired = distance > 0.0625f
                ? MathF.CopySign(Mathf.Lerp(0.4f * requestedSpeed, requestedSpeed, Math.Min(distance, 1f)), gap)
                : 0f;
            // The dynamic predicate leaves velocity alone at zero request. Physics
            // advances the body with linear damping 1 on every tick.
            if (desired != 0f && velocity != desired) velocity = desired;
            bool running = MathF.Abs(velocity) > 1f;
            if (running != wasRunning) transitions++;
            wasRunning = running;
            velocity /= 1f + dt;
            x += velocity * dt;
            if (usePatch) DL.RestoreMoverBoost(state, mover);
        }
        DL.OnArcherDisabled(archer);
        return (transitions, velocity, gap, minScale);
    }
}
