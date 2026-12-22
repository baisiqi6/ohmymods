using KingdomEnhancedMod;
using UnityEngine;

namespace MusketeerRuntimeTests
{
    /// <summary>
    /// 池复用（评审 final-corrections #2）：同一 pointer+GoId 的 Archer 在 OnEnable 复用为新的火铳手 life 时，
    /// 旧 life 的 Fire/Reload/idle 相位与 native-hide 责任**绝不**跨 life——
    /// `MusketeerVisuals.BeforeReuse` 在回调里复位/退场、把销毁与失败重试留给 Sync。
    /// </summary>
    internal static class VisualTests
    {
        internal static void Run()
        {
            Case.Run("reuse resets the old Fire/Reload phase before the new life renders", ReuseResetsOldPhase);
            Case.Run("samurai visual falls back, switches atlas, and returns to the ordinary sprite", SamuraiAtlasSwitch);
            Case.Run("reuse then reapply shows a fresh idle frame (old phase does not carry)", ReuseThenReapply);
            Case.Run("reuse without a new career never leaves the native hidden", ReuseWithoutNewCareer);
            Case.Run("native-hide release failure keeps a receipt and retries on Sync", ReleaseFailureKeepsReceipt);
            Case.Run("own visual carries the shared 0.9 appearance scale (absolute; Z stays 1)", OwnVisualAppearanceScale);
            Case.Run("leisure Stand overlay yields immediately to shot, target, night and pause", LeisurePriority);
            Case.Run("renderer look follows the platform flipY contract without dropping other fields", RendererLookFlipYContract);
            Case.Run("an unconfirmed native hide write is not treated as success", HideWriteUnconfirmedIsNotSuccess);
        }

        private sealed class TestSamuraiAnimation : MusketeerVisuals.ISamuraiAnimation
        {
            private double _shot = double.NaN;
            public void SetMotion(MusketeerMotion motion, double now, double phase, double length, float delta) { }
            public void SetAiming(bool aiming, double now) { }
            public void NotifyShot(double now, double nextEligible) => _shot = now;
            public int FrameAt(double now)
                => double.IsNaN(_shot) ? 0 : System.Math.Clamp(2 + (int)((now - _shot) * 10d), 2, 27);
        }

        private static void SamuraiAtlasSwitch()
        {
            var archer = ArmedMusketeerWithVisuals(out var ordinary);
            var own = FindOwn(archer);
            bool samurai = true;
            MusketeerVisuals.IsSamuraiVisualUnitHook = _ => samurai;
            try
            {
                MusketeerVisuals.SetSamuraiAtlasForTests(null);
                Sync();
                Check.True(own.enabled && Index(own.sprite, ordinary) >= 0, "missing atlas preserves ordinary appearance");

                var sprites = new Sprite[28];
                for (int i = 0; i < sprites.Length; i++) sprites[i] = new Sprite();
                MusketeerVisuals.SetSamuraiAtlasForTests(sprites,
                    new(sprites, 1f, true, new Vector2(0.5f, 0.5f), () => new TestSamuraiAnimation()));
                Sync();
                Check.Equal(0, Index(own.sprite, sprites), "variant uses injected atlas");
                Check.Near(1f, own.transform.localScale.x, 1e-5f, "samurai art scale");
                Time.time = 1f;
                MusketeerVisuals.NotifyShot(archer, 3.6f);
                for (int i = 2; i < 28; i++)
                {
                    Time.time = 1f + (i - 2 + 0.5f) * 0.10f;
                    Sync();
                    Check.Equal(i, Index(own.sprite, sprites), "confirmed shot drives samurai atlas frames");
                }

                samurai = false;
                Sync();
                Check.True(own.enabled && Index(own.sprite, ordinary) >= 0, "released unit returns to ordinary atlas");
                Check.Near(MusketeerAtlas.AppearanceScale, own.transform.localScale.x, 1e-5f, "ordinary art scale restored");
            }
            finally
            {
                MusketeerVisuals.IsSamuraiVisualUnitHook = null;
                MusketeerVisuals.SetSamuraiAtlasForTests(null);
            }
        }

        private static void RendererLookFlipYContract()
        {
            Archer archer = ArmedMusketeerWithVisuals(out _);
            SpriteRenderer own = FindOwn(archer);
            SpriteRenderer native = archer._spriteRenderer;
            Check.True(own != null && native != null, "own and native renderers exist");
            native.sortingLayerID = 7;
            native.sortingOrder = -3;
            native.flipX = true;
            native.color = new Color { r = 0.25f, g = 0.5f, b = 0.75f, a = 0.8f };
            native.sharedMaterial = new Material();
            native.gameObject.layer = 9;
#if !ANDROID
            native.PropertyBlockColor = new Color { r = 0.1f, g = 0.2f, b = 0.3f, a = 0.4f };
#endif
            Sync();

#if !ANDROID
            native.flipY = true; Sync();
            Check.True(own.flipY, "positive native Y copied");
            native.flipY = false; Sync();
            Check.False(own.flipY, "negative native Y copied");
#endif
            bool fields = own.flipX
                && own.color.r == native.color.r && own.color.g == native.color.g
                && own.color.b == native.color.b && own.color.a == native.color.a
                && own.sortingLayerID == native.sortingLayerID && own.sortingOrder == native.sortingOrder
                && own.gameObject.layer == native.gameObject.layer
                && ReferenceEquals(own.sharedMaterial, native.sharedMaterial);
#if ANDROID
            // Android 2.4：flipY 与 Get/SetPropertyBlock 都无 ICall。本用例只证明其余字段仍完整复制、
            // 三个缺失成员一次也没被读取；PropertyBlock 的显式跳过与“只提示一次”由下面的
            // RendererContract.AssertAndroidIcallContract 统一断言（本用例还会再触发多次 Sync）。
            Check.True(SpriteRenderer.FlipYReads == 0 && SpriteRenderer.FlipYWrites == 0 && fields,
                "Android reads=" + SpriteRenderer.FlipYReads + " writes=" + SpriteRenderer.FlipYWrites
                + " color=" + (own.color.r == native.color.r && own.color.a == native.color.a)
                + " layer=" + (own.gameObject.layer == native.gameObject.layer)
                + " material=" + ReferenceEquals(own.sharedMaterial, native.sharedMaterial));
#else
            Check.True(fields
                && own.PropertyBlockColor.r == native.PropertyBlockColor.r
                && own.PropertyBlockColor.g == native.PropertyBlockColor.g
                && own.PropertyBlockColor.b == native.PropertyBlockColor.b
                && own.PropertyBlockColor.a == native.PropertyBlockColor.a,
                "non-Y renderer fields copied");
#endif
        }

        private static void HideWriteUnconfirmedIsNotSuccess()
        {
            Archer archer = ArmedMusketeerWithVisuals(out _);
            SpriteRenderer native = archer._spriteRenderer;
            Check.True(RendererContract.NativeHidden(native), "the first life hid the native renderer");

            MusketeerVisuals.Remove(archer);
            Check.False(RendererContract.NativeHidden(native), "remove returns the native renderer");

            MusketeerVisuals.Apply(archer);
            Check.True(MusketeerVisuals.HasVisual(archer), "re-applied visual exists");
            RendererContract.FailNextNativeWrite(native);   // 这一次隐藏写不会被引擎确认
            Sync();
            Check.False(RendererContract.NativeHidden(native),
                "unconfirmed hide write is not treated as success");
            SpriteRenderer own = FindOwn(archer);
            Check.True(own != null && !own.enabled, "own renderer stays hidden while the hide is unconfirmed");

            Sync();
            Check.True(RendererContract.NativeHidden(native), "next Sync retries and confirms the hide");
            Check.True(own.enabled, "own renderer becomes visible once the hide is confirmed");
        }

        private static void OwnVisualAppearanceScale()
        {
            Archer archer = ArmedMusketeerWithVisuals(out _);
            SpriteRenderer own = FindOwn(archer);
            Check.True(own != null, "own renderer exists");
            Transform ownRoot = own.transform;
            Check.Near(MusketeerAtlas.AppearanceScale, ownRoot.localScale.x, 1e-6d, "X = shared appearance scale");
            Check.Near(MusketeerAtlas.AppearanceScale, ownRoot.localScale.y, 1e-6d, "Y = shared appearance scale");
            Check.Near(1d, ownRoot.localScale.z, 1e-6d, "Z stays 1 (depth untouched)");
            Check.True(ReferenceEquals(ownRoot.parent, archer._spriteRenderer.transform),
                "still mounted under the native renderer (foot-pivot anchor)");
        }

        private static void LeisurePriority()
        {
            Archer archer = ArmedMusketeerWithVisuals(out Sprite[] baseSprites);
            SpriteRenderer own = FindOwn(archer);
            Managers.Inst.kingdom = new Kingdom { isDaytime = true };
            Managers.Inst.game = new Game { state = Game.State.Playing };
            archer._shootingTarget = null;
            SetNativeState(archer, "Stand", 0f, .5f); // Idleness=0: native phase frozen
            bool started = false;
            for (int i = 0; i < 210; i++)
            {
                Time.time += .1f; Time.deltaTime = .1f; Time.frameCount++;
                MusketeerVisuals.Sync();
                if (own.sprite?.Texture?.width == 56 * 4) { started = true; break; }
            }
            Check.True(started, "scaled leisure starts even with frozen native Stand phase");
            if (!started) return;
            Sprite frame = own.sprite;
            Time.timeScale = 0f;
            for (int i = 0; i < 5; i++) { Time.time += .1f; Time.frameCount++; MusketeerVisuals.Sync(); }
            Check.True(ReferenceEquals(frame, own.sprite), "timeScale pause freezes leisure");
            Time.timeScale = 1f;
            Managers.Inst.game.state = Game.State.Menu;
            for (int i = 0; i < 5; i++) { Time.time += .1f; Time.frameCount++; MusketeerVisuals.Sync(); }
            Check.True(ReferenceEquals(frame, own.sprite), "menu freezes leisure");
            Managers.Inst.game.state = Game.State.Playing;
            IslandSaveData.isSavingGame = true;
            for (int i = 0; i < 5; i++) { Time.time += .1f; Time.frameCount++; MusketeerVisuals.Sync(); }
            Check.True(ReferenceEquals(frame, own.sprite), "save freezes leisure");
            IslandSaveData.isSavingGame = false;
            MusketeerVisuals.NotifyShot(archer, Time.time + 2f);
            Check.True(ReferenceEquals(own.sprite, baseSprites[MusketeerAtlas.FireFirstFrame]),
                "same-frame confirmed shot removes leisure and shows Fire without another Sync");
            archer._shootingTarget = Fixture.NewEnemy(EnemyType.TrollWeak);
            for (int i = 0; i < 210; i++)
            {
                Time.time += .1f; Time.frameCount++; MusketeerVisuals.Sync();
            }
            Check.False(own.sprite?.Texture?.width == 56 * 4, "target and gun animation keep leisure off");
            archer._shootingTarget = null;
            Managers.Inst.kingdom.isDaytime = false;
            for (int i = 0; i < 210; i++) { Time.time += .1f; Time.frameCount++; MusketeerVisuals.Sync(); }
            Check.False(own.sprite?.Texture?.width == 56 * 4, "night keeps leisure off");
            MusketeerVisuals.Remove(archer);
            Check.False(RendererContract.NativeHidden(archer._spriteRenderer), "leisure removal returns native renderer");
        }

        private static void ReuseResetsOldPhase()
        {
            Archer archer = ArmedMusketeerWithVisuals(out Sprite[] sprites);
            SpriteRenderer own = FindOwn(archer);
            Check.True(own != null, "own renderer exists");
            SpriteRenderer native = archer._spriteRenderer;

            ShowFirePhase(archer, sprites, own);
            Check.True(RendererContract.NativeHidden(native), "the current life hides the native renderer");
            Check.True(own.enabled, "own renderer visible during Fire");

            // Reload 相位（真实时钟推进）
            Time.time = 0.5f;
            Sync();
            int reloadFrame = Index(own.sprite, sprites);
            Check.True(reloadFrame >= 40 && reloadFrame <= 51, "showing a Reload frame before reuse: " + reloadFrame);

            UnityEngine.Object.Destroyed.Clear();
            MusketeerRuntime.Archer_OnEnable_MusketeerPackage_Patch.Prefix(archer);   // 池复用（同一对象）

            Check.False(MusketeerVisuals.HasVisual(archer), "the old life visual is no longer the current life's");
            Check.False(RendererContract.NativeHidden(native), "native hide responsibility was released (CAS)");
            Check.False(own.enabled, "old own renderer is hidden immediately");
            Check.False(UnityEngine.Object.Destroyed.Contains(own.gameObject),
                "destruction is deferred out of the callback");

            Sync();
            Check.True(UnityEngine.Object.Destroyed.Contains(own.gameObject), "deferred destroy completes on Sync");
            Check.Equal(0, MusketeerVisuals.Count, "no visual until a life re-applies");
            Check.True(MusketeerRuntime.IsArmedMusketeer(archer),
                "a still-marked life keeps its combat package through the visual reuse");
        }

        private static void ReuseThenReapply()
        {
            Archer archer = ArmedMusketeerWithVisuals(out Sprite[] sprites);
            SpriteRenderer own = FindOwn(archer);
            ShowFirePhase(archer, sprites, own);
            Time.time = 0.5f;
            Sync();
            Check.True(Index(own.sprite, sprites) >= 40, "old life was in Reload");

            MusketeerRuntime.Archer_OnEnable_MusketeerPackage_Patch.Prefix(archer);
            Sync();
            Check.Equal(0, MusketeerVisuals.Count, "old visual fully retired");

            // 新 life：重新挂载（runtime 会通过 Tick/ReconcileApplied 调用同样的入口）
            MusketeerVisuals.Apply(archer);
            Check.True(MusketeerVisuals.HasVisual(archer), "new life gets a fresh visual");
            archer._shootingTarget = null;   // 新 life 尚未选目标 → 应是待机相位
            Time.time = 1.0f;
            SetNativeState(archer, "Stand", 0f, 0.5f);
            Sync();

            SpriteRenderer fresh = FindOwn(archer);
            Check.True(fresh != null && fresh != own, "a brand new own renderer serves the new life");
            int frame = Index(fresh.sprite, sprites);
            Check.True(frame >= 0 && frame <= 11, "fresh life shows an idle frame, not the old phase: " + frame);
            Check.True(RendererContract.NativeHidden(archer._spriteRenderer), "the new life hides the native again");
        }

        private static void ReuseWithoutNewCareer()
        {
            Archer archer = ArmedMusketeerWithVisuals(out Sprite[] sprites);
            SpriteRenderer own = FindOwn(archer);
            ShowFirePhase(archer, sprites, own);

            MusketeerIdentity.Units.Remove(archer);           // 池化后被别的职业复用
            MusketeerRuntime.Archer_OnEnable_MusketeerPackage_Patch.Prefix(archer);
            Check.False(RendererContract.NativeHidden(archer._spriteRenderer),
                "the old career never leaves the native renderer hidden");
            Check.False(MusketeerVisuals.HasVisual(archer), "no visual for a non-musketeer life");

            Sync();
            Check.True(UnityEngine.Object.Destroyed.Contains(own.gameObject), "old own renderer retired");
            Check.Equal(0, MusketeerVisuals.Count, "nothing re-applies for a non-musketeer");
        }

        private static void ReleaseFailureKeepsReceipt()
        {
            Archer archer = ArmedMusketeerWithVisuals(out Sprite[] sprites);
            SpriteRenderer own = FindOwn(archer);
            ShowFirePhase(archer, sprites, own);
            Check.True(RendererContract.NativeHidden(archer._spriteRenderer), "native hidden before reuse");

            RendererContract.FailNextNativeWrite(archer._spriteRenderer);   // 归还那一次写失败
            MusketeerRuntime.Archer_OnEnable_MusketeerPackage_Patch.Prefix(archer);
            Check.False(MusketeerVisuals.HasVisual(archer), "old life visual detached even though the release failed");
            Check.True(RendererContract.NativeHidden(archer._spriteRenderer), "native still hidden until the release succeeds");

            Sync();
            Check.False(RendererContract.NativeHidden(archer._spriteRenderer),
                "the retained receipt retried on Sync and released the native hide");
            Check.True(UnityEngine.Object.Destroyed.Contains(own.gameObject), "the root was still retired");
        }

        // ---------- helpers ----------

        private static Archer ArmedMusketeerWithVisuals(out Sprite[] sprites)
        {
            Fixture.Reset();
            Fixture.NewWorld();
            Fixture.InstallNativeArcherPrefab();
            sprites = new Sprite[MusketeerAtlas.FrameCount];
            for (int i = 0; i < sprites.Length; i++) sprites[i] = new Sprite();
            MusketeerVisuals.SetAtlasForTests(sprites);

            Archer archer = Fixture.ArmMusketeer();
            Time.frameCount++;
            MusketeerRuntime.Tick(); // visual reconciliation follows successful package setup
            Check.True(MusketeerVisuals.HasVisual(archer), "visual created for the armed musketeer");
            // 有合法地面目标 = 处于举枪姿态（与游戏里开火中的火铳手一致）。
            archer._shootingTarget = Fixture.NewEnemy(EnemyType.TrollWeak);
            SetNativeState(archer, "Stand", 0f, 0.5f);
            Sync();
            return archer;
        }

        /// <summary>真实射击事件 → Fire 相位（与 gameplay 同一条路径）。</summary>
        private static void ShowFirePhase(Archer archer, Sprite[] sprites, SpriteRenderer own)
        {
            Time.time = 0.05f;
            MusketeerVisuals.NotifyShot(archer, 4.3333333f);
            Sync();
            int frame = Index(own.sprite, sprites);
            Check.True(frame >= 36 && frame <= 39, "showing a Fire frame after the confirmed shot: " + frame);
        }

        private static void SetNativeState(Archer archer, string stateName, float normalizedTime, float length)
        {
            archer._animator.State = new AnimatorStateInfo
            {
                shortNameHash = Animator.StringToHash(stateName),
                normalizedTime = normalizedTime,
                length = length,
            };
        }

        private static void Sync()
        {
            Time.frameCount++;
            Time.deltaTime = 0.05f;
            MusketeerVisuals.Sync();
        }

        private static SpriteRenderer FindOwn(Archer archer)
        {
            Transform native = archer._spriteRenderer.transform;
            for (int i = 0; i < native.Children.Count; i++)
            {
                Transform child = native.Children[i];
                if (child == null || child.gameObject == null) continue;
                SpriteRenderer renderer = child.gameObject.GetComponent<SpriteRenderer>();
                if (renderer != null) return renderer;
            }
            return null;
        }

        private static int Index(Sprite sprite, Sprite[] sprites)
            => sprite == null ? -1 : System.Array.IndexOf(sprites, sprite);
    }
}
