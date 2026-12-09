using System;
using System.Collections.Generic;

namespace HarmonyLib
{
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
    internal sealed class HarmonyPatch : Attribute
    {
        public HarmonyPatch(Type type, string methodName, Type[] argumentTypes = null)
        {
            DeclaringType = type;
            MethodName = methodName;
            ArgumentTypes = argumentTypes ?? Type.EmptyTypes;
        }

        internal Type DeclaringType { get; }
        internal string MethodName { get; }
        internal Type[] ArgumentTypes { get; }
    }

    internal sealed class HarmonyPrefix : Attribute { }
    internal sealed class HarmonyPostfix : Attribute { }
}

namespace UnityEngine
{
    internal class Object
    {
        private static readonly Dictionary<int, WeakReference<Object>> Instances = new();
        private static int _nextInstanceId;

        internal Object()
        {
            InstanceId = ++_nextInstanceId;
            Pointer = (IntPtr)InstanceId;
            Instances.Add(InstanceId, new WeakReference<Object>(this));
        }

        internal int InstanceId { get; }
        internal IntPtr Pointer { get; set; }
        internal bool Destroyed { get; set; }
        internal int GetInstanceID() => InstanceId;

        internal static Object FindObjectFromInstanceID(int id)
            => Instances.TryGetValue(id, out var reference) && reference.TryGetTarget(out var instance)
                && !instance.Destroyed ? instance : null;

        public static bool operator ==(Object left, Object right)
        {
            if (left is null) return right is null || right.Destroyed;
            if (right is null) return left.Destroyed;
            return ReferenceEquals(left, right);
        }

        public static bool operator !=(Object left, Object right) => !(left == right);
        public override bool Equals(object other) => ReferenceEquals(this, other);
        public override int GetHashCode() => InstanceId;
    }

    internal class Component : Object { }
    internal class GameObject : Object { }

    internal sealed class BoxCollider2D : Component
    {
        internal (float x, float y) size { get; set; }
    }
}

internal sealed class Managers : UnityEngine.Object
{
    internal static Managers Inst { get; set; }
    internal static bool InstExists => Inst != null;
    internal Level level { get; set; }
    internal World world { get; set; }
    internal Game game { get; set; }
}

internal sealed class World : UnityEngine.Object
{
    internal static UnityEngine.BoxCollider2D GroundCollider { get; set; }
    internal static float WorldBoundsMargin { get; set; }
    internal Sided<float> worldBounds { get; set; }
}

internal sealed class Sided<T>
{
    internal T left { get; set; }
    internal T right { get; set; }
}

internal sealed class Level : UnityEngine.Object
{
    internal UnityEngine.BoxCollider2D GroundCollider { get; set; }
}

internal sealed class Game : UnityEngine.Object
{
    internal LevelConfig currentLevelConfig { get; set; }
}

internal sealed class LevelConfig : UnityEngine.Object
{
    internal float minLevelWidth { get; set; }
}

internal sealed class DifficultyData
{
    internal enum DifficultyLevel { Normal, Hard }
    internal int levelSizeAddition { get; set; }
}

internal sealed class BiomeHolder
{
    internal static BiomeHolder Inst { get; set; }
    internal bool ThrowOnRead { get; set; }
    private readonly Dictionary<DifficultyData.DifficultyLevel, DifficultyData> _levels = new();
    internal Dictionary<DifficultyData.DifficultyLevel, DifficultyData> difficultyLevels
        => ThrowOnRead ? throw new InvalidOperationException("Missing difficulty table") : _levels;
}

internal sealed class CampaignSaveData
{
    internal static CampaignSaveData current { get; set; }
    internal DifficultyData.DifficultyLevel difficultyLevel { get; set; }
}

internal static class NetworkBigBoss
{
    internal static bool HasWorldAuth { get; set; }
}

internal static class ProgramDirector
{
    internal static bool IsClient { get; set; }
}

internal sealed class SpeedField(float initial)
{
    private float _value = initial;
    internal int Writes { get; private set; }
    internal int FailuresBeforeWrite { get; set; }
    internal int FailuresAfterWrite { get; set; }
    internal int FailBeforeWriteNumber { get; set; }

    internal float Value
    {
        get => _value;
        set
        {
            Writes++;
            if (Writes == FailBeforeWriteNumber)
                throw new InvalidOperationException("Injected failure on selected write");
            if (FailuresBeforeWrite > 0)
            {
                FailuresBeforeWrite--;
                throw new InvalidOperationException("Injected failure before speed write");
            }
            _value = value;
            if (FailuresAfterWrite > 0)
            {
                FailuresAfterWrite--;
                throw new InvalidOperationException("Injected failure after speed write");
            }
        }
    }
}

internal sealed class Mover : UnityEngine.Component
{
    internal enum GoalMode { Off, Position, Object }
    internal GoalMode goalMode { get; set; }
    internal SpeedField Goal { get; } = new(0f);
    internal SpeedField Move { get; } = new(0f);
    internal float _goalSpeed { get => Goal.Value; set => Goal.Value = value; }
    internal float _moveSpeed { get => Move.Value; set => Move.Value = value; }
    internal float _goalOffset { get; set; }
    internal object _goalObject { get; set; }
}

internal sealed class Merchant : UnityEngine.Component
{
    internal SpeedField Walk { get; } = new(0.75f);
    internal float walkSpeed
    {
        get => Destroyed ? throw new InvalidOperationException("Destroyed Merchant") : Walk.Value;
        set
        {
            if (Destroyed) throw new InvalidOperationException("Destroyed Merchant");
            Walk.Value = value;
        }
    }

    internal Mover _mover { get; set; } = new();
    internal Mule _mule { get; set; }
    internal float supplyTimeInHours { get; set; } = 2.0f;

    private void OnEnable() { }
    private void Update() { }
    private void OnDisable() { }
    private void OnDestroy() { }
}

internal sealed class Mule : UnityEngine.Component
{
    internal SpeedField Walk { get; } = new(0.80f);
    internal float walkSpeed { get => Walk.Value; set => Walk.Value = value; }
    internal Mover _mover { get; set; } = new();
    internal float followDistance { get; set; } = 0.65f;
    internal object _muleRaft { get; set; } = new();
    internal float X { get; private set; }

    internal void Follow(Merchant merchant)
    {
        _mover.goalMode = Mover.GoalMode.Object;
        _mover._goalObject = merchant;
        _mover._goalOffset = followDistance;
        _mover._goalSpeed = walkSpeed;
    }

    internal void Follow(UnityEngine.GameObject other) => _mover._goalObject = other;
    internal void TPMuleOnPositionUpdate(float x) => X = x;
    private void OnDisable() { }
}

namespace KingdomEnhancedMod
{
    internal sealed class ConfigEntry<T>(T value)
    {
        internal T Value { get; set; } = value;
    }

    internal static class ModConfig
    {
        internal static ConfigEntry<bool> Enabled { get; } = new(true);
        internal static ConfigEntry<float> MapSizeMultiplier { get; } = new(1f);
    }

    internal sealed class KingdomEnhancedPlugin
    {
        internal static KingdomEnhancedPlugin Instance { get; } = new();
        internal TestLogger LogSource { get; } = new();
    }

    internal sealed class TestLogger
    {
        internal int InfoCount { get; private set; }
        internal int WarningCount { get; private set; }
        internal void LogInfo(object message) => InfoCount++;
        internal void LogWarning(object message) => WarningCount++;
    }
}
