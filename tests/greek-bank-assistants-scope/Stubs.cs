// Stubs.cs — fake game / interop / config surface for the Greek bank-scope regression.
//
// These types exist only so the UNMODIFIED production files can be compiled and driven
// deterministically. They model observable native behavior at the boundary the bank code
// uses (identity, liveness, layer/scene membership, PlayerPrefs, pool registration,
// claim/policy mutation counters) and never the algorithm under test.
//
// Deliberate models:
// - UnityEngine.Object implements Unity's fake-null: a destroyed wrapper compares equal
//   to null, and a "null" comparison against a live object is false.
// - GameObject captures the current Sim scene handle at construction, like Unity's
//   scene binding; moving to another world means creating objects under a new handle.
// - Object.Destroy invokes DestroyListener (a test hook standing in for Unity calling
//   OnDestroy) before the wrapper dies, so Harmony prefix behavior can be observed.
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;
#if ANDROID
using CoatsinkFixture = Il2CppCoatsink.Common;
#else
using CoatsinkFixture = Coatsink.Common;
#endif
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Il2CppInterop.Runtime
{
    // Marker namespace so production `using Il2CppInterop.Runtime;` resolves.
}

namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    public class Il2CppArrayBase<T> : IEnumerable<T>
    {
        private readonly T[] _items;

        public Il2CppArrayBase(int length) { _items = new T[length]; }
        public Il2CppArrayBase(T[] items) { _items = items ?? new T[0]; }

        public int Length => _items.Length;
        public int Count => _items.Length;
        public T this[int index] { get => _items[index]; set => _items[index] = value; }
        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_items).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();
    }

    public class Il2CppReferenceArray<T> : Il2CppArrayBase<T> where T : class
    {
        public Il2CppReferenceArray(int length) : base(length) { }
        public Il2CppReferenceArray(T[] items) : base(items) { }
    }
}

namespace Il2CppInterop.Runtime.Injection
{
    public static class ClassInjector
    {
        public static readonly HashSet<Type> Registered = new HashSet<Type>();
        public static bool IsTypeRegisteredInIl2Cpp(Type type) => Registered.Contains(type);
        public static void RegisterTypeInIl2Cpp(Type type) => Registered.Add(type);
    }
}

namespace HarmonyLib
{
    public static class Priority { public const int Last = 800; }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
    public class HarmonyPatch : Attribute
    {
        public HarmonyPatch() { }
        public HarmonyPatch(Type type) { }
        public HarmonyPatch(Type type, string method) { }
        public HarmonyPatch(Type type, string method, Type[] argumentTypes) { }
    }

    [AttributeUsage(AttributeTargets.Method)] public class HarmonyPrefix : Attribute { }
    [AttributeUsage(AttributeTargets.Method)] public class HarmonyPostfix : Attribute { }
    [AttributeUsage(AttributeTargets.Method)] public class HarmonyFinalizer : Attribute { }
    [AttributeUsage(AttributeTargets.Method)] public class HarmonyPriority : Attribute
    { public HarmonyPriority(int priority) { } }
}

#if ANDROID
namespace Il2CppCoatsink.Common
#else
namespace Coatsink.Common
#endif
{
    // Marker namespace so production `using Coatsink.Common;` (PC) /
    // `using Il2CppCoatsink.Common;` (ANDROID) resolves to the same fixture types.
    /// <summary>原生保存回执位（与真实 2.4 位值一致）：Save|Failure = 0x88。</summary>
    [Flags]
    public enum SaveLoadResult
    {
        Save = 8,
        Delete = 16,
        Cancelled = 32,
        Success = 64,
        Failure = 128,
    }

    /// <summary>协程 Return&lt;T&gt; 按值槽的最小形状（_Save_d__89.@return）。</summary>
    public static class Routine
    {
        public sealed class Return<T>
        {
            public T value;
        }
    }
}

namespace BepInEx.Configuration
{
    public class ConfigEntry<T>
    {
        public T Value;
        public ConfigEntry() { }
        public ConfigEntry(T value) { Value = value; }
    }
}

namespace UnityEngine
{
    public enum HideFlags { None = 0, HideAndDontSave = 61 }
    public enum RigidbodyType2D { Dynamic, Kinematic, Static }
    [Flags] public enum RigidbodyConstraints2D { None = 0, FreezeRotation = 4 }
    public enum AnimatorUpdateMode { Normal, AnimatePhysics, UnscaledTime }
    public enum AnimatorCullingMode { AlwaysAnimate, CullUpdateTransforms, CullCompletely }

    public struct Vector2
    {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
    }

    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 zero => new Vector3(0f, 0f, 0f);
        public static Vector3 one => new Vector3(1f, 1f, 1f);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new Vector3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new Vector3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator *(Vector3 a, float scale) => new Vector3(a.x * scale, a.y * scale, a.z * scale);
        public float this[int index]
        {
            get => index == 0 ? x : index == 1 ? y : z;
            set { if (index == 0) x = value; else if (index == 1) y = value; else z = value; }
        }
        public static float Distance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dy = a.y - b.y, dz = a.z - b.z;
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
        public static Vector3 MoveTowards(Vector3 current, Vector3 target, float maxDelta)
        {
            Vector3 delta = target - current;
            float distance = Distance(current, target);
            if (distance <= maxDelta || distance == 0f) return target;
            return current + delta * (maxDelta / distance);
        }
    }

    public struct Quaternion { public static Quaternion identity => default; }

    public struct Color
    {
        public float r, g, b, a;
        public Color(float r, float g, float b, float a = 1f) { this.r = r; this.g = g; this.b = b; this.a = a; }
        public static Color white => new Color(1f, 1f, 1f, 1f);
    }

    public struct Scene
    {
        public int handle;
        public bool valid;
        public bool IsValid() => valid;
    }

    public static class Mathf
    {
        public static int Min(int a, int b) => a < b ? a : b;
        public static int Max(int a, int b) => a > b ? a : b;
        public static float Min(float a, float b) => a < b ? a : b;
        public static float Max(float a, float b) => a > b ? a : b;
        public static float Abs(float value) => Math.Abs(value);
        public static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
        public static float Clamp(float value, float min, float max) => value < min ? min : value > max ? max : value;
        public static float MoveTowards(float current, float target, float maxDelta)
        {
            if (Math.Abs(target - current) <= maxDelta) return target;
            return current + Math.Sign(target - current) * maxDelta;
        }
        public static float Sign(float value) => value >= 0f ? 1f : -1f;
        public static bool Approximately(float a, float b) => Math.Abs(a - b) < 1e-6f;
    }

    public static class Time
    {
        public static float time;
        public static float deltaTime;
        public static float unscaledTime;
        public static float timeScale = 1f;
        public static int frameCount;
    }

    public static class Random
    {
        public static float Range(float min, float max) => (min + max) * 0.5f;
    }

    public static class PlayerPrefs
    {
        public static readonly Dictionary<string, int> Ints = new Dictionary<string, int>();
        public static readonly List<string> SetKeys = new List<string>();
        public static int HasKeyCalls, GetIntCalls, SetIntCalls, SaveCalls;

        public static bool HasKey(string key) { HasKeyCalls++; return Ints.ContainsKey(key); }
        public static int GetInt(string key) { GetIntCalls++; return Ints.TryGetValue(key, out int value) ? value : 0; }
        public static void SetInt(string key, int value) { SetIntCalls++; SetKeys.Add(key); Ints[key] = value; }
        public static void Save() { SaveCalls++; }
        public static void ResetAll()
        {
            Ints.Clear(); SetKeys.Clear();
            HasKeyCalls = GetIntCalls = SetIntCalls = SaveCalls = 0;
        }
    }

    public class Object
    {
        private static int _nextId;
        private static long _nextPointer;
        internal static readonly List<Object> All = new List<Object>();

        public readonly int Id;
        public IntPtr Pointer;
        public bool Alive = true;
        public string name = "";

        // Unity 的 hideFlags 属于 UnityEngine.Object（GameObject 与组件共用同一属性）；
        // 原生模板/克隆/其 PositionSync 实际读取为 HideAndDontSave=61（live evidence）。
        public HideFlags hideFlags;

        public Object()
        {
            Id = ++_nextId;
            Pointer = (IntPtr)(0x10000000L + _nextPointer++ * 0x40L);
            All.Add(this);
        }

        public int GetInstanceID() => Id;

        public T TryCast<T>() where T : class => this as T;

        public static bool IsNull(Object value) => (object)value == null || !value.Alive;

        public static bool operator ==(Object left, Object right)
        {
            bool leftNull = (object)left == null;
            bool rightNull = (object)right == null;
            if (leftNull && rightNull) return true;
            if (rightNull) return !left.Alive;
            if (leftNull) return !right.Alive;
            return left.Id == right.Id;
        }

        public static bool operator !=(Object left, Object right) => !(left == right);

        public override bool Equals(object other) => other is Object o && this == o;

        public override int GetHashCode() => Id;

        /// <summary>Stands in for Unity calling OnDestroy before the wrapper dies.</summary>
        public static Action<GameObject> DestroyListener;

        public static readonly List<GameObject> Destroyed = new List<GameObject>();

        public static void Destroy(Object target)
        {
            if (target == null) return;
            GameObject owner = target as GameObject;
            if (owner == null)
            {
                Component component = target as Component;
                owner = component != null ? component.gameObject : null;
            }
            if (owner != null) DestroyListener?.Invoke(owner);
            target.Alive = false;
            if (owner != null) Destroyed.Add(owner);
        }

        public static void DontDestroyOnLoad(Object target) { }

        public static Il2CppArrayBase<T> FindObjectsOfType<T>() where T : Object
        {
            // Unity 6 的 FindObjectsOfType 不保证返回 DontSave 对象（HideAndDontSave=61，
            // DontSave=52=V^4|16|32）：本 mod 的模板/克隆/PositionSync 都带该标志，
            // 这正是“丢槽后全局查找回认不到旧演员”的生产路径。组件还要求其 GO 在层级中激活。
            return new Il2CppArrayBase<T>(All.OfType<T>().Where(item => !IsNull(item)
                && (((int)item.hideFlags & 52) == 0)
                && (!(item is Component c) || c.gameObject.activeInHierarchy)).ToArray());
        }
    }

    public static class Resources
    {
        public static readonly List<Object> Assets = new List<Object>();
        public static readonly Dictionary<string, GameObject> Prefabs = new(StringComparer.OrdinalIgnoreCase);
        public static readonly Dictionary<string, Func<BiomeData>> BiomeAssets = new();
        public static int BiomeLoadCalls;
        public static int FindCalls;

        public static T Load<T>(string path) where T : Object
        {
            if (typeof(T) == typeof(BiomeData))
            {
                BiomeLoadCalls++;
                return BiomeAssets.TryGetValue(path, out var load) ? load() as T : null;
            }
            return Prefabs.TryGetValue(path, out GameObject prefab) ? prefab as T : null;
        }

        public static Il2CppArrayBase<T> LoadAll<T>(string path) where T : Object
            => new Il2CppArrayBase<T>(Prefabs
                .Where(pair => pair.Key.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase))
                .Select(pair => pair.Value.GetComponent<Banker>())
                .OfType<T>().Where(item => !Object.IsNull(item)).ToArray());

        public static Il2CppArrayBase<T> FindObjectsOfTypeAll<T>() where T : Object
        {
            FindCalls++;
            return new Il2CppArrayBase<T>(Object.All.OfType<T>().Where(item => !Object.IsNull(item)).ToArray());
        }
    }

    public class Component : Object
    {
        public GameObject gameObject;

        public Transform transform => gameObject != null ? gameObject.transform : null;
        public T GetComponent<T>() where T : Component => gameObject != null ? gameObject.GetComponent<T>() : null;
        public T GetComponentInParent<T>() where T : Component => gameObject != null ? gameObject.GetComponentInParent<T>() : null;
        public T[] GetComponentsInChildren<T>() where T : Component
            => gameObject != null ? gameObject.GetComponentsInChildren<T>() : new T[0];
    }

    public class Behaviour : Component
    {
        public bool enabled = true;
        public bool isActiveAndEnabled => enabled && gameObject != null && gameObject.activeInHierarchy;
    }

    public class MonoBehaviour : Behaviour
    {
        public MonoBehaviour() { }
        public MonoBehaviour(IntPtr pointer) { }
    }

    public class Transform : Component
    {
        private Transform _parent;
        public readonly List<Transform> Children = new List<Transform>();
        public int FailChildReads;
        public Vector3 position;
        public Vector3 localPosition;
        private Vector3 _localScale = new Vector3(1f, 1f, 1f);
        public int Writes;

        /// <summary>Parent tracking feeds GetComponentsInChildren so structure scans see the hierarchy.</summary>
        public Transform Parent
        {
            get => _parent;
            set
            {
                _parent = value;
                if (value != null && !value.Children.Contains(this)) value.Children.Add(this);
            }
        }

        public Vector3 localScale
        {
            get => _localScale;
            set { Writes++; _localScale = value; }
        }

        public void SetParent(Transform value, bool worldPositionStays) => Parent = value;
        public Transform parent => Parent;

        /// <summary>轴对齐的父级缩放/flip 组合（测试替身不做旋转）。</summary>
        public Vector3 TransformVector(Vector3 value)
        {
            Vector3 world = _parent != null ? _parent.TransformVector(value) : value;
            Vector3 scale = localScale;
            return new Vector3(world.x * scale.x, world.y * scale.y, world.z * scale.z);
        }

        public bool IsChildOf(Transform parent)
        {
            if (FailChildReads-- > 0) throw new InvalidOperationException("transient native read");
            for (Transform current = this; current != null; current = current.Parent)
                if (ReferenceEquals(current, parent)) return true;
            return false;
        }

        /// <summary>Issue 100：models Unity subtree scans (includeInactive).</summary>
        public T[] GetComponentsInChildren<T>(bool includeInactive) where T : Component
        {
            var found = new List<T>();
            CollectComponents(this, includeInactive, found);
            return found.ToArray();
        }

        private static void CollectComponents<T>(Transform node, bool includeInactive, List<T> found)
            where T : Component
        {
            if (node == null) return;
            GameObject owner = node.gameObject;
            if (owner == null) return;
            if (!includeInactive && !owner.activeInHierarchy) return;
            T component = owner.GetComponent<T>();
            if (component != null) found.Add(component);
            for (int i = 0; i < node.Children.Count; i++)
                CollectComponents(node.Children[i], includeInactive, found);
        }
    }

    public class GameObject : Object
    {
        public readonly List<Component> Components = new List<Component>();
        private readonly Transform _transform;
        public bool ActiveSelf = true;
        public bool activeSelf => ActiveSelf;
        public int layer;
        public Scene scene;

        public GameObject(string name = "actor")
        {
            this.name = name;
            scene = Sim.CurrentScene;
            _transform = new Transform { gameObject = this };
            Components.Add(_transform);
        }

        public Transform transform => _transform;

        public bool activeInHierarchy
        {
            get
            {
                if (!Alive) return false;
                for (Transform current = _transform; current != null; current = current.Parent)
                {
                    if (current.gameObject == null || !current.gameObject.Alive) return false;
                    if (!current.gameObject.ActiveSelf) return false;
                }
                return true;
            }
        }

        public void SetActive(bool value) => ActiveSelf = value;

        public T AddComponent<T>() where T : Component
        {
            var constructor = typeof(T).GetConstructor(new[] { typeof(IntPtr) });
            T component = constructor != null
                ? (T)constructor.Invoke(new object[] { IntPtr.Zero })
                : (T)Activator.CreateInstance(typeof(T));
            component.gameObject = this;
            // 测试替身：新建的 SpriteRenderer 默认带一个可读身体框，供生产身体框解析读取。
            if (component is SpriteRenderer renderer && name != "KEM_PixelFx")
            {
                renderer.sprite = new Sprite
                {
                    texture = new Texture2D(32, 40) { OpaqueRect = new[] { 6f, 4f, 20f, 20f } },
                    rect = new Rect(0f, 0f, 32f, 40f),
                    pivot = new Vector2(16f, 3f),
                    pixelsPerUnit = 32f
                };
            }
            Components.Add(component);
            return component;
        }

        public T GetComponent<T>() where T : Component
        {
            foreach (Component component in Components)
                if (component is T typed) return typed;
            return null;
        }

        public T GetComponentInChildren<T>() where T : Component => GetComponent<T>();

        public T GetComponentInParent<T>() where T : Component
        {
            for (Transform current = _transform; current != null; current = current.Parent)
            {
                T found = current.gameObject.GetComponent<T>();
                if (found != null) return found;
            }
            return null;
        }

        public T[] GetComponentsInChildren<T>() where T : Component
            => Components.OfType<T>().ToArray();
    }

    public class Avatar : Object { }
    public class Sprite : Object
    {
        public static Sprite Create(Texture2D texture, Rect rect, Vector2 pivot, float ppu, uint extrude, SpriteMeshType meshType)
            => new Sprite { texture = texture, rect = rect,
                pivot = new Vector2(rect.width * pivot.x, rect.height * pivot.y), pixelsPerUnit = ppu };

        public Texture2D texture;
        public Rect rect;
        public Vector2 pivot;
        public float pixelsPerUnit = 32f;
        public bool packed;
        public Vector2[] vertices;
    }

    public struct Rect
    {
        public float x, y, width, height;
        public Rect(float x, float y, float width, float height) { this.x = x; this.y = y; this.width = width; this.height = height; }
    }

    public enum TextureFormat { RGBA32 }
    public enum FilterMode { Point }
    public enum TextureWrapMode { Clamp }
    public enum SpriteMeshType { FullRect }
    public struct Color32
    {
        public byte r, g, b, a;
        public Color32(byte r, byte g, byte b, byte a) => (this.r, this.g, this.b, this.a) = (r, g, b, a);
    }

    public static class ImageConversion
    {
        public static bool LoadImage(Texture2D texture, byte[] bytes, bool markNonReadable)
        {
            if (!PixelFxTests.PngHeader.TryReadDimensions(bytes, out int width, out int height)) return false;
            texture.width = width;
            texture.height = height;
            texture.Pixels = new Color32[width * height];
            texture.Pixels[0].a = 255; // Only the standalone suite models the decoded colors.
            return true;
        }
    }

    public class Texture2D : Object
    {
        public int width, height;
        public bool isReadable = true;
        public float[] OpaqueRect = System.Array.Empty<float>();   // x,y,w,h（纹理坐标）

        public FilterMode filterMode;
        public TextureWrapMode wrapMode;
        public int anisoLevel;
        internal Color32[] Pixels;
        public Color32[] GetPixels32() => Pixels;
        public void SetPixels32(Color32[] pixels) => Pixels = pixels;
        public void Apply(bool updateMipmaps, bool makeNoLongerReadable) => isReadable = !makeNoLongerReadable;
        public Texture2D(int width, int height, TextureFormat format, bool mipChain) : this(width, height) { }

        public Texture2D(int width = 0, int height = 0) { this.width = width; this.height = height; }

        public Color[] GetPixels(int x, int y, int blockWidth, int blockHeight)
        {
            var pixels = new Color[blockWidth * blockHeight];
            bool has = OpaqueRect.Length == 4;
            for (int row = 0; row < blockHeight; row++)
            {
                for (int col = 0; col < blockWidth; col++)
                {
                    bool opaque = has && x + col >= OpaqueRect[0] && x + col < OpaqueRect[0] + OpaqueRect[2]
                        && y + row >= OpaqueRect[1] && y + row < OpaqueRect[1] + OpaqueRect[3];
                    pixels[row * blockWidth + col] = new Color(1f, 1f, 1f, opaque ? 1f : 0f);
                }
            }
            return pixels;
        }
    }
    public class Material : Object
    {
        public Shader shader;
        public Material() { }
        public Material(Shader shader) { this.shader = shader; }
    }

    public class Shader : Object
    {
        public static readonly Dictionary<string, Func<BiomeData>> BiomeAssets = new();
        public static int BiomeLoadCalls;
        public static int FindCalls;
        public static Shader Find(string shaderName) { FindCalls++; return new Shader { name = shaderName }; }
    }

    public class RuntimeAnimatorController : Object
    {
        public RuntimeAnimatorController(string name) { this.name = name; }
    }

    public class AnimatorOverrideController : RuntimeAnimatorController
    {
        /// <summary>
        /// Test hook for the captured runtime path: the current Android 2.4 runtime failed
        /// to resolve the AOC base-controller getter (MissingICall). Tests enable this to
        /// prove the Android branch never calls it; no claim about other Android/PC builds.
        /// </summary>
        public static bool ThrowOnRuntimeControllerGet;
        private RuntimeAnimatorController _runtimeController;

        public RuntimeAnimatorController runtimeAnimatorController
        {
            get => ThrowOnRuntimeControllerGet
                ? throw new MissingMethodException("UnityEngine.AnimatorOverrideController::get_runtimeAnimatorController_Injected")
                : _runtimeController;
            set => _runtimeController = value;
        }

        public AnimatorOverrideController(string name) : base(name) { }
    }

    public class Animator : Behaviour
    {
        /// <summary>
        /// Android 2.4 实测缺失的 API 钩子（仅测试）：当前运行时 avatar/applyRootMotion
        /// setter 与 updateMode getter 经注入层抛 MissingMethodException。只模拟这些成员，
        /// avatar getter、updateMode/cullingMode setter 保持可用，不声称其它平台行为。
        /// </summary>
        public static bool ThrowOnAvatarSet;
        public static bool ThrowOnApplyRootMotionSet;
        public static bool ThrowOnUpdateModeGet;
        public static int UpdateModeSetCalls;

        public RuntimeAnimatorController runtimeAnimatorController;
        private Avatar _avatar;
        private bool _applyRootMotion;
        private AnimatorUpdateMode _updateMode;
        public AnimatorCullingMode cullingMode;
        public readonly Dictionary<int, float> Floats = new Dictionary<int, float>();

        public Avatar avatar
        {
            get => _avatar;
            set => _avatar = ThrowOnAvatarSet
                ? throw new MissingMethodException("UnityEngine.Animator::set_avatar_Injected")
                : value;
        }

        public bool applyRootMotion
        {
            get => _applyRootMotion;
            set => _applyRootMotion = ThrowOnApplyRootMotionSet
                ? throw new MissingMethodException("UnityEngine.Animator::set_applyRootMotion_Injected")
                : value;
        }

        public AnimatorUpdateMode updateMode
        {
            get => ThrowOnUpdateModeGet
                ? throw new MissingMethodException("UnityEngine.Animator::get_updateMode_Injected")
                : _updateMode;
            set
            {
                _updateMode = value;
                UpdateModeSetCalls++;
            }
        }

        public void SetFloat(int hash, float value) => Floats[hash] = value;
        public static int StringToHash(string name) => name.GetHashCode();
        public int PlayedState, PlayCalls;
        public void Play(int state, int layer, float time) { PlayedState = state; PlayCalls++; }
        public void Update(float delta) { }
    }

    public class SpriteRenderer : Behaviour
    {
        /// <summary>Android 2.4 实测缺失的 flipY getter/setter 测试钩子。</summary>
        public static bool ThrowOnFlipYGet;
        public static bool ThrowOnFlipYSet;

        public Sprite sprite;
        public Material sharedMaterial;
        public Color color;
        public bool flipX;
        private bool _flipY;
        public int sortingLayerID, sortingOrder;

        public bool flipY
        {
            get => ThrowOnFlipYGet
                ? throw new MissingMethodException("UnityEngine.SpriteRenderer::get_flipY_Injected")
                : _flipY;
            set => _flipY = ThrowOnFlipYSet
                ? throw new MissingMethodException("UnityEngine.SpriteRenderer::set_flipY_Injected")
                : value;
        }
    }

    public struct Keyframe
    {
        public float time, value, inTangent, outTangent;

        public Keyframe(float time, float value) : this(time, value, 0f, 0f) { }

        public Keyframe(float time, float value, float inTangent, float outTangent)
        {
            this.time = time;
            this.value = value;
            this.inTangent = inTangent;
            this.outTangent = outTangent;
        }
    }

    // Production only authors linear secant tangents; piecewise-linear evaluation is exact for
    // those keys and models the authored shape without importing Unity's curve editor.
    public class AnimationCurve
    {
        private readonly Keyframe[] _keys;

        public AnimationCurve(params Keyframe[] keys) => _keys = keys;

        public Keyframe[] keys => _keys;

        public float Evaluate(float time)
        {
            if (_keys == null || _keys.Length == 0) return 0f;
            if (!(time >= _keys[0].time)) return _keys[0].value;
            for (int i = 1; i < _keys.Length; i++)
            {
                if (time > _keys[i].time) continue;
                Keyframe a = _keys[i - 1];
                Keyframe b = _keys[i];
                float span = b.time - a.time;
                if (!(span > 0f)) return b.value;
                float t = (time - a.time) / span;
                return a.value + (b.value - a.value) * t;
            }
            return _keys[_keys.Length - 1].value;
        }
    }

    /// <summary>共享传送 FX（CoinCourierTeleportFx）触达的最小 LineRenderer 双。</summary>
    public class LineRenderer : Behaviour
    {
        public bool useWorldSpace, loop;
        public int positionCount;
        public int numCapVertices, numCornerVertices;
        public float startWidth, endWidth, widthMultiplier = 1f;
        public AnimationCurve widthCurve;
        public Color startColor, endColor;
        public Material sharedMaterial;
        public int sortingLayerID, sortingOrder;
        public readonly List<Vector3> Positions = new List<Vector3>();

        public void SetPosition(int index, Vector3 value)
        {
            while (Positions.Count <= index) Positions.Add(default);
            Positions[index] = value;
        }
    }

    public class Rigidbody2D : Behaviour
    {
        public RigidbodyType2D bodyType;
        public float gravityScale;
        public RigidbodyConstraints2D constraints;
    }
}

namespace Il2CppSystem
{
    /// <summary>Minimal stand-in for the interop Il2CppSystem.Object parameter type（含 TryCast）。</summary>
    public class Object
    {
        public T TryCast<T>() where T : class => this as T;
    }

    /// <summary>interop 形状单参委托替身（原生 SaveAsync 回调）。</summary>
    public delegate void Action<in T>(T obj);
}

namespace Il2CppSystem.Collections.Generic
{
    /// <summary>
    /// interop 形状字典替身：只实现生产真正使用的成员。Reads/OnGet 是共享账本文档读取的
    /// 观察面（旧 PlayerPrefs 余额键观察迁移到此：文档在 GlobalSaveData.prefs.contents 里）。
    /// </summary>
    public class Dictionary<TKey, TValue>
    {
        private readonly System.Collections.Generic.Dictionary<TKey, TValue> _items =
            new System.Collections.Generic.Dictionary<TKey, TValue>();

        public int Reads;

        /// <summary>Test hook: models a native callback landing inside the shared-ledger document read.</summary>
        public Action<TKey> OnGet;

        public int Count => _items.Count;

        public TValue this[TKey key]
        {
            get => Read(key);
            set => _items[key] = value;
        }

        public bool TryGetValue(TKey key, out TValue value)
        {
            Reads++;
            OnGet?.Invoke(key);
            return _items.TryGetValue(key, out value);
        }

        public bool ContainsKey(TKey key) => _items.ContainsKey(key);
        public void Remove(TKey key) => _items.Remove(key);
        public void Clear() => _items.Clear();

        private TValue Read(TKey key)
        {
            Reads++;
            OnGet?.Invoke(key);
            return _items[key];
        }
    }
}

// ---------------------------------------------------------------------------
// Game surface (global namespace, as the game assembly exposes it).
// ---------------------------------------------------------------------------

public enum CurrencyType { Coins, Jade, Eggs }
public enum DropType { Player, Wildlife, Citizen }
public enum PickUpPolicy { Everyone, OnlyClaimer, Nobody }
public enum Side { Left, Right }
public enum Stat { BiggestStash, BiggestWinterStash, CoinsInBank }
public enum Season { Spring, Summer, Autumn, Winter }

public class Game : Object
{
    public enum State { Menu, Playing, Paused, NetworkClientPlaying, Loading }
    public State state = State.Playing;
    /// <summary>现场岛（SharedBankNative.Scene 的 land 证据）。</summary>
    public int currentLand;
}

public class World : Object
{
    public Transform gameLayer;
}

/// <summary>原生登记类型（实测 2.4：Dynamic = 1，SemiStatic = 2）。</summary>
public enum CRPCType { Static = 0, Dynamic = 1, SemiStatic = 2 }

public class CRPCHeader : UnityEngine.Object
{
    public UnityEngine.GameObject referencedGO;
    public short NetID;
    public int netID;
    public CRPCType HeaderType;
}

/// <summary>固定 903 动态登记表的最小 NetworkPostbox 替身。</summary>
public class NetworkPostbox : UnityEngine.Object
{
    public static NetworkPostbox Instance;
    public readonly Dictionary<short, CRPCHeader> DynamicObjects = new();
}

// ---------------------------------------------------------------------------
// Shared bank native surface：真实 SharedBankNative.cs / SharedBankState.cs 的编译边界。
// 旧 PP 共享余额键（MyMod_SharedBankStash）观察迁移到本观察面：共享余额 = 当前 campaign
// account 的 R3 Live，文档快照存在 GlobalSaveData.prefs.contents["MyMod_SharedBankNative_v1"]。
// ---------------------------------------------------------------------------
public class PrefsSaveData : UnityEngine.Object
{
    public Il2CppSystem.Collections.Generic.Dictionary<string, string> contents = new();
}

public class CampaignSaveData : UnityEngine.Object { }

public class BankerData : Il2CppSystem.Object
{
    public int stashedCoins;
}

public class GlobalSaveData : UnityEngine.Object
{
    public static GlobalSaveData _loaded;
    public PrefsSaveData prefs = new();
    public List<CampaignSaveData> campaigns = new();
    public List<CampaignSaveData> challenges = new();
    public int currentCampaign, currentChallenge;

    public CampaignSaveData GetCurrentCampaign()
        => currentChallenge == 0 ? campaigns[currentCampaign] : challenges[currentChallenge - 1];

    /// <summary>原生 SaveAsync 的最小形状（SharedBankNative.AsyncGate 的门控目标）。</summary>
    public void SaveAsync(Il2CppSystem.Action<CoatsinkFixture.SaveLoadResult> callback) { }

    /// <summary>真实 _Save_d__89 的最小形状（SharedBankNative.SyncGate 读取 state/@return）。</summary>
    public sealed class _Save_d__89
    {
        public int __1__state;
        public GlobalSaveData __4__this;
        private CoatsinkFixture.Routine.Return<CoatsinkFixture.SaveLoadResult> _stored = new();
        public CoatsinkFixture.Routine.Return<CoatsinkFixture.SaveLoadResult> @return
        {
            get => new() { value = _stored.value }; // boxed copy, as the interop Return slot behaves
            set => _stored = new() { value = value.value };
        }
        public bool MoveNext() => false;
    }
}

public class IslandSaveData : UnityEngine.Object
{
    public static IslandSaveData CurrentlySavingIsland;
    public static bool isSavingGame;
    public int land;
    public List<ObjectData> objects = new();
    public void Save(int campaign, int land, int challenge) { }
    public string GetID(Persistent root) => "";
    public bool TryPopObjectsToScene() => true;
    public Persistent TryCreateOrFind(ObjectData row) => null;
    public void UpdateSavedWithRevisions() { }

    public sealed class ObjectData : UnityEngine.Object
    {
        public string uniqueID;
        public int netID;
        public List<ComponentData> componentData2 = new();
    }

    public sealed class ComponentData : UnityEngine.Object
    {
        public new string name;
        public string type, data;
    }
}

public class Player : Behaviour
{
    public Payable selectedPayable;
    public Payable _completingPayable;
    // 原生 Player 是 MonoBehaviour：来源判定依赖 gameObject/parentHeaderRef 的组件语义。
    public CRPCHeader parentHeaderRef = new CRPCHeader();
}

public class Payable : Behaviour
{
    public int Price = 10, priceIncrease;
    public CurrencyType Currency;
    public bool forceBlockPayment, selectedByP1, selectedByP2;
    public Player PlayerSelecting, interactingPlayer;
    public object parentHeaderRef = new object();
    public int _payRPCIndex = 1;
    public int DeselectCalls, TransactionCompleteCalls;
    public Vector3 GetApproximateGameLayerPosition() => new Vector3(0f, 0f, 0f);
    public bool CanPay(Player player) => true;
    public void Deselect(Player player) { DeselectCalls++; selectedByP1 = selectedByP2 = false; PlayerSelecting = null; }
    public virtual void TransactionComplete() { TransactionCompleteCalls++; }
}

public class TowerKnight : Behaviour {  }
public class PayableShield : Payable
{
    public enum Status { Empty, Available, Taken, Broken }
    public TowerKnight syncMediator;
    public bool syncSelf = true;
    public Droppable shieldPrefab;
    public Transform shieldPosition;
    public bool castleConstructing;
    public Status status;
}

public class WorkableBuilding : Object
{
    public bool UnderConstruction;
}

public class Droppable : Behaviour
{
    public virtual bool TryFriendlyClaim(GameObject claimer, float range) => false;
    public object parentHeaderRef = new object();
    public int DropCalls;
    // issue-89 来源/生命周期 hook 面：ReceivePolicyRPC 与 OnEnable/OnDisable 是
    // 生产 hook 的 native target 形状（2.4 interop 同名同签名），测试只按 patch
    // 方法直接驱动，不要求行为。
    public GameObject dropper;
    public int PolicyStarts, Enables, Disables;

    public void ReceivePolicyRPC() { }

    public virtual void OnEnable() { Enables++; }
    public virtual void OnDisable() { Disables++; }

    // 2.4 wrapper：public System.Void Droppable::Persistent_IBehaviour_ApplyData(Il2CppSystem.Object)
    public void Persistent_IBehaviour_ApplyData(Il2CppSystem.Object data) { ApplyDataCalls++; }
    public int ApplyDataCalls;

    public void Drop(GameObject dropper, Vector2 position, Vector2 velocity, PickUpPolicy policy,
        bool force, bool fake, bool animate) { DropCalls++; }
    public void Drop(Vector2 position, PickUpPolicy policy) { DropCalls++; }
}

public class DroppableCurrency : Droppable
{
    public DropType droppedBy = DropType.Player;
    public CurrencyType CurrencyType;
    public PickUpPolicy pickUpPolicy = PickUpPolicy.Everyone;
    public GameObject friendlyClaimer;
    public bool pickedUp;
    public bool Fake;
    public bool ClaimResult = true;
    public int ClaimCalls, PolicyRpcCalls, ClearClaimCalls, SyncPickedUpCalls, MoveToCalls, SetFakeCalls;

    public bool IsFake() => Fake;
    public void SetFake(bool value) { SetFakeCalls++; Fake = value; }

    public override bool TryFriendlyClaim(GameObject claimer, float range)
    {
        ClaimCalls++;
        if (!ClaimResult) return false;
        friendlyClaimer = claimer;
        return true;
    }

    public int FailPolicyRpc;
    public void SendPolicyRPC() { PolicyRpcCalls++; if (FailPolicyRpc-- > 0) throw new InvalidOperationException("RPC not ready"); }
    public void SyncPickedUpAndFake() => SyncPickedUpCalls++;
    public void ClearFriendlyClaimIfClaimer(GameObject claimer)
    {
        ClearClaimCalls++;
        if (friendlyClaimer == claimer) friendlyClaimer = null;
    }
    public void MoveTo(Transform target, Vector3 offset, bool destroyAfter) => MoveToCalls++;
}

/// <summary>
/// ByteBuffer peek 面（issue-89 ReceivePolicyRPC 来源 hook 的只读 API 形状）。
/// 生产只调用 PollDataAvailableLength/PollIndex/bufferAccess；测试用计数器证明
/// Prefix/Postfix 零消费（Reads 不动）与消费一致性。
/// </summary>
public static class ByteBuffer
{
    public static int Index;
    public static int Available;
    public static readonly byte[] Buffer = new byte[64];
    public static int Reads;

    public static void ResetForTest()
    {
        Index = 0;
        Available = 0;
        System.Array.Clear(Buffer, 0, Buffer.Length);
        Reads = 0;
    }

    public static int PollIndex() => Index;
    public static short PollDataAvailableLength() => (short)Available;
    public static byte bufferAccess(int index) => Buffer[index];
    public static byte ReadByte() { Reads++; return Buffer[Index++]; }
    public static bool ReadBool() => ReadByte() != 0;
}

public class CurrencyManager : Behaviour
{
    public DroppableCurrency CoinPrefab;
    public T GetCurrencyTypePrefab<T>(CurrencyType type) where T : Droppable => CoinPrefab as T;
    public bool TryGetData(CurrencyType type, out CurrencyConfig config)
    {
        config = type == CurrencyType.Coins && CoinPrefab != null ? new CurrencyConfig { Prefab = CoinPrefab } : null;
        return config != null;
    }
}

public class CurrencyConfig { public Droppable Prefab; }

public class Scanner
{
    private static long next = 100000;
    public IntPtr Pointer = (IntPtr)(++next);
    public float range, rangeBehind, _interval;
}

public class Wallet : Behaviour
{
    public int TotalCapacity = 1000;
    public Dictionary<CurrencyType, TestCoinSound> currencyPickupSound;
    /// <summary>Native final pickup entry; the fixed-domain wallet gate prefixes it.</summary>
    public int SuckCurrencyCalls;
    public bool SuckCurrency(DroppableCurrency currency, bool playSound)
    {
        SuckCurrencyCalls++;
        return true;
    }
}

public class TestCoinSound
{
    public readonly List<(Vector3 Position, float At)> Plays = new List<(Vector3, float)>();
    public void Play(Vector3 position, bool a, bool b, bool c) => Plays.Add((position, Time.time));
}

public class Castle : Behaviour
{
    public readonly List<int> StashCalls = new List<int>();
    public void SetStash(int value) => StashCalls.Add(value);
}

public class Stats : Object
{
    public readonly Dictionary<Stat, int> MaxCalls = new Dictionary<Stat, int>();
    public readonly Dictionary<Stat, int> StatCalls = new Dictionary<Stat, int>();
    public void SetMax(Stat stat, int value) => MaxCalls[stat] = value;
    public void SetStat(Stat stat, int value, bool animate) => StatCalls[stat] = value;
}

public class Director : Object
{
    public Season CurrentSeason = Season.Spring;
}

public class Banker : Behaviour
{
    public int _stashedCoins;
    public float coinScanRange, coinGatherTargetPercentage, walkSpeed, runSpeed, wanderRange;
    public int playerMaxCoins;
    public Scanner _coinScanner;
    public Wallet _wallet;
    public TestCoinSound dropoffSound;
    public DroppableCurrency _targetCoin;
    public StateMachine _fsm;
    public Mover _mover;
    public int InterestPerDay;
    /// <summary>原生 Banker.BeginRegisteringRPCs 写入的 903 登记回指（双向登记的另一侧）。</summary>
    public CRPCHeader parentHeaderRef;

    /// <summary>原生 BankerData Apply 体：typed stashedCoins 覆盖本体字段。</summary>
    public void Persistent_IBehaviour_ApplyData(Il2CppSystem.Object data)
        => _stashedCoins = data.TryCast<BankerData>().stashedCoins;
    public int AwakeCalls, UpdateCalls, OnDestroyCalls, DayStartCalls, OpenDoorCalls,
        FinaliseCalls, ClaimCoinsCalls, ShouldHideCalls, ShouldEmergeCalls;

    public void Awake() { AwakeCalls++; }
    public void Update() { UpdateCalls++; }
    public void OnDestroy() { OnDestroyCalls++; }
    public void OpenCastleDoor() { OpenDoorCalls++; }
    public void FinaliseEmerge() { FinaliseCalls++; }
    public void ClaimCoins() { ClaimCoinsCalls++; }
    public bool ShouldHide() { ShouldHideCalls++; return true; }
    public bool ShouldEmerge() { ShouldEmergeCalls++; return true; }

    /// <summary>Native day-start: 原版利息只在这里加一次。</summary>
    public void HandleOnDayStart()
    {
        DayStartCalls++;
        if (InterestPerDay != 0) _stashedCoins += InterestPerDay;
    }
}

public class StateMachine
{
    public int Current;
    public int _queuedState;
    public bool _executeQueuedState;
    public float _waitUntilTime;
    public int GoToStateCalls;

    public void GoToState(int state)
    {
        GoToStateCalls++;
        _queuedState = state;
        _executeQueuedState = true;
    }

    public void GoToState(int state, bool force) => GoToState(state);
}

public class Mover : Component
{
    public enum GoalMode { Off = 0, Position = 1, Object = 2 }
    public enum OffsetMode { Distance = 0, Formation = 1, Strict = 2 }

    public bool movingToGoal;
    public GoalMode goalMode;
    public float _goalPosition;
    public GameObject _goalObject;
    public int StopCalls;

    public void Stop() { StopCalls++; movingToGoal = false; }
}

public class Wall : Behaviour { }

public class PayableUpgrade : Behaviour
{
    /// <summary>原生成品证据：未建 Wall0 只有 PayableUpgrade.nextPrefab 直接指向带 Wall 的预制。</summary>
    public GameObject nextPrefab;
}

public class OrderedWalls
{
    private readonly Dictionary<Side, List<Wall>> _walls = new Dictionary<Side, List<Wall>>();
    public List<Wall> this[Side side]
    {
        get => _walls.TryGetValue(side, out List<Wall> value) ? value : null;
        set => _walls[side] = value;
    }
}

public class Kingdom : Object
{
    public Banker banker;
    public Castle castle;
    public float campfirePosition;
    public bool HasBorderLoaded = true;
    public bool isSafe = true;
    public bool isDaytime = true;
    public Player playerOne, playerTwo;
    public Func<Vector3, Player> CrownFinder;
    public OrderedWalls _orderedWalls = new OrderedWalls();
    public readonly Dictionary<Side, float> Borders = new Dictionary<Side, float>();
    public readonly Dictionary<Side, float> IntactBorders = new Dictionary<Side, float>();
    public readonly Dictionary<Side, List<Wall>> WallsBySide = new Dictionary<Side, List<Wall>>();
    public readonly Dictionary<Side, Dictionary<int, Wall>> WallByIndex = new Dictionary<Side, Dictionary<int, Wall>>();

    public float GetBorderSide(Side side) => Borders.TryGetValue(side, out float value) ? value : 0f;
    public float GetBorderSideIntact(Side side)
        => IntactBorders.TryGetValue(side, out float value) ? value : GetBorderSide(side);

    public Wall GetWall(Side side, int index)
    {
        return WallByIndex.TryGetValue(side, out Dictionary<int, Wall> byIndex)
            && byIndex.TryGetValue(index, out Wall wall) ? wall : null;
    }

    public Player GetNearestPlayerWithCrown(Vector3 position)
        => CrownFinder != null ? CrownFinder(position) : new Player();
}

public class Managers : Object
{
    public static Managers Inst;
    public static bool COOP_ENABLED;
    public World world;
    public Kingdom kingdom;
    public PoolManager pools;
    public DroppableRegistrar dropManager;
    public Game game;
    public Stats stats;
    public CurrencyManager currency;
    public Director director;
    public int OnLevelLoadedCalls;

    /// <summary>Native successful-load notification (postfix host for the fixed domain).</summary>
    public void OnLevelLoaded(bool fromSave) { OnLevelLoadedCalls++; }
}

public class DroppableRegistrar : Behaviour
{
    public readonly List<Droppable> Droppables = new List<Droppable>();
    public int QueryCalls;

    public void GetDroppablesInRange<T>(float position, float range, Il2CppArrayBase<T> buffer,
        out int count, object filter) where T : Droppable
    {
        QueryCalls++;
        int written = 0;
        for (int i = 0; i < Droppables.Count && written < buffer.Length; i++)
            if (Droppables[i] is T typed) buffer[written++] = typed;
        count = written;
    }
}

public class Pool : Behaviour
{
    public GameObject prefab;
    // 原生 Pool 的实例集合：FastClone 激活后登记进 _activeCache；FastDespawn 移到 _cache。
    // live evidence: 现场四池各 _activeCache=2/_cache=0（丢槽的旧演员仍在活动集合里）。
    // 测试需要注入 null 集合（读故障模拟），故不做 readonly。
    public List<GameObject> _activeCache = new List<GameObject>();
    public int preload, capacity;
    public bool sync, expendable;
    public short syncID;

    public static readonly Dictionary<GameObject, Pool> ByPrefab = new Dictionary<GameObject, Pool>();
    public static readonly Dictionary<GameObject, Pool> ByInstance = new Dictionary<GameObject, Pool>();
    public static int SpawnGoCalls, DespawnCalls;

    public static Pool GetPoolFromPrefabAsset(GameObject prefab)
        => prefab != null && ByPrefab.TryGetValue(prefab, out Pool pool) ? pool : null;

    public static Pool GetPoolByInstance(GameObject instance)
        => instance != null && ByInstance.TryGetValue(instance, out Pool pool) ? pool : null;

    public static GameObject SpawnGO(GameObject prefab, Vector3 position, Quaternion rotation,
        Transform parent, bool allowInstantiate, bool allowCreatePool, bool assertNonNullPrefab)
    {
        SpawnGoCalls++;
        Pool pool = GetPoolFromPrefabAsset(prefab);
        if (pool == null) return null; // 未注册的 prefab 在原生池里出不了实例
        // 原生 FastClone 只 Instantiate 一次，不在克隆上清/改 hideFlags：模板的
        // HideAndDontSave=61 被克隆与组件继承（现场读取确认）。登记进活动集合。
        GameObject actor = new GameObject(prefab.name + " P" + (pool._activeCache.Count + 1));
        actor.hideFlags = prefab.hideFlags;
        actor.transform.Parent = parent;
        actor.transform.position = position;
        actor.AddComponent<Animator>();
        actor.AddComponent<SpriteRenderer>();
        actor.AddComponent<Rigidbody2D>();
        actor.AddComponent<PositionSync>().hideFlags = prefab.hideFlags;
        ByInstance[actor] = pool;
        pool._activeCache.Add(actor);
        return actor;
    }

    public static void Despawn(GameObject instance, bool destroy)
    {
        DespawnCalls++;
        if (instance != null) UnityEngine.Object.Destroy(instance);
    }

    public static T Spawn<T>(T prefab, Vector3 position, Quaternion rotation, Transform parent,
        bool active) where T : Droppable
    {
        if (prefab == null) return null;
        T clone = (T)Activator.CreateInstance(typeof(T));
        clone.gameObject = new GameObject(prefab.name + "(Clone)");
        clone.gameObject.transform.Parent = parent;
        clone.gameObject.transform.position = position;
        return clone;
    }
}

public class PoolManager : Behaviour
{
    public readonly Dictionary<short, Pool> cachedSyncIdPoolPairs = new Dictionary<short, Pool>();
    public readonly List<Pool> cachedPools = new List<Pool>();
    public readonly Dictionary<string, Pool> cachedNamePoolPairs = new Dictionary<string, Pool>();
    public readonly List<Pool> Created = new List<Pool>();
    public int CreateCalls;

    public Pool CreatePoolFor(GameObject prefab)
    {
        CreateCalls++;
        var root = new GameObject("Pool " + prefab.name);
        root.transform.Parent = transform;
        Pool pool = root.AddComponent<Pool>();
        pool.prefab = prefab;
        Pool.ByPrefab[prefab] = pool;
        return pool;
    }

    public void Init() { }
}

public class PositionSync : Behaviour
{
    public bool onConnectPosSync, enforceHeadingSync, fullAccuracyYSync, disableAnimPassthrough;
    public float syncDeltaThreshold, syncTimeMinInterval;
    public object parentHeaderRef = new object();
    public int SyncCalls, SendCalls;

    public void SetSyncAndRemote(bool sync, bool remote) => SyncCalls++;
    public void SendFullPos(bool force) => SendCalls++;
    public void Update() { }
}

public class Farmhouse : Behaviour { }

public class Farmland : Behaviour
{
    public Farmhouse farmhouse { get; set; }
}
public class Persistent : Behaviour { }

public static class NetworkBigBoss
{
    public static bool HasWorldAuth = true;
    public static bool IsOnline = false;
    public static bool IsClientPresent = false;
    public static bool HasClientCaughtUp = true;
}

public class BiomeSwapData : Object
{
    public class PrefabSwapData { public GameObject original, swap; }
    public class SpriteSwapData { public Sprite original, swap; }
    public class AnimatorSwapData
    {
        public RuntimeAnimatorController original;
        public RuntimeAnimatorController swap;
    }

    public readonly List<AnimatorSwapData> animatorSwapPool = new List<AnimatorSwapData>();
    public readonly List<PrefabSwapData> prefabSwapPool = new List<PrefabSwapData>();
    public readonly List<SpriteSwapData> spriteSwapPool = new List<SpriteSwapData>();
    public GameObject GetPrefabSwap(GameObject original) => null; // Exercise the native list fallback.
}

public class BiomeData : Object
{
    public static BiomeData Current = new BiomeData();
    public T GetAssetSwapForThis<T>(T original) where T : UnityEngine.Object => original;
    public BiomeSwapData swapData;
    public BiomeData baseData;
}

public class BiomeHolder : UnityEngine.Object
{
    public static BiomeHolder Inst = new BiomeHolder();
    public const int OakAndBirchBiomeIndex = 0;
    public const int BambooBiomeIndex = 1;
    public const int DeadlandsBiomeIndex = 2;
    public const int NorselandsBiomeIndex = 3;
    public const int GreeceBiomeIndex = 5;
    public Il2CppArrayBase<string> biomePathStrings;

    private int _biomeIndex = GreeceBiomeIndex;
    public bool FailRead;
    public Il2CppArrayBase<BiomeSwapData> biomePreloadData = new Il2CppArrayBase<BiomeSwapData>(0);
    public Il2CppArrayBase<BiomeData> biomeData = new Il2CppArrayBase<BiomeData>(0);

    public int BiomeIndex
    {
        get => FailRead ? throw new InvalidOperationException("biome read fault") : _biomeIndex;
        set => _biomeIndex = value;
    }
}

// ---------------------------------------------------------------------------
// Unity-free fixture helpers shared by the harness and the stubs.
// ---------------------------------------------------------------------------
public static class Sim
{
    public static int SceneHandle = 1;
    public static bool SceneValid = true;
    public static Scene CurrentScene => new Scene { handle = SceneHandle, valid = SceneValid };

    /// <summary>Creates a layer GameObject in the current scene era, as a world switch would.</summary>
    public static GameObject NewLayer(string name = "GameLayer")
    {
        GameObject layer = new GameObject(name);
        return layer;
    }

    public static GameObject NewActor(string name = "actor", Transform parent = null)
    {
        GameObject actor = new GameObject(name);
        if (parent != null) actor.transform.Parent = parent;
        return actor;
    }
}

// ---------------------------------------------------------------------------
// Mod-side surface used by the production bank files.
// ---------------------------------------------------------------------------
public class ManualLogSource
{
    public readonly List<string> Infos = new List<string>();
    public readonly List<string> Warnings = new List<string>();
    public readonly List<string> Errors = new List<string>();
    public void LogInfo(string message) => Infos.Add(message);
    public void LogWarning(string message) => Warnings.Add(message);
    public void LogError(object message) => Errors.Add(Convert.ToString(message));
}

public class KingdomEnhancedPlugin
{
    public static KingdomEnhancedPlugin Instance = new KingdomEnhancedPlugin();
    public ManualLogSource LogSource = new ManualLogSource();
}

namespace KingdomEnhancedMod
{
    using BepInEx.Configuration;

    public static class ModConfig
    {
        public static ConfigEntry<bool> MusketeerEnabled = new();
        public static ConfigEntry<bool> CoinCourierEnabled = new ConfigEntry<bool>(true);
        public static ConfigEntry<bool> AutoRestockMusketeersEnabled = new();
        public static ConfigEntry<int> AutoRestockMusketeersTarget = new() { Value = 15 };
        public static ConfigEntry<bool> AutoRestockPapyrusScrollsEnabled = new();
        public static ConfigEntry<int> AutoRestockPapyrusScrollsTarget = new() { Value = 4 };
        public static ConfigEntry<bool> AutoRestockBerserkerTowersEnabled = new();
        public static ConfigEntry<bool> AutoRestockKnightTowersEnabled = new();
        public static ConfigEntry<bool> AutoRestockForgeSwordsEnabled = new() { Value = false };
        public static ConfigEntry<bool> AutoRestockPikemenEnabled = new() { Value = false };
        public static ConfigEntry<int> AutoRestockPikemenLeftTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockPikemenRightTarget = new() { Value = 15 };
        public static ConfigEntry<bool> AutoRestockJavelinThrowersEnabled = new() { Value = false };
        public static ConfigEntry<int> AutoRestockJavelinThrowersTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockForgeSwordsTarget = new() { Value = 4 };
        public static ConfigEntry<int> AutoRestockNinjasLeftTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockNinjasRightTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockBerserkersLeftTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockBerserkersRightTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockCatapultBarrelsLeftTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockCatapultBarrelsRightTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockFireTowerAmmoLeftTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockFireTowerAmmoRightTarget = new() { Value = 15 };

        public static ConfigEntry<bool> AutoRestockFarmersEnabled = new ConfigEntry<bool>(false), AutoRestockCatapultBarrelsEnabled = new ConfigEntry<bool>(false), AutoRestockFireTowerAmmoEnabled = new ConfigEntry<bool>(false);
        public static ConfigEntry<int> AutoRestockFarmersTarget = new ConfigEntry<int>(15), AutoRestockCatapultBarrelsTarget = new ConfigEntry<int>(15), AutoRestockFireTowerAmmoTarget = new ConfigEntry<int>(15);
        public static ConfigEntry<bool> Enabled = new ConfigEntry<bool>(true);
        public static ConfigEntry<bool> AutoRestockWorkersEnabled = new ConfigEntry<bool>(false);
        public static ConfigEntry<bool> AutoRestockArchersEnabled = new ConfigEntry<bool>(false);
        public static ConfigEntry<bool> AutoRestockNinjasEnabled = new ConfigEntry<bool>(false);
        public static ConfigEntry<bool> AutoRestockBerserkersEnabled = new ConfigEntry<bool>(false);
        public static ConfigEntry<bool> AutoRestockPeasantsEnabled = new ConfigEntry<bool>(false);
        public static ConfigEntry<bool> AutoRestockCitizenHallsEnabled = new ConfigEntry<bool>(false);
        public static ConfigEntry<int> AutoRestockWorkersTarget = new ConfigEntry<int>(5);
        public static ConfigEntry<int> AutoRestockArchersTarget = new ConfigEntry<int>(5);
        public static ConfigEntry<int> AutoRestockNinjasTarget = new ConfigEntry<int>(5);
        public static ConfigEntry<int> AutoRestockBerserkersTarget = new ConfigEntry<int>(5);
        public static ConfigEntry<int> AutoRestockPeasantsTarget = new ConfigEntry<int>(5);
        public static ConfigEntry<int> AutoRestockCitizenHallsTarget = new ConfigEntry<int>(4);
    }

    /// <summary>Fake counts cache: only the surface AutoRestock reads.</summary>
    internal static class AutoRestockCounts
    {
        internal const int RolePapyrusScroll = 6;
        internal const int RoleForgeSword = 7;
        internal const int RolePikeman = 8;
        internal const int RoleJavelinThrower = 9;
        private static readonly int[] Live = new int[5];
        private static readonly int[] Stock = new int[5];
        private static readonly List<PayableShop> ShopsCache = new List<PayableShop>();

        public static long Version { get; private set; }
        public static List<PayableShop> Shops => ShopsCache;
        public static int ResetCalls, RefreshCalls, HookCalls;
        public static bool RefreshResult = true;

        public static int LiveCount(int role) => role >= 0 && role < Live.Length ? Live[role] : 0;
        public static int StockCount(int role) => role >= 0 && role < Stock.Length ? Stock[role] : 0;
        public static int IncomingCount(int role) => 0;
        public static int LiveCount(int role, int side) => side == 1 ? LiveCount(role) : 0;
        public static int StockCount(int role, int side) => side == 1 ? StockCount(role) : 0;
        public static int IncomingCount(int role, int side) => 0;
        public static int SideOf(PayableShop shop) => 1;
        public static int SideOfCached(IntPtr goPtr, IntPtr shopPtr) => 1;
        public static bool HasShop(int role, int side) => side == 1 && ShopsCache.Exists(shop => ClassifyShop(shop) == role);

        public static int ClassifyShop(PayableShop shop)
        {
            if (shop == null || shop.itemPrefab == null) return -1;
            if (shop is PayableShopBaker) return 4;
            string tag = shop.itemPrefab.name;
            if (tag == "Hammer") return 0;
            if (tag == "Bow") return 1;
            if (tag == "Katana") return 2;
            if (tag == "Axe") return 3;
            return -1;
        }

        public static bool Refresh(Managers managers) { RefreshCalls++; return RefreshResult; }
        public static void Reset() { ResetCalls++; }
        internal static void HookShopAddItem(PayableShop shop) { HookCalls++; }

        public static void SetLive(int role, int value) { Live[role] = value; }
        public static void SetStock(int role, int value) { Stock[role] = value; }
        public static void Clear()
        {
            Array.Clear(Live, 0, Live.Length);
            Array.Clear(Stock, 0, Stock.Length);
            ShopsCache.Clear();
            Version = 0; ResetCalls = RefreshCalls = HookCalls = 0; RefreshResult = true;
        }
    }
}

public class PayableShop : Payable
{
    public Droppable itemPrefab;
    public int maxItems = 99, _limitedNumItems = 99;
    public WorkableBuilding _workableBuilding = new WorkableBuilding();
    public int Items;
    public int GetItemCount() => Items;
    public override void TransactionComplete() { base.TransactionComplete(); Items++; }
}

public class PayableShopBaker : PayableShop { }

namespace KingdomEnhancedMod { internal static class GreekScaleScope { internal static Vector3 NativeScale(Transform t) => t.localScale; internal static void ApplyY(Transform t, float value) { } internal static void Restore(Transform t) { } } }

namespace KingdomEnhancedMod {
internal static class MusketeerIdentity { internal static bool TryGetRestockCounts(out int live,out int guns) { live=guns=0; return false; } }
internal static class MusketeerShop {
 internal const int Price=4; internal enum AutoPurchaseResult { Rejected,Purchased,PaidUncertain }
 internal static bool TryGetAutoRestockTarget(out Payable target) { target=null;return false; }
 internal static bool CanAutoRestock(Payable target,out string reason) { reason="disabled in bank scope fixture"; return false; }
 internal static AutoPurchaseResult PurchaseForAutoRestock(Payable target,Banker banker,System.Action onDebited,out string reason) { throw new System.InvalidOperationException("unexpected musketeer call in bank scope fixture"); }
} }

namespace KingdomEnhancedMod {
/// <summary>
/// 边界替身：本套件不覆盖金币哥布林。银行补丁若意外触到 courier 身份门，立即以明确的
/// NotSupportedException 暴露越界，绝不给出可能被当成 courier 验收的答案。
/// </summary>
internal static class CoinCourierBankScope {
 internal static bool IsCurrentAuthorityBanker(Banker banker) => throw new System.NotSupportedException("coin courier scope is not covered by the greek bank assistants fixture");
} }

// Data-only game boundary: MainBankerFixedDomain excludes the production wall-spot marker.
// The selection algorithm remains linked production code; no wall-placement logic is modelled.
namespace KingdomEnhancedMod
{
    internal static class PatchWorld_WallSpots
    {
        internal const string MarkerPrefix = "KEM_WallSpot";
    }
}

namespace KingdomEnhancedMod
{
    internal static class CitizenHallRestock
    {
        internal static bool IsReady => false;
        internal static long Version => 0;
        internal static int TotalCount => 0;
        internal static int SafeCount => 0;
        internal static int UnshelteredSafeCount => 0;
        internal static int MaxAvailable => 0;
        internal static int EligibleCount => 0;
        internal static bool Refresh(Managers managers, bool force) => false;
        internal static bool TryWallBounds(Kingdom kingdom, out float left, out float right)
        { left = right = 0f; return false; }
        internal static void Reset() { }
        internal static void GetPayables(System.Collections.Generic.List<Payable> output) => output.Clear();
        internal static int Available(Payable target) => -1;
        internal static bool CanPurchase(Payable target, out string reason)
        { reason = "unavailable"; return false; }
    }
}
