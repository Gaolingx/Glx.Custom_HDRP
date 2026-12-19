using System;
using UnityEngine;
using UnityEngine.UI;

namespace Glx.GraphicsDebug.UI
{
    public sealed class TabBarView : MonoBehaviour
    {
        [SerializeField] private Button[] tabButtons = new Button[5];
        [SerializeField] private GameObject[] tabSelectedVisuals = new GameObject[5];
        [SerializeField] private int selectedIndex;
        private bool _wired;

        public event Action<int> TabSelected;

        public int SelectedIndex
        {
            get { return selectedIndex; }
        }

        public void Configure(Button[] buttons, GameObject[] selectedVisuals)
        {
            tabButtons = buttons;
            tabSelectedVisuals = selectedVisuals;
            WireButtons();
            SetSelected(selectedIndex, false);
        }

        private void Awake()
        {
            WireButtons();
            SetSelected(selectedIndex, false);
        }

        public void SetSelected(int index)
        {
            SetSelected(index, true);
        }

        public void SetSelectedSilently(int index)
        {
            SetSelected(index, false);
        }

        private void SetSelected(int index, bool notify)
        {
            int count = tabButtons != null ? tabButtons.Length : 0;
            if (count == 0)
            {
                selectedIndex = Mathf.Max(0, index);
                return;
            }
            selectedIndex = Mathf.Clamp(index, 0, count - 1);
            for (int i = 0; i < count; i++)
            {
                if (tabSelectedVisuals != null && i < tabSelectedVisuals.Length && tabSelectedVisuals[i] != null)
                {
                    tabSelectedVisuals[i].SetActive(i == selectedIndex);
                }
                if (tabButtons[i] != null)
                {
                    tabButtons[i].interactable = i != selectedIndex;
                }
            }
            if (notify)
            {
                TabSelected?.Invoke(selectedIndex);
            }
        }

        private void WireButtons()
        {
            if (_wired || tabButtons == null)
            {
                return;
            }
            for (int i = 0; i < tabButtons.Length; i++)
            {
                if (tabButtons[i] != null)
                {
                    int index = i;
                    tabButtons[i].onClick.AddListener(() => SetSelected(index));
                }
            }
            _wired = true;
        }
    }
}
