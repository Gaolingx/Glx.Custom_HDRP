using UnityEngine;

namespace UnityEngine.Rendering.HighDefinition
{
    // Serialized references keep the hidden guide shaders and compute kernels in Player builds.
    public sealed class RRGuideAssets : ScriptableObject
    {
        internal const string ResourceName = "RRGuideAssets";
        public Shader captureShader;
        public ComputeShader unpackShader;
    }
}
