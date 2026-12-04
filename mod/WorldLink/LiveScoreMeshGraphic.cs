using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace WorldLink
{
    // Use normal scene renderers and the slide's sprite material, never a UI
    // CanvasRenderer. This keeps text, bars and slide arrows in the same queue.
    internal abstract class LiveScoreMeshGraphic
    {
        public readonly RectTransform rectTransform;
        public readonly MeshRenderer Renderer;
        protected readonly Mesh mesh;
        public Color color;

        protected LiveScoreMeshGraphic(RectTransform rect, Material material, Color color)
        {
            rectTransform = rect;
            this.color = color;
            mesh = new Mesh { name = "WorldLink " + rect.name };
            mesh.MarkDynamic();
            rect.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            Renderer = rect.gameObject.AddComponent<MeshRenderer>();
            Renderer.sharedMaterial = material;
            Renderer.shadowCastingMode = ShadowCastingMode.Off;
            Renderer.receiveShadows = false;
            Renderer.lightProbeUsage = LightProbeUsage.Off;
            Renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        public virtual void Prepare(Font font) { }
        public abstract void Render(Font font, int fontRevision);
        public virtual void Release() { if (mesh != null) UnityEngine.Object.Destroy(mesh); }
    }

    internal sealed class LiveScoreMeshLabel : LiveScoreMeshGraphic
    {
        public string text = "";
        public int fontSize;
        public readonly FontStyle fontStyle;
        public HorizontalWrapMode horizontalOverflow = HorizontalWrapMode.Wrap;
        public VerticalWrapMode verticalOverflow = VerticalWrapMode.Truncate;
        private readonly TextGenerator generator = new TextGenerator();
        private string previousText;
        private int previousSize;
        private int previousRevision = -1;
        private Vector2 previousExtents;
        private Color previousColor;
        private Vector3[] positions = new Vector3[0];
        private Vector2[] uvs = new Vector2[0];
        private Color32[] colors = new Color32[0];
        private int[] triangles = new int[0];

        public LiveScoreMeshLabel(RectTransform rect, Material material, FontStyle style, Color color)
            : base(rect, material, color) { fontStyle = style; }

        public override void Prepare(Font font)
        {
            if (!string.IsNullOrEmpty(text)) font.RequestCharactersInTexture(text, fontSize, fontStyle);
        }

        public override void Render(Font font, int fontRevision)
        {
            Vector2 extents = rectTransform.rect.size;
            if (previousText == text && previousSize == fontSize && previousRevision == fontRevision
                && previousExtents == extents && previousColor == color) return;
            if (previousRevision != fontRevision) generator.Invalidate();
            // Match the supplied Unity UI.Text generation settings and local units.
            var settings = new TextGenerationSettings {
                font = font, fontSize = fontSize, fontStyle = fontStyle,
                color = color, textAnchor = TextAnchor.MiddleCenter,
                generationExtents = extents, pivot = rectTransform.pivot,
                scaleFactor = 1f, lineSpacing = 1f, richText = false,
                resizeTextForBestFit = false, updateBounds = false,
                horizontalOverflow = horizontalOverflow, verticalOverflow = verticalOverflow
            };
            if (!generator.Populate(text ?? "", settings))
                throw new InvalidOperationException("Cannot generate scoreboard text mesh.");
            var vertices = generator.verts;
            int count = Math.Max(0, vertices.Count - 4); // Unity's trailing dummy quad.
            if ((count & 3) != 0) throw new InvalidOperationException("Invalid font vertex count.");
            if (positions.Length != count)
            {
                positions = new Vector3[count]; uvs = new Vector2[count]; colors = new Color32[count];
                triangles = new int[count / 4 * 6];
                for (int quad = 0; quad < count / 4; quad++)
                {
                    int vertex = quad * 4, index = quad * 6;
                    triangles[index] = vertex; triangles[index + 1] = vertex + 1; triangles[index + 2] = vertex + 2;
                    triangles[index + 3] = vertex + 2; triangles[index + 4] = vertex + 3; triangles[index + 5] = vertex;
                }
            }
            for (int i = 0; i < count; i++)
            { positions[i] = vertices[i].position; uvs[i] = vertices[i].uv0; colors[i] = vertices[i].color; }
            mesh.Clear();
            if (count > 0)
            {
                mesh.vertices = positions; mesh.uv = uvs; mesh.colors32 = colors;
                mesh.triangles = triangles; mesh.RecalculateBounds();
            }
            previousText = text; previousSize = fontSize; previousRevision = fontRevision;
            previousExtents = extents; previousColor = color;
        }

        public override void Release()
        {
            ((IDisposable)generator).Dispose();
            base.Release();
        }
    }

    internal sealed class LiveScoreMeshBar : LiveScoreMeshGraphic
    {
        private Rect previousRect;
        private Color previousColor;
        private bool initialized;
        private readonly Vector3[] positions = new Vector3[4];
        private readonly Color32[] colors = new Color32[4];
        private static readonly Vector2[] Uvs = { Vector2.zero, Vector2.up, Vector2.one, Vector2.right };
        private static readonly int[] Triangles = { 0, 1, 2, 2, 3, 0 };

        public LiveScoreMeshBar(RectTransform rect, Material material, Color color) : base(rect, material, color) { }

        public override void Render(Font font, int fontRevision)
        {
            Rect rect = rectTransform.rect;
            if (initialized && rect == previousRect && color == previousColor) return;
            positions[0] = new Vector3(rect.xMin, rect.yMin, 0f);
            positions[1] = new Vector3(rect.xMin, rect.yMax, 0f);
            positions[2] = new Vector3(rect.xMax, rect.yMax, 0f);
            positions[3] = new Vector3(rect.xMax, rect.yMin, 0f);
            for (int i = 0; i < colors.Length; i++) colors[i] = color;
            mesh.Clear(); mesh.vertices = positions; mesh.uv = Uvs; mesh.colors32 = colors;
            mesh.triangles = Triangles; mesh.RecalculateBounds();
            previousRect = rect; previousColor = color; initialized = true;
        }
    }
}
