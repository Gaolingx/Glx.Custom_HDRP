using UnityEngine;
using Glx.GraphicsDebug.Core;
using Glx.GraphicsDebug.Runtime.Catalog;
using Glx.GraphicsDebug.Runtime.Scheduling;

namespace Glx.GraphicsDebug.Runtime.Bootstrap
{
    public sealed class DebugConsoleBootstrap : MonoBehaviour
    {
        private static DebugConsoleBootstrap s_Instance;
        [SerializeField] private FeatureCoverageAsset featureCoverage;
        [SerializeField] private bool installOnAwake = true;

        private DebugConsoleScheduler _scheduler;
        private DebugConsoleFacade _facade;

        public static DebugConsoleBootstrap Instance => s_Instance;
        public IDebugConsole Console => _facade;

        private void Awake()
        {
            if (s_Instance != null && s_Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            s_Instance = this;
            DontDestroyOnLoad(gameObject);
            _scheduler = GetComponent<DebugConsoleScheduler>();
            if (_scheduler == null)
                _scheduler = gameObject.AddComponent<DebugConsoleScheduler>();
            _facade = DebugUiInstaller.Install(this, _scheduler, featureCoverage, installOnAwake);
        }

        public void Install()
        {
            if (_facade == null)
            {
                if (_scheduler == null)
                {
                    _scheduler = GetComponent<DebugConsoleScheduler>();
                    if (_scheduler == null)
                        _scheduler = gameObject.AddComponent<DebugConsoleScheduler>();
                }
                _facade = DebugUiInstaller.Install(this, _scheduler, featureCoverage, true);
                return;
            }
            _facade.Install();
        }

        public void Shutdown()
        {
            _facade?.Shutdown();
        }

        private void OnApplicationQuit()
        {
            Shutdown();
        }

        private void OnDestroy()
        {
            if (_facade != null)
                _facade.Shutdown();
            if (s_Instance == this)
                s_Instance = null;
        }
    }
}
