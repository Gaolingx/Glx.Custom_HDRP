using System;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

namespace Glx.GraphicsDebug.UI
{
    [DefaultExecutionOrder(10000)]
    public sealed class CameraToolsService : MonoBehaviour
    {
        private Camera heldCamera;
        private Vector3 heldPosition;
        private Quaternion heldRotation;
        private Camera captureCamera;
        private RenderTexture captureTexture;
        private RenderTexture previousTarget;
        private float captureDeadline;
        private bool capturePending;

        public event Action<bool, string> CaptureCompleted;

        public bool IsHolding(Camera camera)
        {
            return heldCamera != null && heldCamera == camera;
        }

        public void SetHold(Camera camera, bool hold)
        {
            if (!hold)
            {
                if (camera == null || heldCamera == camera)
                    heldCamera = null;
                return;
            }

            if (camera == null)
                return;

            heldCamera = camera;
            heldPosition = camera.transform.position;
            heldRotation = camera.transform.rotation;
        }

        public bool Capture(Camera camera)
        {
            if (camera == null || capturePending)
                return false;

            int width = camera.pixelWidth > 0 ? camera.pixelWidth : Screen.width;
            int height = camera.pixelHeight > 0 ? camera.pixelHeight : Screen.height;
            if (width <= 0 || height <= 0)
                return false;

            captureCamera = camera;
            capturePending = true;
            previousTarget = camera.targetTexture;
            captureTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            captureTexture.name = "GraphicsDebugConsoleScreenshot";
            captureTexture.Create();
            camera.targetTexture = captureTexture;
            captureDeadline = Time.unscaledTime + 5f;
            RenderPipelineManager.endCameraRendering += HandleCameraRendered;
            return true;
        }

        private void LateUpdate()
        {
            if (heldCamera != null)
            {
                heldCamera.transform.SetPositionAndRotation(heldPosition, heldRotation);
            }

            if (capturePending && Time.unscaledTime >= captureDeadline)
                FinishCapture(false, "The selected camera did not render.");
        }

        private void OnDestroy()
        {
            heldCamera = null;
            if (capturePending)
                FinishCapture(false, "Screenshot capture was interrupted.");
        }

        private void HandleCameraRendered(ScriptableRenderContext context, Camera camera)
        {
            if (!capturePending || camera != captureCamera)
                return;

            Texture2D image = null;
            RenderTexture previousActive = RenderTexture.active;
            try
            {
                RenderTexture.active = captureTexture;
                image = new Texture2D(captureTexture.width, captureTexture.height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, captureTexture.width, captureTexture.height), 0, 0);
                image.Apply(false, false);
                string destination = SavePng(image.EncodeToPNG());
                FinishCapture(true, destination);
            }
            catch (Exception exception)
            {
                FinishCapture(false, exception.Message);
            }
            finally
            {
                RenderTexture.active = previousActive;
                if (image != null)
                    Destroy(image);
            }
        }

        private void FinishCapture(bool success, string message)
        {
            RenderPipelineManager.endCameraRendering -= HandleCameraRendered;
            if (captureCamera != null)
                captureCamera.targetTexture = previousTarget;
            if (captureTexture != null)
            {
                captureTexture.Release();
                Destroy(captureTexture);
            }

            captureCamera = null;
            capturePending = false;
            captureTexture = null;
            previousTarget = null;
            CaptureCompleted?.Invoke(success, message);
        }

        private static string SavePng(byte[] bytes)
        {
            string fileName = DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + ".png";
#if UNITY_ANDROID && !UNITY_EDITOR
            return SaveAndroidPng(fileName, bytes);
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "screenshots");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, fileName);
            File.WriteAllBytes(path, bytes);
            return path;
#else
            string fallbackDirectory = Path.Combine(Application.persistentDataPath, "Pictures", "screenshots");
            Directory.CreateDirectory(fallbackDirectory);
            string fallbackPath = Path.Combine(fallbackDirectory, fileName);
            File.WriteAllBytes(fallbackPath, bytes);
            return fallbackPath;
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private static string SaveAndroidPng(string fileName, byte[] bytes)
        {
            using (var version = new AndroidJavaClass("android.os.Build$VERSION"))
            {
                int sdk = version.GetStatic<int>("SDK_INT");
                if (sdk >= 29)
                {
                    using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                    using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                    using (var resolver = activity.Call<AndroidJavaObject>("getContentResolver"))
                    using (var media = new AndroidJavaClass("android.provider.MediaStore$Images$Media"))
                    using (var values = new AndroidJavaObject("android.content.ContentValues"))
                    {
                        values.Call("put", "_display_name", fileName);
                        values.Call("put", "mime_type", "image/png");
                        values.Call("put", "relative_path", "Pictures/screenshots");
                        using (var uri = resolver.Call<AndroidJavaObject>("insert", media.GetStatic<AndroidJavaObject>("EXTERNAL_CONTENT_URI"), values))
                        {
                            if (uri == null)
                                throw new IOException("Android could not create the screenshot entry.");
                            using (var stream = resolver.Call<AndroidJavaObject>("openOutputStream", uri))
                            {
                                if (stream == null)
                                    throw new IOException("Android could not open the screenshot output stream.");
                                stream.Call("write", bytes);
                                stream.Call("flush");
                            }
                            return "Pictures/screenshots/" + fileName;
                        }
                    }
                }

                if (!Permission.HasUserAuthorizedPermission(Permission.ExternalStorageWrite))
                    Permission.RequestUserPermission(Permission.ExternalStorageWrite);
                string directory = "/sdcard/Pictures/screenshots";
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, fileName);
                File.WriteAllBytes(path, bytes);
                return path;
            }
        }
#endif
    }
}
