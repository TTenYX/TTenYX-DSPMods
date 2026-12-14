using System.Linq;
using UnityEngine;
using AutoMiner.Planning;

internal static partial class Program
{
    // Read-only fixture derived from the post-incident Giausar III test copy.
    // It contains vein/pose data only; terrain, collision scene and save data are not replayed.
    private static void CheckGiausarCoalReplay()
    {
        var veins15 = new[]
        {
            new Vector3(-102.181488f,120.006203f,-123.229279f), new Vector3(-103.822159f,118.698578f,-123.124367f),
            new Vector3(-101.801994f,121.626846f,-121.947800f), new Vector3(-105.484039f,118.549622f,-121.848701f),
            new Vector3(-104.119347f,120.054962f,-121.548188f), new Vector3(-101.523315f,118.866806f,-124.866753f),
            new Vector3(-104.693108f,117.003174f,-124.006500f), new Vector3(-100.192604f,122.976242f,-121.927414f),
            new Vector3(-104.959564f,121.003517f,-119.873436f), new Vector3(-99.7240982f,119.385231f,-125.818405f),
            new Vector3(-98.4069443f,118.841820f,-127.360504f), new Vector3(-106.698196f,119.113441f,-120.230965f),
            new Vector3(-98.5086288f,124.225868f,-122.032753f), new Vector3(-106.526154f,116.871559f,-122.561073f),
            new Vector3(-106.494049f,121.071724f,-118.442642f)
        };
        var veins24 = new[]
        {
            new Vector3(156.196075f,-124.852242f,6.53478146f), new Vector3(157.270416f,-123.432198f,7.64923000f),
            new Vector3(155.226288f,-126.119339f,5.16853189f), new Vector3(158.547882f,-121.775269f,7.83268595f),
            new Vector3(159.733505f,-120.268570f,6.97672510f), new Vector3(154.799011f,-126.708481f,3.19839692f),
            new Vector3(160.453659f,-119.396423f,5.20820951f), new Vector3(158.852600f,-121.231461f,9.83782578f),
            new Vector3(153.898239f,-127.751518f,4.78327417f), new Vector3(159.430252f,-120.804443f,4.03477907f),
            new Vector3(158.307678f,-122.201302f,5.79010296f), new Vector3(158.912003f,-120.966553f,11.9192266f),
            new Vector3(153.359131f,-128.454971f,2.87989283f), new Vector3(161.696777f,-117.713989f,5.05739927f),
            new Vector3(160.118546f,-119.557983f,9.79486561f), new Vector3(159.101852f,-120.498375f,13.9550209f),
            new Vector3(152.003006f,-130.056595f,2.89281058f), new Vector3(155.715332f,-125.331963f,8.52261353f),
            new Vector3(155.136520f,-126.330170f,1.16077852f), new Vector3(160.611343f,-119.257118f,3.11976218f),
            new Vector3(157.770065f,-122.339752f,13.0227404f), new Vector3(162.909302f,-116.019997f,5.28357506f),
            new Vector3(161.319778f,-117.895142f,10.2308168f), new Vector3(150.710327f,-131.565414f,2.22262645f)
        };
        var a = new Pose(new Vector3(-109.310944f,123.459579f,-113.529228f), new Quaternion(0.164256483f,0.366376787f,-0.405806839f,-0.821041226f));
        var b = new Pose(new Vector3(-113.077194f,114.469650f,-119.122978f), new Quaternion(0.175133571f,0.364125848f,-0.428299010f,-0.808270156f));
        var c = new Pose(new Vector3(156.415573f,-124.936470f,-2.05588245f), new Quaternion(0.885584295f,0.427090585f,-0.166652396f,0.0745733976f));
        var proto = new PrefabDesc { veinMiner = true, isVeinCollector = true };
        var first = Hits(veins15, 302, a);
        var second = Hits(veins15, 302, b);
        Expect(first.SequenceEqual(new[] { 302,303,304,305,306,307,309,310,311,312,313,314,316 }),
            "Giausar III Coal #01: installed native reach matches the first recorded body’s actual vein set");
        Expect(second.SequenceEqual(new[] { 303,305,307,308,311,312,313,315 }),
            "Giausar III Coal #01: installed native reach matches the second recorded body’s actual vein set");
        Expect(first.Union(second).Count() == 15 && first.Length + second.Length == 21 && PairScore.CountShared(first, second) == 6,
            "Giausar III Coal #01 reference reflects 15 unique, 21 total, 6 shared, not the overlapping run's 30");
        var covered24 = Hits(veins24, 317, c);
        Expect(covered24.SequenceEqual(Enumerable.Range(317, 24).Except(new[] { 333,338,340 })),
            "Giausar III Coal #02: stopped run’s first body retained exactly 21 of 24 native bindings");
        var (preview, body) = StrictRuntimeBoxes();
        CheckPair(veins15, 302, Enumerable.Range(302, 15).ToArray(), 21);
        CheckPair(veins24, 317, covered24, covered24.Length + 1);

        void CheckPair(Vector3[] points, int seed, int[] prior, int minimum)
        {
            var token = System.Threading.CancellationToken.None;
            var ores = points.Select((p, i) => new OreSample(seed + i, (int)EVeinType.Coal, StrictAt200(StrictNum(p)), true)).ToArray();
            var solver = StrictPairSearch.Build(ores, StrictNum(points[0]), StrictTestRadius, preview, body, prior, null, token);
            var best = default(PairScore);
            while (solver.TryNext(out var pair, token))
            {
                var upper = new PairScore(pair.Bindings, pair.Shared);
                if (!upper.BetterThan(best)) break;
                var firstPose = StrictPose(pair.First);
                var secondPose = StrictPose(pair.Second);
                if (StrictHit(firstPose, secondPose, preview, body, 0f) ||
                    !PairScore.TryMeasure(Hits(points, seed, firstPose), Hits(points, seed, secondPose), prior, out var score)) continue;
                Expect(!score.BetterThan(upper), "Coal native reach does not exceed its ranked bound");
                if (score.BetterThan(best)) best = score;
                if (score.Equals(upper)) break;
            }
            Expect(best.Bindings >= minimum && best.Shared >= 0, "The offline coal pair clears the original full hulls and preserves mandatory veins");
            System.Console.WriteLine($"strict pair coal seed={seed}: {solver.CandidateCount} poses, {best.Bindings}/{best.Shared} (offline)");
        }

        int[] Hits(Vector3[] points, int firstId, Pose pose) => Enumerable.Range(firstId, points.Length)
            .Where(id => MinerComponent.IsTargetVeinInRange(points[id - firstId], pose, proto)).ToArray();
    }
}
