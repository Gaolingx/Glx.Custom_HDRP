using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Glx.GraphicsDebug.Core;

namespace Glx.GraphicsDebug.UI
{
    public sealed class VolumePageView : MonoBehaviour
    {
        [SerializeField] private TMP_Text summaryText;
        [SerializeField] private TMP_Text hintText;
        [SerializeField] private VolumeTreeView tree;
        [SerializeField] private TMP_Text pendingLabelText;
        [SerializeField] private Button restoreButton;
        private IStateSource _states;
        private ICommandBus _commands;
        private VolumeSnapshot _snapshot;
        private bool _busy;
        private bool _wired;

        public VolumeTreeView Tree
        {
            get { return tree; }
        }

        public void Bind(IStateSource states, ICommandBus commands)
        {
            Wire();
            if (_states != null)
                _states.Changed -= HandleStateChanged;
            _states = states;
            _commands = commands;
            if (_states != null)
            {
                _states.Changed += HandleStateChanged;
                if (_states.Current != null)
                    HandleStateChanged(_states.Current);
            }
        }

        public void SetMinTouch(float minTouch)
        {
            if (tree != null)
                tree.SetMinTouch(minTouch);
        }

        public void SetCompact(bool compact)
        {
            if (tree != null)
                tree.SetCompact(compact);
        }

        private void Awake()
        {
            Wire();
        }

        private void OnEnable()
        {
            DebugLocalization.LanguageChanged -= HandleLanguageChanged;
            DebugLocalization.LanguageChanged += HandleLanguageChanged;
            if (_states != null && _states.Current != null)
                HandleStateChanged(_states.Current);
        }

        private void OnDisable()
        {
            DebugLocalization.LanguageChanged -= HandleLanguageChanged;
        }

        private void OnDestroy()
        {
            DebugLocalization.LanguageChanged -= HandleLanguageChanged;
            if (_states != null)
                _states.Changed -= HandleStateChanged;
        }

        private void HandleLanguageChanged()
        {
            Render();
        }

        private void Wire()
        {
            if (_wired)
                return;
            if (restoreButton != null)
                restoreButton.onClick.AddListener(HandleRestore);
            _wired = true;
        }

        private void HandleStateChanged(DebugStateSnapshot state)
        {
            if (state == null)
                return;
            _snapshot = state.Volumes;
            _busy = state.Busy;
            Render();
        }

        private void Render()
        {
            VolumeSnapshot snapshot = _snapshot;
            int volumeCount = snapshot != null && snapshot.Volumes != null ? snapshot.Volumes.Count : 0;
            int modifiedCount = 0;
            if (snapshot != null && snapshot.Volumes != null)
            {
                for (int i = 0; i < snapshot.Volumes.Count; i++)
                {
                    VolumeItemViewState volume = snapshot.Volumes[i];
                    if (volume != null && volume.Modified)
                        modifiedCount++;
                }
            }
            if (summaryText != null)
            {
                summaryText.text = volumeCount + DebugLocalization.T(" 个 Volume · ", " Volume(s) · ") +
                                   modifiedCount + DebugLocalization.T(" 个已修改", " modified");
            }
            if (hintText != null)
            {
                hintText.text = DebugLocalization.T(
                    "扫描场景全部 Volume（含禁用）；修改即时生效，仅作用于运行时副本，不写回资产。",
                    "Scans all scene Volumes (including disabled). Edits apply immediately to a runtime copy and never write assets.");
            }
            if (tree != null)
                tree.Render(snapshot, _commands, _busy);
            if (pendingLabelText != null)
            {
                pendingLabelText.text = modifiedCount > 0
                    ? DebugLocalization.T("已修改 ", "Modified ") + modifiedCount + DebugLocalization.T(" 个 Volume", " Volume(s)")
                    : DebugLocalization.T("未修改", "No changes");
            }
            if (restoreButton != null)
                restoreButton.interactable = modifiedCount > 0 && !_busy;
        }

        private void HandleRestore()
        {
            if (_commands == null)
                return;
            _commands.Send(new DebugCommand(CommandKind.RestoreVolumeEdits, CommandPhase.Immediate, "vol-restore", null));
        }
    }
}
