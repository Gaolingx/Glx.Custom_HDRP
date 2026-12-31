using System;
using Glx.DLSSRR.Contracts;
using UnityEngine;

namespace Glx.DLSSRR.Runtime
{
    [CreateAssetMenu(menuName = "GLX/DLSS RR Configuration")]
    public sealed class DlssRRConfiguration : ScriptableObject
    {
        public DlssRRRequestedMode mode;
        public DlssRRQualityMode quality = DlssRRQualityMode.Quality;
        public DlssRRPreset preset;
    }

    public sealed partial class DLSSRRRuntimeService
    {
        static DLSSRRRuntimeService instance;
        bool lockMode, lockQuality, lockPreset;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bootstrap()
        {
            instance?.Dispose();
            instance = null;
            if (DlssRRServiceRegistry.Service != null) return;
            instance = Boot(Resources.Load<DlssRRConfiguration>("DlssRRConfiguration"),
                Environment.GetCommandLineArgs(), DlssRRBackendRegistry.TryCreate, out _);
            instance.Register();
            Application.quitting += instance.Dispose;
        }

#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
        public static void EnsureEditorService()
        {
            if (Application.isPlaying && DlssRRServiceRegistry.Service == null) Bootstrap();
        }
#endif

        internal static DLSSRRRuntimeService Boot(DlssRRConfiguration defaults, string[] arguments,
            DlssRRBackendProvider provider, out string backendReason, Action<string> log = null)
        {
            IDlssRRBackend backend = null;
            backendReason = null;
            if (provider == null)
                backendReason = "No RR runtime backend provider is registered.";
            else if (!provider(defaults, out backend, out var reason))
            {
                backend = null;
                backendReason = string.IsNullOrWhiteSpace(reason) ? "No RR runtime backend available." : reason;
            }
            else if (backend == null)
                backendReason = "RR runtime backend provider returned no backend.";
            var service = new DLSSRRRuntimeService(backend, log: log, backendUnavailableReason: backendReason);
            service.Configure(defaults, arguments);
            DlssRRUserSettings.ApplySavedChoice(service);
            return service;
        }

        public bool Configure(DlssRRConfiguration defaults, string[] arguments)
        {
            var m = defaults != null ? defaults.mode : DlssRRRequestedMode.Off;
            var q = defaults ? defaults.quality : DlssRRQualityMode.Quality;
            var p = defaults ? defaults.preset : DlssRRPreset.Default;
            lockMode = lockQuality = lockPreset = false;
            userModeOverride = pipelinePermissionKnown = pipelineAllowsRayReconstruction = false;
            pipelineAllowsRRPresent = true;
            bool valid = true;
            if (arguments != null)
            {
                foreach (string arg in arguments)
                {
                    if (arg == null) continue;
                    if (arg.StartsWith("-glxRRMode=", StringComparison.OrdinalIgnoreCase))
                    {
                        lockMode = true;
                        valid &= Enum.TryParse(arg.Substring("-glxRRMode=".Length), true, out m);
                    }
                    else if (arg.StartsWith("-glxRRQuality=", StringComparison.OrdinalIgnoreCase))
                    {
                        lockQuality = true;
                        valid &= Enum.TryParse(arg.Substring("-glxRRQuality=".Length), true, out q);
                    }
                    else if (arg.StartsWith("-glxRRPreset=", StringComparison.OrdinalIgnoreCase))
                    {
                        lockPreset = true;
                        valid &= Enum.TryParse(arg.Substring("-glxRRPreset=".Length), true, out p);
                    }
                }
            }
            valid &= Enum.IsDefined(typeof(DlssRRRequestedMode), m) && NativeRRConvert.OptionsValid(q, p);
            if (!valid)
            {
                log("[Glx.DLSSRR][RR] Invalid configuration; RR disabled");
                lockMode = true;
                m = DlssRRRequestedMode.Off;
                q = DlssRRQualityMode.Quality;
                p = DlssRRPreset.Default;
            }
            if (requested != m || quality != q || preset != p)
            {
                requested = m;
                quality = q;
                preset = p;
                Changed();
            }
            return valid;
        }
    }
}
