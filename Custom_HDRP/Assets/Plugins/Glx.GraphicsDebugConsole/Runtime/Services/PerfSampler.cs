using System;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;

namespace Glx.GraphicsDebug.Runtime
{
    public readonly struct PerfSample
    {
        public readonly bool IsAvailable;
        public readonly float Fps;
        public readonly float FrameMs;
        public readonly float WorstFrameMs;
        public readonly float MainThreadMs;
        public readonly long SystemMemoryBytes;
        public readonly long ReservedMemoryBytes;
        public readonly long DrawCalls;
        public readonly long Batches;
        public readonly long SetPassCalls;
        public readonly long Triangles;
        public readonly long Vertices;

        public PerfSample(
            bool isAvailable,
            float fps,
            float frameMs,
            float worstFrameMs,
            float mainThreadMs,
            long systemMemoryBytes,
            long reservedMemoryBytes,
            long drawCalls,
            long batches,
            long setPassCalls,
            long triangles,
            long vertices)
        {
            IsAvailable = isAvailable;
            Fps = fps;
            FrameMs = frameMs;
            WorstFrameMs = worstFrameMs;
            MainThreadMs = mainThreadMs;
            SystemMemoryBytes = systemMemoryBytes;
            ReservedMemoryBytes = reservedMemoryBytes;
            DrawCalls = drawCalls;
            Batches = batches;
            SetPassCalls = setPassCalls;
            Triangles = triangles;
            Vertices = vertices;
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
                    -1,
                    -1,
                    -1,
                    -1,
                    -1,
                    -1,
                    -1);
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
            new RecorderSlot(ProfilerCategory.Render, "Vertices Count")
        };

        private bool disposed;
        private bool visible;
        private bool running;
        private float windowSeconds;
        private int windowFrames;
        private float worstFrameMs;
        private float completedFps = float.NaN;
        private float completedFrameMs = float.NaN;
        private float completedWorstFrameMs = float.NaN;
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
            lastSample = PerfSample.NotAvailable;
            running = true;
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
            }

            lastSample = new PerfSample(
                true,
                completedFps,
                completedFrameMs,
                completedWorstFrameMs,
                ReadMilliseconds(0),
                ReadValue(1),
                ReadValue(2),
                ReadValue(3),
                ReadValue(4),
                ReadValue(5),
                ReadValue(6),
                ReadValue(7));
            return lastSample;
        }

        public void Dispose()
        {
            if (disposed)
                return;

            Stop();
            disposed = true;
            visible = false;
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
