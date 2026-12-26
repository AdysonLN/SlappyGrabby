using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy;

// What each prop's like to fall: made from the finished models (shapes.py, genshapes.py), not by hand. A name, what it sounds like, how heavy
// (grams), how springy, how much it grips, half its box, where its weight is from the model's zero - and for the round ones how far out they go,
// from the foot up. Tenths of a millimetre.
internal static class TumbleShapes {
    private const string Data = """
        cigarette none 12 0.2 0.6 40,40,426 0,0,426 -426,39;426,37
        joint none 12 0.2 0.6 53,53,386 0,0,386 -386,32;386,50
        vape plastic 59 0.3 0.5 173,93,514 0,-5,516
        vapepen plastic 28 0.3 0.5 86,88,515 0,-2,515
        lipstick plastic 33 0.3 0.5 112,112,472 0,0,472 -472,112;-20,111;472,112
        rocks glass 237 0.22 0.55 400,400,420 0,0,406 -336,342;505,400
        shot glass 37 0.22 0.55 228,228,250 0,0,260 -200,153;301,224
        highball glass 284 0.22 0.55 325,325,726 0,0,620 -580,298;115,307;871,325
        martini glass 185 0.22 0.55 610,610,775 0,0,620 -620,188;-459,38;187,39;317,76;931,610
        coupe glass 177 0.22 0.55 520,520,686 0,0,548 -548,217;-406,40;223,38;566,437;823,520
        wine glass 242 0.22 0.55 429,429,956 0,0,764 -764,131;-565,36;72,38;470,402;1147,337
        bottle glass 920 0.22 0.55 378,378,1386 0,0,1148 -1108,368;-242,378;566,366;797,293;1028,137;1663,148
        decanter glass 667 0.22 0.55 475,475,1082 0,0,926 -866,473;-280,475;352,472;442,449;622,175;1299,125
        shaker metal 627 0.28 0.5 425,425,1222 0,0,1222 -1222,307;-357,368;458,424;560,393;764,236;1222,188
        mic wood 118 0.25 0.55 300,300,1082 0,0,1078 -1082,116;-406,134;316,173;496,260;766,300;1082,168
        pressmic wood 175 0.25 0.55 319,319,1157 0,0,1153 -1157,116;-530,132;48,156;145,293;820,319;1157,182
        newscam plastic 2500 0.3 0.5 1220,2320,1285 -550,-380,1275
        brush wood 383 0.25 0.55 380,214,1180 0,-96,1180
        mirror wood 268 0.25 0.55 604,90,1227 0,2,1227
        rose wood 928 0.25 0.55 430,322,1679 19,15,1678
        bouquet wood 661 0.25 0.55 738,738,1559 0,0,1554 -1559,120;-974,149;-325,163;325,460;974,738;1364,136;1559,100
        flowers wood 732 0.25 0.55 737,737,1481 0,0,1477 -1481,120;-926,152;-309,146;309,413;1049,737;1173,695;1481,262
        gift paper 978 0.15 0.6 815,815,836 0,0,836
        ringbox paper 41 0.15 0.6 282,286,290 0,-5,290
        vapor plastic 181 0.3 0.5 176,178,1200 1,4,990
        flash metal 424 0.28 0.5 940,120,940 0,0,0
        lighter metal 33 0.28 0.5 191,64,284 5,0,284
        pack paper 28 0.15 0.6 278,116,442 0,0,442
        vodka glass 954 0.22 0.55 393,393,1220 0,0,1046 -976,391;-214,391;600,382;803,321;1007,182;1465,182
        sake glass 980 0.22 0.55 384,385,1300 0,0,1118 -1048,376;202,378;402,370;842,283;1162,181;1552,160
        whiskey glass 1226 0.22 0.55 347,348,1220 0,0,1270
        liqueur glass 1229 0.22 0.55 456,278,1166 0,0,1206
        winebottle glass 1000 0.22 0.55 373,373,1445 0,0,1216 -1156,373;-253,372;711,366;831,338;1072,172;1735,157
        champagne glass 1178 0.22 0.55 424,424,1416 0,0,1212 -1132,424;-484,424;224,421;460,390;1050,210;1699,172
        water plastic 400 0.3 0.5 335,335,1070 0,0,866 -856,326;-98,335;705,320;883,259;1062,142;1285,140
        can_energy metal 211 0.28 0.5 268,268,728 0,0,582 -582,267;-491,267;-431,268;115,268;722,268;874,233
        can_citrus metal 239 0.28 0.5 325,325,568 0,0,454 -454,314;-336,325;516,325;682,279
        can_cola metal 239 0.28 0.5 325,325,568 0,0,454 -454,314;-336,325;516,325;682,279
        mug glass 339 0.22 0.55 425,425,464 0,0,371 -371,423;-275,425;557,421
        cup glass 281 0.22 0.55 730,730,334 0,0,207 -267,357;-142,730;-114,286;53,419;400,481
        espresso glass 116 0.22 0.55 557,557,281 0,0,171 -225,244;-96,557;-73,216;45,269;337,310
        teacup glass 265 0.22 0.55 744,744,306 0,0,186 -245,351;-130,744;-105,246;23,397;368,524
        latte glass 299 0.22 0.55 367,367,686 0,0,608 -548,283;-406,298;-291,308;223,327;823,367
        togo paper 293 0.15 0.6 427,427,564 0,0,451 -451,293;89,356;606,401;677,427
        iced plastic 524 0.3 0.5 465,465,893 0,0,704 -714,305;-454,328;67,387;662,465;885,376;1071,204
        soda glass 416 0.22 0.55 439,439,756 0,0,604 -604,298;246,356;434,409;907,439
        shake glass 383 0.22 0.55 455,455,896 0,0,716 -716,306;-604,109;-455,112;-231,264;366,350;1075,455
        coffeepot glass 916 0.22 0.55 691,691,656 0,0,524 -524,550;-333,652;-60,691;595,447;787,478
        teapot glass 1497 0.22 0.55 591,995,490 0,-105,490
        milkjug glass 257 0.22 0.55 385,385,488 0,0,390 -390,369;-126,385;240,340;585,344
        beer_amber glass 523 0.22 0.55 311,311,1116 0,0,902 -892,310;-288,311;270,309;455,289;827,157;1339,160
        beer_lager glass 496 0.22 0.55 327,327,1026 0,0,830 -820,325;-265,327;248,320;675,167;1017,140;1231,160
        can_dry metal 256 0.28 0.5 330,330,588 0,0,470 -470,320;-348,330;534,330;706,284
        can_stout metal 319 0.28 0.5 330,330,728 0,0,582 -582,329;-491,329;-431,330;115,330;722,330;874,287
        six_amber glass 2500 0.22 0.55 999,669,1355 0,0,1355
        six_lager glass 2500 0.22 0.55 1047,701,1265 0,0,1265
        six_dry glass 2500 0.22 0.55 1012,671,754 0,0,754
        six_stout glass 2500 0.22 0.55 1012,671,894 0,0,894
        cigar none 12 0.2 0.6 94,94,768 0,0,732 -768,71;-608,92;32,92;768,83
        cigarbox wood 506 0.25 0.55 1010,795,175 0,-9,175
        cutter metal 68 0.28 0.5 662,27,190 0,0,0
        matchbox paper 12 0.15 0.6 180,70,270 0,0,270
        match none 12 0.2 0.6 18,18,240 0,0,240 -240,12;240,15
        ashtray glass 416 0.22 0.55 604,604,183 0,0,177 -183,486;68,598;84,587;99,269;183,270
        ashtray_big glass 1027 0.22 0.55 799,799,189 0,0,183 -189,649;-165,694;-86,742;71,793;189,791
        lolly plastic 14 0.3 0.5 139,139,522 0,0,860 -860,21;-94,21;-40,95;46,138;133,95;184,20
        lolly_swirl plastic 95 0.3 0.5 301,52,846 0,0,846
        hookah glass 2500 0.22 0.55 1307,893,2479 0,-52,2479
        spoon metal 115 0.28 0.5 102,37,950 0,21,950
        dumbbell metal 10000 0.12 0.7 455,455,1220 0,0,0 -1220,364;-1120,451;-725,451;-605,300;-590,150;590,150;605,300;725,451;1120,451;1220,364
        fan wood 140 0.25 0.5 1100,90,1050 0,0,1000
        towel none 260 0 1.6 300,300,300 0,0,-4000
        bong glass 701 0.22 0.55 602,602,1671 0,0,1671 -1671,558;-1462,602;-1323,581;-487,292;487,269;1671,270
        rig glass 266 0.22 0.55 469,469,841 0,0,841 -841,409;-736,464;-456,446;105,195;841,213
        torch metal 753 0.28 0.5 210,675,554 0,-390,524
        syrup glass 378 0.22 0.55 331,331,1120 0,0,946 -896,328;-663,331;-196,331;364,326;924,180;1345,149
        juice glass 571 0.22 0.55 414,414,980 0,0,834 -784,404;-580,414;-90,414;482,408;972,240;1177,249
        sandwich paper 180 0.15 0.6 718,220,622 6,-53,557
        burger paper 240 0.15 0.6 593,310,583 2,-48,503
        pizza paper 120 0.15 0.6 606,174,880 -2,55,814
        taco paper 150 0.15 0.6 242,339,706 1,4,640
        hotdog paper 190 0.15 0.6 260,260,841 0,0,775 -841,35;-455,259;35,260;596,251;736,154;841,154
        donut paper 90 0.15 0.6 452,154,480 3,-7,414
        cookie plastic 30 0.3 0.5 417,89,465 5,-30,399
        icecream paper 130 0.15 0.6 332,332,943 0,0,877 -943,56;-353,155;275,327;511,259;746,287;943,166
        onigiri paper 120 0.15 0.6 420,178,442 -1,0,376
        apple wood 180 0.25 0.55 406,406,445 0,0,383 -445,232;-19,405;167,367;278,279;445,279
        chocolate plastic 90 0.3 0.5 275,89,763 0,-29,697
        crisps paper 90 0.15 0.6 732,295,959 0,4,959
        popcorn paper 120 0.15 0.6 529,529,689 0,0,689
        fries paper 130 0.15 0.6 381,170,544 0,-1,544
        console plastic 650 0.3 0.5 1286,203,615 0,56,437
        heartbag wood 700 0.25 0.55 1030,402,880 0,-67,880
        batbag wood 800 0.25 0.55 1080,440,748 0,-10,712
        clutch wood 450 0.25 0.55 1025,160,540 0,-5,540
        burn_cigarette none 12 0.2 0.6 40,40,507 0,0,507 -507,39;-21,39;507,36
        burn_joint none 12 0.2 0.6 53,53,452 0,0,452 -452,32;-19,44;452,47
        burn_cigar none 18 0.2 0.6 94,94,782 0,0,747 -782,62;-619,92;33,92;782,84
        pizzabox paper 650 0.15 0.6 1785,1791,278 0,-6,192
        novel wood 350 0.25 0.55 146,618,940 0,-592,940
        tome wood 1300 0.25 0.55 260,830,1150 0,-790,1150
        letters paper 120 0.15 0.6 92,536,844 0,-528,844
        bubbles plastic 120 0.3 0.5 186,186,530 0,0,530 -530,177;110,186;243,176;331,131;530,145
        """;
    private static readonly Dictionary<string, string[]> all = Data.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(l => l.Split(' ')).ToDictionary(l => l[0]);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string, int), Tumble.Shape> made = new();   // (TumbleRun.Warm asks too, on another thread)
    /// <summary>One, as big as that. Null: nothing that lies about.</summary>
    internal static Tumble.Shape? Of(string type, float size) {
        if(BallShapes.Of(type, size, 0) is { } own) return own;
        if(!all.TryGetValue(type, out var l)) return null;
        if(made.TryGetValue((type, (int)(size * 100)), out var had)) return had;
        static float F(string s) => int.Parse(s, CultureInfo.InvariantCulture) / 10000f;
        static Vector3 V(string s) { var p = s.Split(','); return new(F(p[0]), F(p[1]), F(p[2])); }
        var rings = l.Length > 7 ? l[7].Split(';').Select(r => r.Split(',')).Select(r => new Vector2(F(r[0]), F(r[1]))).ToArray() : Array.Empty<Vector2>();
        return made[(type, (int)(size * 100))] = Tumble.Shape.Make(rings, V(l[5]), V(l[6]), int.Parse(l[2], CultureInfo.InvariantCulture) / 1000f, float.Parse(l[3], CultureInfo.InvariantCulture), float.Parse(l[4], CultureInfo.InvariantCulture), l[1], size);
    }
    internal static IEnumerable<string> Names => all.Keys;
}
