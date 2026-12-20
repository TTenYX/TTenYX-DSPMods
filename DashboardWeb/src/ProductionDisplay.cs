namespace DashboardWeb;

/// <summary>Fields follow the chart prefab, not the number of columns that happen to fit in a browser.</summary>
internal static class ProductionDisplay
{
    public static string Graph(int preset) => preset switch
    {
        2 => "top",
        3 or 4 => "right",
        5 => "bottom",
        _ => "none"
    };

    public static void Write(Json json, int preset, int layout, int level, bool overhaul, string referenceState,
        double prod, double cons, float refProduction, float refConsumption, double imp, double exp,
        long importStorage, long exportStorage, long storage, long trash)
    {
        bool total = level == 5;
        bool small = preset == 0 || preset == 1;
        if (!small || (total && layout >= 5)) layout = 0;
        if (overhaul && layout == 5) layout = preset == 0 ? 6 : 8;
        bool custom = overhaul && layout >= 6 && layout <= 8;
        bool exact = preset == 1 && !custom && layout != 1 && layout != 2;
        string Level(double v) => overhaul && v >= 10000 && v < 1000000
            ? VanillaFormat.Thousands((long)v) : VanillaFormat.ToLevelString(v, level);
        string Actual(double v) => exact ? VanillaFormat.Preset1(v, VanillaFormat.DecimalLevel(level)) :
            custom && layout == 8 ? VanillaFormat.ToLevelString(v, level) : Level(v);
        string Reference(float v) => !custom ? VanillaFormat.RefSpeed(v) :
            layout == 8 ? VanillaFormat.ToLevelString(v, level) : Level(v);

        string unit = total ? "" : preset == 0 ? "/min" : "/ min";
        string pt = Actual(prod), ct = Actual(cons), rp = Reference(refProduction), rc = Reference(refConsumption);
        string it = Level(imp), et = Level(exp);
        string ist = VanillaFormat.Thousands(importStorage), est = VanillaFormat.Thousands(exportStorage);
        string st = VanillaFormat.Thousands(storage), tt = VanillaFormat.Thousands(trash);
        json.Prop("prodText", pt).Prop("consText", ct).Prop("valueUnit", unit)
            .Prop("refProdText", rp).Prop("refConsText", rc).Prop("refUnit", "/ min")
            .Prop("importText", it).Prop("exportText", et).Prop("importStoreText", ist)
            .Prop("exportStoreText", est).Prop("storageText", st).Prop("trashText", tt);

        bool pending = referenceState == "pending";
        int fields = 0;
        json.Key("fields").BeginArray();
        void Add(string key, string label, string text, string suffix, string tone, bool waiting = false)
        {
            fields++;
            json.BeginObject().Prop("key", key).Prop("label", label.Translate())
                .Prop("text", waiting ? "--" : text).Prop("unit", waiting ? "" : suffix)
                .Prop("tone", waiting ? "zero" : tone).EndObject();
        }
        void Product() => Add(total ? "prodTotal" : "prodRate", total ? "生产总量" : "生产速率", pt, unit, prod == 0 ? "zero" : "prod");
        void Consume() => Add(total ? "consTotal" : "consRate", total ? "消耗总量" : "消耗速率", ct, unit, cons == 0 ? "zero" : "cons");
        void Stock() => Add("storageCount", "仓储数量", st, "", storage == 0 ? "zero" : "mut", pending);
        void Ref(bool production, bool solo = false)
        {
            bool zero = (production ? refProduction : refConsumption) <= 0.001f;
            Add("refRate", "参考速率", production ? rp : rc, preset == 0 ? "/min" : "/ min",
                custom ? "ref" : zero && (solo || preset == 5) ? "zero" : production ? "prod" : "cons", pending);
        }

        if (small)
        {
            switch (layout)
            {
                case 1: Product(); break;
                case 2: Consume(); break;
                case 3 when preset == 1: Product(); Stock(); break;
                case 4 when preset == 1: Consume(); Stock(); break;
                case 5 when preset == 1: Product(); Ref(true, true); break;
                case 6 when custom: Product(); Ref(true, true); break;
                case 6 when preset == 1:
                case 7 when custom: Consume(); Ref(false, true); break;
                case 8 when custom && preset == 1:
                    Add("prodRef", "生产/参考", pt + " / " + (pending ? "--" : rp), unit, "prod");
                    Add("consRef", "消耗/参考", ct + " / " + (pending ? "--" : rc), unit, "cons");
                    break;
                default: Product(); Consume(); break;
            }
        }
        else
        {
            Product(); Consume();
            if (preset == 2 || preset == 4 || preset == 5) { Ref(true); Ref(false); }
            if (preset == 2 || preset == 5)
            {
                Add(total ? "importTotal" : "importRate", total ? "进口总量" : "进口速率", it, unit, imp == 0 ? "zero" : "prod");
                Add(total ? "exportTotal" : "exportRate", total ? "出口总量" : "出口速率", et, unit, exp == 0 ? "zero" : "cons");
            }
            if (preset == 5)
            {
                Add("importStore", "进口储存区", ist, "", importStorage == 0 ? "zero" : "prod", pending);
                Add("exportStore", "出口储存区", est, "", exportStorage == 0 ? "zero" : "cons", pending);
                Stock();
                Add("trashCount", "垃圾数量", tt, "", trash == 0 ? "zero" : "warn", pending);
            }
        }
        json.EndArray().Prop("fieldCols", (fields + 1) / 2).Prop("chartPos", Graph(preset));
    }
}
