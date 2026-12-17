// Minimal typed boundary doubles for compiling the actual android/PatchDivine_StaffCooldown.cs,
// android/MobilePlayerMenu.cs, android/MobilePlayerConfig.cs and the real HoldBridges logger
// bridge into this host scenario project. Shapes mirror only what those files consume:
//   - Il2Cpp.ItemOfPower / Il2Cpp.HermesStaff: one shared native cooldown slot per object, so a
//     TryCast proxy models Il2CppInterop's "same native object, new managed wrapper" identity
//     (the patch writes through the cast result; the test observes the source object). TryCast
//     matches on the simulated native class type, never managed `is`.
//   - The nested HermesStaff._StartAbilityRoutine_d__17 state machine with the audited
//     __1__state / __4__this properties; __4__this can be made to throw so a test can prove the
//     state gate is read before the owner.
//   - `_itemCooldown` counts getters/setters and can fail before/after the store, so the
//     prefix/cleanup failure and exception-identity boundaries can be exercised without
//     claiming anything about real proxy lifetimes.
//   - MobileModPanel records Step rows and their tap callbacks from the real Player menu.
//   - ProbeTicker carries the real FloatLayout read by HoldBridges.
// These doubles never reimplement the Prefix/End or Cycle algorithm and are not native evidence.
using System;
using System.Collections.Generic;

namespace Il2Cpp
{
    internal sealed class ItemCooldownSlot
    {
        internal float Value = 1f;
        internal int GetterCalls;
        internal int SetterCalls;
        internal bool ThrowOnGetter;
        internal Exception GetterException;
        internal readonly HashSet<int> FailBeforeWrite = new HashSet<int>();
        internal readonly HashSet<int> FailAfterWrite = new HashSet<int>();
    }

    internal class ItemOfPower
    {
        // Simulated native object storage: every cast proxy of the same native object shares it.
        internal ItemCooldownSlot Slot = new ItemCooldownSlot();

        // Simulated native class identity (TryCast reads the native class in Il2CppInterop).
        internal Type NativeType = typeof(ItemOfPower);
        internal int TryCastCalls;
        internal bool ThrowOnTryCast;

        internal void Seed(float value) => Slot.Value = value;
        internal float Raw => Slot.Value;
        internal int GetterCalls => Slot.GetterCalls;
        internal int SetterCalls => Slot.SetterCalls;
        internal bool ThrowOnGetter { get => Slot.ThrowOnGetter; set => Slot.ThrowOnGetter = value; }
        internal Exception GetterException { get => Slot.GetterException; set => Slot.GetterException = value; }
        internal HashSet<int> FailBeforeWrite => Slot.FailBeforeWrite;
        internal HashSet<int> FailAfterWrite => Slot.FailAfterWrite;

        internal float _itemCooldown
        {
            get
            {
                Slot.GetterCalls++;
                if (Slot.ThrowOnGetter) throw Slot.GetterException ?? new InvalidOperationException("stub item cooldown getter failure");
                return Slot.Value;
            }
            set
            {
                Slot.SetterCalls++;
                if (Slot.FailBeforeWrite.Contains(Slot.SetterCalls)) throw new InvalidOperationException("stub item cooldown setter failure before write");
                Slot.Value = value;
                if (Slot.FailAfterWrite.Contains(Slot.SetterCalls)) throw new InvalidOperationException("stub item cooldown setter failure after write");
            }
        }

        internal T TryCast<T>() where T : ItemOfPower
        {
            TryCastCalls++;
            if (ThrowOnTryCast) throw new InvalidOperationException("stub TryCast failure");
            if (NativeType != typeof(T)) return null;
            var proxy = (T)Activator.CreateInstance(typeof(T));
            proxy.Slot = Slot; // the cast wrapper shares the same native object
            proxy.NativeType = NativeType;
            return proxy;
        }
    }

    internal class HermesStaff : ItemOfPower
    {
        // Shape of the compiler-generated state machine the MoveNext prefix patches. The state
        // and owner getters count accesses and can throw, so a test can prove the config
        // short-circuit never touches them.
        internal sealed class _StartAbilityRoutine_d__17
        {
            internal bool ThrowOnStateGet;
            internal bool ThrowOnOwnerGet;
            internal int StateReads;
            internal int OwnerReads;
            private int state;
            private HermesStaff owner;

            internal int __1__state
            {
                get
                {
                    StateReads++;
                    if (ThrowOnStateGet) throw new InvalidOperationException("stub state machine state read failure");
                    return state;
                }
                set => state = value;
            }

            internal HermesStaff __4__this
            {
                get
                {
                    OwnerReads++;
                    if (ThrowOnOwnerGet) throw new InvalidOperationException("stub state machine owner read failure");
                    return owner;
                }
                set => owner = value;
            }
        }
    }
}

namespace KingdomEnhancedMod
{
    internal static class PatchWorld_HermesShadeFallback
    {
        internal static string Label { get; set; } = "一键补齐";
        internal static int RefillCalls { get; private set; }

        internal static string GetPurseRefillLabel() => Label;

        internal static void RefillPurseShades() => RefillCalls++;
    }

    internal static class WorldConfigProfiles
    {
        internal const int GreeceBiome = 5;
        internal const int EgyptBiome = 6;
        internal static int ActiveBiome { get; set; } = -1;
        internal static bool IsGreeceActive => ActiveBiome == GreeceBiome;
        internal static bool IsGreeceOnlyBlocked => ActiveBiome >= 0 && !IsGreeceActive;
        internal static bool IsEgyptOnlyBlocked => ActiveBiome >= 0 && ActiveBiome != EgyptBiome;
        internal static bool IsEgyptOrGreeceOnlyBlocked => IsGreeceOnlyBlocked && IsEgyptOnlyBlocked;
    }
}

namespace OhMyMods.AndroidProbe
{
    internal sealed class MobileModPanel
    {
        internal const string GreeceOnlyBadge = "仅希腊可用";
        internal const string EgyptOnlyBadge = "仅埃及可用";
        internal const string EgyptOrGreeceOnlyBadge = "仅埃及/希腊可用";

        internal readonly List<(string Title, string Value, string Help, Action Tap, bool Blocked, string Badge)> Steps = new();
        internal readonly List<(string Title, bool Blocked, string Badge)> Toggles = new();
        internal readonly List<(string Title, bool Blocked, string Badge)> Quantities = new();

        internal void Step(string title, string value, string help, Action tap,
            bool blocked = false, string blockedBadge = GreeceOnlyBadge)
            => Steps.Add((title, blocked ? blockedBadge : value, help, blocked ? null : tap, blocked, blockedBadge));

        internal void Toggle(string title, bool value, string help, Action tap,
            bool blocked = false, string blockedBadge = GreeceOnlyBadge)
            => Toggles.Add((title, blocked, blockedBadge));

        internal void Quantity(string title, int value, string help, Action decrement, Action increment,
            bool blocked = false, string blockedBadge = GreeceOnlyBadge)
            => Quantities.Add((title, blocked, blockedBadge));
    }

    internal static class ProbeTicker
    {
        internal static readonly FloatLayout Layout = new FloatLayout();
    }
}

namespace MelonLoader
{
    internal static class MelonDebug
    {
        internal static void Msg(string message) { }
    }
}
