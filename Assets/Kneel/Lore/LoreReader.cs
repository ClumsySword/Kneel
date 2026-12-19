using System.Collections;
using System.Collections.Generic;
using Kneel.Core;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace Kneel.Lore
{
    // Reading a found document (owner, 2026-12-15: no voice-over, so the page itself carries it). Interact on a
    // LoreFragment in reach stops the world: time holds at 0, gameplay input is off, the level drains of colour,
    // darkens and goes soft behind (a global post Volume: saturation, exposure, vignette, depth of field), and the
    // document comes up on what it was written on, its ink rising a character at a time. Interact, Esc, a click or
    // the pad's face buttons finish the ink, then put it away. The first read marks it found (LoreLibrary).
    //
    // Also owns the "E to Read" prompt over the nearest fragment in reach, and the Interact press for all of them.
    // Made on demand, one per scene.
    public class LoreReader : MonoBehaviour
    {
        public static LoreReader Instance { get; private set; }

        // True while a document is up (the pause menu leaves Esc to it).
        public static bool IsOpen => Instance != null && Instance.open;

        // When the last document was put away (unscaled): the press that closed it mustn't also pause.
        public static float ClosedAt { get; private set; } = -999f;

        // Raised when a document is opened from the world, with its id.
        public static event System.Action<string> Read;

        private static readonly List<LoreFragment> fragments = new List<LoreFragment>();

        private LoreStyle style;
        private Canvas canvas;
        private CanvasGroup group;
        private Image dim;
        private LoreDocumentView document;
        private TextMeshProUGUI hint;
        private Volume volume;
        private PlayerControls controls;
        private InputAction close;
        private bool open;
        private float openedAt;
        private bool suspended;

        // The prompt over the nearest fragment in reach.
        private GameObject promptObject;
        private RectTransform promptCanvas;
        private TextMeshProUGUI prompt;
        private float promptAlpha;
        private LoreFragment promptTarget;
        private PlayerCombat player;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
            ClosedAt = -999f;
            Read = null;
            fragments.Clear();
        }

        public static void Register(LoreFragment fragment)
        {
            if (fragments.Contains(fragment) == false)
                fragments.Add(fragment);
            Ensure();
        }

        public static void Unregister(LoreFragment fragment) => fragments.Remove(fragment);

        public static LoreReader Ensure()
        {
            if (Instance != null)
                return Instance;
            var go = new GameObject("LoreReader");
            return go.AddComponent<LoreReader>();
        }

        private void Awake()
        {
            Instance = this;
            style = Resources.Load<LoreStyle>("LoreStyle");
            BuildOverlay();
            BuildPrompt();
            controls = new PlayerControls();
            controls.Character.Interact.performed += _ => OnInteract();
            close = new InputAction("LoreClose", InputActionType.Button);
            foreach (string path in new[] { "<Keyboard>/escape", "<Keyboard>/space", "<Keyboard>/enter", "<Mouse>/leftButton", "<Mouse>/rightButton", "<Gamepad>/buttonSouth", "<Gamepad>/buttonEast", "<Gamepad>/start" })
                close.AddBinding(path);
        }

        private void OnEnable() => controls.Character.Interact.Enable();

        private void OnDisable()
        {
            controls.Character.Interact.Disable();
            close.Disable();
        }

        private void OnDestroy()
        {
            if (open)
            {
                Time.timeScale = 1f;
                if (suspended)
                    GameplayInput.Resume();
            }

            controls?.Dispose();
            close?.Dispose();
            if (volume != null && volume.profile != null)
                Destroy(volume.profile);
            if (Instance == this)
                Instance = null;
        }

        // --- Opening and closing ---

        private void OnInteract()
        {
            if (open)
            {
                Advance();
                return;
            }

            LoreFragment target = Nearest();
            if (target != null && CanRead())
                Open(target);
        }

        private bool CanRead()
        {
            if (player == null)
                player = FindAnyObjectByType<PlayerCombat>();
            return player != null && player.IsDead == false && player.IsRestricted == false && player.IsInCommittedAction == false
                && Kneel.UI.PauseMenu.IsPaused == false && LevelTransition.Active == false;
        }

        public void Open(LoreFragment fragment)
        {
            LoreEntry entry = fragment != null ? fragment.Entry : null;
            if (entry == null || open || style == null)
                return;
            fragment.MarkRead();
            Read?.Invoke(entry.id);
            Show(entry);
        }

        // Opens a document directly (the playtest, the dev tools).
        public void Show(LoreEntry entry)
        {
            if (open)
                return;
            open = true;
            openedAt = Time.unscaledTime;
            Time.timeScale = 0f;
            GameplayInput.Suspend();
            suspended = true;
            // Interact itself stays live (it turns the page and puts it away), so take it back after the suspend.
            controls.Character.Interact.Enable();
            close.Enable();
            canvas.enabled = true;
            document.Show(entry, true);
            hint.text = Hint();
            Kneel.Audio.Sfx.PlayFlat(Kneel.Audio.SfxId.Pickup, 0.7f);
            StopAllCoroutines();
            StartCoroutine(Fade(1f, 0.35f));
        }

        // Finishes the ink first, then closes.
        private void Advance()
        {
            if (Time.unscaledTime - openedAt < 0.25f)
                return;
            if (document.Revealing)
            {
                document.Complete();
                return;
            }

            Close();
        }

        public void Close()
        {
            if (open == false)
                return;
            open = false;
            ClosedAt = Time.unscaledTime;
            close.Disable();
            Time.timeScale = 1f;
            if (suspended)
            {
                GameplayInput.Resume();
                suspended = false;
            }

            controls.Character.Interact.Enable();
            StopAllCoroutines();
            StartCoroutine(Fade(0f, 0.25f));
        }

        private IEnumerator Fade(float target, float seconds)
        {
            float start = group.alpha;
            float t = 0f;
            while (t < 1f)
            {
                t = Mathf.Min(1f, t + Time.unscaledDeltaTime / seconds);
                float k = t * t * (3f - 2f * t);
                group.alpha = Mathf.Lerp(start, target, k);
                volume.weight = group.alpha;
                // The page settles up into place as it comes, and sinks a little as it goes.
                ((RectTransform)document.transform).anchoredPosition = new Vector2(0f, Mathf.Lerp(-28f, 0f, group.alpha));
                yield return null;
            }

            if (target <= 0f)
                canvas.enabled = false;
        }

        private void Update()
        {
            if (open && close.WasPressedThisFrame())
                Advance();
            UpdatePrompt();
        }

        // Hit-stop ends on real time and sets timeScale back to 1: hold it at 0 while reading.
        private void LateUpdate()
        {
            if (open)
                Time.timeScale = 0f;
        }

        private static string Hint() => KeybindService.KeyFor("Interact") + "    Close";

        // --- The prompt ---

        private LoreFragment Nearest()
        {
            if (player == null)
                player = FindAnyObjectByType<PlayerCombat>();
            if (player == null)
                return null;
            LoreFragment best = null;
            float bestDistance = float.MaxValue;
            foreach (LoreFragment f in fragments)
            {
                if (f == null || f.isActiveAndEnabled == false)
                    continue;
                float d = Vector3.ProjectOnPlane(f.transform.position - player.transform.position, Vector3.up).magnitude;
                float reach = f.reachOverride > 0f ? f.reachOverride : style != null ? style.reach : 1.8f;
                if (d <= reach && d < bestDistance && Mathf.Abs(f.transform.position.y - player.transform.position.y) < 2.5f)
                {
                    best = f;
                    bestDistance = d;
                }
            }

            return best;
        }

        private void UpdatePrompt()
        {
            LoreFragment target = open || CanRead() == false ? null : Nearest();
            if (target != null && target != promptTarget)
                prompt.text = KeybindService.KeyFor("Interact") + " to Read";
            if (target != null)
                promptTarget = target;
            promptAlpha = Mathf.MoveTowards(promptAlpha, target != null ? 1f : 0f, Time.unscaledDeltaTime / 0.12f);
            Camera cam = Camera.main;
            Vector3 screen = cam != null && promptTarget != null ? cam.WorldToScreenPoint(promptTarget.PromptPoint) : Vector3.zero;
            prompt.enabled = promptAlpha > 0f && screen.z > 0f;
            if (prompt.enabled == false)
                return;
            float scale = promptCanvas.lossyScale.x > 0f ? promptCanvas.lossyScale.x : 1f;
            prompt.rectTransform.anchoredPosition = new Vector2(screen.x, screen.y) / scale;
            Color c = prompt.color;
            c.a = promptAlpha * 0.9f;
            prompt.color = c;
        }

        // --- Building ---

        private void BuildOverlay()
        {
            var canvasObject = new GameObject("LoreCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            canvasObject.transform.SetParent(transform, false);
            canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // Under the pause menu (500), over the HUD and the damage vignette.
            canvas.sortingOrder = 450;
            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            group = canvasObject.AddComponent<CanvasGroup>();
            group.alpha = 0f;
            group.interactable = false;
            group.blocksRaycasts = false;

            var dimObject = new GameObject("Dim", typeof(RectTransform));
            dimObject.transform.SetParent(canvasObject.transform, false);
            dim = dimObject.AddComponent<Image>();
            dim.color = new Color(0.02f, 0.015f, 0.01f, 0.55f);
            dim.raycastTarget = false;
            var dimRect = (RectTransform)dimObject.transform;
            dimRect.anchorMin = Vector2.zero;
            dimRect.anchorMax = Vector2.one;
            dimRect.offsetMin = dimRect.offsetMax = Vector2.zero;

            if (style != null)
                document = LoreDocumentView.Create(canvasObject.transform, style, 0.96f);

            var hintObject = new GameObject("Hint", typeof(RectTransform));
            hintObject.transform.SetParent(canvasObject.transform, false);
            hint = hintObject.AddComponent<TextMeshProUGUI>();
            if (style != null)
                hint.font = style.titleFont;
            hint.fontSize = 24f;
            hint.characterSpacing = 6f;
            hint.color = new Color(0.8f, 0.75f, 0.66f, 0.85f);
            hint.alignment = TextAlignmentOptions.Right;
            hint.raycastTarget = false;
            var hintRect = (RectTransform)hintObject.transform;
            hintRect.anchorMin = hintRect.anchorMax = new Vector2(1f, 0f);
            hintRect.pivot = new Vector2(1f, 0.5f);
            hintRect.sizeDelta = new Vector2(600f, 40f);
            hintRect.anchoredPosition = new Vector2(-72f, 54f);
            canvas.enabled = false;

            // The world behind the page: drained, darker, soft.
            var volumeObject = new GameObject("LoreFocus");
            volumeObject.transform.SetParent(transform, false);
            volume = volumeObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 90f;
            volume.weight = 0f;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var colour = profile.Add<ColorAdjustments>(true);
            colour.saturation.Override(-70f);
            colour.postExposure.Override(-0.6f);
            var vignette = profile.Add<Vignette>(true);
            vignette.intensity.Override(0.45f);
            vignette.smoothness.Override(0.8f);
            var focus = profile.Add<DepthOfField>(true);
            focus.mode.Override(DepthOfFieldMode.Gaussian);
            focus.gaussianStart.Override(0.5f);
            focus.gaussianEnd.Override(4f);
            focus.gaussianMaxRadius.Override(1.5f);
            focus.highQualitySampling.Override(true);
            volume.profile = profile;
        }

        private void BuildPrompt()
        {
            promptObject = new GameObject("LorePrompt", typeof(RectTransform), typeof(Canvas));
            promptObject.transform.SetParent(transform, false);
            var promptCanvasComponent = promptObject.GetComponent<Canvas>();
            promptCanvasComponent.renderMode = RenderMode.ScreenSpaceOverlay;
            promptCanvasComponent.sortingOrder = 110;
            promptCanvas = (RectTransform)promptObject.transform;
            var label = new GameObject("Label", typeof(RectTransform));
            label.transform.SetParent(promptObject.transform, false);
            prompt = label.AddComponent<TextMeshProUGUI>();
            prompt.fontSize = 22f;
            prompt.alignment = TextAlignmentOptions.Center;
            prompt.textWrappingMode = TextWrappingModes.NoWrap;
            prompt.raycastTarget = false;
            prompt.color = new Color(0.92f, 0.88f, 0.8f, 0f);
            prompt.outlineWidth = 0.2f;
            prompt.outlineColor = new Color32(10, 8, 6, 255);
            var rect = (RectTransform)label.transform;
            rect.anchorMin = rect.anchorMax = Vector2.zero;
            rect.sizeDelta = new Vector2(300f, 40f);
        }
    }
}
