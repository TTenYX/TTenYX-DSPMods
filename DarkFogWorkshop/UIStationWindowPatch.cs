using System;
using System.Threading;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using static DarkFogWorkshop.DarkFogWorkshop;
using static DarkFogWorkshop.DarkFogWorkshopPatch;

namespace DarkFogWorkshop
{
    /// <summary>只在原版物流塔窗口的主线程回调中操作 UI，不改塔名、槽位或窗口尺寸。</summary>
    [HarmonyPatch(typeof(UIStationWindow))]
    public static class UIStationWindowPatch
    {
        // 原版宽 600；名称框 (40,56) 250×28，首格 y=90。所有新增控件的中心线均为 y=70。
        private const float RowY = 70f;
        private const float CheckX = 306f;
        private const float HelpSize = 24f;
        private const float HelpRight = 48f;
        private const float StatusRight = HelpRight + HelpSize + 10f;
        private const float StatusWidth = 600f - StatusRight - CheckX;
        private const float CompactWidth = 96f;
        private const string HelpName = "dark-fog-workshop-help";
        private const string MetadataName = "dark-fog-workshop-metadata-exchange";
        private const string StatusName = "dark-fog-workshop-status";

        private static int _mainThreadId;
        private static UIStationWindow _window;
        private static UIButton _helpButton;
        private static GameObject _metadataBar;
        private static UIButton _metadataButton;
        private static Image _metadataCheck;
        private static Text _metadataLabel;
        private static Text _status;
        private static WorkshopTip _view;
        private static WorkshopTipLayout _layout;
        private static StationComponent _metadataStation;
        private static StationStore[] _metadataStorage;
        private static int _revision;
        private static bool _warned;

        internal static void CaptureMainThread() => _mainThreadId = Thread.CurrentThread.ManagedThreadId;
        internal static bool IsMainThread() => Thread.CurrentThread.ManagedThreadId == _mainThreadId;

        [HarmonyPostfix, HarmonyPatch("_OnCreate")]
        public static void OnCreate_Postfix(UIStationWindow __instance) => Refresh(__instance, true);

        [HarmonyPostfix, HarmonyPatch("_OnOpen")]
        public static void OnOpen_Postfix(UIStationWindow __instance) => Refresh(__instance, true);

        [HarmonyPostfix, HarmonyPatch("OnStationIdChange")]
        public static void OnStationIdChange_Postfix(UIStationWindow __instance) => Refresh(__instance, true);

        [HarmonyPostfix, HarmonyPatch("_OnUpdate")]
        public static void OnUpdate_Postfix(UIStationWindow __instance) => Refresh(__instance, false);

        [HarmonyPostfix, HarmonyPatch("_OnClose")]
        public static void OnClose_Postfix(UIStationWindow __instance)
        {
            if (IsMainThread() && ReferenceEquals(__instance, _window)) Hide();
        }

        private static void WarnOnce(Exception e)
        {
            if (_warned) return;
            _warned = true;
            Log?.LogWarning($"[Workshop UI] {e}");
        }

        private static PlanetTransport Transport(UIStationWindow window) => window.transport ?? window.factory?.transport;

        private static StationComponent GetStation(UIStationWindow window)
        {
            if (window == null || !window.active || !window.gameObject.activeInHierarchy) return null;
            PlanetTransport transport = Transport(window);
            int id = window.stationId;
            if (transport?.stationPool == null || id <= 0 || id >= transport.stationCursor || id >= transport.stationPool.Length)
                return null;
            StationComponent station = transport.stationPool[id];
            return station != null && station.id == id && !station.isCollector && !station.isVeinCollector &&
                   station.storage != null && station.storage.Length > MatrixSlot ? station : null;
        }

        private static void Hide()
        {
            ++_revision; // 关窗再打开同一座塔，旧确认框也不能授权。
            _metadataStation = null;
            _metadataStorage = null;
            if (_helpButton != null && _helpButton.gameObject.activeSelf)
            {
                _helpButton.gameObject.SetActive(false);
                _helpButton.CloseTip();
                if (_metadataButton != null) _metadataButton.CloseTip();
            }
            if (_metadataBar != null && _metadataBar.activeSelf) _metadataBar.SetActive(false);
            if (_status != null && _status.gameObject.activeSelf) _status.gameObject.SetActive(false);
        }

        private static void Refresh(UIStationWindow window, bool bind)
        {
            if (!IsMainThread() || window == null) return;
            try
            {
                if (bind && (_window != window || _view == null || _helpButton == null || _status == null || _metadataBar == null))
                    Bind(window);
                if (_window != window || _view == null) return;
                StationComponent station = GetStation(window);
                if (station == null)
                {
                    if (_helpButton.gameObject.activeSelf) Hide();
                    return;
                }

                StationStore[] storage = station.storage;
                if (_metadataStorage != null && !ReferenceEquals(storage, _metadataStorage))
                {
                    // 直接切塔不一定经过 _OnClose。提示挂在顶层画布，不能让老塔的提示继续显示。
                    _helpButton.CloseTip();
                    _metadataButton.CloseTip();
                }
                int previousItem = _view.MatrixId;
                int previousRate = _view.RefillRate;
                bool previousEligible = _view.Eligible;
                bool wasHidden = !_helpButton.gameObject.activeSelf;
                bool headerChanged = _view.Read(station, storage);
                if (!ReferenceEquals(storage, station.storage))
                {
                    Hide(); // 扩容 MOD 可能在两次读取间更换 storage，不用上一座塔的快照绑定新数组。
                    return;
                }
                StationComponent target = _view.Eligible ? station : null;
                if (!ReferenceEquals(target, _metadataStation) || !ReferenceEquals(storage, _metadataStorage) ||
                    previousItem != _view.MatrixId || previousRate != _view.RefillRate)
                {
                    ++_revision;
                    _metadataStation = target;
                    _metadataStorage = storage;
                }
                if (wasHidden) _helpButton.gameObject.SetActive(true);
                if (wasHidden || previousEligible != _view.Eligible)
                {
                    _metadataBar.SetActive(_view.Eligible);
                    _status.rectTransform.sizeDelta = new Vector2(_view.Eligible ? CompactWidth : StatusWidth, 22f);
                }
                if (headerChanged || wasHidden)
                {
                    _status.text = _view.Status;
                    Color statusColor = _view.StatusColor;
                    statusColor.a = 191f / 255f;
                    _status.color = statusColor;
                    _status.gameObject.SetActive(_view.Status.Length != 0);
                    _metadataLabel.text = Tr("元数据补仓", "Metadata refill");
                    _metadataCheck.enabled = _view.Enabled;
                    _view.UpdateMetadataTip(_metadataButton);
                }
                if (_helpButton._isPointerEnter)
                {
                    bool shift = VFInput.shift;
                    _view.UpdateHelpTip(_helpButton, shift);
                    if (_layout != null) _layout.Refresh(shift);
                }
            }
            catch (Exception e)
            {
                Hide();
                _view = null; // 失败时停用本窗口的扩展，不让原版每帧重试或报错。
                WarnOnce(e);
            }
        }

        private static void Bind(UIStationWindow window)
        {
            Hide();
            _window = window;
            _view = null;
            RectTransform root = window.windowTrans;
            _helpButton = CreateHelp(root, window.titleText.font);
            // 私有副本沿用原生边框、自动测高和屏幕边缘约束；不改共享预制体或其它按钮的提示。
            var template = TipTemplate(root);
            _helpButton.tips.simpleGeneralTipPrefab = template;
            if (template == null)
            {
                // 旧版 UIButtonTip 不会夹取屏幕边缘，改为向左下方、即窗口内部展开。
                _helpButton.tips.corner = 1;
                _helpButton.tips.offset = new Vector2(-12f, 0f);
            }

            // 29659：站窗模板是 20×20 的 warper-necessary；另有 20×26、图片居中的包装层变体。
            _metadataBar = Widget(root, MetadataName, window.warperNecessaryGroup.gameObject);
            RectTransform bar = (RectTransform)_metadataBar.transform;
            Anchor(bar, false, CheckX, bar.sizeDelta.x, bar.sizeDelta.y);
            _metadataButton = _metadataBar.GetComponentInChildren<UIButton>(true);
            ResetButton(_metadataButton);
            _metadataButton.tips.simpleGeneralTipPrefab = template;
            if (template == null)
            {
                _metadataButton.tips.corner = 2;
                _metadataButton.tips.offset = Vector2.zero;
            }
            _metadataButton.onClick -= OnMetadataExchangeClick;
            _metadataButton.onClick += OnMetadataExchangeClick;
            _metadataLabel = _metadataBar.GetComponentInChildren<Text>(true);
            _metadataCheck = _metadataLabel.transform.parent.Find("checked").GetComponent<Image>();
            RectTransform label = _metadataLabel.rectTransform;
            label.anchorMin = label.anchorMax = label.pivot = new Vector2(0f, 0.5f);
            label.anchoredPosition = new Vector2(24f, 0f);
            label.sizeDelta = new Vector2(88f, 20f);
            StyleText(_metadataLabel, TextAnchor.MiddleLeft, true);
            _metadataLabel.color = new Color32(227, 242, 250, 191);
            foreach (UIButton.Transition transition in _metadataButton.transitions)
            {
                if (transition.target != _metadataLabel) continue;
                transition.normalColor = _metadataLabel.color;
                transition.mouseoverColor = new Color32(255, 255, 255, 200);
                transition.pressedColor = new Color32(195, 218, 230, 175);
            }

            GameObject status = Widget(root, StatusName, _metadataLabel.gameObject);
            _status = status.GetComponent<Text>();
            Anchor(_status.rectTransform, true, -StatusRight, StatusWidth, 22f);
            StyleText(_status, TextAnchor.MiddleRight, false);
            _view = new WorkshopTip();
            _layout = null;
            if (template != null)
            {
                _layout = _helpButton.GetComponent<WorkshopTipLayout>();
                if (_layout == null) _layout = _helpButton.gameObject.AddComponent<WorkshopTipLayout>();
                _layout.Bind(_helpButton, root, _view);
            }
        }

        private static UISimpleGeneralTip TipTemplate(RectTransform root)
        {
            var original = Configs.builtin?.uiDashboardSimpleTipPrefab;
            if (original == null) return null; // UIButton 自动回退为普通的 UIButtonTip。
            var node = Widget(root, "dark-fog-workshop-tip-template", original.gameObject);
            var tip = node.GetComponent<UISimpleGeneralTip>();
            var placeholder = node.transform.Find("image");
            if (placeholder != null) placeholder.gameObject.SetActive(false);
            WorkshopTipFrame.Install(tip, root);
            // 保持原版提示的常规字重与约 75% 不透明度，避免高亮文字泛光发虚。
            tip.titleComp.color = new Color32(227, 242, 250, 191);
            tip.titleComp.fontStyle = FontStyle.Normal;
            tip.subTextComp.color = new Color32(227, 242, 250, 191);
            tip.subTextComp.lineSpacing = 1f;
            foreach (Graphic graphic in tip.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
            return tip;
        }

        private static GameObject Widget(RectTransform root, string name, GameObject source)
        {
            Transform existing = root.Find(name);
            GameObject widget = existing != null ? existing.gameObject : Object.Instantiate(source, root, false);
            widget.name = name;
            widget.SetActive(false);
            foreach (Localizer localizer in widget.GetComponentsInChildren<Localizer>(true))
            {
                localizer.enabled = false;
                Object.Destroy(localizer);
            }
            return widget;
        }

        private static void Anchor(RectTransform rect, bool right, float x, float width, float height)
        {
            float edge = right ? 1f : 0f;
            rect.anchorMin = rect.anchorMax = new Vector2(edge, 1f);
            rect.pivot = new Vector2(edge, 0.5f);
            rect.anchoredPosition3D = new Vector3(x, -RowY, 0f);
            rect.sizeDelta = new Vector2(width, height);
            rect.localScale = Vector3.one;
        }

        private static void StyleText(Text text, TextAnchor alignment, bool clickable)
        {
            text.raycastTarget = clickable;
            text.alignment = alignment;
            text.fontStyle = FontStyle.Normal;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 10;
            text.resizeTextMaxSize = text.fontSize = 14;
        }

        private static void ResetButton(UIButton button)
        {
            button.input = null;
            button.eventReceiver = null;
            button.highlighted = false;
            button.tipTextFormatString = button.tipTitleFormatString = string.Empty;
            button.transitions ??= Array.Empty<UIButton.Transition>();
            button.Init();
            if (button.button != null) button.button.onClick = new Button.ButtonClickedEvent();
            button.tips = new UIButton.TipSettings
            {
                topLevel = true, corner = 3, offset = new Vector2(12f, 0f), width = WorkshopTip.Width,
                delay = 0.2f, type = UIButton.ItemTipType.Other
            };
        }

        private static UIButton CreateHelp(RectTransform root, Font font)
        {
            Transform existing = root.Find(HelpName);
            UIGalaxySelect galaxy = UIRoot.instance != null ? UIRoot.instance.galaxySelect : null;
            Transform native = galaxy != null && galaxy.sandboxToggle != null
                ? galaxy.sandboxToggle.transform.parent.Find("tip-button") : null;
            UIButton help;
            if (existing != null || (native != null && native.GetComponent<UIButton>() != null))
            {
                // 模板已经有问号图片，不能在上面再叠一个字符。
                help = Widget(root, HelpName, existing != null ? existing.gameObject : native.gameObject).GetComponent<UIButton>();
            }
            else
            {
                GameObject obj = new GameObject(HelpName, typeof(RectTransform), typeof(Image), typeof(UIButton));
                obj.SetActive(false);
                obj.transform.SetParent(root, false);
                obj.GetComponent<Image>().color = new Color32(33, 82, 104, 255);
                help = obj.GetComponent<UIButton>();
                Text label = new GameObject("label", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
                label.transform.SetParent(obj.transform, false);
                label.rectTransform.sizeDelta = new Vector2(HelpSize, HelpSize);
                label.font = font;
                label.fontSize = 16;
                label.alignment = TextAnchor.MiddleCenter;
                label.raycastTarget = false;
                label.text = "?";
            }
            ResetButton(help);
            Anchor((RectTransform)help.transform, true, -HelpRight, HelpSize, HelpSize);
            return help;
        }

        private static void OnMetadataExchangeClick(int _)
        {
            if (!IsMainThread()) return;
            try
            {
                UIStationWindow window = _window;
                StationComponent station = GetStation(window);
                if (station == null || !ReferenceEquals(station, _metadataStation) ||
                    !ReferenceEquals(station.storage, _metadataStorage) || !IsMetadataExchangeEligible(station)) return;
                if (IsMetadataExchangeEnabled(station))
                {
                    ++_revision;
                    SetMetadataExchangeEnabled(station, false);
                    Refresh(window, false);
                    return;
                }
                if (!VFPreload.dbDone || UIMessageBox.TopMessage() != null) return;
                var approval = new RefillApproval(window, station);
                if (!approval.IsCurrent()) return;
                _metadataButton.CloseTip();
                approval.Show();
            }
            catch (Exception e) { WarnOnce(e); }
        }

        // 确认前若显示的速率过期，仍需重开确认框。开启后各塔统一跟随全局设置。
        private sealed class RefillApproval
        {
            private readonly UIStationWindow _owner;
            private readonly GameData _session;
            private readonly PlanetTransport _transport;
            private readonly StationComponent _station;
            private readonly StationStore[] _storage;
            private readonly int _id, _entityId, _matrix, _rate, _version, _scene;
            private UIMessageBox _dialog;

            internal RefillApproval(UIStationWindow window, StationComponent station)
            {
                _owner = window;
                _scene = window.gameObject.scene.handle;
                _session = GameMain.data;
                _transport = Transport(window);
                _station = station;
                _storage = _metadataStorage;
                _id = station.id;
                _entityId = station.entityId;
                _matrix = _view.MatrixId;
                _rate = _view.RefillRate;
                _version = ++_revision;
            }

            internal bool IsCurrent()
            {
                return _version == _revision && _session != null && GameMain.isRunning && !GameMain.isEnded &&
                       !GameMain.isLoading && !GameMain.inOtherScene && !DSPGame.IsMenuDemo && ReferenceEquals(GameMain.data, _session) &&
                       _owner != null && _owner == _window && UIRoot.instance != null && UIRoot.instance.uiGame != null &&
                       _owner == UIRoot.instance.uiGame.stationWindow && _owner.gameObject.scene.handle == _scene &&
                       ReferenceEquals(_owner.data, _session) && ReferenceEquals(GetStation(_owner), _station) &&
                       _id == _owner.stationId && _entityId == _station.entityId && _entityId > 0 &&
                       ReferenceEquals(Transport(_owner), _transport) && ReferenceEquals(_transport.gameData, _session) &&
                       ReferenceEquals(_owner.factory?.transport, _transport) && ReferenceEquals(_station.storage, _storage) &&
                       _storage[MatrixSlot].itemId == _matrix && IsMetadataExchangeEligible(_station) &&
                       !IsMetadataExchangeEnabled(_station) && ModConfig.MetadataMatrixPerMinute.Value == _rate;
            }

            internal void Show()
            {
                string message = string.Format(Tr(
                    "{0}，每分钟最多 {1} 个，随全局设置变化。\n先给在途矩阵留位，只补第 1 格剩余缺口。\n未设材料、材料已满或产出倍率为零时仍会补仓。\n<color=#FFAC72BF>消耗账号元数据，不可撤销。</color>",
                    "{0}: up to {1}/min. The global rate applies to all enabled stations.\nReserves space in slot 1 for incoming matrices.\nRefills even with no materials, full outputs or zero production speed.\n<color=#FFAC72BF>Spending account metadata is irreversible.</color>"),
                    ItemName(_matrix), WorkshopTip.Number(_rate)) + "\n\n" + RefillAchievements.Warning();
                // 原版关闭、Esc 都调用按钮 1；只有按钮 2 允许执行确认。
                _dialog = UIMessageBox.Show(Tr("开启元数据补仓？", "Enable metadata refill?"), message,
                    Tr("取消", "Cancel"), Tr("确认开启", "Enable"), UIMessageBox.WARNING, null, Confirm);
            }

            private void Confirm()
            {
                if (!IsMainThread()) return;
                try
                {
                    if (_dialog == null || UIMessageBox.TopMessage() != _dialog) return;
                    _dialog = null;
                    bool valid;
                    lock (_storage)
                    {
                        valid = IsCurrent();
                        if (valid)
                        {
                            SetMetadataExchangeEnabled(_station, true, _transport);
                            valid = IsMetadataExchangeEnabled(_station);
                        }
                    }
                    if (!valid && ReferenceEquals(GameMain.data, _session) && UIRoot.instance != null && UIRoot.instance.uiGame != null)
                        UIRealtimeTip.Popup(Tr("物流塔或设置已变化，未开启补仓。请重新确认。",
                            "Station or settings changed. Refill stays off. Please confirm again."));
                    if (_owner != null && _owner == _window) Refresh(_owner, false);
                }
                catch (Exception e) { WarnOnce(e); }
            }
        }
    }
}
