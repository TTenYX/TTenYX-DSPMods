using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace AutoMiner;

internal sealed class BulkPanel : IDisposable
{
    private const float EdgeGap = 26f; // The vanilla detail background extends 20 units past its rect.
    private const float PanelWidth = 296f;
    private const float InnerWidth = PanelWidth - 24f;
    private static readonly Vector2 TopLeft = new(0f, 1f);
    private static readonly Vector2 TopRight = new(1f, 1f);
    private static readonly Color Ink = new Color32(232, 247, 251, 255);
    private static readonly Color Muted = new Color32(177, 209, 220, 255);
    private static readonly Color Warning = new Color32(255, 192, 117, 255);

    private readonly Action<int> start;
    private readonly Action cancel;
    private UIGame game;
    private GameData session;
    private PlanetData eligible, opened;
    private bool running, replace, disposed, canSolid = true, canOil = true, canCollector;
    private View view;
    private StartRequest pending;

    internal BulkPanel(Action<int> start, Action cancel)
    {
        this.start = start ?? throw new ArgumentNullException(nameof(start));
        this.cancel = cancel ?? throw new ArgumentNullException(nameof(cancel));
    }

    internal void Refresh(UIGame game, PlanetData eligiblePlanet, bool running, bool replace, string progress,
        bool canSolid = true, bool canOil = true, bool canCollector = false)
    {
        if (disposed) return;
        var data = game != null && game.inited ? game.gameData : null;
        if (!ReferenceEquals(this.game, game) || !ReferenceEquals(session, data))
        {
            ForgetTarget();
            DestroyView();
            this.game = game;
            session = data;
        }

        var detail = GetDetail(eligiblePlanet);
        if (detail == null)
        {
            if (eligible != null) ForgetTarget();
            if (view != null && view.Root != null) Show(view.Root, false);
            return;
        }

        if (!ReferenceEquals(eligible, eligiblePlanet)) ForgetTarget();
        if (view == null || view.Root == null || view.Window == null || view.Root.parent != detail.rectTrans)
        {
            ForgetTarget();
            DestroyView();
            var font = detail.typeText != null ? detail.typeText.font : null;
            if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (font == null) return;
            view = CreateView(detail.rectTrans, font, FindChineseFont(detail.typeText, font));
        }
        eligible = eligiblePlanet;
        this.running = running;
        this.replace = replace;
        this.canSolid = canSolid;
        this.canOil = canOil;
        this.canCollector = canCollector;

        var request = pending;
        if (request != null &&
            (!ReferenceEquals(request.Planet, opened) || !ReferenceEquals(request.Planet, eligible) || running ||
             request.Replace != replace || !Application.isFocused ||
             (request.Approved ? UIMessageBox.activeCount != 0 :
                 request.Dialog == null || UIMessageBox.TopMessage() != request.Dialog)))
        {
            DropRequest();
            request = null;
        }

        // Clicks only capture intent; the per-frame caller supplies current eligibility and config.
        bool dispatch = request != null && request.Approved;
        if (dispatch) pending = null;
        UpdateView(progress, dispatch);
        if (dispatch && CanUsePanel(request.Planet)) start(request.Mode);
    }

    private UIPlanetDetail GetDetail(PlanetData planet)
    {
        if (planet == null || session == null || game == null || !game.active || !GameMain.isRunning ||
            GameMain.isPaused || GameMain.isFullscreenPaused || DSPGame.IsMenuDemo ||
            !ReferenceEquals(session, game.gameData) || !ReferenceEquals(session, GameMain.data) ||
            !ReferenceEquals(planet, GameMain.localPlanet) || UIGame.viewMode != EViewMode.Globe ||
            game.globemap == null || !game.globemap.modeReady || VFInput.inFullscreenGUI || game.inZScreen ||
            game.hideAllUI0 || game.hideAllUI1 || VFInput.inScreenshotMode)
            return null;

        var detail = game.planetDetail;
        return detail != null && detail.active && ReferenceEquals(detail.planet, planet) &&
               detail.rectTrans != null && detail.rectTrans.gameObject.activeInHierarchy ? detail : null;
    }

    private bool CanUsePanel(PlanetData planet)
    {
        if (disposed || !Application.isFocused || !ReferenceEquals(planet, eligible) ||
            !ReferenceEquals(planet, opened) || view == null || view.Root == null || view.Window == null ||
            !view.Window.gameObject.activeInHierarchy)
            return false;
        var detail = GetDetail(planet);
        return detail != null && view.Root.parent == detail.rectTrans;
    }

    private void Open()
    {
        if (disposed || !Application.isFocused || UIMessageBox.activeCount != 0 || GetDetail(eligible) == null) return;
        opened = eligible;
        // Prime labels, enable states and progress in Refresh before exposing the controls.
    }

    private void Close()
    {
        opened = null;
        DropRequest();
        if (view != null && view.Window != null) Show(view.Window, false);
    }

    private void StartSolid() => RequestStart(0);
    private void StartOil() => RequestStart(1);
    private void StartCollector() => RequestStart(2);

    private void RequestStart(int mode)
    {
        var target = opened;
        if (running || pending != null || UIMessageBox.activeCount != 0 || !CanUsePanel(target)) return;
        if (replace && (UIDialogGroup.Instance == null || !UIDialogGroup.Instance.isActiveAndEnabled)) return;

        var request = new StartRequest(target, mode, replace);
        pending = request;
        if (!request.Replace) return;

        bool zh = Chinese;
        string name = target.displayName ?? string.Empty;
        // The vanilla dialog interprets rich text; display the planet name as plain text.
        name = name.Replace('<', '‹').Replace('>', '›').Replace('\r', ' ').Replace('\n', ' ');
        if (name.Length > 64) name = name.Substring(0, 64) + "…";
        string equipment = mode == 0 ? Say(zh, "矿机", "mining machines") : mode == 1 ? Say(zh, "原油萃取站", "oil extractors") : Say(zh, "轨道采集器", "orbital collectors");
        string message = zh
            ? $"目标星球：{name}\n重铺可能拆除未连接的已建{equipment}。\n逐处检查，库存不足或不符合条件时跳过。\n取消批量不会撤销已完成的操作。"
            : $"Planet: {name}\nReplacement may dismantle unconnected {equipment}.\nEach site is checked. Ineligible sites or those that\nlack equipment are skipped. Cancelling the batch\ndoes not undo changes already made.";
        // Vanilla Escape / CloseAllMessage invoke button 1. It must be the non-destructive choice.
        request.Dialog = UIMessageBox.Show(Say(zh, "确认行星重铺", "Confirm planet-wide replacement"), message,
            Say(zh, "返回", "Go back"), Say(zh, "确认重铺", "Replace"), UIMessageBox.WARNING,
            () => { if (ReferenceEquals(pending, request)) pending = null; }, () => Confirm(request));
    }

    private void Confirm(StartRequest request)
    {
        if (!ReferenceEquals(pending, request)) return;
        if (running || !request.Replace || !replace || !CanUsePanel(request.Planet) ||
            request.Dialog == null || UIMessageBox.TopMessage() != request.Dialog)
        {
            pending = null;
            return;
        }
        // OnButton2Click pops the dialog after this callback. Never begin from the dialog callback.
        request.Approved = true;
        request.Dialog = null;
    }

    private void CancelRunning()
    {
        if (!running || UIMessageBox.activeCount != 0 || !CanUsePanel(opened)) return;
        view.Cancel.interactable = false;
        cancel();
    }

    private void DropRequest()
    {
        var request = pending;
        pending = null;
        if (request != null && request.Dialog != null)
            request.Dialog.OnButton1Click(); // Only our own dialog; never dismiss unrelated messages.
    }

    private void ForgetTarget()
    {
        eligible = null;
        Close();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        ForgetTarget();
        DestroyView();
        game = null;
        session = null;
    }

    private void DestroyView()
    {
        if (view != null && view.Root != null)
        {
            Show(view.Root, false);
            Object.Destroy(view.Root.gameObject);
        }
        view = null;
    }

    private void UpdateView(string progress, bool dispatch)
    {
        bool zh = Chinese;
        view.UseFont(zh ? view.ChineseFont : view.DefaultFont);
        bool canInteract = Application.isFocused && UIMessageBox.activeCount == 0;
        SetText(view.EntryLabel, running ? Say(zh, "批量采矿 · 进行中", "Bulk mining · Active") : Say(zh, "批量采矿", "Bulk mining"));
        view.Entry.interactable = canInteract;
        Show(view.Root, true);
        if (opened == null) return;

        SetText(view.Title, Say(zh, "行星批量采矿", "Planet bulk mining"));
        SetText(view.Planet, opened.displayName ?? string.Empty);
        SetText(view.Mode, replace
            ? Say(zh, "重铺：可能拆除已有设备，需确认。", "Replace: may dismantle existing equipment. Confirmation required.")
            : Say(zh, "补铺：保留已有设备，只铺合法空位。", "Fill only: keep existing equipment and use valid open sites."));
        var tint = replace ? Warning : Muted;
        if (view.Mode.color != tint) view.Mode.color = tint;
        SetText(view.SolidLabel, Say(zh, "大型采矿机 · 全部固体矿", "Advanced Mining Machines\nAll solid deposits"));
        SetText(view.OilLabel, Say(zh, "原油萃取站 · 全部油井", "Oil Extractors\nAll oil seeps"));
        SetText(view.Progress, pending != null && !pending.Approved
            ? Say(zh, "等待确认重铺。", "Waiting for replacement confirmation.")
            : !string.IsNullOrEmpty(progress) ? progress
            : running ? Say(zh, "正在批量铺设…", "Bulk placement in progress…") : Say(zh, "就绪", "Ready"));
        SetText(view.CancelLabel, Say(zh, "取消批量", "Cancel batch"));
        bool canStart = !running && canInteract && pending == null && !dispatch;
        view.Solid.gameObject.SetActive(canSolid);
        view.Oil.gameObject.SetActive(canOil);
        view.Collector.gameObject.SetActive(canCollector);
        view.Solid.interactable = canStart;
        view.Oil.interactable = canStart;
        view.Collector.interactable = canStart;
        view.Close.interactable = canInteract;
        view.Cancel.interactable = running && canInteract;
        Show(view.Window, true);
    }

    private static bool Chinese => Localization.CurrentLanguageLCID is 2052 or 1028;
    private static string Say(bool chinese, string zh, string en) => chinese ? zh : en;

    private static void SetText(Text text, string value)
    {
        if (text.text != value) text.text = value;
    }

    private static void Show(RectTransform rect, bool value)
    {
        if (rect.gameObject.activeSelf != value) rect.gameObject.SetActive(value);
    }

    private static Font FindChineseFont(Text template, Font font)
    {
        // The sidebar font uses DSP's native fallback stack. Resolve its CJK counterpart
        // explicitly when possible, including when a Chinese LCID has no native locale entry.
        var local = template != null ? template.layoutLocaleSettings : null;
        var locale = local != null ? local : Text.gLayoutLocaleSettings;
        if (locale != null)
        {
            var pairs = locale.GetLanguageLayoutSettings(2052)?.fontPairs;
            if (pairs != null)
                foreach (var pair in pairs)
                    if (pair != null && pair.oldFont == font && pair.newFont != null) return pair.newFont;
        }
        var fallback = Resources.Load<Font>("UI/Fonts/FZCDXJW");
        return fallback != null ? fallback : font;
    }

    private View CreateView(RectTransform detail, Font font, Font chineseFont)
    {
        // Anchor to the actual moving/scaling detail rect, not to a separate full-screen canvas.
        var root = Box(detail, "AutoMiner Bulk", TopLeft, TopRight, -EdgeGap, 0f, 0f, 0f);
        Show(root, false);
        var ui = new View { Root = root, DefaultFont = font, ChineseFont = chineseFont, ActiveFont = font };
        ui.Entry = ButtonAt(root, "Open", font, 0f, 0f, 146f, 30f, Open, out ui.EntryLabel, true);
        ui.Window = Box(root, "Bulk Panel", TopLeft, TopRight, 0f, 38f, PanelWidth, 331f);
        ui.Window.gameObject.AddComponent<Image>().color = new Color32(11, 27, 35, 245);
        ui.Window.gameObject.AddComponent<UIScrollZone>(); // Keep wheel zoom outside the open panel only.
        Show(ui.Window, false);
        var accent = Box(ui.Window, "Accent", TopLeft, TopLeft, 0f, 0f, PanelWidth, 2f).gameObject.AddComponent<Image>();
        accent.color = new Color32(85, 189, 202, 255);
        accent.raycastTarget = false;

        ui.Title = LabelAt(ui.Window, "Title", font, 12f, 7f, 228f, 28f, 19, Ink);
        ui.Close = ButtonAt(ui.Window, "Close", font, 252f, 7f, 32f, 28f, Close, out var closeLabel);
        closeLabel.text = "×";
        ui.Planet = LabelAt(ui.Window, "Planet", font, 12f, 39f, InnerWidth, 23f, 15, Ink);
        ui.Mode = LabelAt(ui.Window, "Mode", font, 12f, 65f, InnerWidth, 36f, 14, Muted);
        ui.Solid = ButtonAt(ui.Window, "Solid", font, 12f, 107f, InnerWidth, 39f, StartSolid, out ui.SolidLabel);
        ui.Oil = ButtonAt(ui.Window, "Oil", font, 12f, 152f, InnerWidth, 39f, StartOil, out ui.OilLabel);
        ui.Collector = ButtonAt(ui.Window, "Collector", font, 12f, 197f, InnerWidth, 39f, StartCollector, out ui.CollectorLabel);
        ui.Progress = LabelAt(ui.Window, "Progress", font, 12f, 242f, InnerWidth, 44f, 14, Muted);
        ui.Cancel = ButtonAt(ui.Window, "Cancel", font, 12f, 291f, InnerWidth, 29f, CancelRunning, out ui.CancelLabel);
        return ui;
    }

    private static RectTransform Box(RectTransform parent, string name, Vector2 anchor, Vector2 pivot,
        float x, float top, float width, float height)
    {
        var obj = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
        var rect = (RectTransform)obj.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = anchor;
        rect.pivot = pivot;
        rect.anchoredPosition = new Vector2(x, -top);
        rect.sizeDelta = new Vector2(width, height);
        return rect;
    }

    private static Text LabelAt(RectTransform parent, string name, Font font, float x, float top, float width, float height,
        int fontSize, Color color, TextAnchor alignment = TextAnchor.MiddleLeft)
    {
        var label = Box(parent, name, TopLeft, TopLeft, x, top, width, height).gameObject.AddComponent<Text>();
        label.font = font;
        label.fontSize = fontSize;
        label.alignment = alignment;
        label.color = color;
        label.supportRichText = false;
        label.horizontalOverflow = HorizontalWrapMode.Wrap;
        label.verticalOverflow = VerticalWrapMode.Truncate;
        label.raycastTarget = false;
        return label;
    }

    private static Button ButtonAt(RectTransform parent, string name, Font font, float x, float top, float width,
        float height, UnityAction click, out Text label, bool rightAligned = false)
    {
        var rect = Box(parent, name, TopLeft, rightAligned ? TopRight : TopLeft, x, top, width, height);
        var image = rect.gameObject.AddComponent<Image>();
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        var colors = button.colors;
        colors.normalColor = new Color32(40, 82, 99, 255);
        colors.highlightedColor = new Color32(58, 117, 132, 255);
        colors.pressedColor = new Color32(29, 61, 74, 255);
        colors.selectedColor = colors.highlightedColor;
        colors.disabledColor = new Color32(26, 45, 53, 255);
        colors.fadeDuration = 0.08f;
        button.colors = colors;
        button.onClick.AddListener(click);
        label = LabelAt(rect, "Label", font, 4f, 0f, width - 8f, height, 14, Ink, TextAnchor.MiddleCenter);
        return button;
    }

    private sealed class StartRequest
    {
        internal readonly PlanetData Planet;
        internal readonly int Mode;
        internal readonly bool Replace;
        internal bool Approved;
        internal UIMessageBox Dialog;

        internal StartRequest(PlanetData planet, int mode, bool replace)
        {
            Planet = planet;
            Mode = mode;
            Replace = replace;
            Approved = !replace;
        }
    }

    private sealed class View
    {
        internal RectTransform Root, Window;
        internal Button Entry, Close, Solid, Oil, Collector, Cancel;
        internal Text EntryLabel, Title, Planet, Mode, SolidLabel, OilLabel, CollectorLabel, Progress, CancelLabel;
        internal Font DefaultFont, ChineseFont, ActiveFont;

        internal void UseFont(Font font)
        {
            if (ActiveFont == font) return;
            ActiveFont = font;
            EntryLabel.font = Title.font = Planet.font = Mode.font = font;
            SolidLabel.font = OilLabel.font = CollectorLabel.font = Progress.font = CancelLabel.font = font;
        }
    }
}
