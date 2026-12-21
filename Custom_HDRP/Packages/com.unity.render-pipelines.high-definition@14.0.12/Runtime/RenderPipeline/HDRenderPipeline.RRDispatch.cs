using Glx.DLSSRR.Contracts;
using UnityEngine.Rendering;

namespace UnityEngine.Rendering.HighDefinition
{
    public partial class HDRenderPipeline
    {
        private DlssRRActiveMode FinalizeRRPreflight(HDCamera hdCamera, CullingResults cullingResults)
        {
            return DlssRRActiveMode.Off;
        }
    }
}
