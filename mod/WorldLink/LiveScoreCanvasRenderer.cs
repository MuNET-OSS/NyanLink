using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Monitor.Game;
using Process;
using UnityEngine;

namespace WorldLink
{
    // Keep the judgement-counter sorting settings, but render geometry through
    // the same scene-renderer/material path as slide arrows instead of UI batching.
    internal sealed class LiveScoreCanvasRenderer
    {
        private static readonly FieldInfo MonitorsField = typeof(GameProcess).GetField("_monitors", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo MainField = typeof(MonitorBase).GetField("Main", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ControllerField = typeof(Monitor.GameMonitor).GetField("GameController", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ArrowsField = typeof(GameCtrl).GetField("_activeArrowList", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly Color[] Accents = {
            new Color(0.32f, 0.90f, 0.94f, 0.5f), new Color(0.72f, 0.60f, 1f, 0.5f),
            new Color(1f, 0.78f, 0.43f, 0.5f), new Color(1f, 0.53f, 0.70f, 0.5f) };
        private readonly Row[] cards = new Row[4];
        private readonly List<LiveScoreMeshGraphic> graphics = new List<LiveScoreMeshGraphic>(20);
        private GameObject root;
        private RectTransform main;
        private Font ownedFont;
        private Vector2 layoutSize;
        private bool logged;
        private Canvas indicatorCanvas;
        private Material fontMaterial;
        private Material barMaterial;
        private Component gameController;
        private int fontRevision;
        private bool arrowLogged;

        private sealed class Row
        {
            public RectTransform Container;
            public LiveScoreMeshLabel Name;
            public LiveScoreMeshLabel Score;
            public LiveScoreMeshLabel Rank;
            public RectTransform Bar;
            public LiveScoreMeshBar Filled;
            public LiveScoreMeshBar Remaining;
            public LiveScoreSample Previous;
            public string LastName;
            public decimal LastAchievement;
            public int LastRank;
        }

        public LiveScoreCanvasRenderer(GameProcess owner)
        {
            try { Create(owner); }
            catch { try { Release(); } catch { } throw; }
        }

        private void Create(GameProcess owner)
        {
            Array monitors = MonitorsField == null ? null : MonitorsField.GetValue(owner) as Array;
            object first = monitors == null || monitors.Length == 0 ? null : monitors.GetValue(0);
            var group = first == null || MainField == null ? null : MainField.GetValue(first) as CanvasGroup;
            main = group == null ? null : group.transform as RectTransform;
            if (main == null) throw new InvalidOperationException("1P Main canvas is unavailable.");
            gameController = ControllerField == null ? null : ControllerField.GetValue(first) as Component;
            var indicator = main.GetComponentsInChildren<GameUpperGaugeCtrl>(true).SingleOrDefault();
            indicatorCanvas = indicator == null ? null : indicator.GetComponent<Canvas>();
            if (indicatorCanvas == null || indicatorCanvas.renderMode != RenderMode.WorldSpace)
                throw new InvalidOperationException("1P judgement-counter world-space Canvas is unavailable.");
            Camera camera = Camera.main;
            if (camera == null) throw new InvalidOperationException("Game camera is unavailable.");

            root = new GameObject("WorldLink Live Scores 2x2", typeof(RectTransform));
            root.SetActive(false);
            root.layer = indicator.gameObject.layer;
            var rect = (RectTransform)root.transform;
            rect.SetParent(main, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            // Match the indicator's actual depth as well as its sorting settings.
            var position = rect.localPosition;
            position.z = main.InverseTransformPoint(indicator.transform.position).z;
            rect.localPosition = position;
            ownedFont = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "Microsoft YaHei UI", "Arial" }, 32);
            if (ownedFont == null) throw new InvalidOperationException("No scoreboard font is available.");
            Font.textureRebuilt += OnFontTextureRebuilt;
            SpriteRenderer arrowPrefab = GameNotePrefabContainer.Arrow;
            if (arrowPrefab == null || arrowPrefab.sharedMaterial == null)
                throw new InvalidOperationException("Slide-arrow render material is unavailable.");
            // Dynamic fonts use an alpha-only atlas. Keep Unity's own font
            // sampling shader so glyphs retain their color, but put its scene
            // renderer into the same transparent queue as the slide arrows.
            fontMaterial = new Material(ownedFont.material) {
                name = "WorldLink Score Font", renderQueue = arrowPrefab.sharedMaterial.renderQueue
            };
            if (fontMaterial.HasProperty("_Color")) fontMaterial.SetColor("_Color", Color.white);
            barMaterial = CopySpriteMaterial(arrowPrefab.sharedMaterial, "WorldLink Score Progress");
            barMaterial.mainTexture = Texture2D.whiteTexture;

            for (int index = 0; index < cards.Length; index++)
            {
                var card = new Row();
                cards[index] = card;
                card.Container = NewRect("Player " + index, rect);
                card.Name = NewText("Name", card.Container, FontStyle.Normal, new Color(0.87f, 0.91f, 0.97f, 0.5f));
                card.Score = NewText("Achievement", card.Container, FontStyle.Bold, new Color(1f, 1f, 1f, 0.5f));
                card.Rank = NewText("Rank", card.Container, FontStyle.Bold, Color.white);
                // YaHei's line height exceeds 1.3 em. Numeric rows must never
                // disappear because Unity truncates a slightly taller font line.
                card.Score.horizontalOverflow = card.Rank.horizontalOverflow = HorizontalWrapMode.Overflow;
                card.Score.verticalOverflow = card.Rank.verticalOverflow = VerticalWrapMode.Overflow;
                card.Bar = NewRect("Progress", card.Container);
                card.Filled = NewImage("Earned", card.Bar, Color.white);
                card.Remaining = NewImage("Remaining", card.Bar, new Color(0.35f, 0.40f, 0.46f, 0.5f));
                card.Container.gameObject.SetActive(false);
            }
        }

        private RectTransform NewRect(string name, Transform parent)
        {
            var obj = new GameObject(name, typeof(RectTransform));
            obj.layer = root.layer;
            var rect = (RectTransform)obj.transform;
            rect.SetParent(parent, false);
            return rect;
        }

        private LiveScoreMeshLabel NewText(string name, Transform parent, FontStyle style, Color color)
        {
            var rect = NewRect(name, parent);
            var text = new LiveScoreMeshLabel(rect, fontMaterial, style, color);
            graphics.Add(text);
            return text;
        }

        private LiveScoreMeshBar NewImage(string name, Transform parent, Color color)
        {
            var rect = NewRect(name, parent);
            var image = new LiveScoreMeshBar(rect, barMaterial, color);
            graphics.Add(image);
            return image;
        }

        private static Material CopySpriteMaterial(Material source, string name)
        {
            var result = new Material(source) { name = name, renderQueue = source.renderQueue };
            if (result.HasProperty("_Color")) result.SetColor("_Color", Color.white);
            if (result.HasProperty("_RendererColor")) result.SetColor("_RendererColor", Color.white);
            if (result.HasProperty("_EnableExternalAlpha")) result.SetFloat("_EnableExternalAlpha", 0f);
            result.DisableKeyword("ETC1_EXTERNAL_ALPHA");
            result.DisableKeyword("PIXELSNAP_ON");
            return result;
        }

        private void OnFontTextureRebuilt(Font changed)
        {
            if (changed == ownedFont) fontRevision++;
        }

        public void Show(LiveScoreSample[] rows)
        {
            if (root == null || main == null) throw new InvalidOperationException("Scoreboard canvas was destroyed.");
            if (rows.Length < 2 || rows.Length > 4) { Hide(); return; }
            Vector2 size = main.rect.size;
            if (size.x <= 0f || size.y <= 0f) throw new InvalidOperationException("1P Main canvas has no visible area.");
            if (layoutSize != size) Layout(size);
            int occupied = 0;
            foreach (LiveScoreSample row in rows)
                occupied |= 1 << (row.Slot == 0 ? 0 : row.Slot - 1);
            for (int index = 0; index < cards.Length; index++)
            {
                bool active = (occupied & (1 << index)) != 0;
                if (cards[index].Container.gameObject.activeSelf != active)
                    cards[index].Container.gameObject.SetActive(active);
            }
            foreach (LiveScoreSample row in rows)
            {
                int index = row.Slot == 0 ? 0 : row.Slot - 1;
                Row card = cards[index];
                Color accent = Accents[index];
                if (ReferenceEquals(card.Previous, row)) continue;
                bool first = card.Previous == null;
                card.Previous = row;
                if (first || card.LastName != row.Name)
                    card.Name.text = (index + 1) + "P · " + row.Name;
                if (first || card.LastAchievement != row.Achievement)
                    card.Score.text = LiveScoreModel.FormatAchievement(row.Achievement);
                if (first || card.LastRank != row.Rank)
                    card.Rank.text = (row.Slot == 0 ? "YOU · " : "") + LiveScoreModel.FormatRank(row.Rank);
                card.LastName = row.Name; card.LastAchievement = row.Achievement; card.LastRank = row.Rank;
                card.Rank.color = accent;
                card.Filled.color = accent;
                float fraction = Mathf.Clamp01((float)(row.Achievement / 101m));
                // Adjacent segments avoid stacking two 50%-alpha images.
                Stretch(card.Filled.rectTransform, 0f, fraction);
                Stretch(card.Remaining.rectTransform, fraction, 1f);
            }
            foreach (var graphic in graphics) graphic.Prepare(ownedFont);
            // Font atlas growth can invalidate UVs. Prepare all glyphs first, then
            // rebuild every affected label using the same atlas revision.
            for (int attempt = 0; attempt < 2; attempt++)
            {
                int revision = fontRevision;
                fontMaterial.mainTexture = ownedFont.material.mainTexture;
                foreach (var graphic in graphics) graphic.Render(ownedFont, revision);
                if (revision == fontRevision) break;
                if (attempt == 1) throw new InvalidOperationException("Scoreboard font atlas did not stabilize.");
            }
            if (!root.activeSelf) root.SetActive(true);
            SynchronizeIndicatorSorting();
            if (!logged)
            {
                logged = true;
                MelonLoader.MelonLogger.Msg("[NyanLink HUD] Live scoreboard visible: " + rows.Length
                    + " players; renderer=MeshRenderer; reference=" + indicatorCanvas.name + "; layer=" + graphics[0].Renderer.sortingLayerName
                    + "; order=" + graphics[0].Renderer.sortingOrder + "; referenceLayer=" + indicatorCanvas.sortingLayerName
                    + "; referenceOrder=" + indicatorCanvas.sortingOrder + "; shader=" + fontMaterial.shader.name + "; queue=" + fontMaterial.renderQueue
                    + "; sortingVerified=true; localZ=" + root.transform.localPosition.z
                    + "; layout=1P,2P/3P,4P; center=50%,60%; noteMask=off; textAlpha=0.5 barAlpha=0.5; background=none; mainSize=" + size);
            }
            LogActiveArrow();
        }

        private void SynchronizeIndicatorSorting()
        {
            if (indicatorCanvas == null)
                throw new InvalidOperationException("Judgement-counter rendering reference was destroyed.");
            foreach (var graphic in graphics)
            {
                var renderer = graphic.Renderer;
                if (renderer.sortingLayerID != indicatorCanvas.sortingLayerID) renderer.sortingLayerID = indicatorCanvas.sortingLayerID;
                if (renderer.sortingOrder != indicatorCanvas.sortingOrder) renderer.sortingOrder = indicatorCanvas.sortingOrder;
                if (renderer.sortingLayerID != indicatorCanvas.sortingLayerID || renderer.sortingOrder != indicatorCanvas.sortingOrder)
                    throw new InvalidOperationException("Scoreboard rendering order does not match the judgement counter.");
            }
        }

        private void LogActiveArrow()
        {
            if (arrowLogged || gameController == null || ArrowsField == null) return;
            var arrows = ArrowsField.GetValue(gameController) as IList;
            if (arrows == null) return;
            foreach (object item in arrows)
            {
                var arrow = item as SpriteRenderer;
                if (arrow == null || !arrow.enabled || !arrow.gameObject.activeInHierarchy || arrow.color.a <= 0.01f) continue;
                var material = arrow.sharedMaterial;
                MelonLoader.MelonLogger.Msg("[NyanLink HUD] Active slide comparison: layer=" + arrow.sortingLayerName
                    + "; layerValue=" + SortingLayer.GetLayerValueFromID(arrow.sortingLayerID) + "; order=" + arrow.sortingOrder
                    + "; shader=" + (material == null ? "null" : material.shader.name) + "; queue=" + (material == null ? -1 : material.renderQueue)
                    + "; worldZ=" + arrow.transform.position.z + "; objectLayer=" + arrow.gameObject.layer
                    + "; HUDlayerValue=" + SortingLayer.GetLayerValueFromID(graphics[0].Renderer.sortingLayerID)
                    + "; HUDworldZ=" + root.transform.position.z + "; HUDobjectLayer=" + root.layer);
                arrowLogged = true;
                break;
            }
        }

        private void Layout(Vector2 area)
        {
            layoutSize = area;
            // Preserve the previous four-player card and font sizes. Reflow the
            // same four cells into two rows instead of enlarging two columns.
            float previousWidth = area.x * 0.84f;
            float previousGap = Mathf.Max(2f, previousWidth * 0.007f);
            float cardWidth = (previousWidth - 3f * previousGap) / 4f;
            int fontSize = Mathf.Clamp(Mathf.RoundToInt(cardWidth * 0.125f), 12, 32);
            float height = fontSize * 3.15f;
            float gap = fontSize * 0.75f;
            float rowGap = fontSize * 0.45f;
            float width = cardWidth * 2f + gap;
            float left = (area.x - width) * 0.5f;
            float top = area.y * 0.60f - (2f * height + rowGap) * 0.5f;
            float padding = fontSize * 0.38f;
            for (int index = 0; index < cards.Length; index++)
            {
                Row card = cards[index];
                Place(card.Container, left + (index % 2) * (cardWidth + gap), top + (index / 2) * (height + rowGap), cardWidth, height);
                card.Name.fontSize = Mathf.Max(8, Mathf.RoundToInt(fontSize * 0.62f));
                card.Score.fontSize = fontSize;
                card.Rank.fontSize = Mathf.Max(8, Mathf.RoundToInt(fontSize * 0.55f));
                Place(card.Name.rectTransform, padding, fontSize * 0.15f, cardWidth - 2f * padding, fontSize * 0.9f);
                Place(card.Score.rectTransform, padding, fontSize * 0.94f, cardWidth - 2f * padding, fontSize * 1.3f);
                Place(card.Rank.rectTransform, padding, fontSize * 2.17f, cardWidth - 2f * padding, fontSize * 0.8f);
                Place(card.Bar, padding, height - Mathf.Max(2f, fontSize * 0.1f), cardWidth - 2f * padding, Mathf.Max(1.5f, fontSize * 0.07f));
            }
        }

        private static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }

        private static void Stretch(RectTransform rect, float left, float right)
        {
            rect.anchorMin = new Vector2(left, 0f);
            rect.anchorMax = new Vector2(right, 1f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        public void Hide() { if (root != null && root.activeSelf) root.SetActive(false); }

        public void Release()
        {
            try
            {
                if (root != null) { root.SetActive(false); UnityEngine.Object.Destroy(root); }
            }
            finally
            {
                root = null;
                main = null;
                indicatorCanvas = null;
                gameController = null;
                Font.textureRebuilt -= OnFontTextureRebuilt;
                foreach (var graphic in graphics) graphic.Release();
                graphics.Clear();
                if (fontMaterial != null) UnityEngine.Object.Destroy(fontMaterial);
                if (barMaterial != null) UnityEngine.Object.Destroy(barMaterial);
                fontMaterial = null;
                barMaterial = null;
                if (ownedFont != null) UnityEngine.Object.Destroy(ownedFont);
                ownedFont = null;
            }
        }
    }
}
