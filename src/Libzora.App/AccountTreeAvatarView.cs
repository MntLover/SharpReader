using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Libzora;

/// <summary>
/// Renders one of the 12 original code-drawn tree species avatars inside a
/// centered 64x64 logical coordinate space so silhouettes stay crisp and aligned
/// from 16px to 64px.
/// </summary>
public sealed class AccountTreeAvatarView : Control
{
    public static readonly StyledProperty<string?> AvatarIdProperty =
        AvaloniaProperty.Register<AccountTreeAvatarView, string?>(nameof(AvatarId));

    private static readonly ConcurrentDictionary<string, Geometry> GeometryCache = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<Color, ImmutableSolidColorBrush> BrushCache = new();
    private static readonly ConcurrentDictionary<(Color Color, double Thickness), ImmutablePen> PenCache = new();

    static AccountTreeAvatarView()
    {
        AffectsRender<AccountTreeAvatarView>(AvatarIdProperty);
    }

    public string? AvatarId
    {
        get => GetValue(AvatarIdProperty);
        set => SetValue(AvatarIdProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
        if (!AccountAvatarCatalog.TryGet(AvatarId, out var def)) return;

        var side = Math.Min(Bounds.Width, Bounds.Height);
        var offsetX = (Bounds.Width - side) * 0.5;
        var offsetY = (Bounds.Height - side) * 0.5;
        var scale = side / 64.0;

        context.FillRectangle(Brush(def.Backdrop), new Rect(offsetX, offsetY, side, side));

        var transform = Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offsetX, offsetY);
        using (context.PushTransform(transform))
        {
            DrawGround(context, def);
            switch (def.Id)
            {
                case "pine": DrawPine(context, def); break;
                case "camphor": DrawCamphor(context, def); break;
                case "maple": DrawMaple(context, def); break;
                case "willow": DrawWillow(context, def); break;
                case "ginkgo": DrawGinkgo(context, def); break;
                case "cypress": DrawCypress(context, def); break;
                case "sakura": DrawSakura(context, def); break;
                case "bamboo": DrawBamboo(context, def); break;
                case "palm": DrawPalm(context, def); break;
                case "plum": DrawPlum(context, def); break;
                case "birch": DrawBirch(context, def); break;
                case "baobab": DrawBaobab(context, def); break;
            }
        }
    }

    private static void DrawGround(DrawingContext context, AccountTreeAvatarDefinition def)
    {
        var baseColor = def.Id == "birch" ? def.Accent : def.Trunk;
        var groundColor = Color.FromArgb(72, baseColor.R, baseColor.G, baseColor.B);
        context.DrawGeometry(null, Pen(groundColor, 2.0), Geo("ground", "M 20,54 Q 32,52.2 44,54"));
    }

    // 1. Pine: tiered triangular evergreen spire
    private static void DrawPine(DrawingContext context, AccountTreeAvatarDefinition def)
    {
        var trunk = Geo("pine-trunk", "M 29.8,42 H 34.2 L 35.2,53.5 H 28.8 Z");
        var bot = Geo("pine-bot", "M 32,27 L 53,45.5 Q 42.5,43.8 32,44.6 Q 21.5,43.8 11,45.5 Z");
        var mid = Geo("pine-mid", "M 32,17.5 L 48.5,34 Q 40.5,32.5 32,33.3 Q 23.5,32.5 15.5,34 Z");
        var top = Geo("pine-top", "M 32,9.5 L 43.2,23.2 Q 37.5,22 32,22.6 Q 26.5,22 20.8,23.2 Z");

        var botHi = Geo("pine-bot-hi", "M 32,27 L 53,45.5 Q 42.5,43.8 32,44.6 Z");
        var midHi = Geo("pine-mid-hi", "M 32,17.5 L 48.5,34 Q 40.5,32.5 32,33.3 Z");
        var topHi = Geo("pine-top-hi", "M 32,9.5 L 43.2,23.2 Q 37.5,22 32,22.6 Z");

        context.DrawGeometry(Brush(def.Trunk), null, trunk);
        context.DrawGeometry(Brush(def.Primary), null, bot);
        context.DrawGeometry(Brush(def.Highlight), null, botHi);
        context.DrawGeometry(Brush(def.Accent), null, Geo("pine-mid-sh", "M 18,33.5 Q 32,35.8 46,33.5 L 44.5,36 Q 32,37.8 19.5,36 Z"));
        context.DrawGeometry(Brush(def.Primary), null, mid);
        context.DrawGeometry(Brush(def.Highlight), null, midHi);
        context.DrawGeometry(Brush(def.Accent), null, Geo("pine-top-sh", "M 22.5,22.6 Q 32,24.8 41.5,22.6 L 40,25 Q 32,26.8 24,25 Z"));
        context.DrawGeometry(Brush(def.Primary), null, top);
        context.DrawGeometry(Brush(def.Highlight), null, topHi);
    }

    // 2. Camphor: broad lush rounded dome canopy
    private static void DrawCamphor(DrawingContext context, AccountTreeAvatarDefinition def)
    {
        var underShadow = Geo("camphor-under", "M 12,28 A 20,12 0 1 0 52,28 A 20,12 0 1 0 12,28");
        context.DrawGeometry(Brush(def.Accent), null, underShadow);

        var trunk = Geo("camphor-trunk",
            "M 27.2,53.5 Q 29.8,45 29.4,35.5 L 22,29.5 L 24.8,27.5 L 31.6,33 L 39,27.5 L 41.8,29.5 L 34.6,35.5 Q 34.2,45 36.8,53.5 Z");
        context.DrawGeometry(Brush(def.Trunk), null, trunk);

        var crown = Brush(def.Primary);
        context.DrawEllipse(crown, null, new Point(19, 27.5), 9, 8.2);
        context.DrawEllipse(crown, null, new Point(45, 27.5), 9, 8.2);
        context.DrawEllipse(crown, null, new Point(32, 22), 16.5, 12.5);
        context.DrawEllipse(crown, null, new Point(32, 28), 18, 9.5);

        var hi = Brush(def.Highlight);
        context.DrawEllipse(hi, null, new Point(25.5, 17.5), 9.5, 6.2);
        context.DrawEllipse(hi, null, new Point(39.5, 21), 7.5, 5.2);
        context.DrawEllipse(hi, null, new Point(16.5, 25), 4.5, 3.8);
    }

    // 3. Maple: 5-pointed palmate autumn leaf crown
    private static void DrawMaple(DrawingContext context, AccountTreeAvatarDefinition def)
    {
        var trunk = Geo("maple-trunk",
            "M 29.6,53.5 Q 30.8,45 30.4,35.5 H 33.6 Q 33.2,45 34.4,53.5 Z");
        var leaf = Geo("maple-leaf",
            "M 32,9.5 L 37.2,19.5 L 48,15.5 L 43.5,25.5 L 54,28.5 L 43.2,34.5 L 45.5,41 L 34.2,39 L 32,42 L 29.8,39 L 18.5,41 L 20.8,34.5 L 10,28.5 L 20.5,25.5 L 16,15.5 L 26.8,19.5 Z");
        var innerHi = Geo("maple-hi",
            "M 32,14.5 L 35.4,22 L 43,19.2 L 40,26.8 L 47,29 L 39.2,33 L 32,37 L 24.8,33 L 17,29 L 24,26.8 L 21,19.2 L 28.6,22 Z");
        var veins = Geo("maple-veins",
            "M 32,37 V 17 M 32,33 L 20.5,20 M 32,33 L 43.5,20");

        context.DrawGeometry(Brush(def.Primary), null, leaf);
        context.DrawGeometry(Brush(def.Highlight), null, innerHi);
        context.DrawGeometry(null, Pen(def.Accent, 1.5), veins);
        context.DrawGeometry(Brush(def.Trunk), null, trunk);
    }

    // 4. Willow: arched crown with cascading weeping strands
    private static void DrawWillow(DrawingContext context, AccountTreeAvatarDefinition def)
    {
        var trunk = Geo("willow-trunk",
            "M 28.8,53.5 Q 31,42 30.2,27.5 L 21,21 L 23.5,19 L 32,24.8 L 40.5,19 L 43,21 L 33.8,27.5 Q 33,42 35.2,53.5 Z");
        context.DrawGeometry(Brush(def.Trunk), null, trunk);

        var canopy = Geo("willow-canopy",
            "M 11,26.5 Q 11,9.5 32,9.5 Q 53,9.5 53,26.5 Q 43,22 32,22.5 Q 21,22 11,26.5 Z");
        var canopyHi = Geo("willow-canopy-hi",
            "M 16.5,20.5 Q 20,11.5 32,11.5 Q 44,11.5 47.5,20.5 Q 39,17.5 32,17.8 Q 25,17.5 16.5,20.5 Z");

        context.DrawGeometry(Brush(def.Primary), null, canopy);
        context.DrawGeometry(Brush(def.Highlight), null, canopyHi);

        // Distinct hanging willow curtains with air gaps around the central trunk.
        var strandPrimary = Pen(def.Primary, 3.3);
        var strandLight = Pen(def.Highlight, 3.0);
        var strandDeep = Pen(def.Accent, 2.2);

        context.DrawGeometry(null, strandPrimary, Geo("willow-s1", "M 13.5,23.5 Q 11.2,34 13.8,45.5"));
        context.DrawGeometry(null, strandLight, Geo("willow-s2", "M 19.5,22 Q 17.8,33 19.8,47.5"));
        context.DrawGeometry(null, strandDeep, Geo("willow-s3", "M 25.5,22 Q 24.5,32 25.5,43.5"));
        context.DrawGeometry(null, strandDeep, Geo("willow-s4", "M 38.5,22 Q 39.5,32 38.5,43.5"));
        context.DrawGeometry(null, strandLight, Geo("willow-s5", "M 44.5,22 Q 46.2,33 44.2,47.5"));
        context.DrawGeometry(null, strandPrimary, Geo("willow-s6", "M 50.5,23.5 Q 52.8,34 50.2,45.5"));
    }

    // 5. Ginkgo: luminous golden biloba fan silhouette with center notch
    private static void DrawGinkgo(DrawingContext context, AccountTreeAvatarDefinition def)
    {
        var trunk = Geo("ginkgo-trunk",
            "M 29.6,53.5 Q 30.8,45 30.5,36 H 33.5 Q 33.2,45 34.4,53.5 Z");
        var fan = Geo("ginkgo-fan",
            "M 32,40.5 L 10.5,26 Q 9,15 19.5,11 Q 27,8.5 32,16.5 Q 37,8.5 44.5,11 Q 55,15 53.5,26 Z");
        var leftHi = Geo("ginkgo-hi-l",
            "M 31,33.5 L 14,23.8 Q 13,15.8 20.5,13 Q 26.5,11.2 31,18.2 Z");
        var rightHi = Geo("ginkgo-hi-r",
            "M 33,33.5 L 33,18.2 Q 37.5,11.2 43.5,13 Q 51,15.8 50,23.8 Z");
        var ribs = Geo("ginkgo-ribs",
            "M 32,38 L 20.5,17 M 32,38 L 32,20 M 32,38 L 43.5,17");

        context.DrawGeometry(Brush(def.Trunk), null, trunk);
        context.DrawGeometry(Brush(def.Primary), null, fan);
        context.DrawGeometry(Brush(def.Highlight), null, leftHi);
        context.DrawGeometry(Brush(def.Highlight), null, rightHi);
        context.DrawGeometry(null, Pen(def.Accent, 1.5), ribs);
    }

    // 6. Cypress: tall slender columnar spire
    private static void DrawCypress(DrawingContext context, AccountTreeAvatarDefinition def)
    {
        var trunk = Geo("cypress-trunk", "M 29.8,53.5 L 30.5,45.5 H 33.5 L 34.2,53.5 Z");
        var silhouette = Geo("cypress-body",
            "M 32,9.5 C 36.2,14 39.2,21.5 40.5,29 C 41.8,36.5 41.2,43.8 36.5,47.2 H 27.5 C 22.8,43.8 22.2,36.5 23.5,29 C 24.8,21.5 27.8,14 32,9.5 Z");
        var shadeLeft = Geo("cypress-shade",
            "M 32,9.5 C 27.8,14 24.8,21.5 23.5,29 C 22.2,36.5 22.8,43.8 27.5,47.2 H 31.5 V 9.5 Z");
        var highlightRight = Geo("cypress-hi",
            "M 32.8,13.5 C 35.8,18 37.6,24.5 38.4,30.5 C 39.2,36.5 38.4,42 35.2,45 H 32.8 Z");

        context.DrawGeometry(Brush(def.Trunk), null, trunk);
        context.DrawGeometry(Brush(def.Primary), null, silhouette);
        context.DrawGeometry(Brush(def.Accent), null, shadeLeft);
        context.DrawGeometry(Brush(def.Highlight), null, highlightRight);
    }

    // 7. Sakura: billowing asymmetrical cherry-blossom clouds on curved boughs
    private static void DrawSakura(DrawingContext context, AccountTreeAvatarDefinition def)
    {
        var trunk = Geo("sakura-trunk",
            "M 28.4,53.5 Q 31.2,45.5 29.8,38.5 Q 28.5,33.5 21.8,27.5 L 24.6,25.5 Q 30.2,30.5 32.4,33.5 Q 35.5,29 41.6,25.2 L 43.8,27.2 Q 36,33.5 34.4,38.8 Q 33.4,45.5 34.6,53.5 Z");
        context.DrawGeometry(Brush(def.Trunk), null, trunk);

        var accent = Brush(def.Accent);
        context.DrawEllipse(accent, null, new Point(22, 27), 11, 8.2);
        context.DrawEllipse(accent, null, new Point(42.5, 27.5), 10.5, 8);

        var main = Brush(def.Primary);
        context.DrawEllipse(main, null, new Point(23.5, 19.5), 13.2, 9.8);
        context.DrawEllipse(main, null, new Point(16.5, 26.5), 7.5, 6.2);
        context.DrawEllipse(main, null, new Point(37, 17.5), 9.5, 7.2);
        context.DrawEllipse(main, null, new Point(43.5, 24.5), 10.5, 8.2);

        var hi = Brush(def.Highlight);
        context.DrawEllipse(hi, null, new Point(22.5, 16.5), 8.2, 5.4);
        context.DrawEllipse(hi, null, new Point(37.5, 15.8), 6.2, 4.2);
        context.DrawEllipse(hi, null, new Point(44.5, 22), 5.6, 4.2);

        // Drifting petals below the crown for instant cherry-blossom recognition.
        context.DrawEllipse(hi, null, new Point(15, 39.5), 2.1, 1.3);
        context.DrawEllipse(main, null, new Point(47.5, 37), 2.1, 1.3);
        context.DrawEllipse(hi, null, new Point(42, 42.5), 1.8, 1.1);
    }

    // 8. Bamboo: two crisp jointed culms and pointed lanceolate leaves
    private static void DrawBamboo(DrawingContext context, AccountTreeAvatarDefinition def)
    {
        var trunk = Brush(def.Trunk);
        var node = Brush(def.Accent);
        var leafMain = Brush(def.Primary);
        var leafHi = Brush(def.Highlight);

        // Two segmented bamboo stalks
        context.FillRectangle(trunk, new Rect(25, 11.5, 4.0, 42.0));
        context.FillRectangle(trunk, new Rect(35.5, 18.5, 3.6, 35.0));

        // Joint nodes
        foreach (var y in new[] { 19.5, 30.0, 41.0, 50.0 })
            context.FillRectangle(node, new Rect(24.0, y, 6.0, 1.8));
        foreach (var y in new[] { 25.5, 35.5, 45.5 })
            context.FillRectangle(node, new Rect(34.6, y, 5.4, 1.8));

        // Sharp pointed leaf clusters
        context.DrawGeometry(leafMain, null, Geo("bamboo-l1", "M 25,20 Q 15,15.5 10.5,19.5 Q 16.5,22.5 25,21 Z"));
        context.DrawGeometry(leafHi, null, Geo("bamboo-l2", "M 25,19.5 Q 17.5,11.5 13.5,11 Q 16.5,16.5 25,20 Z"));
        context.DrawGeometry(leafMain, null, Geo("bamboo-l3", "M 25,30.5 Q 16,29 12,34 Q 18.5,35 25,31.5 Z"));

        context.DrawGeometry(leafHi, null, Geo("bamboo-r1", "M 29,12.5 Q 36,9.5 41.5,12 Q 35.5,15.5 29,13.5 Z"));
        context.DrawGeometry(leafMain, null, Geo("bamboo-r2", "M 39,25.8 Q 48.5,20.5 53.5,24.5 Q 47,28.2 39,26.8 Z"));
        context.DrawGeometry(leafHi, null, Geo("bamboo-r3", "M 39,25.5 Q 46.5,17 50.5,15.5 Q 47.5,21.5 39,26 Z"));
        context.DrawGeometry(leafMain, null, Geo("bamboo-r4", "M 39,35.8 Q 47.5,34.5 51.5,39 Q 45.5,40 39,36.8 Z"));
    }

    // 9. Palm: curving trunk, warm coconut cluster, radiating arching fronds
    private static void DrawPalm(DrawingContext context, AccountTreeAvatarDefinition def)
    {
        var trunk = Geo("palm-trunk",
            "M 27.5,53.5 Q 27,39 31.4,24.5 L 34.8,25.2 Q 32.2,39 33.2,53.5 Z");
        context.DrawGeometry(Brush(def.Trunk), null, trunk);

        var barkPen = Pen(def.Backdrop, 1.2);
        context.DrawGeometry(null, barkPen, Geo("palm-bark", "M 28.4,47 H 32.4 M 28.6,40.5 H 32.6 M 29.6,34 H 33.4"));

        // Radiating palm fronds
        var main = Brush(def.Primary);
        var hi = Brush(def.Highlight);
        context.DrawGeometry(main, null, Geo("palm-f1", "M 33,24.5 Q 21,14 11,17 Q 18,22.5 33,25.2 Z"));
        context.DrawGeometry(hi, null, Geo("palm-f2", "M 33,24.5 Q 23.5,9.5 14.5,10.5 Q 22,16.5 33,24.8 Z"));
        context.DrawGeometry(main, null, Geo("palm-f3", "M 33,25 Q 19,25.5 11.5,33.5 Q 21,30 33,25.8 Z"));
        context.DrawGeometry(hi, null, Geo("palm-f4", "M 33.5,24.5 Q 42.5,9.5 51.5,11.5 Q 44,17 33.5,24.8 Z"));
        context.DrawGeometry(main, null, Geo("palm-f5", "M 33.5,24.5 Q 45.5,15.5 54,21.5 Q 45,24.5 33.5,25.2 Z"));
        context.DrawGeometry(main, null, Geo("palm-f6", "M 33.5,25 Q 46,26.5 51.5,35.5 Q 42.5,31 33.5,25.8 Z"));

        // Warm terracotta coconut accents at the frond crown
        var accent = Brush(def.Accent);
        context.DrawEllipse(accent, null, new Point(31.2, 26.2), 2.2, 2.2);
        context.DrawEllipse(accent, null, new Point(35.0, 26.4), 2.1, 2.1);
    }

    // 10. Plum: sculptural angular ink boughs with open negative space & crimson blossoms
    private static void DrawPlum(DrawingContext context, AccountTreeAvatarDefinition def)
    {
        var branchPen = Pen(def.Trunk, 3.4);
        var twigPen = Pen(def.Trunk, 2.4);

        context.DrawGeometry(null, branchPen, Geo("plum-main",
            "M 29.5,53.5 L 30.2,40 L 46.5,20.5"));
        context.DrawGeometry(null, branchPen, Geo("plum-left",
            "M 30.2,40 L 17.5,25.5"));
        context.DrawGeometry(null, twigPen, Geo("plum-twig1",
            "M 23.5,32.5 L 25.5,16.5"));
        context.DrawGeometry(null, twigPen, Geo("plum-twig2",
            "M 39,29.5 L 48.5,32.5"));
        context.DrawGeometry(null, twigPen, Geo("plum-twig3",
            "M 38.5,30 L 36.5,15.5"));

        var blossom = Brush(def.Primary);
        var center = Brush(def.Highlight);
        var deep = Brush(def.Accent);

        var blossoms = new (double X, double Y, double R)[]
        {
            (15.5, 24.0, 4.6),
            (25.2, 15.0, 4.4),
            (36.5, 14.5, 4.0),
            (47.8, 18.8, 4.8),
            (49.2, 32.8, 4.1),
            (22.5, 32.5, 3.6),
            (38.2, 26.2, 3.5)
        };

        foreach (var (x, y, r) in blossoms)
        {
            context.DrawEllipse(blossom, null, new Point(x, y), r, r);
            context.DrawEllipse(center, null, new Point(x - r * 0.15, y - r * 0.15), r * 0.44, r * 0.44);
        }
        context.DrawEllipse(deep, null, new Point(12.2, 30.2), 2.1, 2.1);
        context.DrawEllipse(deep, null, new Point(42.5, 13.0), 2.0, 2.0);
    }

    // 11. Birch: crisp luminous white bark with dark lenticels & airy chartreuse canopy
    private static void DrawBirch(DrawingContext context, AccountTreeAvatarDefinition def)
    {
        var main = Brush(def.Primary);
        var hi = Brush(def.Highlight);

        context.DrawEllipse(main, null, new Point(20.5, 26), 7.5, 7.2);
        context.DrawEllipse(main, null, new Point(43.5, 25.5), 7.5, 7.2);
        context.DrawEllipse(main, null, new Point(32, 22), 14, 12.2);
        context.DrawEllipse(hi, null, new Point(28.5, 17), 8.5, 6.2);
        context.DrawEllipse(hi, null, new Point(39.5, 21.5), 6.0, 4.8);

        var trunkGeo = Geo("birch-trunk",
            "M 28.8,53.5 L 29.8,33 L 26.2,26.5 L 28.4,25.5 L 32,31.2 L 35.6,25.5 L 37.8,26.5 L 34.2,33 L 35.2,53.5 Z");
        context.DrawGeometry(Brush(def.Trunk), Pen(def.Accent, 1.3), trunkGeo);

        // Horizontal birch-bark lenticel markings
        var bark = Brush(def.Accent);
        context.FillRectangle(bark, new Rect(29.8, 37.5, 3.2, 1.3));
        context.FillRectangle(bark, new Rect(31.2, 42.0, 3.2, 1.3));
        context.FillRectangle(bark, new Rect(29.4, 46.5, 3.0, 1.3));
        context.FillRectangle(bark, new Rect(31.5, 50.2, 3.0, 1.3));
    }

    // 12. Baobab: massive bottle trunk & flat-topped savanna crown
    private static void DrawBaobab(DrawingContext context, AccountTreeAvatarDefinition def)
    {
        var trunk = Geo("baobab-trunk",
            "M 20.5,53.5 Q 24.5,42 24.4,29 Q 24.4,26 18.2,21.5 L 21.8,20.0 Q 27.2,24.2 29.5,25.4 L 32,20.0 L 34.5,25.4 Q 36.8,24.2 42.2,20.0 L 45.8,21.5 Q 39.6,26 39.6,29 Q 39.5,42 43.5,53.5 Z");
        var trunkHi = Geo("baobab-trunk-hi",
            "M 32.5,51.5 Q 32.8,39 33,29.5 L 36.2,29.5 Q 36.5,39 38.8,51.5 Z");
        context.DrawGeometry(Brush(def.Trunk), null, trunk);
        context.DrawGeometry(Brush(def.Accent), null, trunkHi);

        // Compact flat-topped umbrella savanna foliage crown
        var canopy = Geo("baobab-canopy",
            "M 11.5,21.5 Q 9.5,14.5 18.5,14 Q 24.5,9.5 32,10 Q 39.5,9.5 45.5,14 Q 54.5,14.5 52.5,21.5 Z");
        var canopyHi = Geo("baobab-canopy-hi",
            "M 16.5,17.2 Q 16.5,13 22.5,13 Q 27,10.8 32,11.2 Q 37,10.8 41.5,13 Q 47.5,13 47.5,17.2 Z");

        context.DrawGeometry(Brush(def.Primary), null, canopy);
        context.DrawGeometry(Brush(def.Highlight), null, canopyHi);
    }

    private static Geometry Geo(string key, string pathData) =>
        GeometryCache.GetOrAdd(key, static (_, data) => Geometry.Parse(data), pathData);

    private static ImmutableSolidColorBrush Brush(Color color) =>
        BrushCache.GetOrAdd(color, static c => new ImmutableSolidColorBrush(c));

    private static ImmutablePen Pen(Color color, double thickness) =>
        PenCache.GetOrAdd((color, thickness), static k => new ImmutablePen(Brush(k.Color), k.Thickness, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round));
}
