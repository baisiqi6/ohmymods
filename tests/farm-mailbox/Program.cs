using KingdomEnhancedMod;
using System.Text.RegularExpressions;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void Near(float expected, float actual, string message)
    => Check(MathF.Abs(expected - actual) <= 0.001f, $"{message}: expected {expected}, got {actual}");

static string ReadSource(string path)
{
    var directory = new DirectoryInfo(AppContext.BaseDirectory);
    while (directory != null && !File.Exists(Path.Combine(directory.FullName, path)))
        directory = directory.Parent;
    return File.ReadAllText(Path.Combine((directory ?? throw new FileNotFoundException(path)).FullName, path));
}

Check(!FarmMailboxPolicy.IsAlbatrossStyle(0)
    && FarmMailboxPolicy.IsAlbatrossStyle(1) && FarmMailboxPolicy.IsAlbatrossStyle(2), "mailbox species by style");
Near(1.35f, FarmMailboxPolicy.SanitizeScaleY(1.35f), "valid scale preserved");
foreach (float invalid in new[] { 0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
    Near(1f, FarmMailboxPolicy.SanitizeScaleY(invalid), "invalid scale falls back to unit Y");
string mailboxRuntime = ReadSource("il2cpp/FarmMailboxRuntime.cs");
string scaleRuntime = ReadSource("il2cpp/RoleScaleRuntime.cs");
Check(!mailboxRuntime.Contains("CoinCourierGround.TryProbe"), "mailbox must not use the courier's highest collider hit");
Check(!Regex.IsMatch(mailboxRuntime, @":\s*position\.y\b"), "mailbox must not fall back to farmhouse Y");
Check(!Regex.IsMatch(mailboxRuntime, @"SetAppearance\([^;]+,\s*[12]\s*\)"), "mailbox must not raise sprite sorting orders");
Check(Regex.IsMatch(mailboxRuntime, @"SetAppearance\(slot\.BoxRenderer,\s*reference,\s*FarmMailboxGrounding\.BoxSortingOrderOffset\)")
    && Regex.IsMatch(mailboxRuntime, @"SetAppearance\(slot\.PigeonRenderer,\s*slot\.BoxRenderer,\s*FarmMailboxGrounding\.PigeonSortingOrderOffset\)"),
    "box and bird inherit the reference sorting order");
Check(mailboxRuntime.Contains("FarmMailboxGrounding.TryResolveGroundY(")
    && mailboxRuntime.Contains("FarmMailboxGrounding.TryResolveLayerDepths(")
    && mailboxRuntime.Contains("slot.Anchor.z + FarmMailboxGrounding.PigeonDepthOffset"),
    "mailbox runtime uses validated ground and layer depths, including when moving the bird");
Check(Regex.IsMatch(mailboxRuntime, @"!slot\.Retiring && !slot\.Retired && Live\(slot\.Root\)\s*&& FarmMailboxPolicy\.IsAlbatrossStyle\(slot\.Style\) == albatross"),
    "count only live non-retiring slots of the requested species");
Check(scaleRuntime.Contains("CountLiveSpecies(albatross: false)") && scaleRuntime.Contains("CountLiveSpecies(albatross: true)"),
    "both species count routes are registered");
Check(scaleRuntime.Contains("FarmMailboxPolicy.IsAlbatrossStyle(style) ? FarmAlbatrossKey : FarmPigeonKey"),
    "mailbox scale provider routes by species");
Check(Regex.IsMatch(mailboxRuntime, @"slot\.Actor\.Tick\(dt\);\s*Render\(slot\);\s*\}\s*else SyncScale\(slot\);"),
    "pause syncs scale without advancing the actor");
Check(Regex.IsMatch(mailboxRuntime, @"private static void Render\(MailboxSlot slot\)\s*\{\s*SyncScale\(slot\);"),
    "render syncs scale at creation and before visibility early-out");
Check(Regex.IsMatch(mailboxRuntime, @"if \(slot\.LastScaleY == scaleY\) return;[\s\S]*?new Vector3\(1f, scaleY, 1f\)[\s\S]*?TransformSetLocalScale\(slot\.PigeonTransform, scale\)[\s\S]*?slot\.LastScaleY = scaleY;"),
    "only changed Y triggers one bird transform write");
Console.WriteLine("PASS mailbox pigeon/albatross routing, live-count guards and paused scale sync");

static void CheckGroundBounds(bool expected, string scenario, bool hasCollider = true, bool enabled = true,
    bool activeInHierarchy = true, bool sameScene = true, bool isTrigger = false, bool axisAligned = true,
    float x = 10f, float minX = 0f, float maxX = 20f, float minY = -1f, float maxY = 0.875f,
    float expectedY = 0.875f)
{
    bool resolved = FarmMailboxGrounding.TryResolveGroundY(hasCollider, enabled, activeInHierarchy, sameScene,
        isTrigger, axisAligned, x, minX, maxX, minY, maxY, out float y);
    Check(resolved == expected && y == (expected ? expectedY : 0f), $"ground bounds: {scenario}");
}

CheckGroundBounds(true, "exact 0.875 ground top without a visual offset");
CheckGroundBounds(true, "inclusive left edge", x: 0f);
CheckGroundBounds(true, "inclusive right edge", x: 20f);
CheckGroundBounds(true, "follows the collider top instead of hardcoding a height", maxY: 1.25f, expectedY: 1.25f);
CheckGroundBounds(false, "missing collider", hasCollider: false);
CheckGroundBounds(false, "disabled collider", enabled: false);
CheckGroundBounds(false, "inactive collider", activeInHierarchy: false);
CheckGroundBounds(false, "collider from another scene", sameScene: false);
CheckGroundBounds(false, "trigger collider", isTrigger: true);
CheckGroundBounds(false, "rotated collider", axisAligned: false);
CheckGroundBounds(false, "zero width", minX: 10f, maxX: 10f);
CheckGroundBounds(false, "inverted X bounds", minX: 11f, maxX: 9f);
CheckGroundBounds(false, "zero height", minY: 0.875f);
CheckGroundBounds(false, "inverted Y bounds", minY: 1f);
CheckGroundBounds(false, "left of collider", x: -0.01f);
CheckGroundBounds(false, "right of collider", x: 20.01f);
foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
{
    CheckGroundBounds(false, $"non-finite x ({invalid})", x: invalid);
    CheckGroundBounds(false, $"non-finite minX ({invalid})", minX: invalid);
    CheckGroundBounds(false, $"non-finite maxX ({invalid})", maxX: invalid);
    CheckGroundBounds(false, $"non-finite minY ({invalid})", minY: invalid);
    CheckGroundBounds(false, $"non-finite maxY ({invalid})", maxY: invalid);
    Check(!FarmMailboxGrounding.TryResolveLayerDepths(invalid, out float boxZ, out float birdZ)
        && boxZ == 0f && birdZ == 0f, $"non-finite layer depth ({invalid}) is rejected");
}
Check(FarmMailboxGrounding.PigeonDepthOffset == -0.002f
    && FarmMailboxGrounding.BoxSortingOrderOffset == 0 && FarmMailboxGrounding.PigeonSortingOrderOffset == 0,
    "bird depth and inherited sorting order offsets");
foreach (float layerZ in new[] { 0f, 1.25f, -2f })
{
    Check(FarmMailboxGrounding.TryResolveLayerDepths(layerZ, out float boxZ, out float birdZ)
        && boxZ == layerZ && birdZ == layerZ - 0.002f
        && layerZ - 0.01f < birdZ && birdZ < boxZ && boxZ < layerZ + 0.01f,
        $"layer {layerZ}: grass in front of bird, mailbox and tiles");
}
Console.WriteLine("PASS exact collider-top grounding, invalid ground rejection and grass/mailbox depth ordering");

string mailboxVisuals = ReadSource("il2cpp/FarmMailboxVisuals.cs");
Check(Regex.IsMatch(mailboxVisuals, @"Sprite\.Create\(texture,\s*rect,\s*new Vector2\(0\.5f,\s*0f\),\s*PixelsPerUnit"),
    "mailbox and pigeon sprites anchor at bottom center (pivot y = 0) so Y scale preserves foot line");
Check(!mailboxVisuals.Contains("CoinSprite") && !mailboxVisuals.Contains("Shader.Find")
    && !Regex.IsMatch(mailboxVisuals, @"new Texture2D\(\s*10\s*,"),
    "mailbox defers coin sprite and material selection to the shared visual");
Check(mailboxVisuals.Contains("CoinFlightSeconds = 0.34f")
    && mailboxVisuals.Contains("anchor + new Vector3(0f, 0.62f, 0f)")
    && mailboxVisuals.Contains("coin.Age = -FarmMailboxPolicy.RecallDurationSeconds - launched * CoinInterval")
    && Regex.IsMatch(mailboxVisuals, @"if \(coin\.Age >= 0f\)\s*\{\s*if \(!coin\.Started\)\s*\{\s*coin\.Started = NativeCoinFlightVisual\.BeginNode"),
    "mailbox keeps the coin inactive until the first flight frame after the bird returns");
Console.WriteLine("PASS mailbox native coin visual, delayed launch and bottom-pivot flight parameters");
Check(FarmMailboxPolicy.MailboxPerchOffsetY == 35f / 32f, "perch keeps the authored height above the mailbox foot");
static void CheckGroundAndPerchAnchor(int style)
{
    const float mailboxX = 10f;
    foreach (float scaleY in new[] { 0.5f, 1f, 1.5f })
        Check(FarmMailboxPolicy.SanitizeScaleY(scaleY) == scaleY, $"style {style} preserves Y scale {scaleY}");
    Check(FarmMailboxGrounding.TryResolveGroundY(true, true, true, true, false, true,
        mailboxX, 0f, 20f, -1f, 0.875f, out float groundY) && groundY == 0.875f, "actor ground fixture");
    float perchY = groundY + FarmMailboxPolicy.MailboxPerchOffsetY;
    var actor = new FarmMailboxActorState(mailboxX, groundY, 123u, style);
    var unseen = new HashSet<PigeonGroundActivity>
    {
        PigeonGroundActivity.Idle, PigeonGroundActivity.Walk, PigeonGroundActivity.ForageStep,
        PigeonGroundActivity.Peck, PigeonGroundActivity.Sunbathe, PigeonGroundActivity.Preen,
        PigeonGroundActivity.Stretch, PigeonGroundActivity.PerchIdle,
    };
    for (int i = 0; i < 144000 && unseen.Count > 0; i++)
    {
        PigeonGroundActivity activity = actor.GroundActivity;
        if (activity is not (PigeonGroundActivity.HopToPerch or PigeonGroundActivity.HopToGround))
        {
            float expectedY = activity == PigeonGroundActivity.PerchIdle ? perchY : groundY;
            Check(actor.PigeonY == expectedY, $"style {style}, {activity}: expected Y {expectedY}, got {actor.PigeonY}");
            unseen.Remove(activity);
        }
        actor.Tick(0.025f);
    }
    Check(unseen.Count == 0, $"style {style}: untested activities {string.Join(", ", unseen)}");
}

for (int style = 0; style < FarmMailboxPolicy.StyleCount; style++)
    CheckGroundAndPerchAnchor(style);
Console.WriteLine("PASS styles 0/1/2 sanitize Y scale, keep bottom-pivot Y-only contract and preserve ground/perch anchor Y");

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

Check(FarmMailboxPolicy.PigeonFramesPerStyle == 54, "pigeon atlas has 54 frames per style");
Check(FarmMailboxPolicy.PigeonCellWidth == 56 && FarmMailboxPolicy.PigeonCellHeight == 40, "pigeon atlas cell size");
Near(5f, FarmMailboxPolicy.MinRestBufferSeconds, "minimum rest buffer");
Near(12f, FarmMailboxPolicy.MaxRestBufferSeconds, "maximum rest buffer");
Near(1.24f, FarmMailboxPolicy.PreenCycle, "preen cycle duration");
Near(1.53f, FarmMailboxPolicy.StretchCycle, "stretch cycle duration");

var actions = new (FarmPigeonAction Action, int Start, int Count, (int Frame, float Duration)[] Beats)[]
{
    (FarmPigeonAction.Idle, 0, 6, new[] { (0, 0.85f), (1, 0.45f), (0, 0.65f), (2, 0.10f), (3, 0.60f), (4, 0.38f), (5, 0.32f), (0, 0.50f) }),
    (FarmPigeonAction.Walk, 6, 8, new[] { (6, 0.085f), (7, 0.11f), (8, 0.125f), (9, 0.08f), (10, 0.085f), (11, 0.11f), (12, 0.125f), (13, 0.08f) }),
    (FarmPigeonAction.Peck, 14, 6, new[] { (14, 0.10f), (15, 0.075f), (16, 0.08f), (17, 0.075f), (16, 0.09f), (15, 0.075f), (16, 0.11f), (18, 0.24f), (19, 0.30f) }),
    (FarmPigeonAction.Flutter, 20, 6, new[] { (20, 0.18f), (21, 0.08f), (22, 0.10f), (23, 0.09f), (21, 0.075f), (22, 0.10f), (23, 0.09f), (21, 0.09f), (23, 0.11f), (24, 0.18f), (25, 0.28f) }),
    (FarmPigeonAction.Sunbathe, 26, 6, Array.Empty<(int, float)>()),
    (FarmPigeonAction.FlyEmpty, 32, 6, new[] { (32, 0.07f), (33, 0.065f), (34, 0.07f), (35, 0.085f), (36, 0.105f), (37, 0.08f) }),
    (FarmPigeonAction.FlyLoaded, 38, 6, new[] { (38, 0.08f), (39, 0.075f), (40, 0.08f), (41, 0.095f), (42, 0.115f), (43, 0.09f) }),
    (FarmPigeonAction.Preen, 44, 4, new[] { (44, 0.18f), (45, 0.13f), (46, 0.13f), (45, 0.13f),
        (46, 0.13f), (45, 0.13f), (44, 0.15f), (47, 0.26f) }),
    (FarmPigeonAction.Stretch, 48, 6, new[] { (48, 0.24f), (49, 0.15f), (50, 0.48f), (51, 0.09f),
        (52, 0.09f), (51, 0.08f), (52, 0.08f), (51, 0.10f), (53, 0.22f) }),
};
var albatrossBeats = new Dictionary<FarmPigeonAction, (int Frame, float Duration)[]>
{
    [FarmPigeonAction.Walk] = new[] { (6, 0.11f), (7, 0.13f), (8, 0.145f), (9, 0.10f),
        (10, 0.11f), (11, 0.13f), (12, 0.145f), (13, 0.10f) },
    [FarmPigeonAction.FlyEmpty] = new[] { (32, 0.08f), (33, 0.08f), (34, 0.09f), (35, 0.24f),
        (36, 0.24f), (35, 0.22f), (36, 0.21f), (37, 0.09f) },
    [FarmPigeonAction.FlyLoaded] = new[] { (38, 0.09f), (39, 0.085f), (40, 0.095f), (41, 0.26f),
        (42, 0.26f), (41, 0.24f), (42, 0.24f), (43, 0.10f) },
};
Check(actions.Length == 9 && actions.Select(a => a.Action).ToHashSet().SetEquals(Enum.GetValues<FarmPigeonAction>())
    && actions.SelectMany(a => Enumerable.Range(a.Start, a.Count)).SequenceEqual(Enumerable.Range(0, 54)),
    "nine action ranges cover all 54 atlas frames");
for (int style = 0; style < FarmMailboxPolicy.StyleCount; style++)
{
    bool albatross = style != 0;
    Check(FarmMailboxPolicy.IsAlbatrossStyle(style) == albatross, $"species for style {style}");
    foreach (var (action, start, count, pigeonBeats) in actions)
    {
        int Sample(float elapsed, float duration) => FarmMailboxPolicy.ResolvePigeonFrame(action, elapsed, duration, style);
        foreach (float invalid in new[] { float.NaN, float.NegativeInfinity, float.PositiveInfinity, -1f })
        {
            Check(Sample(invalid, 4f) == start, "invalid elapsed");
            Check(Sample(1f, invalid) == start, "invalid duration");
        }
        int largeFrame = Sample(float.MaxValue, float.MaxValue);
        Check(largeFrame >= start && largeFrame < start + count, "large elapsed stays within action");
        var beats = albatross && albatrossBeats.TryGetValue(action, out var alternate) ? alternate : pigeonBeats;
        if (beats.Length == 0) continue;
        float period = 0f;
        foreach (var (_, dur) in beats) period += dur;
        float cursor = 0f;
        var seenFrames = new HashSet<int>();
        foreach (var (expectedFrame, dur) in beats)
        {
            float middle = cursor + dur * 0.5f;
            Check(Sample(cursor + 0.001f, period * 3f) == expectedFrame
                && Sample(cursor + dur - 0.001f, period * 3f) == expectedFrame,
                $"authored beat style {style} {action}@{middle:F3}");
            Check(Sample(middle + period, period * 3f) == expectedFrame,
                $"animation cycles style {style} {action}@{middle + period:F3}");
            seenFrames.Add(expectedFrame);
            cursor += dur;
        }
        Check(seenFrames.SetEquals(Enumerable.Range(start, count)), $"all {count} keyframes visited for {action}");
        Check(Sample(period + 5f, period) == beats[^1].Frame, "finite pose holds last beat");

        if (action is FarmPigeonAction.FlyEmpty or FarmPigeonAction.FlyLoaded)
        {
            int glideSamples = 0;
            const int samples = 1000;
            for (int i = 0; i < samples; i++)
            {
                int frame = Sample((i + 0.5f) * period / samples, period);
                if (frame == start + 3 || frame == start + 4) glideSamples++;
            }
            Check(albatross ? glideSamples > 650 : glideSamples < 650,
                $"style {style} {action} glide share: {(float)glideSamples / samples:P1}");
        }
    }
    int Sun(float elapsed) => FarmMailboxPolicy.ResolvePigeonFrame(FarmPigeonAction.Sunbathe, elapsed, 6f, style);
    Check(Sun(0.10f) == 26 && Sun(0.35f) == 27, "sunbathe sit and settle");
    Check(Sun(0.70f) == 28 && Sun(1.40f) == 29 && Sun(2.10f) == 28 && Sun(2.80f) == 29
        && Sun(3.50f) == 30 && Sun(4.00f) == 31 && Sun(4.70f) == 28, "sunbathe slow non-uniform breathing cycles");
    Check(Sun(5.81f) >= 28 && Sun(5.83f) == 26 && Sun(6f) == 26, "sunbathe standing transition");
}
Check(FarmMailboxPolicy.ResolvePigeonFrame(FarmPigeonAction.Walk, 0.10f, 1f) == 7
    && FarmMailboxPolicy.ResolvePigeonFrame(FarmPigeonAction.Walk, 0.10f, 1f, 0) == 7
    && FarmMailboxPolicy.ResolvePigeonFrame(FarmPigeonAction.Walk, 0.10f, 1f, 1) == 6
    && FarmMailboxPolicy.ResolvePigeonFrame(FarmPigeonAction.Walk, 0.10f, 1f, 2) == 6, "species-specific walking beats");
Check(FarmMailboxPolicy.ResolvePigeonFrame(FarmPigeonAction.FlyEmpty,
    FarmMailboxPolicy.EmptyFlightCycle, FarmMailboxPolicy.EmptyFlightCycle) == 37, "EmptyFlightCycle holds final beat");
Check(FarmMailboxPolicy.ResolvePigeonFrame(FarmPigeonAction.Flutter,
    FarmMailboxPolicy.FlutterCycle, FarmMailboxPolicy.FlutterCycle) == 25, "FlutterCycle holds final beat");
Check(FarmMailboxPolicy.ResolvePigeonFrame(FarmPigeonAction.Peck,
    FarmMailboxPolicy.PeckCycle, FarmMailboxPolicy.PeckCycle) == 19, "PeckCycle holds final beat");
Check(FarmMailboxPolicy.ResolvePigeonFrame(FarmPigeonAction.Idle,
    FarmMailboxPolicy.IdleCycle, FarmMailboxPolicy.IdleCycle) == 0, "IdleCycle holds final beat");

static float CheckGroundActivities(int style, uint seed)
{
    const float dt = 0.025f;
    const int ticks = 144000;
    const float mailboxX = 10f, groundY = 2f;
    float speed = style == 0 ? 0.60f : 0.45f;
    float left = mailboxX - FarmMailboxPolicy.GroundRoamHalfWidth;
    float right = mailboxX + FarmMailboxPolicy.GroundRoamHalfWidth;
    var actor = new FarmMailboxActorState(mailboxX, groundY, seed, style);
    var activities = new HashSet<PigeonGroundActivity>();
    var forageLengths = new HashSet<int>();
    int restTicks = 0, activityTicks = 0, stepsInBout = 0, edgeTurns = 0;
    bool forcedIdle = false;
    float activityStartX = mailboxX;
    Check(actor.GroundActivity == PigeonGroundActivity.Idle, "spawn starts idle");
    for (int i = 0; i < ticks; i++)
    {
        PigeonGroundActivity previous = actor.GroundActivity;
        activities.Add(previous);
        if (previous is PigeonGroundActivity.Idle or PigeonGroundActivity.PerchIdle or PigeonGroundActivity.Sunbathe)
            restTicks++;
        float x = actor.PigeonX;
        bool facingRight = actor.FacingRight;
        actor.Tick(dt);
        PigeonGroundActivity current = actor.GroundActivity;
        Check(actor.Phase == FarmMailboxPhase.IdleReady && actor.IsAcceptingPayment && actor.MailboxVisualState == 0,
            "daily activities remain open");
        Check(MathF.Abs(actor.PigeonX - mailboxX) <= FarmMailboxPolicy.GroundRoamHalfWidth + 0.001f, "roaming bounds");
        Check(actor.PigeonFrame is >= 0 and < FarmMailboxPolicy.PigeonFramesPerStyle, "ground frame stays in atlas");
        Check(current switch
        {
            PigeonGroundActivity.Peck => actor.PigeonFrame is >= 14 and <= 19,
            PigeonGroundActivity.Preen => actor.PigeonFrame is >= 44 and <= 47,
            PigeonGroundActivity.Stretch => actor.PigeonFrame is >= 48 and <= 53,
            _ => true,
        }, "ground pose uses its activity timeline");
        if (current is PigeonGroundActivity.Walk or PigeonGroundActivity.ForageStep)
        {
            Check(actor.PigeonY == groundY, "walk stays on the ground");
            Check(actor.PigeonFrame is >= 6 and <= 13, "ground movement uses walking frames");
            Check(MathF.Abs(actor.PigeonX - x) <= 0.016f, "constant walking speed cap");
            if (previous == current)
            {
                float expected = (actor.FacingRight ? speed : -speed) * dt;
                Check(MathF.Abs(actor.PigeonX - x - expected) < 0.0001f, "species walking speed per tick");
            }
        }
        if (current == PigeonGroundActivity.ForageStep || previous == PigeonGroundActivity.ForageStep)
            Check(actor.PigeonY == groundY && actor.PigeonX >= left && actor.PigeonX <= right,
                "forage step remains on the ground inside the roam band");
        if (previous == current)
        {
            activityTicks++;
            continue;
        }

        float sampledDuration = activityTicks * dt;
        bool finishedActive = previous is PigeonGroundActivity.Walk or PigeonGroundActivity.Flutter
                or PigeonGroundActivity.Preen or PigeonGroundActivity.Stretch or PigeonGroundActivity.HopToGround
            || (previous == PigeonGroundActivity.Peck && current != PigeonGroundActivity.ForageStep);
        if (finishedActive) Check(current == PigeonGroundActivity.Idle, $"{previous} must end in idle, got {current}");
        if ((previous == PigeonGroundActivity.Idle && forcedIdle) || previous == PigeonGroundActivity.PerchIdle)
            Check(sampledDuration >= FarmMailboxPolicy.MinRestBufferSeconds - 0.06f
                && sampledDuration <= FarmMailboxPolicy.MaxRestBufferSeconds + 0.06f,
                $"style {style} {previous} rest duration: {sampledDuration:F3}s");
        if (previous == PigeonGroundActivity.HopToPerch)
            Check(current == PigeonGroundActivity.PerchIdle, "perch hop leads to rest");
        if (previous == PigeonGroundActivity.PerchIdle)
            Check(current == PigeonGroundActivity.HopToGround, "perch rest leads to hop down");
        if (previous == PigeonGroundActivity.Peck)
        {
            Check(MathF.Abs(sampledDuration - FarmMailboxPolicy.PeckCycle) < 2f * dt, "each peck lasts one cycle");
            if (current == PigeonGroundActivity.Idle)
            {
                Check(stepsInBout is 1 or 2, "every forage bout takes one or two steps");
                forageLengths.Add(stepsInBout);
                stepsInBout = 0;
            }
        }
        if (current == PigeonGroundActivity.ForageStep)
        {
            Check(previous == PigeonGroundActivity.Peck, "forage steps start after a peck");
            stepsInBout++;
            if ((facingRight ? right - x : x - left) < 0.20f)
            {
                Check(actor.FacingRight != facingRight, "forage turns away from the roam edge");
                edgeTurns++;
            }
        }
        if (previous == PigeonGroundActivity.ForageStep)
        {
            Check(current == PigeonGroundActivity.Peck && actor.PigeonFrame is >= 14 and <= 19,
                "forage step ends at the next peck");
            float distance = MathF.Abs(actor.PigeonX - activityStartX);
            Check(distance >= 0.24f - speed * dt - 0.001f && distance <= 0.48f + 0.001f,
                $"one short horizontal step, accounting for sampling gap: {distance:F3}");
        }
        forcedIdle = finishedActive;
        activityStartX = actor.PigeonX;
        activityTicks = 0;
    }
    Check(activities.Count == 11 && activities.SetEquals(Enum.GetValues<PigeonGroundActivity>()), "all daily activities appear");
    Check(forageLengths.Count == 2 && edgeTurns > 0, "both forage lengths and the edge turn were exercised");
    float restShare = (float)restTicks / ticks;
    Check(restShare is >= 0.70f and <= 0.82f, $"style {style} seed {seed} resting share: {restShare:P2}");
    return restShare;
}

static void CheckDeliveryLifecycle(int style)
{
    var actor = style == 0 ? new FarmMailboxActorState(10f, 2f, 123u) : new FarmMailboxActorState(10f, 2f, 123u, style);
    for (int i = 0; i < 24000; i++) actor.Tick(0.025f);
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
    Check(actor.IsAcceptingPayment && actor.PigeonFrame is >= 0 and <= 53, "large ground tick stays bounded");
}

static void CheckInterruptedForageDelivery(int style)
{
    const float dt = 0.005f;
    var actor = new FarmMailboxActorState(10f, 2f, 123u, style);
    // A fresh forage bout always overwrites the counter. Inspect it at recall entry to catch a missing reset.
    var pending = typeof(FarmMailboxActorState).GetField("_foragePecksRemaining",
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
    int PendingPecks() => (int)pending.GetValue(actor)!;
    for (int i = 0; i < 48000 && (actor.GroundActivity != PigeonGroundActivity.ForageStep || PendingPecks() == 0); i++)
        actor.Tick(dt);
    Check(actor.GroundActivity == PigeonGroundActivity.ForageStep && PendingPecks() > 0,
        "delivery interrupts a moving forage bout with a pending peck");
    Check(actor.BeginDelivery(10f, 2f, 80f) && PendingPecks() == 0, "recall clears pending forage immediately");

    var recallFrames = new HashSet<int>();
    var outboundFrames = new HashSet<int>();
    var returnFrames = new HashSet<int>();
    foreach (var (phase, frames) in new[] { (FarmMailboxPhase.RecallToBox, recallFrames),
        (FarmMailboxPhase.OutboundFlight, outboundFrames), (FarmMailboxPhase.ReturningFlight, returnFrames) })
    {
        int ticks = 0;
        while (actor.Phase != phase && !actor.IsAcceptingPayment && ticks++ < 4000) actor.Tick(dt);
        Check(actor.Phase == phase, $"style {style} reaches {phase} after forage interruption");
        int phaseSamples = 0, glideSamples = 0;
        while (actor.Phase == phase && ticks++ < 4000)
        {
            int frame = actor.PigeonFrame;
            frames.Add(frame);
            phaseSamples++;
            if (phase == FarmMailboxPhase.OutboundFlight ? frame is 41 or 42 : frame is 35 or 36)
                glideSamples++;
            actor.Tick(dt);
        }
        Check(actor.Phase != phase, $"style {style} finishes {phase}");
        if (phase != FarmMailboxPhase.RecallToBox)
        {
            float glideShare = (float)glideSamples / phaseSamples;
            Check(style == 0 ? glideShare < 0.65f : glideShare > 0.65f,
                $"style {style} {phase} uses its flight cadence: {glideShare:P1} gliding");
        }
    }
    Check(recallFrames.SetEquals(Enumerable.Range(32, 6)), "short recall hop sweeps every pigeon wingbeat frame");
    Check(outboundFrames.Contains(41) && outboundFrames.Contains(42), $"style {style} outbound glide frames");
    Check(returnFrames.Contains(35) && returnFrames.Contains(36), $"style {style} returning glide frames");
    Check(actor.IsAcceptingPayment && actor.GroundActivity == PigeonGroundActivity.PerchIdle && PendingPecks() == 0,
        "delivery lands without resuming the interrupted forage");
}

for (int style = 0; style < FarmMailboxPolicy.StyleCount; style++)
{
    float[] restShares = new[] { 123u, 456u, 789u }.Select(seed => CheckGroundActivities(style, seed)).ToArray();
    float meanRestShare = restShares.Average();
    Check(meanRestShare is >= 0.70f and <= 0.80f, $"style {style} aggregate resting share: {meanRestShare:P2}");
    CheckDeliveryLifecycle(style);
    CheckInterruptedForageDelivery(style);
    Console.WriteLine($"PASS style {style}: 11 ground activities, {restShares.Min():P1}–{restShares.Max():P1} (avg {meanRestShare:P1}) resting, delivery lifecycle");
}

Console.WriteLine("PASS farm mailbox policy, payment receipt, 54-frame animation and delivery lifecycle");
