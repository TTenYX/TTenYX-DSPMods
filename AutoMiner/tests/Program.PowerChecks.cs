using System;
using AutoMiner;
using UV = UnityEngine.Vector3;

internal static partial class Program
{
    private static void CheckPowerPlanning()
    {
        // Layout: two new settings rows (checkbox + supply mode) and one equipment
        // row button. The fixed widths must still leave room for the right-aligned
        // auto-supply toggle.
        Expect(BatchPanelLayout.PowerCheckTop >= BatchPanelLayout.DepositRowsSliderTop + 50 &&
            BatchPanelLayout.PowerModeLabelTop == BatchPanelLayout.PowerCheckTop + BatchPanelLayout.PlacementCheckPitch &&
            BatchPanelLayout.PowerModeTop == BatchPanelLayout.PowerModeLabelTop + 20 &&
            BatchPanelLayout.PowerModeHeight == 30,
            "The evidence gate and supply-mode rows sit below the last slider without overlap");
        Expect(BatchPanelLayout.SettingsHeight ==
            BatchPanelLayout.Header + BatchPanelLayout.PowerModeTop + BatchPanelLayout.PowerModeHeight + BatchPanelLayout.SettingsBottomPadding,
            "The settings window grows to contain both new rows and the bottom padding");
        var inner = BatchPanelLayout.StandardWidth - 2 * BatchPanelLayout.Side;
        Expect(BatchPanelLayout.GridButtonLeft == BatchPanelLayout.DenseButtonLeft + BatchPanelLayout.DenseButtonWidth + 8 &&
            BatchPanelLayout.GridButtonLeft + BatchPanelLayout.GridButtonWidth <
                inner - BatchPanelLayout.AutoSupplyWidth - BatchPanelLayout.AutoSupplyRightGap &&
            BatchPanelLayout.GridButtonLeft > BatchPanelLayout.DenseButtonLeft + BatchPanelLayout.DenseButtonWidth,
            "Complete grid fits between the dense button and the right-aligned auto-supply toggle");

        // The vanilla coverage/connection rule is a chord on the normalised
        // reference sphere, not an arc or a planar drop shadow.
        const float rr = 200.2f;
        UV At(float chord)
        {
            var angle = 2f * (float)Math.Asin(Math.Min(1.0, chord / (2.0 * rr)));
            return new UV((float)Math.Sin(angle) * rr, (float)Math.Cos(angle) * rr, 0f);
        }
        var north = new UV(0f, rr, 0f);
        Expect(PowerWork.InCoverRange(north, 10.5f, At(10.45f), rr) &&
            !PowerWork.InCoverRange(north, 10.5f, At(10.55f), rr) &&
            PowerWork.InCoverRange(north, 26.5f, At(26.45f), rr) &&
            !PowerWork.InCoverRange(north, 26.5f, At(26.55f), rr),
            "Tower coverage is 10.5 m and substation coverage is 26.5 m on the reference sphere");
        Expect(PowerWork.InLinkRange(north, 22.5f, At(22.4f), 22.5f, rr) &&
            !PowerWork.InLinkRange(north, 22.5f, At(22.6f), 22.5f, rr) &&
            PowerWork.InLinkRange(north, 22.5f, At(53.4f), 53.5f, rr) &&
            !PowerWork.InLinkRange(north, 22.5f, At(53.6f), 53.5f, rr),
            "Node connection uses max(connectA, connectB): 22.5 m for both towers, 53.5 m when a substation is one side");
        Expect(PowerWork.Tesla == 2201 && PowerWork.Substation == 2212,
            "Mode A speaks of Tesla Tower 2201 and mode B of Satellite Substation 2212");
        Expect(!PowerWork.InCoverRange(north, 6.5f, At(10f), rr),
            "The 2202 wireless tower (6.5 m cover) is not silently substituted for mode A");

        // Native BuildTool_Click: PowerTooClose when two power nodes are closer
        // than sqrt(12.25) = 3.5 m. The old collision envelope for tower 2201
        // was only 0.3 * sqrt(2) * 2.05 = 0.87 m, so a planned bridge could be
        // accepted here and then rejected at commit, leaving separate towers.
        var teslaFootprint = 0.3f * (float)Math.Sqrt(2.0);
        var teslaClearance = PowerWork.PlannedClearance(teslaFootprint);
        Expect(PowerWork.NativePowerNodeSpacing == 3.5f &&
            PowerWork.PlannedNodeSpacingMargin >= 0.1f &&
            teslaClearance >= 3.5f + PowerWork.PlannedNodeSpacingMargin &&
            teslaClearance * teslaClearance > 12.25f,
            "Planned Tesla nodes keep more than the vanilla 3.5 m PowerTooClose spacing");
        var substationFootprint = (float)Math.Sqrt(3.45 * 3.45 + 3.45 * 3.45);
        Expect(Math.Abs(PowerWork.PlannedClearance(substationFootprint) - 4.8796f * 2.05f) < 0.01f,
            "Substation clearance keeps its existing wider collision envelope");
    }
}
