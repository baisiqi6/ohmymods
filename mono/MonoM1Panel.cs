#if MONO_M1_CORE
using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace KingdomEnhancedMod;

public class ModPanel : MonoBehaviour
{
    private static ModPanel _instance;
    private static bool _shown;
    internal static bool IsShown => _shown;

    private ModPanelStyles _styles;
    private LocalSaveRedirectPolicy.Resolution _saveRedirect;
    private string _runtimeDetails;

    public static void EnsureCreated()
    {
        if (_instance != null) return;
        var host = new GameObject("KingdomEnhancedMod_MonoM1Panel");
        DontDestroyOnLoad(host);
        host.hideFlags = HideFlags.HideAndDontSave;
        _instance = host.AddComponent<ModPanel>();
    }

    private void Update()
    {
        PatchDiag_FrameWatch.Tick();
        using var timing = new PatchDiag_FrameWatch.Timing(FrameWatchSection.Update);
        bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        if (Input.GetKeyDown(KeyCode.F5) || (ctrl && Input.GetKeyDown(KeyCode.F10))) _shown = !_shown;
        if (Input.GetKeyDown(KeyCode.Escape)) _shown = false;

        PatchUI_PanelFocus.Tick();
        WorldConfigProfiles.Tick();
        WallEngineerRuntime.Tick(Managers.Inst, Time.time);
        GreekScaleScope.Tick();
        PatchWorld_OptionalVegetation.Tick();
    }

    private void FixedUpdate() => PatchDiag_FrameWatch.RecordFixedStep();

    private void OnGUI()
    {
        if (!_shown) return;
        _styles ??= ModPanelStyles.Create(GUI.skin);
        _saveRedirect ??= LocalSaveRedirectPolicy.Resolve(BepInEx.Paths.GameRootPath);
        _runtimeDetails ??= $"Unity {Application.unityVersion} · {RuntimeInformation.ProcessArchitecture} · build {BuildInfo.revision}";

        const float panelWidth = 680f, panelHeight = 513f, margin = ModPanelLayout.PanelMargin;
        float scale = Mathf.Min(1f, Screen.width / (panelWidth + 24f), Screen.height / (panelHeight + 24f));
        if (scale <= 0f) return;
        var origin = new Vector3((Screen.width - panelWidth * scale) * 0.5f,
            (Screen.height - panelHeight * scale) * 0.5f, 0f);

        var oldMatrix = GUI.matrix;
        var oldSkin = GUI.skin;
        int oldDepth = GUI.depth;
        GUI.matrix = oldMatrix * Matrix4x4.TRS(origin, Quaternion.identity, new Vector3(scale, scale, 1f));
        GUI.skin = _styles.Skin;
        GUI.depth = -100;
        try
        {
            ModPanelControls.DrawPanelSurface(new Rect(0f, 0f, panelWidth, panelHeight), _styles);
            GUI.Label(new Rect(margin, 18f, 430f, 42f), "OhMyMods", _styles.Title);
            if (GUI.Button(new Rect(panelWidth - margin - 118f, 18f, 118f, 36f), "Close · Esc", _styles.Button))
                _shown = false;

            ImGuiCompat.DrawTexture(new Rect(margin, 66f, panelWidth - 2f * margin, 1f), _styles.TrackTexture);
            GUI.BeginGroup(new Rect(margin, 80f, panelWidth - 2f * margin, panelHeight - 80f));
            try { DrawCards(panelWidth - 2f * margin); }
            finally { GUI.EndGroup(); }
        }
        finally
        {
            GUI.depth = oldDepth;
            GUI.skin = oldSkin;
            GUI.matrix = oldMatrix;
        }
    }

    private void DrawCards(float width)
    {
        float y = 0f;
        bool enabled = ModConfig.Enabled.Value;
        float controlY = ModPanelLayout.DrawWideCard(ref y, width, "Mod settings", enabled ? "Enabled" : "Disabled",
            "Gameplay speed hooks are outside M1.", _styles, $"Configured speed multiplier: {ModConfig.SpeedMultiplier.Value:0.##}×");
        if (GUI.Button(new Rect(16f, controlY, 152f, 32f), enabled ? "Disable" : "Enable", _styles.Button))
            ModConfig.Enabled.Value = !enabled;

        bool redirected = _saveRedirect.Enabled && string.Equals(Filer.folder, _saveRedirect.TargetFolder, StringComparison.Ordinal);
        ModPanelLayout.DrawWideCard(ref y, width, "Local saves", redirected ? "Redirected" : "Game default",
            WorldConfigProfiles.PanelSubtitleText, _styles);
        ModPanelLayout.DrawWideCard(ref y, width, "Mac 2.4.7 Mono", "M1", _runtimeDetails, _styles);
    }

    private void OnDestroy()
    {
        _shown = false;
        PatchUI_PanelFocus.Tick();
        WallEngineerRuntime.Reset();
        _styles?.Dispose();
    }
}
#endif
