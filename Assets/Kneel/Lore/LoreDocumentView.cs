using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Kneel.Lore
{
    // A found document laid out on what it was written on: a letter or loose page on parchment, a book's page with
    // its gutter, a note taken off a body (stained, scorched), a roll, cut stone with the letters sunk into it, or
    // the regiment's banner in crimson with its honours in thread. The title above it, the place it was found below.
    // Ink comes up a character at a time (Complete skips to the end); a scrawl's letters lean and wander.
    //
    // Built in code under any RectTransform laid out for a 1920x1080 canvas: the in-world reader (LoreReader) and
    // the pause menu's Journal both use it.
    public class LoreDocumentView : MonoBehaviour
    {
        private LoreStyle style;
        private RectTransform root;
        private RectTransform sheetRect;
        private Image shadow;
        private Image sheet;
        private TextMeshProUGUI title;
        private Image rule;
        private TextMeshProUGUI body;
        private TextMeshProUGUI bodyShade;
        private TextMeshProUGUI place;

        private LoreEntry entry;
        private float progress;
        private bool scrawl;
        private int seed;

        public bool Revealing => entry != null && progress < CharacterCount + style.revealSoftness;

        public LoreEntry Entry => entry;

        private int CharacterCount => body != null ? body.textInfo.characterCount : 0;

        public static LoreDocumentView Create(Transform parent, LoreStyle style, float scale = 1f)
        {
            var go = new GameObject("LoreDocument", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var view = go.AddComponent<LoreDocumentView>();
            view.style = style;
            view.root = (RectTransform)go.transform;
            view.root.anchorMin = view.root.anchorMax = new Vector2(0.5f, 0.5f);
            view.root.sizeDelta = new Vector2(1100f, 1000f);
            view.root.localScale = Vector3.one * scale;
            view.Build();
            return view;
        }

        private void Build()
        {
            shadow = NewImage("Shadow", root, SoftDisc(), new Color(0f, 0f, 0f, 0.75f));
            sheet = NewImage("Sheet", root, null, Color.white);
            sheet.preserveAspect = true;
            sheetRect = sheet.rectTransform;

            title = NewText("Title", root, style.titleFont, 30f, new Color(0.92f, 0.87f, 0.77f), TextAlignmentOptions.Bottom);
            title.characterSpacing = 12f;
            rule = NewImage("Rule", root, SoftDisc(), new Color(0.95f, 0.55f, 0.25f, 0.65f));

            bodyShade = NewText("BodyShade", sheetRect, style.bodyFont, 32f, Color.black, TextAlignmentOptions.TopLeft);
            body = NewText("Body", sheetRect, style.bodyFont, 32f, style.ink, TextAlignmentOptions.TopLeft);
            foreach (TextMeshProUGUI t in new[] { body, bodyShade })
            {
                t.enableAutoSizing = true;
                t.fontSizeMin = 18f;
                t.fontSizeMax = 34f;
                t.textWrappingMode = TextWrappingModes.Normal;
                t.overflowMode = TextOverflowModes.Truncate;
            }


            place = NewText("Place", root, style.bodyFont, 25f, new Color(0.72f, 0.68f, 0.62f), TextAlignmentOptions.Top);
            place.fontStyle = FontStyles.Italic;
            place.characterSpacing = 2f;
        }

        public void Show(LoreEntry shown, bool reveal)
        {
            entry = shown;
            seed = shown.id.GetHashCode();
            scrawl = shown.hand == "scrawl";
            bool cut = shown.IsCut;
            bool banner = shown.prop == "banner";
            bool printed = shown.hand == "print" && banner == false;

            Sprite sprite = SheetFor(shown);
            sheet.sprite = sprite;
            Vector2 size = SheetSize(sprite, shown);
            sheetRect.anchorMin = sheetRect.anchorMax = new Vector2(0.5f, 0.5f);
            sheetRect.sizeDelta = size;
            sheetRect.anchoredPosition = new Vector2(0f, -10f);
            sheetRect.localRotation = Quaternion.Euler(0f, 0f, cut ? 0f : Mathf.Lerp(-1.4f, 1.4f, Hash01(seed)));
            RectTransform shadowRect = shadow.rectTransform;
            shadowRect.anchorMin = shadowRect.anchorMax = new Vector2(0.5f, 0.5f);
            shadowRect.sizeDelta = size * 1.18f;
            shadowRect.anchoredPosition = new Vector2(10f, -26f);

            // Margins inside the sheet: wide on paper, wider on stone and cloth where the edge is rough.
            Vector4 margin = cut || banner ? new Vector4(0.14f, 0.16f, 0.14f, 0.16f) : new Vector4(0.12f, 0.1f, 0.12f, 0.14f);
            if (shown.prop == "book")
                margin.x = 0.16f;
            if (banner)
                margin = new Vector4(0.13f, 0.14f, 0.13f, 0.24f);
            // The field note's burnt corner (Lore_FieldNote.png) takes the lower right: its hole and charred rim start
            // 60% of the way down at the right edge and cut across to 86% down at half the width, so the writing stays
            // on the clean paper above it.
            if (shown.prop == "corpse_note")
                margin = new Vector4(0.12f, 0.09f, 0.12f, 0.43f);
            foreach (TextMeshProUGUI t in new[] { body, bodyShade })
            {
                RectTransform r = t.rectTransform;
                r.anchorMin = new Vector2(margin.x, margin.w);
                r.anchorMax = new Vector2(1f - margin.z, 1f - margin.y);
                r.offsetMin = r.offsetMax = Vector2.zero;
                t.font = cut || printed || banner ? style.titleFont : style.bodyFont;
                t.alignment = cut || printed || banner ? TextAlignmentOptions.Center : TextAlignmentOptions.TopLeft;
                t.characterSpacing = cut ? 9f : printed || banner ? 5f : scrawl ? -1f : 0f;
                t.lineSpacing = cut || banner ? 22f : scrawl ? 4f : 8f;
                t.fontSizeMax = cut || banner ? 30f : 34f;
                t.paragraphSpacing = cut || banner ? 0f : 14f;
                t.text = Markup(shown.body) + Signature(shown, cut || banner || printed);
            }

            // Ink on paper; cut letters pale with the cut's shadow over them; thread on the banner.
            // Cut letters are grooves: dark, with the light catching their lower lip (the shade copy, nudged down).
            body.color = cut ? new Color(0.055f, 0.05f, 0.048f, 1f) : banner ? style.thread : scrawl ? Color.Lerp(style.ink, new Color(0.3f, 0.2f, 0.13f), 0.35f) : style.ink;
            bodyShade.gameObject.SetActive(cut || banner);
            bodyShade.color = cut ? new Color(style.cutStone.r, style.cutStone.g, style.cutStone.b, 0.72f) : new Color(0.05f, 0.04f, 0.04f, 0.6f);
            bodyShade.rectTransform.anchoredPosition = cut ? new Vector2(0f, -2f) : new Vector2(1.5f, -1.5f);


            RectTransform tr = title.rectTransform;
            tr.anchorMin = tr.anchorMax = new Vector2(0.5f, 0.5f);
            tr.sizeDelta = new Vector2(1100f, 60f);
            tr.anchoredPosition = new Vector2(0f, size.y * 0.5f + 52f);
            title.text = shown.title.ToUpperInvariant();
            RectTransform rr = rule.rectTransform;
            rr.anchorMin = rr.anchorMax = new Vector2(0.5f, 0.5f);
            rr.sizeDelta = new Vector2(520f, 3f);
            rr.anchoredPosition = new Vector2(0f, size.y * 0.5f + 16f);

            RectTransform pr = place.rectTransform;
            pr.anchorMin = pr.anchorMax = new Vector2(0.5f, 0.5f);
            pr.sizeDelta = new Vector2(1100f, 40f);
            pr.anchoredPosition = new Vector2(0f, -size.y * 0.5f - 36f);
            place.text = string.IsNullOrEmpty(shown.place) ? "" : "Found at " + shown.place;

            progress = reveal ? -2f : 100000f;
            body.ForceMeshUpdate();
            ApplyInk();
        }

        // Skips the ink to the end.
        public void Complete()
        {
            progress = 100000f;
            ApplyInk();
        }

        private void LateUpdate()
        {
            if (entry == null)
                return;
            if (progress < 100000f)
                progress += style.revealRate * Time.unscaledDeltaTime;
            ApplyInk();
        }

        // Per-character alpha (the reveal) and, for a scrawl, each letter's lean and wander.
        private void ApplyInk()
        {
            foreach (TextMeshProUGUI t in new[] { body, bodyShade })
            {
                if (t.gameObject.activeSelf == false)
                    continue;
                t.ForceMeshUpdate();
                TMP_TextInfo info = t.textInfo;
                for (int i = 0; i < info.characterCount; i++)
                {
                    TMP_CharacterInfo c = info.characterInfo[i];
                    if (c.isVisible == false)
                        continue;
                    float alpha = Mathf.Clamp01((progress - i) / style.revealSoftness);
                    int m = c.materialReferenceIndex;
                    int v = c.vertexIndex;
                    Color32[] colours = info.meshInfo[m].colors32;
                    for (int k = 0; k < 4; k++)
                        colours[v + k].a = (byte)(colours[v + k].a * alpha);

                    if (scrawl)
                    {
                        Vector3[] verts = info.meshInfo[m].vertices;
                        Vector3 mid = (verts[v] + verts[v + 2]) * 0.5f;
                        float lean = (Hash01(seed + i * 7) - 0.5f) * 9f - 3f;
                        float lift = (Hash01(seed + i * 13) - 0.5f) * 3.5f + Mathf.Sin(i * 0.21f + seed) * 1.5f;
                        float size = 0.95f + Hash01(seed + i * 17) * 0.1f;
                        Matrix4x4 jitter = Matrix4x4.TRS(new Vector3(0f, lift, 0f), Quaternion.Euler(0f, 0f, lean), Vector3.one * size);
                        for (int k = 0; k < 4; k++)
                            verts[v + k] = jitter.MultiplyPoint3x4(verts[v + k] - mid) + mid;
                    }
                }

                t.UpdateVertexData(TMP_VertexDataUpdateFlags.Colors32 | TMP_VertexDataUpdateFlags.Vertices);
            }

        }

        private Sprite SheetFor(LoreEntry e)
        {
            if (e.prop == "banner")
                return style.cloth;
            if (e.IsCut)
                return style.stone;
            switch (e.prop)
            {
                case "book": return style.bookPage;
                case "corpse_note": return style.fieldNote;
                case "scroll": return style.scroll;
                default: return style.parchment;
            }
        }

        private static Vector2 SheetSize(Sprite sprite, LoreEntry e)
        {
            float aspect = sprite != null ? sprite.rect.width / sprite.rect.height : 0.75f;
            // Short cut inscriptions sit on a smaller stone; long writing on a full page.
            float height = 840f;
            if (aspect > 1f)
            {
                float width = e.IsCut && e.body.Length < 200 ? 860f : 1060f;
                return new Vector2(width, width / aspect);
            }

            return new Vector2(height * aspect, height);
        }

        // Who wrote it, closing the text: right-aligned in italics under writing, centred under cut or sewn letters.
        private static string Signature(LoreEntry e, bool centred)
        {
            if (string.IsNullOrEmpty(e.author))
                return "";
            // Signed in the text already ("Bet Dunne her lines", "H. Rede, mason").
            string[] lines = e.body.TrimEnd().Split('\n');
            string last = lines[lines.Length - 1].ToLowerInvariant();
            string first = e.author.Split(' ', ',')[0].ToLowerInvariant();
            if (last.Contains(e.author.ToLowerInvariant()) || (first.Length > 2 && last.Contains(first)) || last.Contains(e.author.Split(',')[0].ToLowerInvariant()))
                return "";
            string name = e.author.Replace("<", "&lt;");
            return centred ? "\n\n<size=80%>" + name + "</size>" : "\n\n<align=right><i>\u2014 " + name + "</i></align>";
        }

        // Editorial lines ("[Below, in coarse black thread...]") in grey italics; anything else as written.
        private static string Markup(string text)
        {
            text = text.Replace("<", "&lt;");
            var lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.StartsWith("[") && line.EndsWith("]"))
                    lines[i] = "<i><alpha=#88><size=85%>" + line + "</size><alpha=#FF></i>";
            }

            return string.Join("\n", lines);
        }

        private static float Hash01(int n)
        {
            unchecked
            {
                uint h = (uint)n * 2654435761u;
                h ^= h >> 15;
                h *= 2246822519u;
                h ^= h >> 13;
                return (h & 0xFFFFFF) / (float)0xFFFFFF;
            }
        }

        private static Sprite softDisc;

        // A soft round falloff, for the sheet's shadow and the title's rule.
        private static Sprite SoftDisc()
        {
            if (softDisc != null)
                return softDisc;
            const int size = 128;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2f - 1f;
                    float dy = (y + 0.5f) / size * 2f - 1f;
                    float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * a * (3f - 2f * a) * 255f));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            softDisc = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            return softDisc;
        }

        private static Image NewImage(string name, Transform parent, Sprite sprite, Color colour)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var image = go.AddComponent<Image>();
            image.sprite = sprite;
            image.color = colour;
            image.raycastTarget = false;
            return image;
        }

        private static TextMeshProUGUI NewText(string name, Transform parent, TMP_FontAsset font, float size, Color colour, TextAlignmentOptions alignment)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var text = go.AddComponent<TextMeshProUGUI>();
            if (font != null)
                text.font = font;
            text.fontSize = size;
            text.color = colour;
            text.alignment = alignment;
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.Normal;
            return text;
        }
    }
}
