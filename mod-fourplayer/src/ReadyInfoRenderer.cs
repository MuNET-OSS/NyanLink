using System;
using System.Reflection;
using Manager;
using Process;
using UnityEngine;
using UnityEngine.UI;

namespace WorldLink
{
    internal sealed class ReadyInfoRenderer
    {
        private readonly Card[] cards = new Card[4];
        private GameObject root;
        private Font font;
        private RectTransform main;
        private AssetManager assets;
        private Vector2 size;
        private string lastState;
        private Text title;
        private sealed class Card
        {
            public RectTransform Root;
            public RawImage Icon;
            public Text Name, Difficulty, Ready, History;
            public int IconId = int.MinValue;
            public uint Address;
        }

        public ReadyInfoRenderer(MusicSelectProcess owner)
        {
            try { Create(owner); }
            catch { Release(); throw; }
        }

        private void Create(MusicSelectProcess owner)
        {
            var field = typeof(MonitorBase).GetField("Main", BindingFlags.Instance | BindingFlags.NonPublic);
            var group = owner.MonitorArray == null || owner.MonitorArray.Length == 0 ? null : field.GetValue(owner.MonitorArray[0]) as CanvasGroup;
            main = group == null ? null : group.transform as RectTransform;
            var containerField = typeof(ProcessBase).GetField("container", BindingFlags.Instance | BindingFlags.NonPublic);
            var container = (ProcessDataContainer)containerField.GetValue(owner);
            assets = container.assetManager;
            if (main == null || assets == null) throw new InvalidOperationException("Preparation UI is unavailable.");
            root = new GameObject("WorldLink Preparation Players", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
            root.SetActive(false);
            var rect = (RectTransform)root.transform;
            rect.SetParent(main, false);
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            root.layer = main.gameObject.layer;
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.overrideSorting = true;
            canvas.sortingLayerID = SortingLayer.NameToID("Default");
            canvas.sortingOrder = 30000;
            root.GetComponent<CanvasGroup>().blocksRaycasts = false;
            root.GetComponent<CanvasGroup>().interactable = false;
            font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "Microsoft YaHei UI", "Arial" }, 28);
            if (font == null) throw new InvalidOperationException("Preparation font is unavailable.");
            title = Label("Room members", rect, 19, new Color(.84f, .94f, 1f));
            title.alignment = TextAnchor.MiddleCenter;
            for (int i = 0; i < 4; i++)
            {
                var card = cards[i] = new Card { Root = Rect("Player " + (i + 1), rect) };
                var panel = card.Root.gameObject.AddComponent<Image>();
                panel.color = new Color(.035f, .09f, .14f, .82f); panel.raycastTarget = false;
                card.Icon = Rect("Icon", card.Root).gameObject.AddComponent<RawImage>();
                card.Icon.raycastTarget = false;
                card.Name = Label("Name", card.Root, 17, Color.white);
                card.Name.resizeTextForBestFit = true;
                card.Name.resizeTextMinSize = 12; card.Name.resizeTextMaxSize = 17;
                card.Name.verticalOverflow = VerticalWrapMode.Truncate;
                card.Difficulty = Label("Difficulty", card.Root, 18, Color.white);
                card.Ready = Label("Ready", card.Root, 17, Color.white);
                card.History = Label("History", card.Root, 17, Color.white);
            }
        }

        private RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform)); go.layer = root.layer;
            var rect = (RectTransform)go.transform; rect.SetParent(parent, false); return rect;
        }

        private Text Label(string name, Transform parent, int pointSize, Color color)
        {
            var text = Rect(name, parent).gameObject.AddComponent<Text>();
            text.font = font; text.fontSize = pointSize; text.color = color; text.supportRichText = false;
            text.alignment = TextAnchor.MiddleLeft; text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow; text.raycastTarget = false;
            return text;
        }

        private static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0, 1); rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y); rect.sizeDelta = new Vector2(width, height);
        }

        private void Layout()
        {
            size = main.rect.size;
            // The native monitor is circular. Keep the full row (including its
            // outer top corners) inside that circle, above the selection ribbon.
            float diameter = Math.Min(size.x, size.y), scale = diameter / 1080f;
            float gap = diameter * .012f, rowWidth = diameter * .74f;
            float margin = (size.x - rowWidth) * .5f;
            float width = (rowWidth - gap * 3) / 4;
            float top = (size.y - diameter) * .5f + diameter * .17f;
            Place(title.rectTransform, (size.x - 360 * scale) * .5f, top, 360 * scale, 26 * scale);
            for (int i = 0; i < 4; i++)
            {
                Card c = cards[i];
                Place(c.Root, margin + i * (width + gap), top + 28 * scale, width, 132 * scale);
                Place(c.Icon.rectTransform, 10 * scale, 10 * scale, 43 * scale, 43 * scale);
                Place(c.Name.rectTransform, 61 * scale, 7 * scale, width - 69 * scale, 29 * scale);
                Place(c.Ready.rectTransform, 61 * scale, 32 * scale, width - 69 * scale, 24 * scale);
                Place(c.Difficulty.rectTransform, 10 * scale, 60 * scale, width - 20 * scale, 28 * scale);
                Place(c.History.rectTransform, 10 * scale, 92 * scale, width - 20 * scale, 29 * scale);
            }
        }

        public void Show(ReadyPlayerRow[] rows)
        {
            if (main.rect.size != size) Layout();
            title.text = "联机准备  " + rows.Length + " / 4";
            string state = "";
            for (int i = 0; i < cards.Length; i++)
            {
                var card = cards[i]; card.Root.gameObject.SetActive(i < rows.Length);
                if (i >= rows.Length) continue;
                var row = rows[i];
                card.Name.text = row.Number + "P  " + row.Name;
                card.Ready.text = row.Ready ? "已准备" : "准备中";
                card.Ready.color = row.Ready ? new Color(.37f, 1f, .6f) : new Color(.85f, .88f, .93f);
                card.Difficulty.text = DifficultyName(row.Difficulty);
                card.Difficulty.color = DifficultyColor(row.Difficulty);
                card.History.text = row.History.DisplayText;
                if (card.IconId != row.IconId || card.Address != row.Address)
                {
                    card.Icon.texture = assets.GetIconTexture2D(row.Local ? 0 : i + 1, row.IconId);
                    card.Icon.color = card.Icon.texture == null ? Color.clear : Color.white;
                    card.IconId = row.IconId; card.Address = row.Address;
                }
                state += row.Number + ":" + row.Difficulty + ":" + row.Ready + ":" + row.IconId + ":" + row.History.Kind + ":" + row.History.Achievement + ";";
            }
            root.SetActive(true);
            if (state != lastState)
            {
                lastState = state;
                MelonLoader.MelonLogger.Msg("[NyanLink Ready] " + rows.Length + " players; top row; main=" + size + "; players=" + state);
            }
        }

        public static string DifficultyName(int value)
        {
            string[] names = { "BASIC", "ADVANCED", "EXPERT", "MASTER", "Re:MASTER", "宴" };
            return value >= 0 && value < names.Length ? names[value] : "未知难度";
        }
        private static Color DifficultyColor(int value)
        {
            Color[] colors = { new Color(.4f, 1f, .45f), new Color(1f, .86f, .3f), new Color(1f, .4f, .48f),
                new Color(.82f, .5f, 1f), new Color(.94f, .78f, 1f), new Color(1f, .5f, .86f) };
            return value >= 0 && value < colors.Length ? colors[value] : Color.white;
        }
        public void Hide() { if (root != null) root.SetActive(false); }
        public void Release()
        {
            if (root != null) { root.SetActive(false); UnityEngine.Object.Destroy(root); root = null; }
            if (font != null) { UnityEngine.Object.Destroy(font); font = null; }
        }
    }
}
