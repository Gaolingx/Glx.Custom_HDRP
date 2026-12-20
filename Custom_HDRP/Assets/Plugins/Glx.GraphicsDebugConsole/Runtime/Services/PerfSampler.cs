using System;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace Glx.GraphicsDebug.Runtime
{
    public readonly struct PerfSample
    {
        public readonly bool IsAvailable;
        public readonly float Fps;
        public readonly float FrameMs;
        public readonly float WorstFrameMs;
        public readonly float MainThreadMs;
        public readonly float RenderThreadMs;
        public readonly long SystemMemoryBytes;
        public readonly long ReservedMemoryBytes;
        public readonly long DrawCalls;
        public readonly long Batches;
        public readonly long SavedByBatching;
        public readonly long SetPassCalls;
        public readonly long Triangles;
        public readonly long Vertices;
        public readonly long ShadowCasters;
        public readonly long VisibleSkinnedMeshes;
        public readonly int AnimationsPlaying;
        public readonly int AnimatorsPlaying;
        public readonly int ParticleCount;
        public readonly int ParticleEmitterCount;
        public readonly int ScreenWidth;
        public readonly int ScreenHeight;
        public readonly int RenderWidth;
        public readonly int RenderHeight;
        public readonly float CpuLoadPercent;
        public readonly float GpuLoadPercent;

        public PerfSample(
            bool isAvailable,
            float fps,
            float frameMs,
            float worstFrameMs,
            float mainThreadMs,
            float renderThreadMs,
            long systemMemoryBytes,
            long reservedMemoryBytes,
            long drawCalls,
            long batches,
            long savedByBatching,
            long setPassCalls,
            long triangles,
            long vertices,
            long shadowCasters,
            long visibleSkinnedMeshes,
            int animationsPlaying,
            int animatorsPlaying,
            int particleCount,
            int particleEmitterCount,
            int screenWidth,
            int screenHeight,
            int renderWidth,
            int renderHeight,
            float cpuLoadPercent,
            float gpuLoadPercent)
        {
            IsAvailable = isAvailable;
            Fps = fps;
            FrameMs = frameMs;
            WorstFrameMs = worstFrameMs;
            MainThreadMs = mainThreadMs;
            RenderThreadMs = renderThreadMs;
            SystemMemoryBytes = systemMemoryBytes;
            ReservedMemoryBytes = reservedMemoryBytes;
            DrawCalls = drawCalls;
            Batches = batches;
            SavedByBatching = savedByBatching;
            SetPassCalls = setPassCalls;
            Triangles = triangles;
            Vertices = vertices;
            ShadowCasters = shadowCasters;
            VisibleSkinnedMeshes = visibleSkinnedMeshes;
            AnimationsPlaying = animationsPlaying;
            AnimatorsPlaying = animatorsPlaying;
            ParticleCount = particleCount;
            ParticleEmitterCount = particleEmitterCount;
            ScreenWidth = screenWidth;
            ScreenHeight = screenHeight;
            RenderWidth = renderWidth;
            RenderHeight = renderHeight;
            CpuLoadPercent = cpuLoadPercent;
            GpuLoadPercent = gpuLoadPercent;
        }

        public static PerfSample NotAvailable
        {
            get
            {
                return new PerfSample(
                    false,
                    float.NaN,
                    float.NaN,
                    float.NaN,
                    float.NaN,
                    float.NaN,
                    -1,
                    -1,
                    -1,
                    -1,
                    -1,
                    -1,
                    -1,
                    -1,
                    -1,
                    -1,
                    -1,
                    -1,
                    -1,
                    -1,
                    -1,
                    -1,
                    -1,
                    -1,
                    float.NaN,
                    float.NaN);
            }
        }
    }

    public sealed class PerfSampler : IDisposable
    {
        private sealed class RecorderSlot
        {
            public readonly ProfilerCategory Category;
            public readonly string Name;
            public ProfilerRecorder Recorder;
            public bool Started;

            public RecorderSlot(ProfilerCategory category, string name)
            {
                Category = category;
                Name = name;
            }
        }

        private readonly List<RecorderSlot> recorders = new List<RecorderSlot>
        {
            new RecorderSlot(ProfilerCategory.Render, "Main Thread"),
            new RecorderSlot(ProfilerCategory.Memory, "Total Used Memory"),
            new RecorderSlot(ProfilerCategory.Memory, "Total Reserved Memory"),
            new RecorderSlot(ProfilerCategory.Render, "Draw Calls Count"),
            new RecorderSlot(ProfilerCategory.Render, "Batches Count"),
            new RecorderSlot(ProfilerCategory.Render, "SetPass Calls Count"),
            new RecorderSlot(ProfilerCategory.Render, "Triangles Count"),
            new RecorderSlot(ProfilerCategory.Render, "Vertices Count"),
            new RecorderSlot(ProfilerCategory.Render, "Shadow Casters Count"),
            new RecorderSlot(ProfilerCategory.Render, "Visible Skinned Meshes Count"),
            new RecorderSlot(ProfilerCategory.Render, "Static Batched Draw Calls Count"),
            new RecorderSlot(ProfilerCategory.Render, "Dynamic Batched Draw Calls Count"),
            new RecorderSlot(ProfilerCategory.Render, "Instanced Batched Draw Calls Count"),
            new RecorderSlot(ProfilerCategory.Render, "CPU Render Thread Frame Time")
        };

        private readonly SystemLoadSampler loadSampler = new SystemLoadSampler();
        private bool disposed;
        private bool visible;
        private bool running;
        private float windowSeconds;
        private int windowFrames;
        private float worstFrameMs;
        private float completedFps = float.NaN;
        private float completedFrameMs = float.NaN;
        private float completedWorstFrameMs = float.NaN;
        private int particleCount = -1;
        private int particleEmitterCount = -1;
        private int animationsPlaying = -1;
        private int animatorsPlaying = -1;
        private PerfSample lastSample = PerfSample.NotAvailable;

        public bool IsVisible { get { return visible; } }
        public bool IsRunning { get { return running; } }
        public PerfSample LastSample { get { return lastSample; } }

        public void SetVisible(bool isVisible)
        {
            if (disposed)
                return;

            visible = isVisible;
            if (visible)
                Start();
            else
                Stop();
        }

        public void Start()
        {
            if (disposed || running)
                return;

            visible = true;
            ResetWindow();
            ResetCompletedWindow();
            particleCount = -1;
            particleEmitterCount = -1;
            animationsPlaying = -1;
            animatorsPlaying = -1;
            lastSample = PerfSample.NotAvailable;
            running = true;
            UpdateSceneStats();
            try
            {
                loadSampler.Start();
            }
            catch
            {
            }
            for (int i = 0; i < recorders.Count; i++)
            {
                RecorderSlot slot = recorders[i];
                try
                {
                    slot.Recorder = ProfilerRecorder.StartNew(slot.Category, slot.Name, 8);
                    slot.Started = slot.Recorder.Valid;
                    if (!slot.Started)
                        slot.Recorder.Dispose();
                }
                catch
                {
                    try
                    {
                        slot.Recorder.Dispose();
                    }
                    catch
                    {
                    }

                    slot.Started = false;
                }
            }
        }

        public void Stop()
        {
            try
            {
                loadSampler.Stop();
            }
            catch
            {
            }
            if (!running)
            {
                lastSample = PerfSample.NotAvailable;
                ResetWindow();
                ResetCompletedWindow();
                return;
            }

            for (int i = 0; i < recorders.Count; i++)
            {
                RecorderSlot slot = recorders[i];
                if (!slot.Started)
                    continue;

                try
                {
                    slot.Recorder.Dispose();
                }
                catch
                {
                }

                slot.Started = false;
            }

            running = false;
            lastSample = PerfSample.NotAvailable;
            particleCount = -1;
            particleEmitterCount = -1;
            animationsPlaying = -1;
            animatorsPlaying = -1;
            ResetWindow();
            ResetCompletedWindow();
        }

        public PerfSample Sample(float unscaledDeltaTime)
        {
            if (disposed || !visible || !running || !HasValidRecorder())
            {
                lastSample = PerfSample.NotAvailable;
                return lastSample;
            }

            if (unscaledDeltaTime > 0f && !float.IsNaN(unscaledDeltaTime) && !float.IsInfinity(unscaledDeltaTime))
            {
                windowSeconds += unscaledDeltaTime;
                windowFrames++;
                float frameMs = unscaledDeltaTime * 1000f;
                if (frameMs > worstFrameMs)
                    worstFrameMs = frameMs;
            }

            if (windowSeconds >= 0.5f && windowFrames > 0)
            {
                completedFps = windowFrames / windowSeconds;
                completedFrameMs = 1000f / completedFps;
                completedWorstFrameMs = worstFrameMs;
                ResetWindow();
                UpdateSceneStats();
            }

            try
            {
                loadSampler.Sample();
            }
            catch
            {
            }

            int screenWidth;
            int screenHeight;
            ReadScreenSize(out screenWidth, out screenHeight);
            float scale = ReadDynamicResolutionScale();
            int renderWidth = screenWidth > 0 ? Mathf.Clamp(Mathf.RoundToInt(screenWidth * scale), 1, screenWidth) : -1;
            int renderHeight = screenHeight > 0 ? Mathf.Clamp(Mathf.RoundToInt(screenHeight * scale), 1, screenHeight) : -1;

            lastSample = new PerfSample(
                true,
                completedFps,
                completedFrameMs,
                completedWorstFrameMs,
                ReadMilliseconds(0),
                ReadMilliseconds(13),
                ReadValue(1),
                ReadValue(2),
                ReadValue(3),
                ReadValue(4),
                ReadSavedByBatching(),
                ReadValue(5),
                ReadValue(6),
                ReadValue(7),
                ReadValue(8),
                ReadValue(9),
                animationsPlaying,
                animatorsPlaying,
                particleCount,
                particleEmitterCount,
                screenWidth,
                screenHeight,
                renderWidth,
                renderHeight,
                loadSampler.CpuPercent,
                loadSampler.GpuPercent);
            return lastSample;
        }

        public void Dispose()
        {
            if (disposed)
                return;

            Stop();
            try
            {
                loadSampler.Dispose();
            }
            catch
            {
            }
            disposed = true;
            visible = false;
        }

        private long ReadSavedByBatching()
        {
            long total = -1;
            for (int i = 10; i <= 12; i++)
            {
                long value = ReadValue(i);
                if (value < 0)
                    continue;
                if (total < 0)
                    total = 0;
                total += value;
            }
            return total;
        }

        private void UpdateSceneStats()
        {
            UpdateParticleStats();
            UpdateAnimationStats();
        }

        private void UpdateParticleStats()
        {
            try
            {
                ParticleSystem[] systems = UnityEngine.Object.FindObjectsByType<ParticleSystem>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                int emitters = 0;
                int particles = 0;
                for (int i = 0; i < systems.Length; i++)
                {
                    ParticleSystem system = systems[i];
                    if (system == null || !system.gameObject.activeInHierarchy)
                        continue;
                    emitters++;
                    particles += system.particleCount;
                }
                particleEmitterCount = emitters;
                particleCount = particles;
            }
            catch
            {
                particleEmitterCount = -1;
                particleCount = -1;
            }
        }

        private void UpdateAnimationStats()
        {
            try
            {
                Animation[] animations = UnityEngine.Object.FindObjectsByType<Animation>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                int playingAnimations = 0;
                for (int i = 0; i < animations.Length; i++)
                {
                    Animation animation = animations[i];
                    if (animation != null && animation.isActiveAndEnabled && animation.isPlaying)
                        playingAnimations++;
                }
                animationsPlaying = playingAnimations;
            }
            catch
            {
                animationsPlaying = -1;
            }

            try
            {
                Animator[] animators = UnityEngine.Object.FindObjectsByType<Animator>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                int playingAnimators = 0;
                for (int i = 0; i < animators.Length; i++)
                {
                    Animator animator = animators[i];
                    if (animator != null && animator.isActiveAndEnabled && animator.runtimeAnimatorController != null && animator.layerCount > 0)
                        playingAnimators++;
                }
                animatorsPlaying = playingAnimators;
            }
            catch
            {
                animatorsPlaying = -1;
            }
        }

        private static void ReadScreenSize(out int width, out int height)
        {
            try
            {
                width = Screen.width;
                height = Screen.height;
            }
            catch
            {
                width = -1;
                height = -1;
            }
            if (width <= 0)
                width = -1;
            if (height <= 0)
                height = -1;
        }

        private static float ReadDynamicResolutionScale()
        {
            try
            {
                DynamicResolutionHandler handler = DynamicResolutionHandler.instance;
                if (handler == null)
                    return 1f;
                float scale = handler.GetCurrentScale();
                if (float.IsNaN(scale) || float.IsInfinity(scale) || scale <= 0f)
                    return 1f;
                return scale > 1f ? 1f : scale;
            }
            catch
            {
                return 1f;
            }
        }

        private bool HasValidRecorder()
        {
            for (int i = 0; i < recorders.Count; i++)
            {
                RecorderSlot slot = recorders[i];
                if (!slot.Started)
                    continue;

                try
                {
                    if (slot.Recorder.Valid)
                        return true;
                }
                catch
                {
                }
            }

            return false;
        }

        private float ReadMilliseconds(int index)
        {
            long value = ReadValue(index);
            return value < 0 ? float.NaN : value / 1000000f;
        }

        private long ReadValue(int index)
        {
            if (index < 0 || index >= recorders.Count)
                return -1;

            RecorderSlot slot = recorders[index];
            if (!slot.Started)
                return -1;

            try
            {
                return slot.Recorder.Valid ? slot.Recorder.LastValue : -1;
            }
            catch
            {
                return -1;
            }
        }

        private void ResetWindow()
        {
            windowSeconds = 0f;
            windowFrames = 0;
            worstFrameMs = 0f;
        }

        private void ResetCompletedWindow()
        {
            completedFps = float.NaN;
            completedFrameMs = float.NaN;
            completedWorstFrameMs = float.NaN;
        }
    }
}
