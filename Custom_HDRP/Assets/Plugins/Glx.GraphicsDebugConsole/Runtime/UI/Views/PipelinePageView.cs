using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Glx.GraphicsDebug.Core;

namespace Glx.GraphicsDebug.UI
{
    public sealed class PipelinePageView : MonoBehaviour
    {
        [SerializeField] private TMP_Text assetNameText;
        [SerializeField] private TMP_Text assetMetaText;
        [SerializeField] private TMP_Text coverageHintText;
        [SerializeField] private InspectorTreeView tree;
        [SerializeField] private TMP_Text pendingLabelText;
        [SerializeField] private Button applyButton;
        [SerializeField] private TMP_Text applyButtonLabel;
        [SerializeField] private Button resetButton;
        [SerializeField] private Button restoreButton;
        private IStateSource _states;
        private ICommandBus _commands;
        private PipelineSnapshot _snapshot;
        private bool _busy;
        private bool _wired;

        public InspectorTreeView Tree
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
            if (applyButton != null)
                applyButton.onClick.AddListener(HandleApply);
            if (resetButton != null)
                resetButton.onClick.AddListener(HandleReset);
            if (restoreButton != null)
                restoreButton.onClick.AddListener(HandleRestore);
            _wired = true;
        }

        private void HandleStateChanged(DebugStateSnapshot state)
        {
            if (state == null)
                return;
            _snapshot = state.Pipeline;
            _busy = state.Busy;
            Render();
        }

        private void Render()
        {
            PipelineSnapshot snapshot = _snapshot;
            bool isHdrp = snapshot != null && snapshot.IsHdrp;
            if (assetNameText != null)
                assetNameText.text = snapshot != null && !string.IsNullOrEmpty(snapshot.AssetName)
                    ? snapshot.AssetName
                    : DebugLocalization.T("无生效管线资产", "No active pipeline asset");
            if (assetMetaText != null)
            {
                assetMetaText.text = snapshot != null
                    ? "ID: " + snapshot.AssetId + " · " + (isHdrp ? "HDRP" : DebugLocalization.T("非 HDRP 管线", "Non-HDRP Pipeline"))
                    : "N/A";
            }
            int dirtyCount = 0;
            int unavailableCount = 0;
            if (snapshot != null && snapshot.Groups != null)
            {
                for (int i = 0; i < snapshot.Groups.Count; i++)
                {
                    RpFieldViewState field = snapshot.Groups[i];
                    if (field == null)
                        continue;
                    if (field.IsDirty)
                        dirtyCount++;
                    if (field.Availability == RpFieldAvailability.DisabledByBuildCoverage)
                        unavailableCount++;
                }
            }
            if (coverageHintText != null)
            {
                if (!isHdrp)
                    coverageHintText.text = DebugLocalization.T("当前管线不是 HDRP，仅支持只读查看。", "Active pipeline is not HDRP; view is read-only.");
                else if (unavailableCount > 0)
                    coverageHintText.text = "Feature Coverage: " + unavailableCount +
                                            DebugLocalization.T(" 项特性未声明（请重建 Feature Coverage）", " feature(s) not declared (rebuild Feature Coverage)");
                else
                    coverageHintText.text = DebugLocalization.T("Feature Coverage: 已覆盖", "Feature Coverage: Covered");
            }
            if (tree != null)
                tree.Render(snapshot, _commands, _busy);
            if (pendingLabelText != null)
                pendingLabelText.text = dirtyCount > 0
                    ? DebugLocalization.T("待应用 ", "Pending ") + dirtyCount + DebugLocalization.T(" 项 · 需重建", " item(s) · Rebuild required")
                    : DebugLocalization.T("无待应用修改", "No pending changes");
            if (applyButtonLabel != null)
                applyButtonLabel.text = DebugLocalization.T("应用 (", "Apply (") + dirtyCount + ")";
            if (applyButton != null)
                applyButton.interactable = dirtyCount > 0 && !_busy && isHdrp;
            if (resetButton != null)
                resetButton.interactable = dirtyCount > 0 && !_busy;
            if (restoreButton != null)
                restoreButton.interactable = !_busy && isHdrp;
        }

        private void HandleApply()
        {
            if (_commands == null)
                return;
            _commands.Send(new DebugCommand(CommandKind.ApplyRpEdits, CommandPhase.Pipeline, "rp-apply", null));
        }

        private void HandleReset()
        {
            if (_commands == null)
                return;
            _commands.Send(new DebugCommand(CommandKind.ResetRpDrafts, CommandPhase.Pipeline, "rp-reset", null));
        }

        private void HandleRestore()
        {
            if (_commands == null)
                return;
            int assetId = _snapshot != null ? _snapshot.AssetId : 0;
            _commands.Send(new DebugCommand(CommandKind.RestoreRpOriginal, CommandPhase.Pipeline, "rp-restore", assetId));
        }
    }
}
