using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Glx.GraphicsDebug.Core;

namespace Glx.GraphicsDebug.UI
{
    public sealed class PresetRowView : MonoBehaviour
    {
        [SerializeField] private Button button;
        [SerializeField] private Image background;
        [SerializeField] private TMP_Text nameText;
        [SerializeField] private TMP_Text assetText;
        [SerializeField] private TMP_Text badgeText;
        [SerializeField] private Color normalColor = new Color(0.09f, 0.12f, 0.16f, 1f);
        [SerializeField] private Color activeColor = new Color(0.14f, 0.28f, 0.42f, 1f);
        private Action _clicked;
        private bool _wired;

        private void Awake()
        {
            Wire();
        }

        private void OnEnable()
        {
            Wire();
        }

        public void Render(QualityPresetInfo preset, Action onClicked)
        {
            Wire();
            _clicked = onClicked;
            bool active = preset != null && preset.IsActive;
            if (nameText != null)
                nameText.text = preset != null ? FormatName(preset) : string.Empty;
            if (assetText != null)
                assetText.text = preset != null ? preset.RpAssetName : string.Empty;
            if (badgeText != null)
            {
                badgeText.text = active ? DebugLocalization.T("当前", "Current") : string.Empty;
                badgeText.gameObject.SetActive(active);
            }
            if (background != null)
                background.color = active ? activeColor : normalColor;
            if (button != null)
                button.interactable = true;
        }

        private void Wire()
        {
            if (_wired)
                return;
            if (button == null)
                button = GetComponent<Button>();
            if (button != null)
                button.onClick.AddListener(HandleClick);
            _wired = true;
        }

        private void HandleClick()
        {
            Action callback = _clicked;
            callback?.Invoke();
        }

        private static string FormatName(QualityPresetInfo preset)
        {
            if (preset == null)
                return string.Empty;
            string name = string.IsNullOrEmpty(preset.QualityName) ? preset.Type.ToString() : preset.QualityName;
            return preset.Type == GraphicsType.Custom ? name + " (Custom)" : name;
        }
    }
}
