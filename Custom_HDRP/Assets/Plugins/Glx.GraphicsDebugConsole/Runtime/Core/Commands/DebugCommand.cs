using System;

namespace Glx.GraphicsDebug.Core
{
    public enum CommandPhase
    {
        Immediate,
        Display,
        Pipeline
    }

    public enum CommandKind
    {
        SetTargetFrameRate,
        SetVSync,
        TogglePerfHud,
        SetPerfSampling,
        SetPanelExpanded,
        SetFullScreenMode,
        SetResolution,
        SwitchQualityPreset,
        EditRpField,
        ApplyRpEdits,
        ResetRpDrafts,
        RestoreRpOriginal,
        ExportLogs,
        QuitGame,
        EditVolumeField,
        RestoreVolumeEdits,
        SetVolumeScanning,
        SetGlobalMaterialMipBiasOverride,
        SetLodCrossFade,
        SetTextureMipmapLimit
    }

    public readonly struct DebugCommand
    {
        public readonly CommandKind Kind;
        public readonly CommandPhase Phase;
        public readonly string Key;
        public readonly object Payload;

        public DebugCommand(CommandKind kind, CommandPhase phase, string key, object payload)
        {
            Kind = kind;
            Phase = phase;
            Key = key;
            Payload = payload;
        }

        public override string ToString()
        {
            return Kind + ":" + Phase + ":" + Key;
        }
    }
}
