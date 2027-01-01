using System;
using UnityEngine;
using UnityEngine.UI;

namespace DarkFogWorkshop
{
    // 只从原版确认框借三层图形，不实例化弹窗控制器、遮罩、按钮或拖动器。
    // 在未激活的私有 template 上装配，原生 UIButton 继续管理每个提示实例的生命周期。
    internal sealed class WorkshopTipFrame : MonoBehaviour
    {
        private Material _owned;
        private static bool _warned;

        internal static void Install(UISimpleGeneralTip tip, RectTransform station)
        {
            var root = tip.trans;
            if (root.Find("dfw-frame") != null) return;
            GameObject shell = null;
            try
            {
                var original = Resources.Load<GameObject>("Prefabs/MessageBox VE");
                var window = original != null ? original.transform.Find("Window") : null;
                var body = window?.Find("Body")?.GetComponent<TranslucentImage>();
                var border = window?.Find("Body/border")?.GetComponent<Image>();
                var shadow = window?.Find("shadow")?.GetComponent<Image>();
                var source = station.Find("panel-bg")?.GetComponent<TranslucentImage>()?.source;
                if (source == null) source = FindObjectOfType<TranslucentImageSource>();
                if (body == null || border == null || shadow == null || body.sprite == null ||
                    border.sprite == null || shadow.sprite == null || body.material == null || source == null)
                    throw new InvalidOperationException("Native message box frame or blur source missing");

                shell = new GameObject("dfw-frame", typeof(RectTransform)) { layer = root.gameObject.layer };
                shell.SetActive(false);
                var frame = (RectTransform)shell.transform;
                frame.SetParent(root, false);
                frame.SetAsFirstSibling();
                frame.anchorMin = Vector2.zero;
                frame.anchorMax = Vector2.one;
                frame.sizeDelta = frame.anchoredPosition = Vector2.zero;
                Layer<Image>(frame, shadow);
                var glass = Layer<TranslucentImage>(frame, body);
                glass.source = source;
                glass.spriteBlending = body.spriteBlending;
                glass.lateUpdating = body.lateUpdating;
                Layer<Image>(glass.rectTransform, border);
                glass.gameObject.AddComponent<WorkshopTipFrame>();
                // 保留原生正文及测高逻辑，只隐藏仪表盘提示的三层黑色底图。
                root.Find("shadow")?.gameObject.SetActive(false);
                root.Find("bg")?.gameObject.SetActive(false);
                root.Find("border")?.gameObject.SetActive(false);
                shell.SetActive(true);
            }
            catch (Exception ex)
            {
                if (shell != null) Destroy(shell);
                if (!_warned) DarkFogWorkshop.Log?.LogWarning("[Workshop UI] Using original tip: " + ex.Message);
                _warned = true;
            }
        }

        private static T Layer<T>(RectTransform parent, Image sample) where T : Image
        {
            var obj = new GameObject(sample.gameObject.name, typeof(RectTransform)) { layer = parent.gameObject.layer };
            var rect = (RectTransform)obj.transform;
            var src = sample.rectTransform;
            rect.SetParent(parent, false);
            rect.anchorMin = src.anchorMin;
            rect.anchorMax = src.anchorMax;
            rect.pivot = src.pivot;
            rect.sizeDelta = src.sizeDelta;
            rect.anchoredPosition = src.anchoredPosition;
            var layer = obj.AddComponent<T>();
            layer.sprite = sample.sprite;
            layer.type = sample.type;
            layer.fillCenter = sample.fillCenter;
            layer.color = sample.color;
            layer.material = sample.material;
            layer.raycastTarget = false;
            return layer;
        }

        // TranslucentImage.Start/LateUpdate 会把 _BlurTex、_CropRegion 写回材质。
        // 只在实际显示的副本上分配一次，不污染原版材质，也不在悬停进出时重复分配。
        private void OnEnable()
        {
            if (_owned != null) return;
            var glass = GetComponent<TranslucentImage>();
            _owned = new Material(glass.material) { name = glass.material.name + " (DarkFogWorkshop)" };
            glass.material = _owned;
        }

        private void OnDestroy()
        {
            if (_owned != null) Destroy(_owned);
        }
    }
}
