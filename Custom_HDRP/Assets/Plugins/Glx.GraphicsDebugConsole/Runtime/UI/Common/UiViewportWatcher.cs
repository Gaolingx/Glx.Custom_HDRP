using UnityEngine;

namespace Glx.GraphicsDebug.UI
{
    public sealed class UiViewportWatcher : MonoBehaviour
    {
        [SerializeField] private ResponsiveLayoutController controller;
        private ViewportMetrics _observed;
        private bool _hasObserved;
        private bool _pending;
        private int _changeFrame;
        private bool _dimensionsChanged;
        private bool _applying;

        public void SetController(ResponsiveLayoutController value)
        {
            controller = value;
            _hasObserved = false;
            _pending = true;
            _changeFrame = Time.frameCount;
        }

        private void OnEnable()
        {
            _hasObserved = false;
            _pending = true;
            _changeFrame = Time.frameCount;
        }

        private void Update()
        {
            if (controller == null)
            {
                controller = GetComponent<ResponsiveLayoutController>();
            }
            if (controller == null)
            {
                return;
            }

            ViewportMetrics current = controller.ReadMetrics();
            if (!_hasObserved || _dimensionsChanged || !UiMetrics.Approximately(current, _observed))
            {
                _observed = current;
                _hasObserved = true;
                _dimensionsChanged = false;
                _pending = true;
                _changeFrame = Time.frameCount;
            }

            if (_pending && Time.frameCount > _changeFrame)
            {
                _pending = false;
                _dimensionsChanged = false;
                _applying = true;
                controller.Apply(ResponsiveLayoutSolver.Solve(_observed));
                _applying = false;
                _dimensionsChanged = false;
            }
        }

        private void OnRectTransformDimensionsChange()
        {
            if (!_applying)
            {
                _dimensionsChanged = true;
            }
        }

        public void RequestRebuild()
        {
            _pending = true;
            _changeFrame = Time.frameCount;
        }
    }
}
