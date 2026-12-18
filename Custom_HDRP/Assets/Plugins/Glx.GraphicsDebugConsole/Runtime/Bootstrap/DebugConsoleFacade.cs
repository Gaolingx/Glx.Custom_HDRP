using System;
using Glx.GraphicsDebug.Core;
using Glx.GraphicsDebug.Runtime.Catalog;
using Glx.GraphicsDebug.Runtime.Scheduling;

namespace Glx.GraphicsDebug.Runtime.Bootstrap
{
    public sealed class DebugConsoleFacade : IDebugConsole, ICommandBus, IStateSource
    {
        private readonly DebugConsoleScheduler _scheduler;
        private readonly FeatureCoverageAsset _coverage;
        private bool _installed;

        public DebugConsoleFacade(DebugConsoleScheduler scheduler, FeatureCoverageAsset coverage = null)
        {
            _scheduler = scheduler;
            _coverage = coverage;
        }

        public ICommandBus Commands => this;
        public IStateSource States => this;
        public DebugStateSnapshot Current => _scheduler != null ? _scheduler.CurrentState : null;
        public event Action<DebugStateSnapshot> Changed;
        public event Action<string> Warning;

        public void Install()
        {
            if (_installed || _scheduler == null)
                return;
            _scheduler.StateChanged += OnStateChanged;
            _scheduler.Warning += OnWarning;
            _scheduler.Install(_coverage);
            _installed = true;
        }

        public void Shutdown()
        {
            if (!_installed || _scheduler == null)
                return;
            _scheduler.StateChanged -= OnStateChanged;
            _scheduler.Warning -= OnWarning;
            _scheduler.Shutdown();
            _installed = false;
        }

        public void Send(in DebugCommand command)
        {
            if (_installed && _scheduler != null)
                _scheduler.Enqueue(command);
        }

        private void OnStateChanged(DebugStateSnapshot state)
        {
            Changed?.Invoke(state);
        }

        private void OnWarning(string message)
        {
            Warning?.Invoke(message);
        }
    }
}
