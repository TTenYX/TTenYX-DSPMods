using System;

namespace TextBoost
{
    // Only catalogued labels whose text slot is independent may be enlarged. Inputs, placeholders,
    // shared columns and text that the game rewrites at runtime keep their native size, because a
    // fixed enlargement there would either break editing or produce overlap that no offline model
    // can rule out.
    internal static class BoostPolicy
    {
        internal const int MaxPixels = 12;
        internal const int MaxSize = 96;
        internal static bool Candidate(Control f)
        {
            if (f == null) return false;
            string k = f.Key, s = f.Section;
            if (k.IndexOf("Input", StringComparison.Ordinal) >= 0 || k.IndexOf("Placeholder", StringComparison.Ordinal) >= 0 ||
                k == "ShareCode" || k == "SavePath" || k == "FolderPath" || k == "Search" || k == "Memo" || k == "Breadcrumb" || k == "PathSeparator") return false;
            if (s.StartsWith("Blueprint.", StringComparison.Ordinal))
            {
                switch (k) { case "Name": case "NameDisplay": case "Description": case "DescriptionDisplay": case "FolderDescription": case "FolderDescriptionDisplay": case "Author": case "AuthorDisplay": case "Version": case "VersionDisplay": case "FieldName": case "FieldNameDisplay": case "FieldValue": case "FieldValueDisplay": return false; }
            }
            if (s == "Logistics.Station")
            {
                switch (k) { case "Power": case "Energy": case "State": case "CurrentCount": case "OrderedCount": case "MaxCount": case "SlotLabel": case "SlotSliderLimit": case "SlotSpeed": return false; }
            }
            if ((s == "Starmap.Planet" || s == "Starmap.Star") && (k == "ResourceName" || k == "ResourceValue")) return false;
            if (s == "Tooltip.Item" && (k == "Property" || k == "Value")) return false;
            return true;
        }
    }
}
