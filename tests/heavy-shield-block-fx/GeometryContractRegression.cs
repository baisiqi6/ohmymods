using KingdomEnhancedMod;
using UnityEngine;

internal static class GeometryContractRegression
{
    internal static void Run(Action<bool, string> check)
    {
        var clock = new HeavyShieldGemPulse();
        check(!clock.TryStart(1d, false) && clock.TryStart(1d, true), "paused start rejected, first live hit accepted");
        check(clock.Observe(1.2d, true) && !clock.TryStart(1.21d, true), "cooldown keeps an existing pulse");
        check(!clock.Observe(1.15d, true) && !clock.IsActive, "clock rollback cancels");
        check(!clock.TryStart(1.16d, true) && !clock.TryStart(1.44d, true) && clock.TryStart(1.45d, true),
            "rollback preserves the original monotonic cooldown");
        check(!clock.Observe(1.46d, false) && !clock.IsActive && !clock.TryStart(1.47d, true),
            "pause cancels without reopening cooldown");
        check(!clock.TryStart(double.NaN, true) && !clock.TryStart(double.PositiveInfinity, true)
            && !clock.TryStart(-1d, true), "invalid clocks rejected");

        Managers.Inst.game.state = Game.State.Playing;
        Time.timeScale = 1f;
        int objects = GameObject.FxRoots.Count;
        var parent = new GameObject("mirrored-parent");
        parent.transform.position = new Vector3(3f, 5f, 2f);
        var go = new GameObject("shield-body");
        go.transform.SetParent(parent.transform, false);
        go.transform.localScale = new Vector3(.5f, 1f / 3f, 1f);
        go.layer = 7;
        var own = go.AddComponent<SpriteRenderer>();
        own.color = new Color(.3f, .5f, .8f, .25f);
        own.sortingLayerID = 11;
        own.sortingOrder = 23;

        double now = 100d;
        foreach (int parentSign in new[] { -1, 1 })
        foreach (bool flip in new[] { false, true })
        {
            parent.transform.localScale = new Vector3(parentSign * 2f, 3f, 1f);
            own.flipX = flip;
            int facing = parentSign * (flip ? -1 : 1);
            var fx = HeavyShieldBlockFx.TryCreate(own);
            Time.unscaledTimeAsDouble = now++;
            fx.OnBlock();
            fx.Sync(facing);
            var root = GameObject.FxRoots.Single(g => g.name == "KEM_PixelFx");
            var renderer = root.GetComponent<SpriteRenderer>();
            var position = renderer.transform.position;
            check(renderer.enabled && renderer.flipX == (facing < 0), "flipX follows world-facing");
            check(Near(position.x, 3f + facing * .22f) && Near(position.y, 5.36f) && Near(position.z, 2f),
                "shield anchor mirrors once under signed parent scale");
            check(renderer.sprite.pixelsPerUnit == 32f && Near(renderer.sprite.pivot.x, 10f)
                && Near(renderer.sprite.pivot.y, 16f), "shield strip keeps its authored pixel pivot and PPU");
            check(renderer.color == new Color(1f, 1f, 1f, .25f), "source contributes alpha without tinting the strip");
            check(renderer.sortingOrder == 24 && renderer.sortingLayerID == 11 && renderer.gameObject.layer == 7
                && ReferenceEquals(renderer.sharedMaterial, own.sharedMaterial), "shield inherits source look");
            check(root.Components.Count == 1 && root.transform.Children.Count == 0, "one renderer with no child objects");
            fx.Dispose();
            check(!renderer.enabled && renderer.sprite == null, "dispose returns the slot");
        }
        check(GameObject.FxRoots.Count == objects + 1, "geometry cases reuse one lazy renderer");

        var ground = new Vector3(8f, 2f, 4f);
        HeavyShieldBlockFx.PlayBashWave(own, ground, -1);
        var wave = GameObject.FxRoots.Single(g => g.name == "KEM_PixelFx").GetComponent<SpriteRenderer>();
        check(wave.enabled && wave.sprite.texture.width == 336 && wave.sprite.texture.height == 28
            && wave.sprite.rect.width == 56 && Near(wave.sprite.pivot.y, 3f), "bash uses its six-frame ground strip");
        check(wave.flipX && Near(wave.transform.position.x, 7.65f) && Near(wave.transform.position.y, ground.y)
            && Near(wave.transform.position.z, ground.z), "bash starts at ground height facing left");
        check(wave.sortingOrder == 24 && wave.sortingLayerID == 11 && wave.gameObject.layer == 7
            && ReferenceEquals(wave.sharedMaterial, own.sharedMaterial), "bash inherits source look");
        PixelFxPlayer.TickChannel(PixelFxChannel.Shield, .05f);
        check(wave.sprite.rect.x == 56f, "bash progresses to F1");
        PixelFxPlayer.TickChannel(PixelFxChannel.Shield, .32f);
        check(!wave.enabled && wave.sprite == null, "bash expires");
    }

    private static bool Near(float left, float right) => MathF.Abs(left - right) < .0001f;
}
