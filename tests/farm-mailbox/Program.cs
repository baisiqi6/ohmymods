using KingdomEnhancedMod;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void Near(float expected, float actual, string message)
    => Check(MathF.Abs(expected - actual) <= 0.001f, $"{message}: expected {expected}, got {actual}");

for (int level = 0; level <= 3; level++)
{
    Check(FarmMailboxPolicy.IsEligibleFarmhouse(level, false) == (level >= 2), $"farm level {level}");
    Check(FarmMailboxPolicy.IsEligibleFarmhouse(level, true), $"stable at level {level}");
}
var styles = new int[3];
for (int x = -300; x <= 300; x += 20)
{
    int style = FarmMailboxPolicy.SelectStyleIndex(x, 0f);
    Check(style == FarmMailboxPolicy.SelectStyleIndex(x - 0.02f, 0.01f)
        && style == FarmMailboxPolicy.SelectStyleIndex(x + 0.02f, -0.01f), "style drift");
    styles[style]++;
}
Check(styles.All(count => count >= 6), "all three styles distributed across farms");
Near(-7.4f, FarmMailboxPolicy.ComputeMailboxX(-10f, 0f), "east-facing mailbox");
Near(7.4f, FarmMailboxPolicy.ComputeMailboxX(10f, 0f), "west-facing mailbox");
Near(0f, FarmMailboxPolicy.ComputeMailboxX(float.NaN, 0f), "invalid farmhouse");
Near(8f, FarmMailboxPolicy.ComputeRoundTripSeconds(float.PositiveInfinity), "invalid distance");
Near(8f, FarmMailboxPolicy.ComputeRoundTripSeconds(-1f), "negative distance");
Near(13f, FarmMailboxPolicy.ComputeRoundTripSeconds(70f), "middle distance");
Near(18f, FarmMailboxPolicy.ComputeRoundTripSeconds(140f), "maximum distance");
Near(18f, FarmMailboxPolicy.ComputeRoundTripSeconds(300f), "clamped distance");
float previousTrip = 0f;
for (int distance = 0; distance <= 150; distance++)
{
    float trip = FarmMailboxPolicy.ComputeRoundTripSeconds(distance);
    float cooldown = FarmMailboxPolicy.ComputeAwayCooldownSeconds(distance);
    Check(trip >= previousTrip && trip >= 8f && trip <= 18f && cooldown >= 2.5f, "trip bounds");
    Near(trip, cooldown + FarmMailboxPolicy.OutboundDurationSeconds + FarmMailboxPolicy.ReturnDurationSeconds,
        "flight time included in round trip");
    previousTrip = trip;
}
int previousCoins = 0;
for (int coins = -1; coins <= 2000; coins++)
{
    int visual = FarmMailboxPolicy.VisualCoinCount(coins);
    Check(coins < 8 ? visual == Math.Max(0, coins) : visual >= 8 && visual <= 16, "visual coin bounds");
    Check(visual >= previousCoins, "visual coin monotonicity");
    previousCoins = visual;
}
Check(FarmMailboxPolicy.VisualCoinCount(int.MaxValue) == 16, "visual pool cap");
for (int flags = 0; flags < 32; flags++)
foreach (FarmMailboxPhase phase in Enum.GetValues<FarmMailboxPhase>())
for (int coins = 0; coins <= 4; coins++)
{
    bool enabled = (flags & 1) != 0;
    bool offline = (flags & 2) != 0;
    bool playing = (flags & 4) != 0;
    bool saving = (flags & 8) != 0;
    bool banker = (flags & 16) != 0;
    Check(FarmMailboxPolicy.CanStartDeposit(enabled, offline, playing, saving, banker, phase, coins)
        == (flags == 23 && phase == FarmMailboxPhase.IdleReady && coins >= 3), "deposit gate");
}
Check(FarmMailboxPolicy.CanRefundPostageToWallet(10, 8, 6), "refund fits alongside gems");
Check(!FarmMailboxPolicy.CanRefundPostageToWallet(10, 9, 6), "refund cannot be partially clamped");
Check(!FarmMailboxPolicy.CanRefundPostageToWallet(10, 10, 10), "full purse returns floating coins");
Check(!FarmMailboxPolicy.CanRefundPostageToWallet(int.MaxValue, int.MaxValue, int.MaxValue),
    "refund capacity arithmetic cannot overflow");

var receipt = new FarmMailboxPaymentReceipt();
Check(!receipt.Consume(1, true, 2), "unarmed receipt");
Check(receipt.TryArm(1) && !receipt.TryArm(2), "split-screen payer ownership");
Check(!receipt.Consume(1, false, 2) && !receipt.Consume(2, true, 2) && !receipt.Consume(1, true, 1),
    "receipt requires same payer, completion and exact postage");
Check(receipt.Consume(1, true, 2) && receipt.WasConsumedBy(1) && !receipt.Consume(1, true, 2)
    && !receipt.TryArm(1), "one completion per receipt");
receipt.Reset();
Check(receipt.TryArm(2) && receipt.Consume(2, true, 2), "receipt reusable");

var actions = new (FarmPigeonAction Action, int Start, int Count, (int Frame, float Duration)[] Beats)[]
{
    (FarmPigeonAction.Idle, 0, 6, new[] { (0, 0.85f), (1, 0.45f), (0, 0.65f), (2, 0.10f), (3, 0.60f), (4, 0.38f), (5, 0.32f), (0, 0.50f) }),
    (FarmPigeonAction.Walk, 6, 8, new[] { (6, 0.085f), (7, 0.11f), (8, 0.125f), (9, 0.08f), (10, 0.085f), (11, 0.11f), (12, 0.125f), (13, 0.08f) }),
    (FarmPigeonAction.Peck, 14, 6, new[] { (14, 0.10f), (15, 0.075f), (16, 0.08f), (17, 0.075f), (16, 0.09f), (15, 0.075f), (16, 0.11f), (18, 0.24f), (19, 0.30f) }),
    (FarmPigeonAction.Flutter, 20, 6, new[] { (20, 0.18f), (21, 0.08f), (22, 0.10f), (23, 0.09f), (21, 0.075f), (22, 0.10f), (23, 0.09f), (21, 0.09f), (23, 0.11f), (24, 0.18f), (25, 0.28f) }),
    (FarmPigeonAction.Sunbathe, 26, 6, Array.Empty<(int, float)>()),
    (FarmPigeonAction.FlyEmpty, 32, 6, new[] { (32, 0.07f), (33, 0.065f), (34, 0.07f), (35, 0.085f), (36, 0.105f), (37, 0.08f) }),
    (FarmPigeonAction.FlyLoaded, 38, 6, new[] { (38, 0.08f), (39, 0.075f), (40, 0.08f), (41, 0.095f), (42, 0.115f), (43, 0.09f) }),
};
foreach (var (action, start, count, beats) in actions)
{
    foreach (float invalid in new[] { float.NaN, float.NegativeInfinity, float.PositiveInfinity, -1f })
    {
        Check(FarmMailboxPolicy.ResolvePigeonFrame(action, invalid, 4f) == start, "invalid elapsed");
        Check(FarmMailboxPolicy.ResolvePigeonFrame(action, 1f, invalid) == start, "invalid duration");
    }
    if (beats.Length == 0) continue;
    float period = 0f;
    foreach (var (_, dur) in beats) period += dur;
    float cursor = 0f;
    var seenFrames = new HashSet<int>();
    foreach (var (expectedFrame, dur) in beats)
    {
        float middle = cursor + dur * 0.5f;
        Check(FarmMailboxPolicy.ResolvePigeonFrame(action, middle, period * 3f) == expectedFrame,
            $"authored beat {action}@{middle:F3}");
        Check(FarmMailboxPolicy.ResolvePigeonFrame(action, middle + period, period * 3f) == expectedFrame,
            $"animation cycles {action}@{middle + period:F3}");
        seenFrames.Add(expectedFrame);
        cursor += dur;
    }
    Check(seenFrames.Count == count, $"all {count} keyframes visited for {action}");
    int largeFrame = FarmMailboxPolicy.ResolvePigeonFrame(action, float.MaxValue, float.MaxValue);
    Check(largeFrame >= start && largeFrame < start + count, "large elapsed stays within action");
    Check(FarmMailboxPolicy.ResolvePigeonFrame(action, period + 5f, period) == beats[^1].Frame, "finite pose holds last beat");
}
Check(FarmMailboxPolicy.ResolvePigeonFrame(FarmPigeonAction.FlyEmpty,
    FarmMailboxPolicy.EmptyFlightCycle, FarmMailboxPolicy.EmptyFlightCycle) == 37, "EmptyFlightCycle holds final beat");
Check(FarmMailboxPolicy.ResolvePigeonFrame(FarmPigeonAction.Flutter,
    FarmMailboxPolicy.FlutterCycle, FarmMailboxPolicy.FlutterCycle) == 25, "FlutterCycle holds final beat");
Check(FarmMailboxPolicy.ResolvePigeonFrame(FarmPigeonAction.Peck,
    FarmMailboxPolicy.PeckCycle, FarmMailboxPolicy.PeckCycle) == 19, "PeckCycle holds final beat");
Check(FarmMailboxPolicy.ResolvePigeonFrame(FarmPigeonAction.Idle,
    FarmMailboxPolicy.IdleCycle, FarmMailboxPolicy.IdleCycle) == 0, "IdleCycle holds final beat");
int Sun(float elapsed) => FarmMailboxPolicy.ResolvePigeonFrame(FarmPigeonAction.Sunbathe, elapsed, 6f);
Check(Sun(0.10f) == 26 && Sun(0.35f) == 27, "sunbathe sit and settle");
Check(Sun(0.70f) == 28 && Sun(1.40f) == 29 && Sun(2.10f) == 28 && Sun(2.80f) == 29
    && Sun(3.50f) == 30 && Sun(4.00f) == 31 && Sun(4.70f) == 28, "sunbathe slow non-uniform breathing cycles");
Check(Sun(5.81f) >= 28 && Sun(5.83f) == 26 && Sun(6f) == 26, "sunbathe standing transition");

var actor = new FarmMailboxActorState(10f, 2f, 123u);
var activities = new HashSet<PigeonGroundActivity>();
for (int i = 0; i < 24000; i++)
{
    activities.Add(actor.GroundActivity);
    float x = actor.PigeonX;
    actor.Tick(0.025f);
    Check(actor.Phase == FarmMailboxPhase.IdleReady && actor.IsAcceptingPayment && actor.MailboxVisualState == 0,
        "daily activities remain open");
    Check(MathF.Abs(actor.PigeonX - 10f) <= FarmMailboxPolicy.GroundRoamHalfWidth + 0.001f, "roaming bounds");
    if (actor.GroundActivity == PigeonGroundActivity.Walk)
    {
        Near(2f, actor.PigeonY, "walk stays on the ground");
        Check(MathF.Abs(actor.PigeonX - x) <= 0.016f, "constant walking speed");
    }
}
Check(activities.SetEquals(Enum.GetValues<PigeonGroundActivity>()), "all daily activities appear");
float recallX = actor.PigeonX;
float recallY = actor.PigeonY;
Check(actor.BeginDelivery(10f, 2f, -60f) && !actor.BeginDelivery(10f, 2f, -60f), "begin one delivery");
Near(recallX, actor.PigeonX, "recall preserves initial x");
Near(recallY, actor.PigeonY, "recall preserves initial y");
Check(actor.Phase == FarmMailboxPhase.RecallToBox && actor.MailboxVisualState == 1, "recall raises flag");
var snapshot = (actor.Phase, actor.PigeonX, actor.PigeonY, actor.PigeonFrame, actor.PigeonAlpha);
foreach (float dt in new[] { 0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
{
    actor.Tick(dt);
    Check(snapshot == (actor.Phase, actor.PigeonX, actor.PigeonY, actor.PigeonFrame, actor.PigeonAlpha), "frozen tick");
}
actor.Tick(0.2f);
Check(actor.PigeonFrame is >= 32 and <= 37, "recall wingbeat");
actor.Tick(0.221f);
float perch = 2f + FarmMailboxPolicy.MailboxPerchOffsetY;
Near(perch, actor.PigeonY, "transfer perch");
Check(actor.Phase == FarmMailboxPhase.Transferring && actor.PigeonFrame is >= 20 and <= 25, "transfer flutter");
actor.Tick(0.7f);
Check(actor.Phase == FarmMailboxPhase.Transferring && actor.PigeonFrame is >= 0 and <= 5, "transfer anticipation");
actor.Tick(0.2f);
Check(actor.Phase == FarmMailboxPhase.OutboundFlight && !actor.FacingRight
    && actor.PigeonFrame is >= 38 and <= 43 && actor.MailboxVisualState == 1, "loaded flight toward camp");
actor.Tick(1.2f);
Check(actor.Phase == FarmMailboxPhase.OutboundFlight && actor.PigeonAlpha is > 0f and < 1f, "outbound fade");
actor.Tick(0.15f);
Check(actor.Phase == FarmMailboxPhase.AwayCooldown && actor.MailboxVisualState == 2
    && !actor.PigeonVisible && !actor.IsAcceptingPayment && actor.PigeonAlpha == 0f, "away lock");
actor.Tick(FarmMailboxPolicy.ComputeAwayCooldownSeconds(70f) + 0.1f);
Check(actor.Phase == FarmMailboxPhase.ReturningFlight && actor.FacingRight
    && actor.PigeonFrame is >= 32 and <= 37 && actor.PigeonAlpha is > 0f and < 1f
    && !actor.IsAcceptingPayment && actor.MailboxVisualState == 2, "return fade and lock");
actor.Tick(1.15f);
Check(actor.Phase == FarmMailboxPhase.IdleReady && actor.GroundActivity == PigeonGroundActivity.PerchIdle
    && actor.MailboxVisualState == 0 && actor.IsAcceptingPayment && actor.PigeonAlpha == 1f, "landing unlocks");
Near(10f, actor.PigeonX, "landing x");
Near(perch, actor.PigeonY, "landing y");
actor.Tick(1.36f);
Near(2f, actor.PigeonY, "post-delivery hop down");
Check(actor.BeginDelivery(10f, 2f, 150f), "repeat deposit");
actor.Tick(FarmMailboxPolicy.RecallDurationSeconds + FarmMailboxPolicy.TransferDurationSeconds + 17.98f);
Check(actor.Phase == FarmMailboxPhase.ReturningFlight && !actor.FacingRight, "large tick carries across phases");
actor.Tick(0.03f);
Check(actor.IsAcceptingPayment, "max round trip ends at 18 seconds");
actor.Tick(float.MaxValue);
Check(actor.IsAcceptingPayment && actor.PigeonFrame is >= 0 and <= 43, "large ground tick stays bounded");

Console.WriteLine("PASS farm mailbox policy, payment receipt, 44-frame animation and delivery lifecycle");
