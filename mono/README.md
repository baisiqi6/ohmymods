# Mac 2.5.3 Mono Compatibility Layer (`mono/`)

Zero-fork compatibility layer that compiles the entire `il2cpp/` mainline gameplay codebase onto **Kingdom Two Crowns Mac 2.5.3** (`BuildInfo = 2.5.3 rev 25987 hash 26172db67c`, Unity `6000.3.8f1`, Mono `6.13.0`, Mach-O Universal 2 ARM64/x86_64; also compatible with legacy Mac `2.4.7` Mono) via **BepInEx 6 Mono** (`6.0.0-be.793`, Doorstop `4.6.0`).

> **Strict Separation**: Never touch active Mac 2.4.0 IL2CPP (`/Applications/ohmymods/`), Steam official installs, or frozen root Mono 2.1.0 (`Main.cs` + `Patch_*.cs`).

## Architecture

- **`OhMyMods.MacMono.csproj`**: Targets `netstandard2.1` (`LangVersion 14.0`, defines `MONO;BIE;BIE6;KTC_GAME_250`) and wildcard-includes `../il2cpp/**/*.cs` (excluding only `NativeDetourHelper.cs`, `Net6NullableAttribute.cs`, and test artifacts) plus `EmbeddedAssets.props` and `PalaceAssets.props`.
- **`PublicizerPatcher/` + `tools/RefPublicizer/`**: Unity `6000.3.8f1` Mono lacks `IgnoresAccessChecksToAttribute`. Both the runtime BepInEx 6 Preloader patcher and the build-time reference publicizer share a single `AssemblyVisibility.Apply` implementation that publicizes `Assembly-CSharp.dll` while preserving `SerializeField`/`SerializeReference`, marking non-serialized fields `IsNotSerialized`, skipping event backing fields, and clearing `IsInitOnly` on `IslandSaveData.MAX_BIOME_ISLANDS`.
- **`MonoCompat/`**:
  - `MonoPointerExtensions.cs` + `MonoObjectIdentity.cs`: C# 14 extension properties (`Pointer`, `m_CachedPtr`) backed by a GC-weak `ConditionalWeakTable` so destroyed Unity 6 objects (whose `GetInstanceID()` drops to `0`) keep a stable, collision-free `.Pointer` while `.m_CachedPtr` transitions to `IntPtr.Zero`.
  - `MonoHarmonyBootstrap.cs`: Defers `IslandSaveData` Harmony patches and `PalacePlayable.InstallOnce` until `Loader.Awake()` completes, preventing premature `IslandSaveData..cctor() -> UpdateFileProps()` crashes during BepInEx's `Application..cctor()` entrypoint.
  - `MonoStateMachineHelper.cs`, `MonoFastRead.cs`, `MonoArrayShims.cs`, `MonoInteropShims.cs`, `MonoBclCompat.cs`, `MonoCollections.cs`, `MonoGlobalAliases.cs`, `MonoSmokeHarness.cs`.
- **`tests/MonoCompatTests/`**: Host unit tests covering shared array shims, Unity 6 destroy identity retention, C# 14 extension properties, explicit interface resolution, state-machine resolution, and Publicizer visibility/serialization rules.

## Prerequisites

1. **SDKs**: `.NET 10 SDK` (required for C# 14 extension properties in `OhMyMods.MacMono.csproj` and `MonoCompatTests`) and `.NET 8 SDK` (or `.NET 10` for `RefPublicizer` / `PublicizerPatcher`).
2. **Isolated Mac 2.5.3 Mono Runtime Directories** (`/Applications/ohmymods-253-mono/` for clean build/smoke reference; `/Applications/ohmymods-253-pharaoh/` and `/Applications/ohmymods-253-greece/` for isolated play copies):
   - Extract `KingdomTwoCrowns.app` (2.5.3 Mono) into `/Applications/ohmymods-253-mono/`.
   - Create symlink `KingdomTwoCrowns_Data -> KingdomTwoCrowns.app/Contents/Resources/Data`.
   - Install **BepInEx `6.0.0-be.793` (`BepInEx-Unity.Mono-macos-universal`)** with Doorstop `4.6.0`.
   - Set **`ForceBepInExTTYDriver = true`** in `BepInEx/config/BepInEx.cfg` (see `BepInEx.mac247.cfg.example`) so non-TTY / Finder / Steam launches do not crash `UnityPreloader.Run()` via Mono's `CStreamWriter`.
3. **Save & Preferences Isolation (Mandatory before first launch)**:
   - Override `HOME`, `CFFIXED_USER_HOME`, and `XDG_DATA_HOME` to a private directory (e.g. `/Applications/ohmymods-253-mono/isolated-home`) to isolate `persistentDataPath`, `GSE Saves`, and `Player.log`.
   - Because macOS `cfprefsd` ignores `HOME`, change each isolated `.app`'s `Info.plist` `CFBundleIdentifier` (e.g. `nl.noio.kingdom-two-crowns.ohmymods-253-mono`, `.ohmymods-253-pharaoh`, `.ohmymods-253-greece`) and re-sign adhoc (`codesign --force --deep --sign - KingdomTwoCrowns.app`) so `PlayerPrefs` never touches active Mac 2.4.0's `~/Library/Preferences/nl.noio.kingdom-two-crowns.plist`.

## Build & Test

```bash
# 1. Build (outputs to /tmp/ohmymods-mac253-dist by default; ./mono/build-mac247.sh remains a backward-compatible wrapper)
./mono/build-mac253.sh --game-root /Applications/ohmymods-253-mono

# 2. Build and install into an isolated Mac 2.5.3 Mono environment
./mono/build-mac253.sh --game-root /Applications/ohmymods-253-mono --install /Applications/ohmymods-253-mono

# 3. Run MonoCompatTests (probes OHMYMODS_MAC253_ROOT -> OHMYMODS_MAC247_ROOT -> /Applications/ohmymods-253-mono -> /Applications/ohmymods-247-mono)
.local/toolchains/dotnet10/dotnet run --project mono/tests/MonoCompatTests/MonoCompatTests.csproj -c Release \
  -p:BepInExCoreDir=/Applications/ohmymods-253-mono/BepInEx/core

# 4. Optional headless live smoke (JSON round-trip, 68/68 Palace manifest, 11 ModPanel tabs)
OHMYMODS_MONO_SMOKE_QUIT_SECONDS=6 OHMYMODS_MONO_SMOKE_TEST_UI=1 /Applications/ohmymods-253-mono/launch-isolated.sh
```

Set `OHMYMODS_MONO_SMOKE_TEST_SAVE=1` to probe a native save once after entering `Playing` in the isolated runtime. Allow time to load the test campaign before the quit deadline. With no quit timeout configured, the save smoke waits up to 60 seconds for gameplay and leaves the game open.

## Known Runtime Notes

- `[Error : BepInEx] Unable to start Unity log writer` is a benign upstream BepInEx `6.0.0-be.793` icall mismatch on Unity `6000.3.8f1`; `BepInEx/LogOutput.log` and console output work normally.
- The Mac Mono plugin ships `System.Text.Json.dll`, `System.Text.Encodings.Web.dll`, and `Microsoft.Bcl.AsyncInterfaces.dll` alongside `KingdomEnhancedMod.dll`. The preloader redirects `System.Buffers`, `System.Threading.Tasks.Extensions`, and `System.Numerics.Vectors` to Unity's `netstandard 2.1` type forwarders. The package excludes the five conflicting `netstandard2.0` DLLs for those assemblies plus `System.Memory.dll` and `System.Runtime.CompilerServices.Unsafe.dll`. The launcher detects these leftovers after an in-place upgrade.
