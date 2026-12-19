using System;
using System.Collections.Generic;
using UnityEngine;

namespace HarmonyLib
{
    internal sealed class HarmonyPriorityAttribute : Attribute
    {
        internal HarmonyPriorityAttribute(int priority) { }
    }
    internal static class Priority
    {
        internal const int Last = 0;
        internal const int First = 800;
    }
}

namespace Il2CppInterop.Runtime
{
    internal static class DelegateSupport
    {
        internal static T ConvertDelegate<T>(Action managed)
            => (T)(object)new NetworkPostbox.DynAction(managed);
    }
}

namespace UnityEngine
{
    internal static class Time
    {
        internal static float unscaledTime { get; set; }
    }
}

internal sealed class Player : Component
{
    public int playerId { get; set; }
    public CRPCHeader parentHeaderRef { get; set; }
}

internal sealed class CRPCHeader
{
    public IntPtr Pointer { get; set; }
    public List<NetworkPostbox.DynAction> RemoteMethodList { get; } = new();
    public List<(int Slot, byte[] Bytes)> Sent { get; } = new();

    public bool RegisterComponents(GameObject owner) => true;
    public void Flush() => RemoteMethodList.Clear();
    public void CallMethodRemotely(int slot) => Sent.Add((slot, ByteBuffer.Written.ToArray()));
}

internal sealed class NetworkPostbox
{
    internal static NetworkPostbox Instance { get; set; }
    internal Dictionary<GameObject, CRPCHeader> Headers { get; } = new();
    internal CRPCHeader GetHeaderFromObject(GameObject owner, bool searchDynamic)
        => Headers.TryGetValue(owner, out var header) ? header : null;
    internal void RefreshStorage() { }

    internal sealed class DynAction
    {
        private static int _pointer;
        private readonly Action _managed;
        internal DynAction(Action managed) => _managed = managed;
        internal IntPtr Pointer { get; } = new(++_pointer);
        internal void Invoke() => _managed();
    }
}

internal static class NetworkBigBoss
{
    internal static bool IsOnline { get; set; }
    internal static bool HasClientCaughtUp { get; set; }
    internal static bool HasWorldAuth { get; set; }
    internal static bool IsClientPresent { get; set; }
}

internal static class ByteBuffer
{
    private static byte[] _read;
    private static int _index;
    internal static List<byte> Written { get; } = new();
    internal static int PollDataAvailableLength() => _read.Length - _index;
    internal static int PollIndex() => _index;
    internal static byte bufferAccess(int index) => _read[index];
    internal static byte ReadByte() => _read[_index++];
    internal static void PrepWriteBuffer() => Written.Clear();
    internal static void Write(byte value) => Written.Add(value);

    internal static void Feed(byte[] bytes, int index)
    {
        _read = bytes;
        _index = index;
    }
}

internal sealed class Kingdom
{
    internal Player playerOne { get; set; }
    internal Player playerTwo { get; set; }
}

internal sealed class Managers
{
    internal static Managers Inst { get; set; }
    internal Kingdom kingdom { get; set; }
    internal IntPtr Pointer => (IntPtr)19;
    internal World world { get; } = new();
    internal Game game { get; } = new();
    public void OnLevelLoaded() { }
    public void PrepareUnload() { }
}

internal sealed class BiomeHolder
{
    internal static BiomeHolder Inst { get; set; }
    internal int BiomeIndex { get; set; }
}

internal static class ProgramDirector
{
    internal static bool MainScene { get; set; }
    internal static bool IsClient { get; set; }
    internal static bool IsMainSceneActive() => MainScene;
}

internal sealed class PoolManager { public void Init() { } }
internal sealed class CampaignSaveData { public void ApplyToScene() { } }
internal sealed class Level { public void GenerateInternal() { } }
internal static class Wallet { internal static bool InfiniteMoney { get; set; } }

namespace KingdomEnhancedMod
{
    internal static class FrameWorldContext
    {
        internal static int Frame => -1;
        internal static int FrameCount => Il2CppFastRead.FrameCount();
        internal static Managers Managers => global::Managers.Inst;
        internal static World World => Managers?.world;
        internal static Game Game => Managers?.game;
        internal static int Biome => Il2CppFastRead.BiomeIndex();
        internal static bool IsMainSceneActive => ProgramDirector.MainScene;
    }

    internal static class Il2CppFastRead
    {
        internal static Managers ManagersInst() => Managers.Inst;
        internal static bool IsLive(object value) => value != null;
        internal static int FrameCount() => 0;
        internal static int ComponentSceneHandle(Managers value) => 1;
        internal static int BiomeIndex() => BiomeHolder.Inst?.BiomeIndex ?? -1;
        internal static bool IsMainSceneActive() => ProgramDirector.MainScene;
    }
}

internal sealed class World { internal IntPtr Pointer => (IntPtr)20; }
internal sealed class Game { internal IntPtr Pointer => (IntPtr)21; }
