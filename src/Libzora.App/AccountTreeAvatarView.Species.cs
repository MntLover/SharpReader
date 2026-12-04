using Avalonia;
using Avalonia.Media;

namespace Libzora;

public sealed partial class AccountTreeAvatarView
{
    // 1. Pine: tiered scalloped evergreen spire with cast shadows and sunlit upper-left slopes
    private static void DrawPine(DrawingContext context, AccountTreeAvatarDefinition def, DetailLevel detail)
    {
        DrawGroundShadow(context, def, detail, halfWidth: 11.5, contactHalfWidth: 5.2);

        var trunk = Geo("pine-trunk-v2",
            "M 29.2,41.5 H 34.8 L 36.0,53.8 Q 32.0,54.5 28.0,53.8 Z");
        context.DrawGeometry(TrunkGrad(def), null, trunk);
        context.DrawGeometry(Brush(Alpha(def.Shadow, 210)), null,
            Geo("pine-trunk-sh-v2", "M 29.1,42.5 H 34.9 L 35.2,46.2 Q 32.0,45.0 28.8,46.2 Z"));

        if (detail == DetailLevel.Compact)
        {
            DrawPineTier(context, def, detail, "c-bot",
                "M 32.0,26.0 L 53.0,45.4 Q 47.5,46.4 42.5,44.4 Q 37.2,46.6 32.0,44.8 Q 26.8,46.6 21.5,44.4 Q 16.5,46.4 11.0,45.4 Z",
                "M 32.0,26.0 L 11.0,45.4 Q 16.5,46.4 21.5,44.4 Q 26.8,46.6 32.0,44.8 Z",
                null);
            DrawPineTier(context, def, detail, "c-mid",
                "M 32.0,16.8 L 48.2,33.6 Q 43.2,34.4 39.0,32.8 Q 35.5,34.4 32.0,33.0 Q 28.5,34.4 25.0,32.8 Q 20.8,34.4 15.8,33.6 Z",
                "M 32.0,16.8 L 15.8,33.6 Q 20.8,34.4 25.0,32.8 Q 28.5,34.4 32.0,33.0 Z",
                "M 18.0,33.8 Q 32.0,36.2 46.0,33.8 L 44.5,36.4 Q 32.0,38.4 19.5,36.4 Z");
            DrawPineTier(context, def, detail, "c-top",
                "M 32.0,8.5 L 43.2,22.4 Q 39.2,23.2 36.0,21.8 Q 34.0,23.2 32.0,22.2 Q 30.0,23.2 28.0,21.8 Q 24.8,23.2 20.8,22.4 Z",
                "M 32.0,8.5 L 20.8,22.4 Q 24.8,23.2 28.0,21.8 Q 30.0,23.2 32.0,22.2 Z",
                "M 22.5,22.6 Q 32.0,24.8 41.5,22.6 L 40.2,25.0 Q 32.0,26.8 23.8,25.0 Z");
            return;
        }

        DrawPineTier(context, def, detail, "d-t4",
            "M 32.0,29.5 L 53.2,45.2 Q 47.6,46.5 42.6,44.4 Q 37.2,46.6 32.0,44.6 Q 26.8,46.6 21.4,44.4 Q 16.4,46.5 10.8,45.2 Z",
            "M 32.0,29.5 L 10.8,45.2 Q 16.4,46.5 21.4,44.4 Q 26.8,46.6 32.0,44.6 L 32.0,38.0 Z",
            null);
        DrawPineTier(context, def, detail, "d-t3",
            "M 32.0,21.4 L 49.0,35.6 Q 44.2,36.8 39.8,34.8 Q 35.8,36.6 32.0,35.0 Q 28.2,36.6 24.2,34.8 Q 19.8,36.8 15.0,35.6 Z",
            "M 32.0,21.4 L 15.0,35.6 Q 19.8,36.8 24.2,34.8 Q 28.2,36.6 32.0,35.0 L 32.0,28.5 Z",
            "M 17.5,35.8 Q 32.0,38.4 46.5,35.8 L 45.0,38.4 Q 32.0,40.4 19.0,38.4 Z");
        DrawPineTier(context, def, detail, "d-t2",
            "M 32.0,14.5 L 45.0,26.6 Q 41.0,27.6 37.5,26.0 Q 34.8,27.5 32.0,26.2 Q 29.2,27.5 26.5,26.0 Q 23.0,27.6 19.0,26.6 Z",
            "M 32.0,14.5 L 19.0,26.6 Q 23.0,27.6 26.5,26.0 Q 29.2,27.5 32.0,26.2 L 32.0,20.5 Z",
            "M 21.2,26.8 Q 32.0,29.0 42.8,26.8 L 41.4,29.1 Q 32.0,30.8 22.6,29.1 Z");
        DrawPineTier(context, def, detail, "d-t1",
            "M 32.0,8.4 L 40.6,18.6 Q 37.6,19.4 35.0,18.2 Q 33.5,19.3 32.0,18.4 Q 30.5,19.3 29.0,18.2 Q 26.4,19.4 23.4,18.6 Z",
            "M 32.0,8.4 L 23.4,18.6 Q 26.4,19.4 29.0,18.2 Q 30.5,19.3 32.0,18.4 Z",
            "M 24.8,18.8 Q 32.0,20.6 39.2,18.8 L 38.0,20.8 Q 32.0,22.2 26.0,20.8 Z");

        if (detail == DetailLevel.Detailed)
        {
            var rimPen = Pen(Alpha(def.Accent, 185), 1.05);
            context.DrawGeometry(null, rimPen, Geo("pine-rim-v2",
                "M 24.2,17.2 L 31.6,9.5 M 19.8,25.2 L 29.8,16.4 M 15.8,34.2 L 29.4,23.2 M 12.2,43.8 L 28.8,31.6"));
        }
    }

    private static void DrawPineTier(
        DrawingContext context,
        AccountTreeAvatarDefinition def,
        DetailLevel detail,
        string key,
        string bodyPath,
        string sunPath,
        string? castShadowPath)
    {
        if (castShadowPath is not null)
        {
            context.DrawGeometry(Brush(Alpha(def.Shadow, 210)), null, Geo($"pine-sh-{key}", castShadowPath));
        }

        context.DrawGeometry(CrownGrad(def), null, Geo($"pine-body-{key}", bodyPath));
        context.DrawGeometry(CrownSunGrad(def), null, Geo($"pine-sun-{key}", sunPath));

        if (detail == DetailLevel.Detailed && castShadowPath is null)
        {
            context.DrawGeometry(null, Pen(Alpha(def.Shadow, 90), 0.9), Geo($"pine-edge-{key}", bodyPath));
        }
    }

    // 2. Camphor: monumental scalloped dome canopy supported by gnarled forked limbs
    private static void DrawCamphor(DrawingContext context, AccountTreeAvatarDefinition def, DetailLevel detail)
    {
        DrawGroundShadow(context, def, detail, halfWidth: 13.5, contactHalfWidth: 6.8);

        var backCanopy = Geo("camphor-back-v3",
            "M 11.4,31.2 C 8.8,28.2 9.8,20.6 15.8,18.8 C 18.4,12.0 25.8,9.4 32.0,9.8 C 38.2,9.4 45.6,12.0 48.2,18.8 C 54.2,20.6 55.2,28.2 52.6,31.2 C 49.0,37.8 40.0,38.8 32.0,37.2 C 24.0,38.8 15.0,37.8 11.4,31.2 Z");
        context.DrawGeometry(CrownDeepGrad(def), null, backCanopy);

        var trunk = Geo("camphor-trunk-v3",
            "M 25.8,53.8 Q 29.2,47.5 29.3,36.8 L 21.0,29.5 L 23.6,27.5 L 30.8,33.2 L 32.0,27.0 L 33.4,33.2 L 40.6,27.5 L 43.0,29.5 L 34.7,36.8 Q 34.8,47.5 38.2,53.8 Q 32.0,54.6 25.8,53.8 Z");
        context.DrawGeometry(TrunkGrad(def), null, trunk);

        if (detail != DetailLevel.Compact)
        {
            context.DrawGeometry(null, Pen(Alpha(def.TrunkLight, 110), 0.95),
                Geo("camphor-bark-v3", "M 30.4,51.0 Q 30.8,44.0 30.6,37.2 M 33.5,51.2 Q 33.2,45.5 33.4,39.5"));
        }

        // Cohesive sculpted crown mass with soft shaded underside and layered top-left leaf billows
        var mainDome = Geo("camphor-main-v3",
            "M 11.0,27.6 C 10.2,21.6 14.8,17.4 20.6,17.8 C 23.6,11.6 31.2,9.6 37.8,11.4 C 44.0,13.0 47.4,17.6 49.4,19.4 C 53.8,22.2 53.6,29.8 48.2,33.2 C 42.6,36.0 35.6,33.8 31.2,33.6 C 24.5,34.4 12.6,33.6 11.0,27.6 Z");
        context.DrawGeometry(CrownGrad(def), null, mainDome);

        var rightPuff = Geo("camphor-rpuff-v3",
            "M 35.2,25.2 C 36.8,20.0 43.6,18.8 48.6,21.8 C 52.8,24.4 52.6,30.6 47.6,33.0 C 42.2,35.2 35.4,31.2 35.2,25.2 Z");
        context.DrawGeometry(Brush(Alpha(def.Shadow, 115)), null, rightPuff);

        var leftPuff = Geo("camphor-lpuff-v3",
            "M 12.6,26.8 C 12.2,21.4 16.8,18.2 22.4,18.6 C 27.0,19.0 30.2,22.8 29.2,27.4 C 25.4,31.4 14.6,31.4 12.6,26.8 Z");
        var topCrown = Geo("camphor-top-v3",
            "M 19.8,19.0 C 20.4,12.8 26.8,9.8 33.2,10.2 C 39.4,10.8 44.2,14.8 43.6,20.2 C 39.2,23.2 26.2,24.0 19.8,19.0 Z");
        context.DrawGeometry(Brush(Alpha(def.Highlight, 175)), null, leftPuff);
        context.DrawGeometry(CrownSunGrad(def), null, topCrown);

        if (detail != DetailLevel.Compact)
        {
            var sunTop = Geo("camphor-sunt-v3",
                "M 23.2,16.2 C 24.0,12.2 29.0,10.4 34.0,11.2 C 37.6,12.0 39.4,14.4 38.2,17.2 C 34.0,18.8 26.6,18.4 23.2,16.2 Z");
            context.DrawGeometry(Brush(Alpha(def.Accent, 155)), null, sunTop);
        }

        if (detail == DetailLevel.Detailed)
        {
            var fleck = Brush(Alpha(def.Accent, 185));
            context.DrawEllipse(fleck, null, new Point(25.5, 13.8), 1.3, 0.9);
            context.DrawEllipse(fleck, null, new Point(17.5, 22.5), 1.2, 0.85);
            context.DrawEllipse(fleck, null, new Point(34.5, 20.8), 1.1, 0.8);
            context.DrawEllipse(fleck, null, new Point(43.2, 24.5), 1.0, 0.75);
        }
    }

    // 3. Maple: fiery layered palmate autumn foliage sprays on a graceful dark forked trunk
    private static void DrawMaple(DrawingContext context, AccountTreeAvatarDefinition def, DetailLevel detail)
    {
        DrawGroundShadow(context, def, detail, halfWidth: 12.0, contactHalfWidth: 5.0);

        var shadowCanopy = Geo("maple-sh-v2",
            "M 32.5,10.2 L 37.5,19.2 L 47.8,15.0 L 44.2,24.8 L 53.8,27.8 L 44.2,34.5 L 46.8,41.0 L 36.2,38.4 L 32.5,41.6 L 28.2,38.6 L 18.2,41.0 L 20.8,34.6 L 11.2,28.0 L 21.0,24.6 L 17.5,15.2 L 27.6,19.2 Z");
        var mainCanopy = Geo("maple-main-v2",
            "M 32.0,9.0 L 36.8,18.2 L 47.2,13.8 L 43.2,23.8 L 53.2,26.8 L 43.2,33.5 L 45.8,39.8 L 35.4,37.2 L 32.0,40.4 L 28.6,37.2 L 18.2,39.8 L 20.8,33.5 L 10.8,26.8 L 20.8,23.8 L 16.8,13.8 L 27.2,18.2 Z");

        context.DrawGeometry(Brush(Alpha(def.Shadow, 225)), null, shadowCanopy);
        context.DrawGeometry(CrownGrad(def), null, mainCanopy);

        var sunSpray = Geo("maple-sun-v2",
            "M 29.8,12.2 L 33.2,19.2 L 40.8,16.5 L 37.8,24.0 L 44.0,26.2 L 36.2,30.8 L 30.8,34.6 L 25.0,31.2 L 18.2,28.0 L 23.2,24.4 L 20.0,16.8 L 26.8,19.5 Z");
        context.DrawGeometry(CrownSunGrad(def), null, sunSpray);

        if (detail != DetailLevel.Compact)
        {
            var topGlow = Geo("maple-glow-v2",
                "M 27.6,14.2 L 30.4,19.8 L 35.6,17.8 L 33.4,23.4 L 28.2,26.2 L 23.6,23.4 L 21.6,18.0 L 25.6,19.8 Z");
            context.DrawGeometry(Brush(Alpha(def.Accent, 185)), null, topGlow);
            context.DrawGeometry(null, Pen(Alpha(def.Shadow, 130), 1.1),
                Geo("maple-veins-v2", "M 32.0,36.2 V 16.5 M 32.0,31.8 L 20.6,20.0 M 32.0,31.8 L 43.4,20.0 M 31.8,34.2 L 22.4,35.6 M 32.2,34.2 L 41.6,35.6"));
        }

        // Graceful sinuous forked trunk stepping cleanly in front of the lower bough cleft
        var trunk = Geo("maple-trunk-v2",
            "M 28.8,53.8 Q 30.6,47.0 30.4,37.8 L 24.8,32.2 L 26.4,30.8 L 31.4,35.4 L 37.6,30.6 L 39.2,32.0 L 33.6,37.8 Q 33.4,47.0 35.2,53.8 Q 32.0,54.4 28.8,53.8 Z");
        context.DrawGeometry(TrunkGrad(def), null, trunk);

        if (detail == DetailLevel.Detailed)
        {
            var leafBrush = Brush(def.Highlight);
            var leafAccent = Brush(def.Accent);
            context.DrawGeometry(leafBrush, null, Geo("maple-f1-v2", "M 15.0,43.8 L 16.4,45.6 L 14.5,46.6 L 13.4,44.8 Z"));
            context.DrawGeometry(leafAccent, null, Geo("maple-f2-v2", "M 49.0,44.8 L 50.4,46.4 L 48.6,47.5 L 47.4,45.8 Z"));
        }
    }

    // 4. Willow: arched dome crown with layered weeping leaf curtains framing the trunk
    private static void DrawWillow(DrawingContext context, AccountTreeAvatarDefinition def, DetailLevel detail)
    {
        DrawGroundShadow(context, def, detail, halfWidth: 13.0, contactHalfWidth: 5.5);

        if (detail != DetailLevel.Compact)
        {
            var backBrush = Brush(Alpha(def.Shadow, 170));
            context.DrawGeometry(backBrush, null, Geo("willow-b1-v2", "M 22.8,22.0 Q 21.0,33.0 23.4,44.0 Q 25.4,33.0 25.0,22.0 Z"));
            context.DrawGeometry(backBrush, null, Geo("willow-b2-v2", "M 39.0,22.0 Q 38.6,33.0 40.6,44.0 Q 43.0,33.0 41.2,22.0 Z"));
        }

        var trunk = Geo("willow-trunk-v2",
            "M 27.6,53.8 Q 30.8,44.5 29.8,29.5 L 20.4,22.0 L 22.8,19.8 L 31.4,26.0 L 41.2,19.8 L 43.6,22.0 L 34.2,29.5 Q 33.4,44.5 36.4,53.8 Q 32.0,54.5 27.6,53.8 Z");
        context.DrawGeometry(TrunkGrad(def), null, trunk);

        var dome = Geo("willow-dome-v2",
            "M 11.0,26.8 C 10.6,15.5 19.5,9.4 32.0,9.4 C 44.5,9.4 53.4,15.5 53.0,26.8 Q 47.5,24.2 42.5,25.4 Q 37.2,23.2 32.0,24.2 Q 26.8,23.2 21.5,25.4 Q 16.5,24.2 11.0,26.8 Z");
        var domeSun = Geo("willow-dome-sun-v2",
            "M 14.5,21.5 C 16.8,13.5 23.8,10.6 32.0,10.8 C 38.5,11.0 43.2,13.6 45.2,19.2 Q 38.5,17.2 32.0,17.8 Q 23.5,17.2 14.5,21.5 Z");
        context.DrawGeometry(CrownGrad(def), null, dome);
        context.DrawGeometry(CrownSunGrad(def), null, domeSun);

        if (detail == DetailLevel.Compact)
        {
            var mainStrand = CrownGrad(def);
            var deepStrand = CrownDeepGrad(def);
            context.DrawGeometry(mainStrand, null, Geo("willow-c1-v3", "M 11.4,24.5 Q 9.6,35.5 13.0,46.2 Q 15.8,35.5 15.6,24.2 Z"));
            context.DrawGeometry(deepStrand, null, Geo("willow-c2-v3", "M 17.6,22.8 Q 16.4,35.0 19.6,48.0 Q 22.0,35.0 21.4,22.8 Z"));
            context.DrawGeometry(mainStrand, null, Geo("willow-c3-v3", "M 24.8,22.2 Q 24.4,31.5 25.8,41.2 Q 27.6,31.5 27.6,22.2 Z"));
            context.DrawGeometry(deepStrand, null, Geo("willow-c4-v3", "M 42.6,22.8 Q 42.0,35.0 44.4,48.0 Q 47.6,35.0 46.4,22.8 Z"));
            context.DrawGeometry(mainStrand, null, Geo("willow-c5-v3", "M 48.4,24.2 Q 48.2,35.5 51.0,46.2 Q 54.4,35.5 52.6,24.5 Z"));
            return;
        }

        // Tapered sculpted weeping willow curtains with clear negative space around trunk
        context.DrawGeometry(CrownSunGrad(def), null,
            Geo("willow-d1", "M 11.4,24.8 Q 9.6,35.5 12.8,46.2 Q 15.2,35.5 15.0,24.2 Z"));
        context.DrawGeometry(CrownGrad(def), null,
            Geo("willow-d2", "M 17.2,22.6 Q 15.8,35.5 19.2,48.6 Q 21.8,35.5 21.0,22.4 Z"));
        context.DrawGeometry(CrownDeepGrad(def), null,
            Geo("willow-d3", "M 24.6,22.2 Q 24.0,31.5 25.4,41.5 Q 27.2,31.5 27.2,22.2 Z"));
        context.DrawGeometry(CrownDeepGrad(def), null,
            Geo("willow-d4", "M 36.8,22.2 Q 36.8,31.5 38.6,41.5 Q 40.0,31.5 39.4,22.2 Z"));
        context.DrawGeometry(CrownGrad(def), null,
            Geo("willow-d5", "M 43.0,22.4 Q 42.2,35.5 44.8,48.6 Q 48.2,35.5 46.8,22.6 Z"));
        context.DrawGeometry(CrownSunGrad(def), null,
            Geo("willow-d6", "M 49.0,24.2 Q 48.8,35.5 51.2,46.2 Q 54.4,35.5 52.6,24.8 Z"));

        if (detail == DetailLevel.Detailed)
        {
            var silkyPen = Pen(Alpha(def.Accent, 180), 0.9);
            context.DrawGeometry(null, silkyPen, Geo("willow-silk-v2",
                "M 13.0,25.5 Q 11.6,35.0 13.0,44.5 M 18.8,23.8 Q 17.8,35.5 19.2,46.8 M 45.0,23.8 Q 46.0,35.5 44.8,46.8 M 51.0,25.5 Q 52.4,35.0 51.0,44.5"));
        }
    }

    // 5. Ginkgo: iconic golden bilobed fan silhouette with deep top cleft and dichotomous ribs
    private static void DrawGinkgo(DrawingContext context, AccountTreeAvatarDefinition def, DetailLevel detail)
    {
        DrawGroundShadow(context, def, detail, halfWidth: 12.0, contactHalfWidth: 4.8);

        var backFan = Geo("ginkgo-back-v3",
            "M 32.0,40.4 L 12.2,27.2 Q 10.6,17.2 20.0,13.0 Q 27.0,10.5 32.0,18.2 Q 37.0,10.5 44.0,13.0 Q 53.4,17.2 51.8,27.2 Z");
        context.DrawGeometry(CrownDeepGrad(def), null, backFan);

        var mainFan = Geo("ginkgo-main-v3",
            "M 32.0,39.2 L 10.6,25.6 Q 9.4,16.2 17.6,12.0 Q 22.8,9.8 27.0,11.8 Q 30.2,13.4 32.0,17.4 Q 33.8,13.4 37.0,11.8 Q 41.2,9.8 46.4,12.0 Q 54.6,16.2 53.4,25.6 Z");
        context.DrawGeometry(CrownGrad(def), null, mainFan);

        // Soft curved sunlit upper-left fan highlights blended organically along the lobes
        var leftGlow = Geo("ginkgo-lglow-v3",
            "M 11.4,24.8 Q 10.8,16.6 18.2,12.6 Q 23.4,10.4 27.8,13.2 Q 30.4,15.2 31.2,20.0 Q 25.8,27.2 11.4,24.8 Z");
        var rightGlow = Geo("ginkgo-rglow-v3",
            "M 33.2,19.4 Q 34.8,14.2 38.2,12.4 Q 43.2,10.4 47.4,13.2 Q 52.2,16.6 51.8,23.6 Q 41.2,25.4 33.2,19.4 Z");
        context.DrawGeometry(Brush(Alpha(def.Highlight, 170)), null, leftGlow);
        context.DrawGeometry(Brush(Alpha(def.Highlight, 120)), null, rightGlow);

        if (detail != DetailLevel.Compact)
        {
            var ribPen = Pen(Alpha(def.Shadow, 145), 1.15);
            context.DrawGeometry(null, ribPen, Geo("ginkgo-ribs-v2",
                "M 32.0,37.2 L 17.8,18.6 M 32.0,37.2 L 24.4,15.5 M 32.0,37.2 L 39.6,15.5 M 32.0,37.2 L 46.2,18.6"));
        }

        var trunk = Geo("ginkgo-trunk-v2",
            "M 28.8,53.8 Q 30.4,47.0 30.4,37.8 L 27.8,32.5 L 29.8,31.4 L 32.0,35.6 L 34.2,31.4 L 36.2,32.5 L 33.6,37.8 Q 33.6,47.0 35.2,53.8 Q 32.0,54.4 28.8,53.8 Z");
        context.DrawGeometry(TrunkGrad(def), null, trunk);

        if (detail == DetailLevel.Detailed)
        {
            context.DrawGeometry(null, Pen(Alpha(def.Accent, 210), 1.05),
                Geo("ginkgo-rim-v2", "M 12.0,22.8 Q 13.0,14.5 21.2,11.8 Q 27.2,10.6 31.2,16.5"));
            context.DrawGeometry(Brush(def.Highlight), null,
                Geo("ginkgo-f1-v2", "M 16.0,45.2 L 13.8,43.0 Q 15.6,41.6 17.4,42.8 Z"));
            context.DrawGeometry(Brush(def.Primary), null,
                Geo("ginkgo-f2-v2", "M 48.0,46.2 L 46.0,44.0 Q 47.8,42.8 49.4,43.8 Z"));
        }
    }

    // 6. Cypress: tall slender notched architectural flame spire with vertical foliage shading
    private static void DrawCypress(DrawingContext context, AccountTreeAvatarDefinition def, DetailLevel detail)
    {
        DrawGroundShadow(context, def, detail, halfWidth: 9.2, contactHalfWidth: 4.2);

        var trunk = Geo("cypress-trunk-v2",
            "M 29.5,53.8 L 30.5,45.2 H 33.5 L 34.5,53.8 Q 32.0,54.4 29.5,53.8 Z");
        context.DrawGeometry(TrunkGrad(def), null, trunk);

        var spire = detail == DetailLevel.Compact
            ? Geo("cypress-c-v2",
                "M 32.0,8.5 C 36.2,13.6 39.4,21.5 40.8,29.5 C 42.0,37.2 41.2,44.2 36.5,47.6 H 27.5 C 22.8,44.2 22.0,37.2 23.2,29.5 C 24.6,21.5 27.8,13.6 32.0,8.5 Z")
            : Geo("cypress-d-v2",
                "M 32.0,8.4 L 35.6,14.8 L 34.6,15.5 L 38.6,22.8 L 37.4,23.6 L 41.0,31.6 L 39.8,32.5 L 41.8,39.5 Q 41.0,45.2 36.4,47.6 H 27.6 Q 23.0,45.2 22.2,39.5 L 24.2,32.5 L 23.0,31.6 L 26.6,23.6 L 25.4,22.8 L 29.4,15.5 L 28.4,14.8 Z");

        context.DrawGeometry(CrownGrad(def), null, spire);

        var rightShade = Geo("cypress-shade-v3",
            "M 32.6,10.0 C 36.2,15.0 39.2,22.5 40.4,30.2 C 41.5,37.2 40.6,43.8 36.4,47.2 Q 33.6,47.6 31.8,47.0 Q 34.4,37.2 33.4,27.5 Q 32.6,18.2 32.6,10.0 Z");
        context.DrawGeometry(Brush(Alpha(def.Shadow, 150)), null, rightShade);

        var leftSunPlume = Geo("cypress-sun-v3",
            "M 31.4,10.4 C 28.0,15.2 25.4,22.2 24.4,29.8 C 23.4,36.2 24.4,42.4 28.2,46.2 Q 30.8,45.2 31.6,42.2 Q 29.8,33.5 31.2,24.0 Q 32.0,16.5 31.4,10.4 Z");
        context.DrawGeometry(Brush(Alpha(def.Highlight, 165)), null, leftSunPlume);

        if (detail != DetailLevel.Compact)
        {
            context.DrawGeometry(Brush(Alpha(def.Accent, 140)), null,
                Geo("cypress-p1-v3", "M 31.0,12.5 C 28.8,16.8 27.2,22.0 26.6,27.0 Q 29.0,25.2 31.2,26.4 Q 30.6,19.4 31.0,12.5 Z"));
            context.DrawGeometry(Brush(Alpha(def.Highlight, 155)), null,
                Geo("cypress-p2-v3", "M 30.2,28.4 C 27.2,31.8 26.0,37.0 26.5,42.0 Q 28.8,40.4 30.8,41.2 Q 29.8,34.8 30.2,28.4 Z"));
        }

        if (detail == DetailLevel.Detailed)
        {
            context.DrawGeometry(null, Pen(Alpha(def.Accent, 185), 0.95),
                Geo("cypress-tuft-v2", "M 28.6,16.0 L 31.6,10.6 M 25.6,25.2 L 29.8,18.4 M 24.2,35.8 L 28.8,28.8"));
        }
    }

    // 7. Sakura: sculptural S-curved trunk with billowing blossom clouds and drifting petals
    private static void DrawSakura(DrawingContext context, AccountTreeAvatarDefinition def, DetailLevel detail)
    {
        DrawGroundShadow(context, def, detail, halfWidth: 12.5, contactHalfWidth: 5.0);

        var backCloud = Geo("sakura-back-v2",
            "M 11.8,29.2 C 9.8,25.0 13.0,19.2 19.2,18.6 C 21.8,12.4 30.5,9.5 37.8,12.8 C 44.5,14.5 52.8,19.8 52.5,27.5 C 51.8,33.0 45.2,35.6 38.8,34.2 C 33.2,32.5 28.2,32.2 22.8,34.4 C 16.5,35.2 13.0,32.6 11.8,29.2 Z");
        context.DrawGeometry(CrownDeepGrad(def), null, backCloud);

        var trunk = Geo("sakura-trunk-v2",
            "M 27.6,53.8 Q 31.2,46.0 29.4,38.4 Q 27.8,33.6 20.5,27.6 L 23.2,25.4 Q 29.5,30.2 32.0,33.4 Q 35.4,28.6 42.6,24.6 L 44.8,26.8 Q 36.2,33.4 34.4,38.6 Q 33.4,46.0 35.4,53.8 Q 31.5,54.5 27.6,53.8 Z");
        context.DrawGeometry(TrunkGrad(def), null, trunk);

        var rightCloud = Geo("sakura-rc-v3",
            "M 34.4,23.2 C 36.0,17.8 43.2,16.4 48.2,19.8 C 53.6,22.6 53.8,29.6 48.4,32.6 C 43.2,34.8 36.6,32.4 34.4,27.8 Z");
        var leftCloud = Geo("sakura-lc-v3",
            "M 10.6,25.2 C 10.2,19.2 15.2,15.2 21.8,15.8 C 25.2,10.2 33.8,9.2 39.2,13.4 C 42.8,16.4 42.2,22.6 37.8,26.0 C 32.8,29.4 24.2,30.8 17.4,30.2 C 13.0,29.6 10.8,27.6 10.6,25.2 Z");
        var sunCrest = Geo("sakura-crest-v3",
            "M 19.6,17.4 C 21.8,11.6 29.0,9.8 34.8,12.0 C 38.4,13.6 39.8,17.0 37.8,20.0 C 32.6,22.2 24.4,21.2 19.6,17.4 Z");

        context.DrawGeometry(CrownGrad(def), null, rightCloud);
        context.DrawGeometry(CrownGrad(def), null, leftCloud);
        context.DrawGeometry(Brush(Alpha(def.Accent, 165)), null, sunCrest);

        if (detail != DetailLevel.Compact)
        {
            DrawBlossom(context, def.Highlight, def.Accent, def.Shadow, def.Accent, 22.8, 17.0, 3.0, detail);
            DrawBlossom(context, def.Highlight, def.Accent, def.Shadow, def.Accent, 35.0, 15.8, 2.7, detail);
            DrawBlossom(context, def.Highlight, def.Accent, def.Shadow, def.Accent, 45.6, 23.2, 2.8, detail);
            DrawBlossom(context, def.Primary, def.Highlight, def.Shadow, def.Accent, 16.0, 25.0, 2.6, detail);
        }

        if (detail == DetailLevel.Detailed)
        {
            var petalHi = Brush(def.Highlight);
            var petalSoft = Brush(def.Accent);
            context.DrawEllipse(petalHi, null, new Point(14.8, 39.2), 1.9, 1.15);
            context.DrawEllipse(petalSoft, null, new Point(48.8, 36.8), 1.9, 1.15);
            context.DrawEllipse(petalHi, null, new Point(43.2, 43.8), 1.6, 1.0);
        }
    }

    // 8. Bamboo: slender jointed cylindrical culms with layered lanceolate leaf fans
    private static void DrawBamboo(DrawingContext context, AccountTreeAvatarDefinition def, DetailLevel detail)
    {
        DrawGroundShadow(context, def, detail, halfWidth: 11.8, contactHalfWidth: 5.5);

        if (detail != DetailLevel.Compact)
        {
            var mistCulm = Geo("bamboo-mist-v2", "M 30.8,14.5 Q 32.0,34.0 31.2,53.6 H 33.4 Q 34.0,34.0 32.8,14.5 Z");
            context.DrawGeometry(Brush(Alpha(def.Primary, 105)), null, mistCulm);
            context.DrawGeometry(Brush(Alpha(def.Primary, 95)), null,
                Geo("bamboo-mleaf-v2", "M 32.2,15.5 Q 38.5,11.0 43.5,13.0 Q 38.0,17.2 32.2,16.4 Z"));
        }

        var leftCulm = detail == DetailLevel.Compact
            ? Geo("bamboo-c1-c3", "M 24.5,11.5 H 28.9 V 53.8 H 24.5 Z")
            : Geo("bamboo-c1-v3", "M 24.8,11.5 Q 25.6,32.5 24.8,53.8 H 28.8 Q 29.4,32.5 28.4,11.5 Z");
        var rightCulm = detail == DetailLevel.Compact
            ? Geo("bamboo-c2-c3", "M 35.3,18.2 H 39.3 V 53.8 H 35.3 Z")
            : Geo("bamboo-c2-v3", "M 35.6,18.2 Q 36.4,36.0 35.4,53.8 H 39.0 Q 39.8,36.0 38.8,18.2 Z");
        var culmBrush = detail == DetailLevel.Compact ? Brush(def.Trunk) : TrunkGrad(def);
        context.DrawGeometry(culmBrush, null, leftCulm);
        context.DrawGeometry(culmBrush, null, rightCulm);

        var nodeBrush = Brush(def.Accent);
        var nodeLip = Brush(Alpha(def.TrunkLight, 175));
        foreach (var y in new[] { 19.5, 30.2, 41.2, 50.2 })
        {
            context.FillRectangle(nodeBrush, new Rect(24.1, y, 5.4, 1.7));
            if (detail == DetailLevel.Detailed)
            {
                context.FillRectangle(nodeLip, new Rect(24.3, y - 0.7, 4.9, 0.65));
                context.FillRectangle(Brush(Alpha(def.Accent, 75)), new Rect(25.0, y + 1.7, 3.6, 1.3));
            }
        }
        foreach (var y in new[] { 25.5, 35.8, 45.8 })
        {
            context.FillRectangle(nodeBrush, new Rect(34.9, y, 5.0, 1.65));
            if (detail == DetailLevel.Detailed)
            {
                context.FillRectangle(nodeLip, new Rect(35.1, y - 0.7, 4.5, 0.65));
                context.FillRectangle(Brush(Alpha(def.Accent, 75)), new Rect(35.6, y + 1.65, 3.3, 1.2));
            }
        }

        if (detail != DetailLevel.Compact)
        {
            context.DrawGeometry(null, Pen(def.Accent, 1.2), Geo("bamboo-twigs-v2",
                "M 25.2,20.0 L 18.8,17.5 M 25.2,30.6 L 19.4,29.8 M 28.4,12.8 L 33.8,11.2 M 38.8,25.8 L 44.8,22.8 M 38.8,36.2 L 44.2,35.6"));
        }

        var leafDeep = CrownDeepGrad(def);
        var leafMain = CrownGrad(def);
        var leafSun = detail == DetailLevel.Compact ? CrownGrad(def) : CrownSunGrad(def);

        // Left fan sprays
        context.DrawGeometry(leafDeep, null, Geo("bamboo-l1d-v2", "M 24.8,20.5 Q 15.2,20.0 10.6,24.8 Q 17.5,24.8 24.8,21.4 Z"));
        context.DrawGeometry(leafMain, null, Geo("bamboo-l1m-v2", "M 24.8,19.8 Q 14.5,14.8 10.4,18.8 Q 16.8,21.8 24.8,20.6 Z"));
        context.DrawGeometry(leafSun, null, Geo("bamboo-l1s-v2", "M 24.8,19.4 Q 17.2,10.6 13.0,10.4 Q 16.8,16.0 24.8,20.0 Z"));
        context.DrawGeometry(leafMain, null, Geo("bamboo-l2m-v2", "M 24.8,30.8 Q 15.6,29.0 11.8,33.8 Q 18.5,35.0 24.8,31.6 Z"));
        if (detail != DetailLevel.Compact)
            context.DrawGeometry(leafSun, null, Geo("bamboo-l2s-v2", "M 24.8,30.4 Q 17.5,25.6 14.0,26.8 Q 18.2,29.6 24.8,31.0 Z"));

        // Top and right fan sprays
        context.DrawGeometry(leafSun, null, Geo("bamboo-t1s-v2", "M 28.6,12.2 Q 36.2,8.8 41.8,11.6 Q 35.6,15.2 28.6,13.2 Z"));
        context.DrawGeometry(leafDeep, null, Geo("bamboo-r1d-v2", "M 38.8,26.4 Q 48.2,25.5 52.8,30.0 Q 45.8,30.2 38.8,27.2 Z"));
        context.DrawGeometry(leafMain, null, Geo("bamboo-r1m-v2", "M 38.8,25.8 Q 48.8,20.2 53.6,24.2 Q 46.8,28.0 38.8,26.6 Z"));
        context.DrawGeometry(leafSun, null, Geo("bamboo-r1s-v2", "M 38.8,25.4 Q 46.2,16.2 50.6,15.2 Q 47.4,21.2 38.8,26.0 Z"));
        context.DrawGeometry(leafMain, null, Geo("bamboo-r2m-v2", "M 38.8,36.2 Q 47.6,34.5 51.6,39.2 Q 45.4,40.2 38.8,37.0 Z"));
    }

    // 9. Palm: S-curved ringed trunk, coconut cluster, and radiating pinnate fronds
    private static void DrawPalm(DrawingContext context, AccountTreeAvatarDefinition def, DetailLevel detail)
    {
        DrawGroundShadow(context, def, detail, halfWidth: 11.5, contactHalfWidth: 4.8);

        var trunk = Geo("palm-trunk-v2",
            "M 27.0,53.8 Q 26.8,39.0 31.2,24.5 L 34.8,25.2 Q 32.0,39.0 33.4,53.8 Q 30.2,54.4 27.0,53.8 Z");
        context.DrawGeometry(TrunkGrad(def), null, trunk);

        if (detail != DetailLevel.Compact)
        {
            context.DrawGeometry(null, Pen(Alpha(def.TrunkLight, 145), 1.05), Geo("palm-bark-v2",
                "M 28.2,48.0 Q 30.2,47.0 32.4,48.0 M 28.4,42.5 Q 30.4,41.5 32.4,42.5 M 29.0,37.0 Q 30.8,36.0 32.6,37.0 M 29.8,31.5 Q 31.4,30.6 33.2,31.5"));
        }

        // Shaded back drooping fronds
        context.DrawGeometry(CrownDeepGrad(def), null,
            Geo("palm-b1-v2", "M 32.8,25.2 Q 19.2,26.2 11.2,34.4 Q 16.5,31.6 19.2,32.2 Q 22.8,29.5 25.8,30.2 Q 29.5,27.4 32.8,26.0 Z"));
        context.DrawGeometry(CrownDeepGrad(def), null,
            Geo("palm-b2-v2", "M 33.4,25.2 Q 46.2,27.0 52.0,35.6 Q 47.0,32.4 44.2,32.8 Q 40.8,30.0 38.0,30.5 Q 35.5,27.6 33.4,26.0 Z"));

        // Front lush radiating fronds (feathered pinnate edges at Standard/Detailed)
        if (detail == DetailLevel.Compact)
        {
            context.DrawGeometry(CrownDeepGrad(def), null, Geo("palm-c1-v3", "M 33.0,24.5 Q 20.5,14.0 10.6,17.2 Q 18.0,22.8 33.0,25.2 Z"));
            context.DrawGeometry(CrownGrad(def), null, Geo("palm-c2-v3", "M 33.0,24.5 Q 23.5,9.5 14.5,10.5 Q 22.0,16.5 33.0,24.8 Z"));
            context.DrawGeometry(CrownGrad(def), null, Geo("palm-c3-v3", "M 33.5,24.5 Q 42.5,9.5 51.5,11.5 Q 44.0,17.0 33.5,24.8 Z"));
            context.DrawGeometry(CrownDeepGrad(def), null, Geo("palm-c4-v3", "M 33.5,24.5 Q 45.8,15.5 54.0,21.5 Q 45.0,24.5 33.5,25.2 Z"));
        }
        else
        {
            context.DrawGeometry(CrownGrad(def), null,
                Geo("palm-f1-v2", "M 32.8,24.6 Q 20.2,14.2 10.4,17.6 L 15.2,19.4 L 16.5,21.4 L 20.4,20.8 L 22.2,22.8 L 26.2,22.2 L 28.0,24.0 L 32.8,25.2 Z"));
            context.DrawGeometry(CrownSunGrad(def), null,
                Geo("palm-f2-v2", "M 32.8,24.4 Q 23.8,9.4 14.6,10.4 L 18.6,13.6 L 18.6,15.6 L 22.4,16.6 L 23.0,18.6 L 26.8,19.6 L 32.8,24.8 Z"));
            context.DrawGeometry(CrownSunGrad(def), null,
                Geo("palm-f3-v2", "M 33.4,24.4 Q 42.2,9.5 51.2,11.5 L 47.4,14.2 L 47.2,16.2 L 43.4,17.2 L 42.8,19.0 L 39.0,19.8 L 33.4,24.8 Z"));
            context.DrawGeometry(CrownGrad(def), null,
                Geo("palm-f4-v2", "M 33.4,24.6 Q 45.8,15.6 54.0,21.6 L 49.4,22.4 L 47.8,24.2 L 44.2,23.2 L 42.4,24.8 L 38.4,23.8 L 33.4,25.2 Z"));
            context.DrawGeometry(CrownSunGrad(def), null,
                Geo("palm-f5-v3", "M 33.0,24.2 Q 31.8,14.8 25.8,9.6 Q 32.6,12.6 33.5,24.6 Z"));
        }

        if (detail == DetailLevel.Detailed)
        {
            context.DrawGeometry(null, Pen(Alpha(def.Highlight, 165), 0.9), Geo("palm-spines-v2",
                "M 32.8,24.6 Q 22.5,16.2 12.8,17.4 M 32.8,24.4 Q 25.0,12.2 16.6,11.2 M 33.4,24.4 Q 41.2,12.4 49.0,12.2 M 33.4,24.6 Q 43.5,17.8 51.8,21.2"));
        }

        // Coconut trio
        var nutDark = Brush(Darken(def.Accent, 0.78));
        var nutMain = Brush(def.Accent);
        var nutHi = Brush(Alpha(def.BackdropTop, 200));
        context.DrawEllipse(nutDark, null, new Point(33.0, 27.6), 2.1, 2.0);
        context.DrawEllipse(nutMain, null, new Point(31.1, 26.2), 2.2, 2.1);
        context.DrawEllipse(nutMain, null, new Point(34.9, 26.3), 2.1, 2.0);
        if (detail == DetailLevel.Detailed)
        {
            context.DrawEllipse(nutHi, null, new Point(30.4, 25.5), 0.65, 0.65);
            context.DrawEllipse(nutHi, null, new Point(34.2, 25.6), 0.60, 0.60);
        }
    }

    // 10. Plum: calligraphic tapered ink boughs with open negative space and 5-petal crimson blossoms
    private static void DrawPlum(DrawingContext context, AccountTreeAvatarDefinition def, DetailLevel detail)
    {
        DrawGroundShadow(context, def, detail, halfWidth: 11.2, contactHalfWidth: 4.8);

        var limbs = Geo("plum-limbs-v2",
            "M 27.6,53.8 Q 29.4,47.0 28.8,40.4 L 15.8,25.8 L 17.4,24.2 L 22.8,30.2 L 24.2,15.5 L 26.2,15.6 L 25.2,31.2 L 30.2,36.8 L 36.6,29.0 L 35.6,15.2 L 37.5,15.2 L 39.0,27.0 L 46.8,19.2 L 48.6,20.8 L 40.6,28.8 L 49.4,31.8 L 48.6,33.6 L 38.8,30.8 L 32.4,39.8 Q 32.0,47.0 34.0,53.8 Q 30.8,54.4 27.6,53.8 Z");
        context.DrawGeometry(TrunkGrad(def), null, limbs);

        if (detail != DetailLevel.Compact)
        {
            context.DrawGeometry(null, Pen(Alpha(def.TrunkLight, 115), 0.85),
                Geo("plum-bark-v2", "M 29.2,51.2 Q 30.2,45.5 30.0,40.4 L 44.2,23.2"));
            context.DrawGeometry(null, Pen(def.Trunk, 1.5),
                Geo("plum-twigs-v2", "M 18.6,27.2 L 12.2,30.4 M 41.2,23.8 L 43.2,13.6"));
        }

        // Open-spaced crimson plum blossoms with golden stamens
        DrawPlumFlower(context, def, 15.4, 24.0, 4.5, detail);
        DrawPlumFlower(context, def, 25.2, 14.8, 4.3, detail);
        DrawPlumFlower(context, def, 36.6, 14.4, 4.0, detail);
        DrawPlumFlower(context, def, 47.8, 19.0, 4.7, detail);
        DrawPlumFlower(context, def, 49.4, 32.6, 4.0, detail);
        DrawPlumFlower(context, def, 22.4, 32.4, 3.6, detail);
        DrawPlumFlower(context, def, 38.2, 26.4, 3.5, detail);

        // Deep-crimson buds at twig extremities
        var budBrush = Brush(def.Shadow);
        context.DrawEllipse(budBrush, null, new Point(12.0, 30.4), 1.8, 1.8);
        context.DrawEllipse(budBrush, null, new Point(43.2, 13.4), 1.7, 1.7);
        if (detail == DetailLevel.Detailed)
        {
            context.DrawEllipse(Brush(def.Primary), null, new Point(19.2, 43.2), 1.15, 0.85);
            context.DrawEllipse(Brush(def.Highlight), null, new Point(43.5, 44.6), 1.15, 0.85);
        }
    }

    private static void DrawPlumFlower(
        DrawingContext context,
        AccountTreeAvatarDefinition def,
        double x,
        double y,
        double r,
        DetailLevel detail) =>
        DrawBlossom(context, def.Primary, def.Highlight, def.Shadow, def.Accent, x, y, r, detail);

    // 11. Birch: tall slender twin silver-white trunks with lenticels and airy chartreuse crown
    private static void DrawBirch(DrawingContext context, AccountTreeAvatarDefinition def, DetailLevel detail)
    {
        DrawGroundShadow(context, def, detail, halfWidth: 11.2, contactHalfWidth: 5.2);

        var backCrown = Geo("birch-back-v2",
            "M 16.5,24.8 C 14.8,19.2 18.8,14.0 24.4,13.6 C 26.6,9.2 35.6,8.8 39.2,13.2 C 44.8,14.2 48.8,19.4 47.2,25.2 C 45.2,30.2 38.5,32.2 32.0,31.2 C 25.5,32.2 18.5,30.2 16.5,24.8 Z");
        context.DrawGeometry(CrownDeepGrad(def), null, backCrown);

        // Twin pearl-white birch trunks (tall upright main + leaning slender companion)
        var mainTrunk = Geo("birch-t1-v2",
            "M 27.6,53.8 L 28.8,31.0 L 24.8,24.4 L 26.4,23.4 L 30.2,29.0 L 34.4,23.4 L 36.0,24.4 L 32.0,31.0 L 32.8,53.8 Z");
        var twinTrunk = Geo("birch-t2-v2",
            "M 34.8,53.8 L 35.6,34.5 L 39.6,27.0 L 41.0,27.8 L 37.6,35.0 L 38.2,53.8 Z");

        var barkOutline = Pen(def.Accent, detail == DetailLevel.Compact ? 1.15 : 1.0);
        context.DrawGeometry(TrunkGrad(def), barkOutline, twinTrunk);
        context.DrawGeometry(TrunkGrad(def), barkOutline, mainTrunk);

        // Root collars & horizontal dark lenticel bands
        var lenticel = Brush(def.Accent);
        context.FillRectangle(lenticel, new Rect(28.0, 52.0, 4.4, 1.8));
        context.FillRectangle(lenticel, new Rect(35.0, 52.0, 3.0, 1.8));

        context.FillRectangle(lenticel, new Rect(28.9, 36.2, 2.7, 1.15));
        context.FillRectangle(lenticel, new Rect(29.8, 41.2, 2.6, 1.15));
        context.FillRectangle(lenticel, new Rect(28.3, 46.2, 2.8, 1.15));
        context.FillRectangle(lenticel, new Rect(35.8, 39.2, 2.1, 1.05));
        context.FillRectangle(lenticel, new Rect(35.3, 45.2, 2.2, 1.05));

        // Airy, tall, vertical-oval sunlit leaf clusters leaving subtle bark peeks
        var leftPuff = Geo("birch-l-v3",
            "M 14.5,24.6 C 14.2,19.4 18.4,16.0 23.2,16.8 C 27.0,17.5 29.0,22.2 26.8,26.6 C 23.8,29.8 15.8,29.2 14.5,24.6 Z");
        var rightPuff = Geo("birch-r-v3",
            "M 35.8,24.0 C 36.4,18.8 41.4,16.0 46.0,17.8 C 49.6,19.5 50.2,25.2 46.8,28.4 C 43.2,30.8 36.4,28.6 35.8,24.0 Z");
        var topLoft = Geo("birch-top-v3",
            "M 21.8,17.4 C 22.4,11.0 27.6,8.4 32.8,8.8 C 38.0,9.2 42.4,13.2 41.2,19.0 C 38.2,22.6 25.2,22.8 21.8,17.4 Z");

        context.DrawGeometry(CrownGrad(def), null, rightPuff);
        context.DrawGeometry(CrownGrad(def), null, leftPuff);
        context.DrawGeometry(Brush(Alpha(def.Highlight, 210)), null, topLoft);

        if (detail == DetailLevel.Detailed)
        {
            var fleck = Brush(Alpha(def.Highlight, 215));
            context.DrawEllipse(fleck, null, new Point(26.2, 12.6), 1.3, 0.9);
            context.DrawEllipse(fleck, null, new Point(19.2, 21.4), 1.15, 0.85);
            context.DrawEllipse(fleck, null, new Point(36.2, 15.2), 1.2, 0.85);
            context.DrawEllipse(fleck, null, new Point(44.2, 22.0), 1.1, 0.8);
        }
    }

    // 12. Baobab: massive fluted bottle trunk with upturned crown limbs and flat savanna canopy pads
    private static void DrawBaobab(DrawingContext context, AccountTreeAvatarDefinition def, DetailLevel detail)
    {
        DrawGroundShadow(context, def, detail, halfWidth: 14.5, contactHalfWidth: 9.5);

        var trunk = Geo("baobab-trunk-v2",
            "M 19.6,53.8 Q 24.4,43.0 24.4,29.5 Q 24.2,26.0 17.6,21.4 L 21.2,19.8 Q 27.0,24.2 29.4,25.2 L 31.8,19.0 L 34.6,25.2 Q 37.0,24.2 42.8,19.8 L 46.4,21.4 Q 39.8,26.0 39.6,29.5 Q 39.6,43.0 44.4,53.8 Q 37.2,54.6 32.0,53.4 Q 26.8,54.6 19.6,53.8 Z");
        context.DrawGeometry(TrunkGrad(def), null, trunk);

        if (detail != DetailLevel.Compact)
        {
            context.DrawGeometry(null, Pen(Alpha(def.Accent, 125), 1.05), Geo("baobab-flute-v3",
                "M 27.4,52.2 Q 28.8,41.5 28.4,30.2 M 35.8,52.2 Q 35.2,41.5 35.2,30.2 M 23.2,52.4 Q 25.4,46.0 25.8,39.5"));
            context.DrawGeometry(Brush(Alpha(def.TrunkLight, 85)), null, Geo("baobab-sunhip-v3",
                "M 23.2,51.2 Q 26.0,41.5 25.8,30.2 L 28.2,30.4 Q 28.4,41.5 26.2,51.4 Z"));
        }

        // Flat-topped savanna umbrella canopy pads with crisp shadowed flat undersides
        var underPad = Geo("baobab-under-v2",
            "M 10.6,22.2 Q 10.2,19.2 16.5,19.0 H 47.5 Q 53.8,19.2 53.4,22.2 Z");
        var mainPad = Geo("baobab-main-v2",
            "M 10.5,21.0 C 9.5,14.8 16.5,13.6 22.0,13.8 C 25.5,9.6 38.5,9.6 42.0,13.8 C 47.5,13.6 54.5,14.8 53.5,21.0 Z");
        var leftPad = Geo("baobab-lpad-v3",
            "M 12.2,19.0 C 12.0,15.0 17.5,14.2 23.4,14.6 C 24.8,16.4 24.0,18.4 21.0,18.8 Z");
        var topPad = Geo("baobab-tpad-v3",
            "M 22.6,15.4 C 23.6,10.8 28.0,10.0 32.0,10.2 C 36.0,10.0 40.4,10.8 41.4,15.4 Z");

        context.DrawGeometry(Brush(def.Shadow), null, underPad);
        context.DrawGeometry(CrownGrad(def), null, mainPad);
        context.DrawGeometry(Brush(Alpha(def.Highlight, 165)), null, leftPad);
        context.DrawGeometry(Brush(Alpha(def.Highlight, 185)), null, topPad);

        if (detail == DetailLevel.Detailed)
        {
            var fleck = Brush(Alpha(def.Highlight, 190));
            context.DrawEllipse(fleck, null, new Point(28.5, 11.8), 1.4, 0.75);
            context.DrawEllipse(fleck, null, new Point(16.8, 16.0), 1.2, 0.7);
            context.DrawEllipse(fleck, null, new Point(44.2, 16.4), 1.1, 0.65);
        }
    }
}
