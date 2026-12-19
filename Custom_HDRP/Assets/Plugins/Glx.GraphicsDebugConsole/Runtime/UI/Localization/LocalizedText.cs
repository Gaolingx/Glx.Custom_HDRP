using TMPro;
using UnityEngine;

namespace Glx.GraphicsDebug.UI
{
    public sealed class LocalizedText : MonoBehaviour
    {
        [SerializeField] private TMP_Text label;
        [SerializeField] private string chinese = string.Empty;
        [SerializeField] private string english = string.Empty;
        private bool _subscribed;

        public string ChineseText
        {
            get { return chinese; }
        }

        public string EnglishText
        {
            get { return english; }
        }

        public void Configure(TMP_Text target, string zh, string en)
        {
            label = target != null ? target : GetComponent<TMP_Text>();
            chinese = zh ?? string.Empty;
            english = en ?? string.Empty;
            Apply();
        }

        public void Apply()
        {
            if (label == null)
                label = GetComponent<TMP_Text>();
            if (label != null)
                label.text = DebugLocalization.T(chinese, english);
        }

        private void OnEnable()
        {
            if (label == null)
                label = GetComponent<TMP_Text>();
            Subscribe();
            Apply();
        }

        private void OnDisable()
        {
            Unsubscribe();
        }

        private void OnDestroy()
        {
            Unsubscribe();
        }

        private void Subscribe()
        {
            if (_subscribed)
                return;
            DebugLocalization.LanguageChanged += Apply;
            _subscribed = true;
        }

        private void Unsubscribe()
        {
            if (!_subscribed)
                return;
            DebugLocalization.LanguageChanged -= Apply;
            _subscribed = false;
        }
    }
}
