using System;
using KingdomEnhancedMod;
using UnityEngine;

namespace HarmonyLib
{
    [AttributeUsage(AttributeTargets.Class)]
    internal sealed class HarmonyPatch(Type declaringType, string methodName) : Attribute
    {
        public Type DeclaringType { get; } = declaringType;
        public string MethodName { get; } = methodName;
    }

    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class HarmonyPrefix : Attribute { }

    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class HarmonyPostfix : Attribute { }

    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class HarmonyFinalizer : Attribute { }
}

namespace UnityEngine
{
    internal sealed class GameObject
    {
        public string name;
    }

    internal static class Mathf
    {
        public static int RoundToInt(float value) => (int)MathF.Round(value);
    }
}

namespace KingdomEnhancedMod
{
    internal sealed class ConfigEntry<T>(T value)
    {
        public T Value { get; set; } = value;
    }

    internal static class ModConfig
    {
        internal const int MaxNativeGemChestBonus = 10;
        public static ConfigEntry<bool> Enabled = new(true);
        public static ConfigEntry<int> NativeGemChestBonus = new(4);
    }

    internal sealed class KingdomEnhancedPlugin
    {
        public static KingdomEnhancedPlugin Instance { get; } = new();
        public TestLogger LogSource { get; } = new();

        internal sealed class TestLogger
        {
            public void LogWarning(object data) { }
        }
    }
}

internal static class NetworkBigBoss
{
    public static bool HasWorldAuth { get; set; } = true;
}

internal sealed class LevelConfig
{
    public float incomeMultiplier = 1f;
}

internal sealed class Game
{
    public LevelConfig currentLevelConfig = new();
}

internal sealed class Managers
{
    public static Managers Inst = new();
    public Game game = new();
}

internal enum CurrencyType { Coins, Gems }

internal sealed class Chest
{
    public CurrencyType currencyType;
    public int currencyAmount;
    public GameObject gameObject = new();
    public float activateSpawnWaitTime = 0.25f;
    public float spawnWaitTime = 0.1f;
    public bool? KeepPersisting { get; private set; }

    private void DontPersistInstance(bool keepPersisting) => KeepPersisting = keepPersisting;

    internal sealed class _SpillCurrency_d__26
    {
        public int __1__state;
        public Chest __4__this;
        public int _numToDrop_5__2;
        public bool ThrowOnState1BeforeConsume;
        public int DropCount { get; private set; }
        public bool APEmpty { get; private set; }
        public float WaitSeconds { get; private set; }

        public bool MoveNext() => MoveNext(true);

        internal bool MoveNext(bool runOriginal)
        {
            PatchEconomy_GemChestBonus.Prefix(this, out var state);
            Exception thrown = null;
            bool result = false;
            try
            {
                if (runOriginal) result = MoveNextNative();
                PatchEconomy_GemChestBonus.Postfix(this, runOriginal, state);
            }
            catch (Exception e)
            {
                thrown = e;
            }

            Exception final = PatchEconomy_GemChestBonus.Finalizer(thrown, state);
            if (final != null) throw final;
            return result;
        }

        private bool MoveNextNative()
        {
            int state = __1__state;
            __1__state = -1;

            switch (state)
            {
                case 0:
                    WaitSeconds = __4__this.activateSpawnWaitTime;
                    __1__state = 1;
                    return true;
                case 1:
                    if (ThrowOnState1BeforeConsume) throw new InvalidOperationException("injected native fault");
                    float incomeMultiplier = Managers.Inst.game.currentLevelConfig.incomeMultiplier;
                    _numToDrop_5__2 = Mathf.RoundToInt(__4__this.currencyAmount * incomeMultiplier);
                    __4__this.currencyAmount = 0;
                    __4__this.DontPersistInstance(false);
                    break;
                case 2:
                    break;
                default:
                    return false;
            }

            // The ARM64 loop decrements before checking and yields state 2 only if another drop remains.
            while (_numToDrop_5__2-- > 0)
            {
                DropCount++;
                if (_numToDrop_5__2 > 0)
                {
                    WaitSeconds = __4__this.spawnWaitTime;
                    __1__state = 2;
                    return true;
                }
                // 0xae08c4 jumps back to the decrement, then enters the fade in this call.
            }

            APEmpty = true;
            WaitSeconds = 10f;
            __1__state = 3;
            return true;
        }
    }
}
