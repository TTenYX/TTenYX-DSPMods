using System;
using BlueprintPlus.Core;
using UnityEngine;

namespace BlueprintPlus.UI;

internal static class InspectorEnhancer
{
    internal static void OnSettingsChanged()
    {
        if (!RuntimeState.CoreUiAllowed) return;
        InspectorView[] views = Resources.FindObjectsOfTypeAll<InspectorView>();
        for (int i = 0; i < views.Length; i++)
        {
            InspectorView view = views[i];
            if (view == null) continue;
            try { view.RefreshFromSettings(); }
            catch (Exception e) { BlueprintPlusPlugin.Log.LogWarning("Inspector view refresh failed: " + e); }
        }
    }
}
