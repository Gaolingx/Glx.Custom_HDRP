using System.Collections;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Glx.GraphicsDebug.Runtime
{
    public sealed class QuitService
    {
        private bool pending;
        private Coroutine coroutine;
        private MonoBehaviour coroutineHost;
        private int coroutineGeneration;

        public bool IsPending { get { return pending; } }

        public void Quit()
        {
            pending = true;
        }

        public void Quit(MonoBehaviour host)
        {
            pending = true;
            if (host == null)
                return;

            if (coroutine != null && coroutineHost == null)
            {
                coroutine = null;
                coroutineHost = null;
            }

            if (coroutine != null)
                return;

            int generation = ++coroutineGeneration;
            coroutineHost = host;
            try
            {
                coroutine = host.StartCoroutine(QuitAtEndOfFrame(generation));
            }
            catch
            {
                // Keep the request pending so a scheduler can call FlushAtFrameEnd directly.
                coroutine = null;
                coroutineHost = null;
            }
        }

        public bool FlushAtFrameEnd()
        {
            if (!pending)
                return false;

            pending = false;
#if UNITY_EDITOR
            EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
            return true;
        }

        public void Cancel()
        {
            pending = false;
            coroutineGeneration++;
            StopScheduledCoroutine();
        }

        private IEnumerator QuitAtEndOfFrame(int generation)
        {
            yield return new WaitForEndOfFrame();

            if (generation != coroutineGeneration)
                yield break;

            coroutine = null;
            coroutineHost = null;
            if (pending)
                FlushAtFrameEnd();
        }

        private void StopScheduledCoroutine()
        {
            if (coroutine == null)
            {
                coroutineHost = null;
                return;
            }

            try
            {
                if (coroutineHost != null)
                    coroutineHost.StopCoroutine(coroutine);
            }
            catch
            {
            }

            coroutine = null;
            coroutineHost = null;
        }
    }
}
