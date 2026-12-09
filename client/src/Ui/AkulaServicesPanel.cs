using System;
using System.Linq;
using Akula.Shared;
using EFT;
using EFT.UI;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Akula.Client.Ui;

/// <summary>
/// The account panel on Akula's Services tab: a status line and three sections (Launder,
/// Borrow, Repay). Each section has its figures, an amount readout, a slider and one action
/// button that opens the game's confirmation window.
/// <para>
/// The slider and the button are copies of the game's own: the slider from the stack-split
/// dialog, the button from that dialog's Accept, so they look and sound like the rest of the
/// UI. If a copy cannot be made, a plain stand-in in the same colours takes its place. (The
/// split dialog itself is not used: it builds one notch per position and hung the game on
/// rouble amounts in 1.1.6.)
/// </para>
/// </summary>
public static class AkulaServicesPanel
{
    private sealed class Section
    {
        public TextMeshProUGUI Body;
        public TextMeshProUGUI Amount;
        public Slider Slider;
        public Button Action;
        public TextMeshProUGUI ActionText;
        public string ActionCaption;
        public bool PlainAction;
        public Func<long> Max;
        public Action<long> Run;
        public long Step = 1;
        public long LastMax = -1;
        public bool Enabled;

        public long Chosen
        {
            get
            {
                var max = Max();
                if (max <= 0 || Slider == null)
                {
                    return 0;
                }

                var positions = Mathf.RoundToInt(Slider.value);
                return positions >= Slider.maxValue ? max : Math.Min(max, Math.Max(1, positions) * Step);
            }
        }
    }

    private static GameObject _root;
    private static TextMeshProUGUI _account;
    private static Section _launder;
    private static Section _borrow;
    private static Section _repay;
    private static TMP_FontAsset _font;
    private static bool _subscribed;
    private static Slider _sliderTemplate;
    private static Button _buttonTemplate;

    /// <summary>Most positions a slider has; a step is 1, 2 or 5 × 10ⁿ roubles.</summary>
    private const int MaxPositions = 200;

    private static readonly Color Panel = new Color(0.04f, 0.045f, 0.05f, 0.94f);
    private static readonly Color Card = new Color(0.10f, 0.11f, 0.12f, 0.95f);
    private static readonly Color Accent = new Color(0.77f, 0.73f, 0.60f, 1f);
    private static readonly Color Body = new Color(0.82f, 0.82f, 0.80f, 1f);
    private static readonly Color Dim = new Color(0.55f, 0.55f, 0.53f, 1f);

    public static void Show(ServicesScreen screen)
    {
        if (_root == null)
        {
            Build(screen);
        }

        _root.SetActive(true);
        _root.transform.SetAsLastSibling();
        Refresh();

        if (!_subscribed)
        {
            _subscribed = true;
            AkulaState.Changed += () => AkulaPlugin.OnMainThread(Refresh);
        }

        _ = AkulaState.Refresh(false);
    }

    public static void Hide()
    {
        if (_root != null)
        {
            _root.SetActive(false);
        }
    }

    private static void Refresh()
    {
        if (_root == null || !_root.activeInHierarchy)
        {
            return;
        }

        var s = AkulaState.Current;
        var hasAccount = s.OwnedTier >= 1;
        var hasCard = !string.IsNullOrEmpty(s.CardId);

        if (!hasAccount)
        {
            _account.text = "akula_svc_no_account".Localized();
        }
        else
        {
            var status = (s.Locked ? "akula_status_locked" : "akula_status_active").Localized();
            var line = string.Format("akula_svc_account".Localized(), TierName(s.CardTier > 0 ? s.CardTier : s.OwnedTier),
                AkulaState.Money(s.Balance), AkulaState.Money(s.Capacity), status);
            _account.text = hasCard ? line : line + "\n<color=#c8a060>" + "akula_svc_no_card".Localized() + "</color>";
        }

        _launder.Body.text = string.Format("akula_svc_launder_info".Localized(), AkulaState.Money(s.Balance), (s.Cut * 100).ToString("0"));
        SetUp(_launder, hasCard && !s.Locked && s.Balance > 0);

        _borrow.Body.text = string.Format("akula_svc_borrow_text".Localized(),
            AkulaState.Money(s.LoanCap), (s.Interest * 100).ToString("0.#"), AkulaIds.DueRaids);
        if (s.Loan == null && !s.CanBorrow && hasAccount)
        {
            _borrow.Body.text += "\n\n<color=#c8a060>" + (s.BorrowBlock ?? "akula_err_generic").Localized() + "</color>";
        }

        SetUp(_borrow, s.Loan == null && s.CanBorrow);

        if (s.Loan == null)
        {
            _repay.Body.text = "akula_svc_repay_none".Localized();
        }
        else
        {
            var due = s.Loan.Overdue ? "akula_attr_overdue".Localized()
                : s.Loan.DueIn <= 1 ? "akula_attr_due_now".Localized()
                : string.Format("akula_attr_due_in".Localized(), s.Loan.DueIn);
            _repay.Body.text = string.Format("akula_svc_repay_text".Localized(),
                AkulaState.Money(s.Loan.Owed), AkulaState.Money(s.Loan.Principal), due);
        }

        SetUp(_repay, s.Loan != null);
    }

    /// <summary>Fits the slider to the current maximum, keeping the chosen amount where it can.</summary>
    private static void SetUp(Section section, bool enabled)
    {
        var max = Math.Max(0, section.Max());
        enabled &= max > 0;
        section.Enabled = enabled;

        if (max != section.LastMax)
        {
            var keep = section.LastMax > 0 ? section.Chosen : max; // first time: the full amount
            section.LastMax = max;
            section.Step = Step(Math.Max(1, max));
            var positions = (int)Math.Max(1, (Math.Max(1, max) + section.Step - 1) / section.Step);
            section.Slider.wholeNumbers = true;
            section.Slider.minValue = 1;
            section.Slider.maxValue = positions;
            var at = keep >= max ? positions : (int)Math.Max(1, Math.Min(positions, keep / section.Step));
            section.Slider.SetValueWithoutNotify(at);
        }

        section.Slider.interactable = enabled;
        section.Action.interactable = enabled;
        if (section.ActionText != null && section.ActionText.text != section.ActionCaption)
        {
            section.ActionText.text = section.ActionCaption; // the game's label may reset itself
        }

        if (section.ActionText != null)
        {
            section.ActionText.color = enabled ? Accent : Dim;
        }

        ShowAmount(section);
    }

    private static void ShowAmount(Section section)
    {
        if (!section.Enabled)
        {
            section.Amount.text = "NOTHING".Localized();
            section.Amount.color = Dim;
            return;
        }

        var amount = section.Chosen;
        section.Amount.color = Accent;
        if (section == _launder)
        {
            var clean = amount - (long)Math.Ceiling(amount * AkulaState.Current.Cut);
            section.Amount.text = $"{AkulaState.Money(amount)}  <size=70%><color=#8c8c87>→ {AkulaState.Money(clean)} {"akula_svc_clean".Localized()}</color></size>";
        }
        else
        {
            section.Amount.text = AkulaState.Money(amount);
        }
    }

    private static long Step(long max)
    {
        for (long magnitude = 1; ; magnitude *= 10)
        {
            foreach (var m in new long[] { 1, 2, 5 })
            {
                var step = m * magnitude;
                if ((max + step - 1) / step <= MaxPositions)
                {
                    return step;
                }
            }
        }
    }

    private static string TierName(int tier) =>
        tier >= 1 && tier <= AkulaIds.TierNames.Length ? AkulaIds.TierNames[tier - 1] : $"Tier {tier}";

    // ---- building ----

    private static void Build(ServicesScreen screen)
    {
        _font = screen.GetComponentsInParent<Canvas>(true).SelectMany(c => c.GetComponentsInChildren<TextMeshProUGUI>(true))
                    .Select(t => t.font).FirstOrDefault(f => f != null)
                ?? TMP_Settings.defaultFontAsset;
        FindTemplates();

        _root = new GameObject("akula_services", typeof(RectTransform), typeof(Image));
        var rt = (RectTransform)_root.transform;
        rt.SetParent(screen.transform, false);
        var area = ((RectTransform)screen.transform).rect;
        if (area.width < 400 || area.height < 300)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(1300, 640);
            rt.anchoredPosition = Vector2.zero;
        }
        else
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(24, 24);
            rt.offsetMax = new Vector2(-24, -24);
        }

        _root.GetComponent<Image>().color = Panel;
        var column = _root.AddComponent<VerticalLayoutGroup>();
        column.padding = new RectOffset(36, 36, 30, 30);
        column.spacing = 18;
        column.childControlWidth = column.childControlHeight = true;
        column.childForceExpandWidth = true;
        column.childForceExpandHeight = false;

        Text(_root.transform, "akula_svc_title".Localized(), 30, Accent, FontStyles.Bold, 44);
        _account = Text(_root.transform, "", 18, Body, FontStyles.Normal, 56);

        var row = new GameObject("cards", typeof(RectTransform));
        row.transform.SetParent(_root.transform, false);
        row.AddComponent<LayoutElement>().flexibleHeight = 1;
        var h = row.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 18;
        h.childControlWidth = h.childControlHeight = true;
        h.childForceExpandWidth = h.childForceExpandHeight = true;

        _launder = BuildSection(row.transform, "akula_svc_launder", "akula_svc_launder_button",
            () => AkulaState.Current.Balance, amount => CardServices.LaunderAmount(ItemUiContext.Instance, amount));
        _borrow = BuildSection(row.transform, "akula_svc_borrow", "akula_svc_borrow_button",
            () => AkulaState.Current.LoanCap, amount => CardServices.BorrowAmount(ItemUiContext.Instance, amount));
        _repay = BuildSection(row.transform, "akula_svc_repay", "akula_svc_repay_button",
            () => AkulaState.Current.Loan?.Owed ?? 0, amount => CardServices.RepayAmount(ItemUiContext.Instance, amount));

        Text(_root.transform, "akula_svc_hint".Localized(), 15, Dim, FontStyles.Italic, 26);
        AkulaPlugin.Debug($"Akula services panel: screen rect {area.width:0}x{area.height:0}, font {_font?.name}, " +
                          $"slider {(_sliderTemplate != null ? "game" : "plain")}, button {(_buttonTemplate != null ? "game" : "plain")}");
    }

    /// <summary>The split dialog's slider and Accept button, as templates for copies.</summary>
    private static void FindTemplates()
    {
        try
        {
            var dialog = ItemUiContext.Instance?.SplitDialog;
            if (dialog == null)
            {
                return;
            }

            var intSlider = AccessTools.Field(typeof(SplitDialog), "_intSlider")?.GetValue(dialog) as Component;
            if (intSlider != null)
            {
                _sliderTemplate = AccessTools.Field(intSlider.GetType(), "_slider")?.GetValue(intSlider) as Slider;
            }

            _buttonTemplate = AccessTools.Field(typeof(SplitDialog), "_acceptButton")?.GetValue(dialog) as Button;
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"Akula services panel: templates: {ex.Message}");
        }
    }

    private static Section BuildSection(Transform parent, string titleKey, string actionKey, Func<long> max, Action<long> run)
    {
        var section = new Section { Max = max, Run = run };

        var card = new GameObject(titleKey, typeof(RectTransform), typeof(Image));
        card.transform.SetParent(parent, false);
        card.GetComponent<Image>().color = Card;
        var v = card.AddComponent<VerticalLayoutGroup>();
        v.padding = new RectOffset(22, 22, 20, 22);
        v.spacing = 12;
        v.childControlWidth = v.childControlHeight = true;
        v.childForceExpandWidth = true;
        v.childForceExpandHeight = false;

        Text(card.transform, titleKey.Localized(), 22, Accent, FontStyles.Bold, 32);
        section.Body = Text(card.transform, "", 17, Body, FontStyles.Normal, 0);
        section.Body.GetComponent<LayoutElement>().flexibleHeight = 1;
        section.Body.alignment = TextAlignmentOptions.TopLeft;

        Text(card.transform, "akula_amount".Localized().ToUpper(), 14, Dim, FontStyles.Normal, 20);
        section.Amount = Text(card.transform, "", 24, Accent, FontStyles.Bold, 34);

        section.Slider = MakeSlider(card.transform);
        section.Slider.onValueChanged.AddListener(_ => ShowAmount(section));

        // Room between the slider and the button, so a low grab on the handle never lands on the button.
        var gap = new GameObject("gap", typeof(RectTransform));
        gap.transform.SetParent(card.transform, false);
        var gapLe = gap.AddComponent<LayoutElement>();
        gapLe.preferredHeight = gapLe.minHeight = 10;

        section.ActionCaption = actionKey.Localized().ToUpper();
        section.Action = MakeButton(card.transform, section.ActionCaption, out section.ActionText, out section.PlainAction);
        section.Action.onClick.AddListener(() =>
        {
            try
            {
                var amount = section.Chosen;
                if (section.Enabled && amount > 0)
                {
                    section.Run(amount);
                }
            }
            catch (Exception ex)
            {
                AkulaPlugin.Log.LogWarning($"Akula services: {ex.Message}");
            }
        });

        return section;
    }

    private static Slider MakeSlider(Transform parent)
    {
        Slider slider = null;
        if (_sliderTemplate != null)
        {
            GameObject holder = null;
            try
            {
                // The game's handle is taller than its track and hangs outside the slider's rect.
                // The copy sits centred in a holder tall enough for the whole handle, so the
                // layout leaves room for it and nothing below sits under it.
                var trackH = ((RectTransform)_sliderTemplate.transform).rect.height;
                var handleH = _sliderTemplate.handleRect != null ? _sliderTemplate.handleRect.rect.height : 0f;
                if (trackH < 4) trackH = 24;
                if (handleH < 4) handleH = trackH * 1.6f;
                var holderH = Mathf.Max(44, Mathf.Max(trackH, handleH) + 20);

                holder = new GameObject("akula_slider_row", typeof(RectTransform));
                holder.transform.SetParent(parent, false);
                var hle = holder.AddComponent<LayoutElement>();
                hle.preferredHeight = hle.minHeight = holderH;
                hle.flexibleWidth = 1;

                var copy = UnityEngine.Object.Instantiate(_sliderTemplate.gameObject, holder.transform, false);
                copy.name = "akula_slider";
                var crt = (RectTransform)copy.transform;
                crt.anchorMin = new Vector2(0, 0.5f);
                crt.anchorMax = new Vector2(1, 0.5f);
                crt.pivot = new Vector2(0.5f, 0.5f);
                crt.sizeDelta = new Vector2(-16, trackH);
                crt.anchoredPosition = Vector2.zero;
                AkulaPlugin.Debug($"Akula services panel: slider track {trackH:0}px, handle {handleH:0}px, row {holderH:0}px");
                copy.SetActive(true);
                // Only the slider itself: drop the split dialog's notches, scripts and value field.
                foreach (var t in copy.GetComponentsInChildren<Transform>(true).Where(t => t != copy.transform && t.name.IndexOf("otch", StringComparison.OrdinalIgnoreCase) >= 0).ToList())
                {
                    UnityEngine.Object.DestroyImmediate(t.gameObject);
                }

                foreach (var input in copy.GetComponentsInChildren<TMP_InputField>(true).ToList())
                {
                    UnityEngine.Object.DestroyImmediate(input.gameObject);
                }


                slider = copy.GetComponent<Slider>();
                if (slider == null || slider.handleRect == null)
                {
                    UnityEngine.Object.Destroy(holder);
                    slider = null;
                }
                else
                {
                    slider.onValueChanged = new Slider.SliderEvent();
                    slider.direction = Slider.Direction.LeftToRight;
                }
            }
            catch (Exception ex)
            {
                AkulaPlugin.Debug($"Akula services panel: game slider copy failed, using a plain one: {ex.Message}");
                if (holder != null) UnityEngine.Object.Destroy(holder);
                slider = null;
            }
        }

        return slider != null ? slider : PlainSlider(parent);
    }

    /// <summary>A stand-in slider in the panel's colours: track, fill and a square handle.</summary>
    private static Slider PlainSlider(Transform parent)
    {
        var root = new GameObject("akula_slider", typeof(RectTransform));
        root.transform.SetParent(parent, false);
        var le = root.AddComponent<LayoutElement>();
        le.preferredHeight = 26;
        le.minHeight = 26;

        var track = Child(root.transform, "track", new Color(0.18f, 0.19f, 0.19f, 1f));
        track.anchorMin = new Vector2(0, 0.35f);
        track.anchorMax = new Vector2(1, 0.65f);
        track.offsetMin = track.offsetMax = Vector2.zero;

        var fillArea = new GameObject("fill area", typeof(RectTransform)).GetComponent<RectTransform>();
        fillArea.SetParent(root.transform, false);
        fillArea.anchorMin = new Vector2(0, 0.35f);
        fillArea.anchorMax = new Vector2(1, 0.65f);
        fillArea.offsetMin = new Vector2(0, 0);
        fillArea.offsetMax = new Vector2(-10, 0);
        var fill = Child(fillArea, "fill", new Color(0.62f, 0.58f, 0.46f, 1f));
        fill.offsetMin = fill.offsetMax = Vector2.zero;

        var handleArea = new GameObject("handle area", typeof(RectTransform)).GetComponent<RectTransform>();
        handleArea.SetParent(root.transform, false);
        handleArea.anchorMin = Vector2.zero;
        handleArea.anchorMax = Vector2.one;
        handleArea.offsetMin = new Vector2(10, 0);
        handleArea.offsetMax = new Vector2(-10, 0);
        var handle = Child(handleArea, "handle", Accent);
        handle.sizeDelta = new Vector2(20, 0);

        var slider = root.AddComponent<Slider>();
        slider.fillRect = fill;
        slider.handleRect = handle;
        slider.targetGraphic = handle.GetComponent<Image>();
        slider.direction = Slider.Direction.LeftToRight;
        var colors = slider.colors;
        colors.highlightedColor = new Color(1f, 0.95f, 0.8f, 1f);
        colors.disabledColor = new Color(0.35f, 0.35f, 0.35f, 1f);
        slider.colors = colors;
        return slider;
    }

    private static RectTransform Child(Transform parent, string name, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        go.GetComponent<Image>().color = color;
        var rt = (RectTransform)go.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        return rt;
    }

    private static Button MakeButton(Transform parent, string text, out TextMeshProUGUI label, out bool plain)
    {
        Button button = null;
        label = null;
        plain = false;
        if (_buttonTemplate != null)
        {
            try
            {
                var copy = UnityEngine.Object.Instantiate(_buttonTemplate.gameObject, parent, false);
                copy.name = "akula_action";
                copy.SetActive(true);
                // The game's localisation component would put "ACCEPT" back: keep only the text.
                foreach (var mb in copy.GetComponentsInChildren<MonoBehaviour>(true)
                             .Where(m => m != null && m.GetType().Name.IndexOf("Locali", StringComparison.OrdinalIgnoreCase) >= 0).ToList())
                {
                    UnityEngine.Object.DestroyImmediate(mb);
                }

                button = copy.GetComponent<Button>();
                if (button == null)
                {
                    UnityEngine.Object.Destroy(copy);
                }
                else
                {
                    button.onClick = new Button.ButtonClickedEvent();
                    // The copied button's own text stays blank (its script drives it from the
                    // dialog it came from), so it is switched off and our label goes on top.
                    var old = copy.GetComponentsInChildren<TMP_Text>(true).ToList();
                    AkulaPlugin.Debug($"Akula services panel: button texts {string.Join(", ", old.Select(t => $"{t.GetType().Name} '{t.name}'"))}");
                    foreach (var t in old)
                    {
                        t.enabled = false;
                    }

                    label = Text(copy.transform, text, 18, Accent, FontStyles.Bold, 0);
                    label.alignment = TextAlignmentOptions.Center;
                    label.enableWordWrapping = false;
                    var lrt = (RectTransform)label.transform;
                    lrt.anchorMin = Vector2.zero;
                    lrt.anchorMax = Vector2.one;
                    lrt.offsetMin = lrt.offsetMax = Vector2.zero;
                    label.GetComponent<LayoutElement>().ignoreLayout = true;
                    label.transform.SetAsLastSibling();
                    var le = copy.GetComponent<LayoutElement>() ?? copy.AddComponent<LayoutElement>();
                    le.preferredHeight = Mathf.Max(40, ((RectTransform)copy.transform).rect.height);
                    le.minHeight = 40;
                }
            }
            catch (Exception ex)
            {
                AkulaPlugin.Debug($"Akula services panel: game button copy failed, using a plain one: {ex.Message}");
                button = null;
            }
        }

        if (button != null)
        {
            return button;
        }

        plain = true;
        return PlainButton(parent, text, out label);
    }

    private static Button PlainButton(Transform parent, string text, out TextMeshProUGUI label)
    {
        var go = new GameObject("akula_action", typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        var le = go.AddComponent<LayoutElement>();
        le.preferredHeight = 46;
        le.minHeight = 46;
        var image = go.GetComponent<Image>();
        image.color = Color.white;
        var button = go.GetComponent<Button>();
        button.targetGraphic = image;
        var colors = button.colors;
        colors.normalColor = new Color(0.22f, 0.23f, 0.22f, 1f);
        colors.highlightedColor = new Color(0.36f, 0.35f, 0.30f, 1f);
        colors.pressedColor = new Color(0.50f, 0.47f, 0.38f, 1f);
        colors.selectedColor = colors.normalColor;
        colors.disabledColor = new Color(0.14f, 0.14f, 0.14f, 0.7f);
        button.colors = colors;

        label = Text(go.transform, text, 18, Accent, FontStyles.Bold, 0);
        label.alignment = TextAlignmentOptions.Center;
        var lrt = (RectTransform)label.transform;
        lrt.anchorMin = Vector2.zero;
        lrt.anchorMax = Vector2.one;
        lrt.offsetMin = lrt.offsetMax = Vector2.zero;
        return button;
    }

    private static TextMeshProUGUI Text(Transform parent, string text, float size, Color color, FontStyles style, float height)
    {
        var go = new GameObject("text", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        if (_font != null)
        {
            t.font = _font;
        }

        t.text = text;
        t.fontSize = size;
        t.color = color;
        t.fontStyle = style;
        t.enableWordWrapping = true;
        t.raycastTarget = false;
        t.richText = true;
        var le = go.AddComponent<LayoutElement>();
        if (height > 0)
        {
            le.preferredHeight = height;
        }

        return t;
    }
}
