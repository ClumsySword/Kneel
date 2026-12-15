using System.Collections.Generic;
using Kneel.Core;
using Kneel.Lore;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Kneel.UI
{
    // The pause menu's Journal: every document Kael has found, by level, with how many each level holds, and the
    // selected one shown beside the list as it was found (LoreDocumentView, ink already dry). Rebuilt each time it
    // opens. One list in a masked viewport that scrolls with the selection and the mouse wheel, like Controls.
    public class JournalPanel : MenuPanel, IScrollHandler
    {
        [SerializeField] private RectTransform rowContainer;
        [SerializeField] private MenuItemView rowTemplate;
        [SerializeField] private TMP_Text headerTemplate;
        [SerializeField] private MenuItemView backButton;
        [SerializeField] private RectTransform documentArea;
        // Shown when nothing at all has been found yet.
        [SerializeField] private TMP_Text emptyLabel;
        [SerializeField] private float rowHeight = 40f;
        [SerializeField] private float headerHeight = 54f;
        [SerializeField] private RectTransform viewport;
        [SerializeField] private float edgePadding = 24f;
        [SerializeField] private float documentScale = 0.62f;

        private readonly List<MenuSelectable> navigable = new List<MenuSelectable>();
        private readonly List<GameObject> built = new List<GameObject>();
        private readonly Dictionary<MenuSelectable, LoreEntry> entries = new Dictionary<MenuSelectable, LoreEntry>();
        private LoreDocumentView document;
        private float cursor;
        private float scroll;

        protected override MenuSelectable FirstSelected => navigable[0];

        protected override void Awake()
        {
            base.Awake();
            rowTemplate.gameObject.SetActive(false);
            headerTemplate.gameObject.SetActive(false);
            backButton.Confirmed += _ => Back();
            backButton.Selected += ScrollIntoView;
            backButton.Selected += _ => ShowDocument(null);
            var style = Resources.Load<LoreStyle>("LoreStyle");
            if (style != null)
            {
                document = LoreDocumentView.Create(documentArea, style, documentScale);
                document.gameObject.SetActive(false);
            }
        }

        protected override void OnOpening()
        {
            Rebuild();
        }

        private void Rebuild()
        {
            foreach (GameObject go in built)
            {
                Destroy(go);
            }

            built.Clear();
            navigable.Clear();
            entries.Clear();
            cursor = -edgePadding;
            int total = 0;
            for (int i = 0; i < LevelCatalog.Levels.Count; i++)
            {
                LevelCatalog.Level level = LevelCatalog.Levels[i];
                var all = new List<LoreEntry>(LoreLibrary.ForLevel(i + 1));
                if (all.Count == 0)
                {
                    continue;
                }

                int found = 0;
                foreach (LoreEntry e in all)
                {
                    found += LoreLibrary.IsFound(e.id) ? 1 : 0;
                }

                total += found;
                if (cursor < -edgePadding)
                {
                    cursor -= headerHeight * 0.25f;
                }

                TMP_Text header = Instantiate(headerTemplate, rowContainer);
                header.name = "Header_" + level.Numeral;
                header.text = $"{level.Numeral}  ·  {level.Name.ToUpperInvariant()}<pos=88%><alpha=#99>{found} / {all.Count}";
                header.gameObject.SetActive(true);
                built.Add(header.gameObject);
                Place(header.rectTransform, headerHeight);

                foreach (LoreEntry e in all)
                {
                    if (LoreLibrary.IsFound(e.id) == false)
                    {
                        continue;
                    }

                    MenuItemView row = Instantiate(rowTemplate, rowContainer);
                    row.name = "Entry_" + e.id;
                    row.Text = e.title;
                    row.gameObject.SetActive(true);
                    built.Add(row.gameObject);
                    Place((RectTransform)row.transform, rowHeight);
                    entries[row] = e;
                    row.Selected += ScrollIntoView;
                    row.Selected += item => ShowDocument(entries.TryGetValue(item, out LoreEntry shown) ? shown : null);
                    navigable.Add(row);
                }
            }

            cursor -= headerHeight * 0.4f;
            Place((RectTransform)backButton.transform, rowHeight);
            navigable.Add(backButton);
            selection.SetItems(navigable);
            emptyLabel.gameObject.SetActive(total == 0);
            scroll = 0f;
            rowContainer.anchoredPosition = new Vector2(rowContainer.anchoredPosition.x, 0f);
            ShowDocument(null);
        }

        private void ShowDocument(LoreEntry entry)
        {
            if (document == null)
            {
                return;
            }

            if (entry == null)
            {
                // Back keeps the last page up, so moving off the list doesn't blink it away.
                if (document.Entry == null || navigable.Count <= 1)
                {
                    document.gameObject.SetActive(false);
                }

                return;
            }

            document.gameObject.SetActive(true);
            if (document.Entry != entry)
            {
                document.Show(entry, false);
            }
        }

        private void Place(RectTransform rect, float height)
        {
            rect.anchoredPosition = new Vector2(0f, cursor - height * 0.5f);
            cursor -= height;
        }

        private float MaxScroll => Mathf.Max(0f, -cursor + edgePadding - viewport.rect.height);

        private void Update()
        {
            Vector2 position = rowContainer.anchoredPosition;
            float step = 1f - Mathf.Exp(-3f * Time.unscaledDeltaTime / 0.12f);
            position.y = Mathf.Abs(position.y - scroll) < 0.5f ? scroll : Mathf.Lerp(position.y, scroll, step);
            rowContainer.anchoredPosition = position;
        }

        private void ScrollIntoView(MenuSelectable item)
        {
            var rect = (RectTransform)item.transform;
            float margin = rowHeight * 1.2f;
            float top = -rect.anchoredPosition.y - rect.rect.height * 0.5f - margin;
            float bottom = -rect.anchoredPosition.y + rect.rect.height * 0.5f + margin;
            float target = scroll;
            if (navigable.Count > 0 && item == navigable[0])
            {
                target = 0f;
            }
            else if (top < target)
            {
                target = top;
            }
            else if (bottom > target + viewport.rect.height)
            {
                target = bottom - viewport.rect.height;
            }

            scroll = Mathf.Clamp(target, 0f, MaxScroll);
        }

        public void OnScroll(PointerEventData eventData)
        {
            if (!IsOpen || Mathf.Approximately(eventData.scrollDelta.y, 0f))
            {
                return;
            }

            scroll = Mathf.Clamp(scroll - Mathf.Sign(eventData.scrollDelta.y) * 2f * rowHeight, 0f, MaxScroll);
        }
    }
}
