using System;
using System.Reflection;
using Process;
using UnityEngine;

namespace WorldLink
{
    // IMGUI uses top-left coordinates; WorldToScreenPoint uses bottom-left.
    // Resolve the existing 1P play area without creating or changing any Canvas.
    public static class LiveScoreViewport
    {
        private static readonly FieldInfo MonitorsField = typeof(GameProcess).GetField("_monitors", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo MainField = typeof(MonitorBase).GetField("Main", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly Vector3[] Corners = new Vector3[4];

        public static Rect Resolve(GameProcess owner)
        {
            int width;
            int height;
            try { width = Screen.width; height = Screen.height; }
            catch { return new Rect(0f, 0f, 1f, 1f); }
            if (width <= 0 || height <= 0) return new Rect(0f, 0f, Math.Max(1, width), Math.Max(1, height));

            Camera camera = null;
            try { camera = Camera.main; }
            catch { }
            try
            {
                if (owner != null && camera != null && MonitorsField != null && MainField != null)
                {
                    Array monitors = MonitorsField.GetValue(owner) as Array;
                    if (monitors != null && monitors.Length > 0)
                    {
                        object first = monitors.GetValue(0);
                        CanvasGroup main = first == null ? null : MainField.GetValue(first) as CanvasGroup;
                        RectTransform transform = main == null ? null : main.transform as RectTransform;
                        if (transform != null)
                        {
                            transform.GetWorldCorners(Corners);
                            float left = float.PositiveInfinity;
                            float right = float.NegativeInfinity;
                            float top = float.PositiveInfinity;
                            float bottom = float.NegativeInfinity;
                            bool usable = true;
                            for (int i = 0; i < Corners.Length; i++)
                            {
                                Vector3 point = camera.WorldToScreenPoint(Corners[i]);
                                if (!Finite(point.x) || !Finite(point.y) || !Finite(point.z) || point.z <= 0f)
                                { usable = false; break; }
                                float guiY = height - point.y;
                                left = Math.Min(left, point.x);
                                right = Math.Max(right, point.x);
                                top = Math.Min(top, guiY);
                                bottom = Math.Max(bottom, guiY);
                            }
                            Rect clipped;
                            if (usable && TryClip(new Rect(left, top, right - left, bottom - top), width, height, out clipped))
                                return clipped;
                        }
                    }
                }
            }
            catch
            {
                // A monitor may be destroyed between scene teardown callbacks.
                // The HUD must never turn a cosmetic failure into a game exception.
            }

            float orthographicSize = 960f;
            try
            {
                if (camera != null && camera.orthographic && Finite(camera.orthographicSize) && camera.orthographicSize > 0f)
                    orthographicSize = camera.orthographicSize;
            }
            catch { }

            // AquaMai SinglePlayer retains the original 1080-square main area at
            // the bottom of a 1920-high view (orthographicSize=960). HideSubMonitor
            // changes the size to 540, making that main area span the full height.
            float projectedSize = height * (1080f / (2f * orthographicSize));
            float mainWidth = Math.Min(width, projectedSize);
            float mainHeight = Math.Min(height, projectedSize);
            Rect fallback;
            if (TryClip(new Rect((width - mainWidth) * 0.5f, height - mainHeight, mainWidth, mainHeight), width, height, out fallback))
                return fallback;
            return new Rect(0f, 0f, width, height);
        }

        private static bool Finite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool TryClip(Rect value, int screenWidth, int screenHeight, out Rect clipped)
        {
            clipped = default(Rect);
            if (!Finite(value.x) || !Finite(value.y) || !Finite(value.width) || !Finite(value.height)
                || value.width <= 0f || value.height <= 0f) return false;
            float left = Math.Max(0f, value.xMin);
            float right = Math.Min(screenWidth, value.xMax);
            float top = Math.Max(0f, value.yMin);
            float bottom = Math.Min(screenHeight, value.yMax);
            if (right - left < 1f || bottom - top < 1f) return false;
            clipped = new Rect(left, top, right - left, bottom - top);
            return true;
        }
    }
}
