using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Loader;
using System.Text.Json.Nodes;

namespace DashboardWeb;

internal sealed class DashboardWebPlugin
{
    public static DashboardWebPlugin? Log => null;
    public void LogDebug(string message) { }
    public void LogInfo(string message) { }
    public void LogWarning(string message) { }
}

// Runs against the installed game's pure formatters, without starting Unity or reading a save.
internal static class DisplayChecks
{
    private static int _count;
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
        ++_count;
    }

    public static int Main(string[] args)
    {
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("zh-CN");
            string managed = args.Length > 0 ? args[0] : @"D:\Program Files (x86)\Steam\steamapps\common\Dyson Sphere Program\DSPGAME_Data\Managed";
            AssemblyLoadContext.Default.Resolving += (context, assembly) => {
                var path = Path.Combine(managed, assembly.Name + ".dll");
                return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
            };
            Run();
            Console.WriteLine("PASS " + _count + " display & history assertions");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static JsonNode Fields(int preset, int layout = 0, int level = 1, bool overhaul = true, string state = "ready")
    {
        var j = new Json().BeginObject();
        ProductionDisplay.Write(j, preset, layout, level, overhaul, state, 1018621, 234567, 12993750, 1280580, 66, 10, 60336, 66000, 681457118, 0);
        return JsonNode.Parse(j.EndObject().ToString())!;
    }

    private static void Run()
    {
        var sizes = new[] {2,2,6,2,4,10};
        for (int i = 0; i < 6; i++)
        {
            var d = Fields(i);
            Check(d["fields"]!.AsArray().Count == sizes[i], "wrong visible set " + i);
            Check(d["fieldCols"]!.GetValue<int>() * 2 == sizes[i], "column count " + i);
            Check(d["chartPos"]!.ToString() == new[]{"none","none","top","right","right","bottom"}[i], "history position " + i);
        }
        Check(Fields(1)["prodText"]!.ToString()=="1,018,621", "grouped actual");
        Check(Fields(5)["consText"]!.ToString()=="234,567" && Fields(5,0,1,false)["consText"]!.ToString()=="234\u2009k", "overhaul versus vanilla");
        Check(Fields(4)["refProdText"]!.ToString()=="12.9\u2009M", "truncated reference");
        Check(Fields(4,0,5)["fields"]![0]!["unit"]!.ToString()=="" && Fields(4,0,5)["fields"]![2]!["unit"]!.ToString()=="/ min", "totals vs rates");
        Check(Fields(5,0,5)["fields"]![4]!["key"]!.ToString()=="importTotal" && Fields(5,0,5)["fields"]![4]!["unit"]!.ToString()=="", "trade totals");
        Check(Fields(0,6)["fields"]![1]!["text"]!.ToString()=="12.9\u2009M", "small actual + reference");
        Check(Fields(1,6,1,false)["fields"]![0]!["key"]!.ToString()=="consRate", "layout 6 without overhaul");
        Check(Fields(1,6)["fields"]![0]!["key"]!.ToString()=="prodRate", "layout 6 with overhaul");
        Check(Fields(1,8)["fields"]![1]!["key"]!.ToString()=="consRef", "overhaul combined");
        Check(Fields(1,3)["fields"]![1]!["text"]!.ToString()=="681,457,118", "storage");
        Check(Fields(1,2)["fields"]!.AsArray().Count==1, "solo consume");
        Check(Fields(4,0,1,true,"pending")["fields"]![3]!["text"]!.ToString()=="--", "unknown is not zero");
        Check(VanillaFormat.KmgCompact(180)=="180" && VanillaFormat.KmgCompact(241200)=="241k"
            && VanillaFormat.KmgCompact(63030272)=="63.0M" && VanillaFormat.KmgCompact(1987626764160)=="1.98T",
            "dyson compact KMG");
        Check(VanillaFormat.KmgCompact(10000)=="10.0k" && VanillaFormat.KmgCompact(123456789)=="123M",
            "dyson compact KMG truncates");
        Check(VanillaFormat.KmgPower(0)=="0W" && VanillaFormat.KmgPower(792824887800)=="792GW"
            && VanillaFormat.KmgPower(47554992000)=="47.5GW" && VanillaFormat.KmgPower(1940071772160)=="1.94TW",
            "dyson power KMG");
        var a = new long[1200]; var b = new long[120];
        a[599]=3000000000L; a[596]=5; a[1199]=170; b[59]=3;
        var history=JsonNode.Parse(ProductionHistory.Build(a,b,1,180)!)!;
        Check(history["product"]!.AsArray().Count==60 && history["consume"]!.AsArray().Count==60,"bucket count");
        Check(history["product"]![59]!.GetValue<long>()==3000000000L && history["product"]![58]!.GetValue<int>()==5,"right edge");
        Check(history["peak"]!.GetValue<long>()==3000000003L,"one-sided peak with import");
        Check(ProductionHistory.Build(a,new long[0],5,1)==null,"malformed trace");
        var canvas = new DashboardCanvas();
        var samples = new JsonObject();
        foreach (int ui in new[] {900, 960, 1000, 1024, 1080, 1120, 1152, 1200, 1260, 1280, 1350, 1440})
        {
            float fullWidth = ui * 16f / 9;
            var g = JsonNode.Parse(canvas.Scaled(fullWidth, ui, 32, 44, 0, 0))!;
            int x=g["x"]!.GetValue<int>(), y=g["y"]!.GetValue<int>();
            Check(x==(int)((fullWidth-32)/116)*8 && y==(ui-44)/116*8, "whole grid " + ui);
            Check(Math.Abs(2*g["originX"]!.GetValue<int>()+14.5*x-fullWidth+32)<=1.001, "x padding " + ui);
            Check(Math.Abs(2*g["originY"]!.GetValue<int>()+14.5*y-ui+44)<=1.001, "y padding " + ui);
            samples[ui.ToString()]=g;
        }
        var wide=JsonNode.Parse(canvas.Scaled(2560, 1080, 0, 0, 0, 0))!;
        Check(wide["x"]!.GetValue<int>()==176 && wide["y"]!.GetValue<int>()==72, "no fixed Overhaul insets");
        string temp=Directory.CreateDirectory(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../docs/contract/_tmp"))).FullName;
        File.WriteAllText(Path.Combine(temp,"grids.json"),samples.ToJsonString());
        foreach(var file in new[]{"snapshot-real.json","snapshot-page2.json"}) Replay(file);
    }

    private static void Replay(string file)
    {
        string folder=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../docs/contract"));
        var root=JsonNode.Parse(File.ReadAllText(Path.Combine(folder,file)))!;
        int plots=0, zero=0;
        foreach (var card in root["cards"]!.AsArray())
        {
            var data=card!["data"]!.AsObject();
            if (card["type"]!.ToString()!="itemProduction") continue;
            int Int(string key) => data[key]!.GetValue<int>();
            long L(string key) => data[key]!.GetValue<long>();
            double D(string key) => data[key]!.GetValue<double>();
            int k=card["presetIndex"]!.GetValue<int>();
            var j=new Json().BeginObject();
            ProductionDisplay.Write(j,k,card["layout"]!.GetValue<int>(),Int("timeLevel"),true,data["refState"]!.ToString(),
                D("production"),D("consumption"),(float)D("refProduction"),(float)D("refConsumption"),D("importRate"),D("exportRate"),
                L("importStorage"),L("exportStorage"),L("storage"),L("trash"));
            foreach(var field in JsonNode.Parse(j.EndObject().ToString())!.AsObject()) data[field.Key]=field.Value?.DeepClone();
            if (ProductionDisplay.Graph(k)=="none") { data["history"]=null;data["historyState"]="disabled";continue; }
            var hist=data["history"]!;
            Check(hist["product"]!.AsArray().Count==60 && hist["consume"]!.AsArray().Count==60,"missing bins");
            data["historyState"]="ready"; plots++;
            if (hist["product"]!.AsArray().Concat(hist["consume"]!.AsArray()).All(x=>x!.GetValue<long>()==0)) zero++;
        }
        bool first=file=="snapshot-real.json";
        Check(plots==(first?19:24) && zero==(first?0:2),"plots and zero lines " + file);
        root["overhaul"]=true;
        var output=Directory.CreateDirectory(Path.Combine(folder,"_tmp"));
        File.WriteAllText(Path.Combine(output.FullName,file),root.ToJsonString());
        Console.WriteLine($"{file}: {plots} production plots, {zero} flat zero");
    }
}
