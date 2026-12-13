# Mac 2.4.7 Mono Compatibility Layer (`mono/`)

Zero-fork compatibility layer that compiles the entire `il2cpp/` mainline gameplay codebase (416 shared `.cs` files + 295 embedded assets) onto **Kingdom Two Crowns Mac 2.4.7** (`BuildInfo = 2.5.0 rev 25916`, Unity `6000.3.8f1`, Mono `6.13.0`, Mach-O Universal 2 ARM64/x86_64) via **BepInEx 6 Mono** (`6.0.0-be.793`, Doorstop `4.6.0`).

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
2. **Isolated Mac 2.4.7 Mono Runtime Directory** (e.g. `/Applications/ohmymods-247-mono/`):
   - Extract `KingdomTwoCrowns.app` (2.4.7 Mono) into `/Applications/ohmymods-247-mono/`.
   - Create symlink `KingdomTwoCrowns_Data -> KingdomTwoCrowns.app/Contents/Resources/Data`.
   - Install **BepInEx `6.0.0-be.793` (`BepInEx-Unity.Mono-macos-universal`)** with Doorstop `4.6.0`.
   - Set **`ForceBepInExTTYDriver = true`** in `BepInEx/config/BepInEx.cfg` (see `BepInEx.mac247.cfg.example`) so non-TTY / Finder / Steam launches do not crash `UnityPreloader.Run()` via Mono's `CStreamWriter`.
3. **Save & Preferences Isolation (Mandatory before first launch)**:
   - Override `HOME`, `CFFIXED_USER_HOME`, and `XDG_DATA_HOME` to a private directory (e.g. `/Applications/ohmymods-247-mono/isolated-home`) to isolate `persistentDataPath`, `GSE Saves`, and `Player.log`.
   - Because macOS `cfprefsd` ignores `HOME`, change the isolated `.app`'s `Info.plist` `CFBundleIdentifier` (e.g. `nl.noio.kingdom-two-crowns.ohmymods-247-mono`) and re-sign adhoc (`codesign --force --deep --sign - KingdomTwoCrowns.app`) so `PlayerPrefs` never touches active Mac 2.4.0's `~/Library/Preferences/nl.noio.kingdom-two-crowns.plist`.

## Build & Test

```bash
# 1. Build (outputs to /tmp/ohmymods-mac247-dist by default)
./mono/build-mac247.sh --game-root /Applications/ohmymods-247-mono

# 2. Build and install into the isolated Mac 2.4.7 Mono environment
./mono/build-mac247.sh --game-root /Applications/ohmymods-247-mono --install /Applications/ohmymods-247-mono

# 3. Run MonoCompatTests
.local/toolchains/dotnet10/dotnet run --project mono/tests/MonoCompatTests/MonoCompatTests.csproj -c Release \
  -p:BepInExCoreDir=/Applications/ohmymods-247-mono/BepInEx/core

# 4. Optional headless live smoke (cold boot + 68/68 Palace manifest + all 11 ModPanel OnGUI tabs)
OHMYMODS_MONO_SMOKE_QUIT_SECONDS=6 OHMYMODS_MONO_SMOKE_TEST_UI=1 /Applications/ohmymods-247-mono/launch-isolated.sh
```

## Known Runtime Notes

- `[Error : BepInEx] Unable to start Unity log writer` is a benign upstream BepInEx `6.0.0-be.793` icall mismatch on Unity `6000.3.8f1`; `BepInEx/LogOutput.log` and console output work normally.
- On Mac 2.4.7 Mono, `System.Text.Json 8.0.5` and its NuGet runtime assemblies are deployed alongside `KingdomEnhancedMod.dll` (`CopyLocalLockFileAssemblies=true`) and coexist cleanly with the game's `Managed/System.Memory.dll` facade.
