#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.IO;
using UnityEngine.Experimental.Rendering;

namespace UnityEngine.Rendering.HighDefinition
{
    [RequireComponent(typeof(Camera)), DisallowMultipleComponent]
    public sealed class RRGuideDebug : MonoBehaviour
    {
        public enum Channel { Off, Diffuse, Specular, Normal, Roughness, Distance, BeforeTransparency, Scattering, Motion, Depth, Jitter }
        public Shader captureShader;
        public ComputeShader unpackShader;
        public Channel channel;
        Texture2D m_Image;
        Channel m_Shown;
        string m_Status;
        bool m_Requested;

#if UNITY_EDITOR
        void Reset()
        {
            const string root = "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/RR/";
            captureShader = UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>(root + "RRGuideCapture.shader");
            unpackShader = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>(root + "RRGuideUnpack.compute");
        }
#endif
        void OnDisable() => Clear();

        void Clear()
        {
            m_Requested = false;
            CoreUtils.Destroy(m_Image);
            m_Image = null;
        }

        void Update()
        {
            if (!m_Requested) return;
            m_Requested = false;
            Capture();
        }

        public bool Capture()
        {
            Clear();
            m_Status = "Guide unavailable";
            if (!captureShader || !unpackShader)
            {
                var assets = Resources.Load<RRGuideAssets>(RRGuideAssets.ResourceName);
                if (!captureShader && assets) captureShader = assets.captureShader;
                if (!unpackShader && assets) unpackShader = assets.unpackShader;
            }
            if (channel == Channel.Off || !captureShader || !unpackShader || !SystemInfo.supportsAsyncGPUReadback ||
                RRGuideCapture.Request != null || Camera.current != null || !Application.isPlaying) return false;
            var target = GetComponent<Camera>();
            var material = CoreUtils.CreateEngineMaterial(captureShader);
            using var resources = new RRGuideResources();
            ulong lease = 0;
            byte[] pixels = null;
            var selected = channel;
            Vector2Int size = default;
            int frame = Time.frameCount;
            RRGuideCapture Begin(HDCamera hd, GraphicsFormat format)
            {
                if (hd.camera != target || lease != 0 || hd.IsDLSSRREnabled() || hd.IsDLSSEnabled()) return null;
                size = new Vector2Int(hd.actualWidth, hd.actualHeight);
                var layout = new RRInputCapture(size, size, format, hd.frameSettings.IsEnabled(FrameSettingsField.SubsurfaceScattering));
                if (!resources.TryAcquire(layout, out lease)) return null;
                var jitter = hd.taaJitter;
                return new RRGuideCapture(resources, lease, material, unpack: new RRGuideUnpackPass(unpackShader))
                {
                    preview = (graph, capture) => capture.Preview(graph, selected, jitter, r =>
                    {
                        if (!r.hasError) pixels = r.GetData<byte>().ToArray();
                    })
                };
            }
            try
            {
                RRGuideCapture.Request = Begin;
                target.Render();
            }
            finally
            {
                RRGuideCapture.Request = null;
                if (lease != 0)
                {
                    AsyncGPUReadback.WaitAllRequests();
                    resources.Retire(lease);
                }
                CoreUtils.Destroy(material);
            }
            if (pixels == null) return false;
            m_Image = new Texture2D(size.x, size.y, TextureFormat.RGBA32, false, true);
            m_Image.LoadRawTextureData(pixels);
            m_Image.Apply(false);
            m_Shown = selected;
            m_Status = $"{selected}  {size.x}x{size.y}  frame {frame}";
            return true;
        }

        public string Export()
        {
            if (!m_Image || channel != m_Shown) return null;
            var path = Path.Combine(Application.persistentDataPath, $"RR_{m_Shown}_{Guid.NewGuid():N}.png");
            File.WriteAllBytes(path, m_Image.EncodeToPNG());
            return path;
        }

        void OnGUI()
        {
            if (channel == Channel.Off) return;
            if (GUI.Button(new Rect(8, 8, 160, 28), channel.ToString()))
                channel = channel == Channel.Jitter ? Channel.Diffuse : channel + 1;
            if (GUI.Button(new Rect(172, 8, 95, 28), "Capture")) m_Requested = true;
            if (!m_Image || channel != m_Shown)
            {
                if (!m_Image) GUI.Label(new Rect(8, 40, 320, 24), m_Status ?? "Select a guide and capture");
                return;
            }
            if (GUI.Button(new Rect(271, 8, 95, 28), "Save PNG")) Debug.Log(Export());
            GUI.Label(new Rect(8, 40, 480, 24), m_Status);
            GUI.DrawTexture(new Rect(8, 68, Screen.width - 16, Screen.height - 76), m_Image, ScaleMode.ScaleToFit);
        }
    }
}
#endif
