using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DarkFogTarget;

// The native location label already owns the tracking and alarm hitboxes. Resize
// that label, not the threat meter or the scroll view, so both buttons follow it.
internal sealed class MonitorRow
{
    private const int Gap = 5, MaxWidth = 155 - Gap;
    private readonly Text label;
    private readonly UIButton button;
    private readonly string nativeLocation, nativeTip;
    private readonly Vector2 position, size;
    private readonly int fontSize;
    private readonly Color color;
    private readonly TextAnchor alignment;
    private readonly List<PlanetData> planets = new(2);
    private readonly List<string> names = new(2);
    private Phase phase;
    private int language;
    private string shown, tip, systemName;

    internal MonitorRow(UIDarkFogMonitorEntry row)
    {
        label = row.locationText;
        button = row.thrtButton;
        nativeLocation = label.text;
        nativeTip = button.tips.tipText;
        size = label.rectTransform.sizeDelta;
        position = label.rectTransform.anchoredPosition;
        fontSize = label.fontSize;
        color = label.color;
        alignment = label.alignment;
    }

    internal void Refresh(EnemyDFHiveSystem hive)
    {
        var next = TargetReader.Read(hive, planets);
        if (next == Phase.Vanilla)
        {
            Restore();
            return;
        }

        int lcid = Localization.CurrentLanguageLCID;
        var star = string.IsNullOrEmpty(nativeLocation) ? "" : hive.starData.displayName;
        bool changed = phase != next || language != lcid || star != systemName ||
            label.text != shown || names.Count != planets.Count;
        for (int i = 0; !changed && i < planets.Count; i++)
            changed = names[i] != planets[i].displayName;
        if (!changed) return;

        phase = next;
        language = lcid;
        systemName = star;
        bool zh = (lcid & 0x3ff) == 4;
        names.Clear();
        foreach (var p in planets) names.Add(p.displayName);
        string context = Caption.Clean(star);
        string first = names.Count == 0 ? "" : Caption.Clean(names[0]);
        string prefix = Caption.Title(phase, zh);
        string suffix = names.Count > 1 ? " +" + (names.Count - 1) : "";
        string body = names.Count == 0 && context.Length != 0 ? " · " + context : Caption.WithStar(first, context);

        label.fontSize = 12;
        label.alignment = TextAnchor.MiddleLeft;
        label.color = phase switch
        {
            Phase.Incoming => new Color32(255, 173, 132, 255),
            Phase.Forecast => new Color32(153, 231, 244, 255),
            _ => new Color32(160, 175, 186, 255)
        };
        label.rectTransform.anchoredPosition = position + Vector2.right * Gap;
        shown = Caption.Fit(prefix, body, suffix, Fits);
        label.text = shown;
        label.rectTransform.sizeDelta = new Vector2(Math.Min(MaxWidth, (float)Math.Ceiling(label.preferredWidth) + 1), size.y);

        // Translate the original key before appending text. Leave third-party
        // format-string tooltips alone rather than introducing unescaped braces.
        if (string.IsNullOrEmpty(button.tipTextFormatString))
        {
            tip = nativeTip.Translate() + "\n\n" + Caption.Detail(phase, zh, names, context);
            button.tips.tipText = tip;
            if (button._isPointerEnter) button.UpdateTip();
        }
    }

    private bool Fits(string value)
    {
        label.text = value;
        return label.preferredWidth <= MaxWidth - 1;
    }

    internal void Restore()
    {
        if (phase == Phase.Vanilla) return;
        phase = Phase.Vanilla;
        names.Clear();
        planets.Clear();
        if (label != null)
        {
            label.text = nativeLocation;
            label.fontSize = fontSize;
            label.color = color;
            label.alignment = alignment;
            label.rectTransform.anchoredPosition = position;
            label.rectTransform.sizeDelta = size;
        }
        if (button != null && tip != null && button.tips.tipText == tip)
        {
            button.tips.tipText = nativeTip;
            if (button._isPointerEnter) button.UpdateTip();
        }
    }
}
