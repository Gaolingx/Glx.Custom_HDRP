using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Glx.GraphicsDebug.UI
{
    [RequireComponent(typeof(CanvasGroup))]
    public sealed class DebugPanelView : MonoBehaviour
    {
        [SerializeField] private CanvasGroup panelGroup;
        [SerializeField] private CanvasGroup backdropGroup;
        [SerializeField] private RectTransform panelRect;
        [SerializeField] private TabBarView tabBar;
        [SerializeField] private GameObject[] pages = new GameObject[5];
        [SerializeField] private FloatingBallView floatingBall;
        [SerializeField] private TMP_Text presetChipText;
        [SerializeField] private Button closeButton;
        [SerializeField] private Button languageButton;
        [SerializeField] private TMP_Text languageButtonLabel;
        [SerializeField] private float animationDuration = UiConstants.DefaultAnimationDuration;
        [SerializeField] private int activeTab;
        private Vector2 _visiblePosition;
        private Vector2 _hiddenPosition;
        private float _animationTime;
        private float _animationFromAlpha;
        private float _animationToAlpha;
        private bool _animationOpen;
        private bool _expanded;
        private bool _animating;
        private bool _ballWired;

        public event Action<bool> ExpandedChanged;
        public event Action<int> TabChanged;
        public event Action<LayoutPlan> LayoutApplied;

        public bool IsExpanded
        {
            get { return _expanded; }
        }

        public int ActiveTab
        {
            get { return activeTab; }
        }

        public Vector2 VisiblePosition
        {
            get { return _visiblePosition; }
        }

        public Vector2 HiddenPosition
        {
            get { return _hiddenPosition; }
        }

        public void Configure(CanvasGroup group, CanvasGroup backdrop, RectTransform rect, TabBarView tabs, GameObject[] pageObjects, FloatingBallView ball)
        {
            panelGroup = group;
            backdropGroup = backdrop;
            panelRect = rect;
            tabBar = tabs;
            pages = pageObjects;
            floatingBall = ball;
            WireReferences();
            SetTab(activeTab, false);
            SetExpanded(false, false);
        }

        private void Awake()
        {
            WireReferences();
            SetTab(activeTab, false);
            SetExpanded(false, false);
        }

        private void OnEnable()
        {
            WireReferences();
            DebugLocalization.LanguageChanged += HandleLanguageChanged;
            UpdateLanguageButtonLabel();
        }

        private void OnDisable()
        {
            DebugLocalization.LanguageChanged -= HandleLanguageChanged;
        }

        private void Update()
        {
            if (!_animating || panelRect == null)
            {
                return;
            }
            _animationTime += Time.unscaledDeltaTime;
            float t = animationDuration <= 0f ? 1f : _animationTime / animationDuration;
            panelRect.anchoredPosition = UiTween.Move(_animationOpen ? _hiddenPosition : _visiblePosition, _animationOpen ? _visiblePosition : _hiddenPosition, t);
            float alpha = UiTween.Fade(_animationFromAlpha, _animationToAlpha, t);
            SetAlpha(alpha);
            if (t >= 1f)
            {
                _animating = false;
                panelRect.anchoredPosition = _animationOpen ? _visiblePosition : _hiddenPosition;
                SetAlpha(_animationToAlpha);
                if (!_expanded)
                {
                    SetRaycastState(false);
                }
            }
        }

        public void Open()
        {
            SetExpanded(true, true);
        }

        public void Close()
        {
            SetExpanded(false, true);
        }

        public void Toggle()
        {
            SetExpanded(!_expanded, true);
        }

        public void SetExpanded(bool expanded)
        {
            SetExpanded(expanded, true);
        }

        public void SetTab(int index)
        {
            SetTab(index, true);
        }

        public void ApplyLayout(LayoutPlan plan)
        {
            _visiblePosition = plan.PanelAnchoredPosition;
            _hiddenPosition = plan.BottomSheet
                ? _visiblePosition + new Vector2(0f, -plan.PanelSize.y)
                : _visiblePosition + new Vector2(plan.PanelSize.x, 0f);
            if (panelRect == null || _animating)
            {
                LayoutApplied?.Invoke(plan);
                return;
            }
            panelRect.anchoredPosition = _expanded ? _visiblePosition : _hiddenPosition;
            LayoutApplied?.Invoke(plan);
        }

        public void SetPresetChip(string text)
        {
            if (presetChipText != null)
                presetChipText.text = text ?? string.Empty;
        }

        private void SetExpanded(bool expanded, bool animate)
        {
            _expanded = expanded;
            SetRaycastState(expanded);
            if (floatingBall != null)
            {
                floatingBall.SetExpanded(expanded);
            }
            if (panelRect != null)
            {
                _animationOpen = expanded;
                _animationTime = 0f;
                _animationFromAlpha = panelGroup != null ? panelGroup.alpha : (expanded ? 0f : 1f);
                _animationToAlpha = expanded ? 1f : 0f;
                _animating = animate && animationDuration > 0f;
                if (!_animating)
                {
                    panelRect.anchoredPosition = expanded ? _visiblePosition : _hiddenPosition;
                    SetAlpha(_animationToAlpha);
                }
            }
            if (!expanded)
            {
                SetRaycastState(false);
            }
            ExpandedChanged?.Invoke(expanded);
        }

        private void SetTab(int index, bool notify)
        {
            int maxTab = pages != null && pages.Length > 0 ? pages.Length - 1 : 4;
            activeTab = Mathf.Clamp(index, 0, maxTab);
            if (tabBar != null)
            {
                tabBar.SetSelectedSilently(activeTab);
            }
            if (pages != null)
            {
                for (int i = 0; i < pages.Length; i++)
                {
                    if (pages[i] != null)
                    {
                        pages[i].SetActive(i == activeTab);
                    }
                }
            }
            if (notify)
            {
                TabChanged?.Invoke(activeTab);
            }
        }

        private void SetRaycastState(bool enabled)
        {
            if (panelGroup != null)
            {
                panelGroup.interactable = enabled;
                panelGroup.blocksRaycasts = enabled;
            }
            if (backdropGroup != null)
            {
                backdropGroup.interactable = enabled;
                backdropGroup.blocksRaycasts = enabled;
            }
        }

        private void SetAlpha(float alpha)
        {
            if (panelGroup != null)
            {
                panelGroup.alpha = alpha;
            }
            if (backdropGroup != null)
            {
                backdropGroup.alpha = alpha;
            }
        }

        private void WireReferences()
        {
            if (panelGroup == null)
            {
                panelGroup = GetComponent<CanvasGroup>();
            }
            if (panelRect == null)
            {
                panelRect = transform as RectTransform;
            }
            if (tabBar != null && !_ballWired)
            {
                tabBar.TabSelected += HandleTabSelected;
            }
            if (floatingBall != null && !_ballWired)
            {
                floatingBall.Clicked += Toggle;
                _ballWired = true;
            }
            if (closeButton != null && !_closeWired)
            {
                closeButton.onClick.AddListener(Close);
                _closeWired = true;
            }
            if (languageButton != null && !_languageWired)
            {
                languageButton.onClick.AddListener(HandleLanguageToggle);
                _languageWired = true;
            }
        }

        private bool _closeWired;
        private bool _languageWired;

        private void HandleLanguageToggle()
        {
            DebugLocalization.Toggle();
        }

        private void HandleLanguageChanged()
        {
            UpdateLanguageButtonLabel();
        }

        private void UpdateLanguageButtonLabel()
        {
            if (languageButtonLabel == null)
                return;
            languageButtonLabel.text = DebugLocalization.IsChinese ? "中" : "EN";
        }

        private void HandleTabSelected(int index)
        {
            SetTab(index, false);
            TabChanged?.Invoke(index);
        }
    }
}
