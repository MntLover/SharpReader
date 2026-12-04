using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Libzora;

/// <summary>
/// Renders one of the 12 original code-drawn tree species avatars inside a
/// centered 64x64 logical coordinate space with size-aware botanical detail so
/// silhouettes stay crisp and recognizable from 16px to 64px.
/// </summary>
public sealed partial class AccountTreeAvatarView : Control
{
    public static readonly StyledProperty<string?> AvatarIdProperty =
        AvaloniaProperty.Register<AccountTreeAvatarView, string?>(nameof(AvatarId));

    private enum DetailLevel
    {
        Compact,
        Standard,
        Detailed
    }

    private static readonly ConcurrentDictionary<string, Geometry> GeometryCache = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<Color, ImmutableSolidColorBrush> BrushCache = new();
    private static readonly ConcurrentDictionary<(Color Color, double Thickness), ImmutablePen> PenCache = new();
    private static readonly ConcurrentDictionary<string, IImmutableBrush> GradientCache = new(StringComparer.Ordinal);

    private static readonly (double Cos, double Sin)[] BlossomDirections =
    [
        (0.0, -1.0),
        (0.951057, -0.309017),
        (0.587785, 0.809017),
        (-0.587785, 0.809017),
        (-0.951057, -0.309017)
    ];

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
        var detail = side < 22 ? DetailLevel.Compact
            : side < 36 ? DetailLevel.Standard
            : DetailLevel.Detailed;

        context.FillRectangle(BackdropBrush(def), new Rect(offsetX, offsetY, side, side));

        var transform = Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offsetX, offsetY);
        using (context.PushTransform(transform))
        {
            switch (def.Id)
            {
                case "pine": DrawPine(context, def, detail); break;
                case "camphor": DrawCamphor(context, def, detail); break;
                case "maple": DrawMaple(context, def, detail); break;
                case "willow": DrawWillow(context, def, detail); break;
                case "ginkgo": DrawGinkgo(context, def, detail); break;
                case "cypress": DrawCypress(context, def, detail); break;
                case "sakura": DrawSakura(context, def, detail); break;
                case "bamboo": DrawBamboo(context, def, detail); break;
                case "palm": DrawPalm(context, def, detail); break;
                case "plum": DrawPlum(context, def, detail); break;
                case "birch": DrawBirch(context, def, detail); break;
                case "baobab": DrawBaobab(context, def, detail); break;
            }
        }
    }

    private static void DrawGroundShadow(
        DrawingContext context,
        AccountTreeAvatarDefinition def,
        DetailLevel detail,
        double halfWidth,
        double contactHalfWidth = 0)
    {
        var baseColor = def.Id == "birch" ? def.Accent : def.Trunk;
        if (detail == DetailLevel.Compact)
        {
            context.DrawEllipse(Brush(Alpha(baseColor, 48)), null, new Point(32, 54.0), halfWidth * 0.9, 1.7);
            return;
        }

        context.DrawEllipse(RadialShadowBrush(def.Id, baseColor, 62), null, new Point(32, 54.2), halfWidth, 2.3);
        var coreWidth = contactHalfWidth > 0 ? contactHalfWidth : halfWidth * 0.44;
        context.DrawEllipse(Brush(Alpha(baseColor, 54)), null, new Point(32, 53.9), coreWidth, 1.15);

        if (detail == DetailLevel.Detailed)
        {
            var span = halfWidth * 0.85;
            var path = $"M {32 - span:F1},54.3 Q 32,53.2 {32 + span:F1},54.3";
            context.DrawGeometry(null, Pen(Alpha(baseColor, 56), 0.95), Geo($"ground-{halfWidth:F1}", path));
        }
    }

    private static void DrawBlossom(
        DrawingContext context,
        Color petalColor,
        Color highlightColor,
        Color throatColor,
        Color stamenColor,
        double x,
        double y,
        double r,
        DetailLevel detail)
    {
        if (detail == DetailLevel.Compact)
        {
            context.DrawEllipse(Brush(petalColor), null, new Point(x, y), r, r);
            context.DrawEllipse(Brush(highlightColor), null, new Point(x - r * 0.18, y - r * 0.18), r * 0.56, r * 0.56);
            context.DrawEllipse(Brush(stamenColor), null, new Point(x, y), Math.Max(0.9, r * 0.28), Math.Max(0.9, r * 0.28));
            return;
        }

        var petalDist = r * 0.44;
        var petalRadius = r * 0.53;
        var baseBrush = Brush(petalColor);
        var hiBrush = Brush(Alpha(highlightColor, 200));

        for (var i = 0; i < BlossomDirections.Length; i++)
        {
            var (dx, dy) = BlossomDirections[i];
            var px = x + dx * petalDist;
            var py = y + dy * petalDist;
            context.DrawEllipse(baseBrush, null, new Point(px, py), petalRadius, petalRadius);
            if (i is 0 or 4)
            {
                context.DrawEllipse(hiBrush, null, new Point(px - r * 0.08, py - r * 0.08), petalRadius * 0.66, petalRadius * 0.66);
            }
        }

        context.DrawEllipse(Brush(Alpha(throatColor, 180)), null, new Point(x, y), r * 0.28, r * 0.28);
        context.DrawEllipse(Brush(stamenColor), null, new Point(x, y), Math.Max(0.85, r * 0.18), Math.Max(0.85, r * 0.18));

        if (detail == DetailLevel.Detailed && r >= 3.6)
        {
            var dotBrush = Brush(Alpha(stamenColor, 225));
            for (var i = 0; i < 3; i++)
            {
                var (dx, dy) = BlossomDirections[i * 2];
                context.DrawEllipse(dotBrush, null, new Point(x + dx * r * 0.30, y + dy * r * 0.30), 0.48, 0.48);
            }
        }
    }

    private static IImmutableBrush BackdropBrush(AccountTreeAvatarDefinition def) =>
        LinearBrush($"bg-{def.Id}", 0.5, 0.0, 0.5, 1.0, (def.BackdropTop, 0.0), (def.BackdropBottom, 1.0));

    private static IImmutableBrush CrownGrad(AccountTreeAvatarDefinition def) =>
        LinearBrush($"cg-{def.Id}", 0.16, 0.08, 0.86, 0.94, (def.Highlight, 0.0), (def.Primary, 0.52), (def.Shadow, 1.0));

    private static IImmutableBrush CrownSunGrad(AccountTreeAvatarDefinition def) =>
        LinearBrush($"csg-{def.Id}", 0.14, 0.06, 0.86, 0.92, (def.Accent, 0.0), (def.Highlight, 0.52), (def.Primary, 1.0));

    private static IImmutableBrush CrownDeepGrad(AccountTreeAvatarDefinition def) =>
        LinearBrush($"cdg-{def.Id}", 0.2, 0.05, 0.85, 0.95, (def.Primary, 0.0), (def.Shadow, 1.0));

    private static IImmutableBrush TrunkGrad(AccountTreeAvatarDefinition def) =>
        LinearBrush($"tg-{def.Id}", 0.08, 0.5, 0.94, 0.5, (def.TrunkLight, 0.0), (def.Trunk, 0.52), (Darken(def.Trunk, 0.72), 1.0));

    private static IImmutableBrush RadialShadowBrush(string id, Color baseColor, byte centerAlpha) =>
        GradientCache.GetOrAdd($"rs-{id}-{centerAlpha}", _ =>
        {
            var center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
            var brush = new RadialGradientBrush
            {
                Center = center,
                GradientOrigin = center,
                RadiusX = new RelativeScalar(0.5, RelativeUnit.Relative),
                RadiusY = new RelativeScalar(0.5, RelativeUnit.Relative)
            };
            brush.GradientStops.Add(new GradientStop(Alpha(baseColor, centerAlpha), 0.0));
            brush.GradientStops.Add(new GradientStop(Alpha(baseColor, (byte)(centerAlpha * 0.45)), 0.55));
            brush.GradientStops.Add(new GradientStop(Alpha(baseColor, 0), 1.0));
            return brush.ToImmutable();
        });

    private static IImmutableBrush LinearBrush(
        string key,
        double x0,
        double y0,
        double x1,
        double y1,
        params (Color Color, double Offset)[] stops) =>
        GradientCache.GetOrAdd(key, _ =>
        {
            var brush = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(x0, y0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(x1, y1, RelativeUnit.Relative)
            };
            foreach (var (color, offset) in stops)
            {
                brush.GradientStops.Add(new GradientStop(color, offset));
            }
            return brush.ToImmutable();
        });

    private static Color Alpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    private static Color Darken(Color c, double factor) =>
        Color.FromArgb(c.A, (byte)Math.Clamp(c.R * factor, 0, 255), (byte)Math.Clamp(c.G * factor, 0, 255), (byte)Math.Clamp(c.B * factor, 0, 255));

    private static Geometry Geo(string key, string pathData) =>
        GeometryCache.GetOrAdd(key, static (_, data) => Geometry.Parse(data), pathData);

    private static ImmutableSolidColorBrush Brush(Color color) =>
        BrushCache.GetOrAdd(color, static c => new ImmutableSolidColorBrush(c));

    private static ImmutablePen Pen(Color color, double thickness) =>
        PenCache.GetOrAdd((color, thickness), static k => new ImmutablePen(Brush(k.Color), k.Thickness, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round));
}
