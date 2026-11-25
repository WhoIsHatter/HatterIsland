using System.Windows;
using System.Windows.Media;

namespace Island;

internal static class LyricRegrowth
{
    internal const double Settled = .98;

    private readonly record struct Strand(Point Root, Point Bend1, Point Bend2, Point Tip)
    {
        public Point At(double t)
        {
            double u = 1 - t;
            var p = u * u * u * (Vector)Root + 3 * u * u * t * (Vector)Bend1 +
                3 * u * t * t * (Vector)Bend2 + t * t * t * (Vector)Tip;
            return (Point)p;
        }
    }

    internal static Rect Envelope(Size size, double formation, double inlet, bool fromAbove)
    {
        double width = Math.Min(size.Width, 8) + Math.Max(0, size.Width - 8) *
            IslandMotion.SmoothStep(formation / .68);
        double height = size.Height * (.15 + .85 * IslandMotion.SmoothStep(formation / .84));
        return new Rect((size.Width - width) * inlet, fromAbove ? 0 : size.Height - height, width, height);
    }

    internal static (Geometry Strands, Geometry Seal) Build(Size size, double formation, double inlet, bool fromAbove)
    {
        Rect bounds = Envelope(size, formation, inlet, fromAbove);
        Point At(double x, double y) => new(bounds.Left + bounds.Width * x,
            fromAbove ? bounds.Top + bounds.Height * y : bounds.Bottom - bounds.Height * y);

        var strands = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var pen = strands.Open())
        {
            var source = At(inlet, .045);
            var leftFeed = new Strand(source, At(inlet - .037, .30), At(.20, .80), At(.053, .55));
            var rightFeed = new Strand(source, At(inlet + .065, .29), At(.76, .12), At(.95, .40));
            double width = bounds.Height * (.066 + formation * .145);
            Draw(pen, leftFeed, Phase(formation, 0, .42), width * 1.11);
            Draw(pen, rightFeed, Phase(formation, .04, .48), width);
            Draw(pen, new Strand(source, At(inlet + .022, .40), At(.27, .91), At(.52, .73)),
                Phase(formation, .08, .68), width * .70);

            // Each twig opens from a section of its parent that has already grown.
            var leftClaw = new Strand(leftFeed.At(.91), At(.015, .94), At(.37, 1.04), At(.56, .77));
            var rightClaw = new Strand(rightFeed.At(.89), At(1.02, .78), At(.83, 1.09), At(.46, .82));
            Draw(pen, leftClaw, Phase(formation, .35, .85), width * .77);
            Draw(pen, rightClaw, Phase(formation, .40, .89), width * .73);

            Draw(pen, new Strand(leftFeed.At(.86), At(.025, .065), At(.29, -.04), At(.60, .39)),
                Phase(formation, .32, .77), width * .64);
            Draw(pen, new Strand(rightFeed.At(.78), At(.97, -.06), At(.65, -.025), At(.43, .41)),
                Phase(formation, .34, .80), width * .57);
            Draw(pen, new Strand(leftClaw.At(.38), At(.28, .73), At(.34, .41), At(.65, .56)),
                Phase(formation, .56, .88), width * .48);
            Draw(pen, new Strand(rightClaw.At(.38), At(.82, .76), At(.60, .33), At(.32, .54)),
                Phase(formation, .61, .93), width * .54);
        }
        strands.Freeze();

        double left = Phase(formation, .59, .97);
        double right = Phase(formation, .63, .97);
        if (left <= 0 && right <= 0)
            return (strands, Geometry.Empty);
        var seal = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var pen = seal.Open())
        {
            DrawFront(pen, At, left, leftSide: true);
            DrawFront(pen, At, right, leftSide: false);
        }
        seal.Freeze();
        return (strands, seal);
    }

    private static double Phase(double value, double start, double end) =>
        IslandMotion.SmoothStep((value - start) / (end - start));

    private static void DrawFront(StreamGeometryContext pen, Func<double, double, Point> at, double depth, bool leftSide)
    {
        if (depth <= 0)
            return;
        double heel = leftSide ? .55 : .60;
        double spread = .13 + .87 * Phase(depth, 0, .82);
        Point Edge(double x, double y)
        {
            double bent = heel + (y - heel) * spread;
            return leftSide ? at(x, bent) : at(1 - x, 1 - bent);
        }

        double root = .05 * (1 - depth);
        double curl = Math.Sin(depth * Math.PI) * .29;
        double reach = root + depth * (.74 - root);
        double join = Phase(depth, .73, 1);
        Point Front(double x, double y) => Edge(x + (reach - x) * join, y);
        double AtDepth(double part) => root + (reach - root) * part;
        double outerY = -join * .09;
        pen.BeginFigure(Edge(root, outerY), true, true);
        pen.LineTo(Edge(AtDepth(join), outerY), true, false);
        pen.BezierTo(Front(AtDepth(.49), -curl), Front(AtDepth(.95), .015), Front(AtDepth(.86), .25), true, false);
        pen.BezierTo(Front(AtDepth(.66), .43), Front(reach + curl * .62, .50), Front(reach, .65), true, false);
        pen.BezierTo(Front(reach, .87), Front(AtDepth(.52), 1 + curl), Edge(AtDepth(join), 1 - outerY), true, false);
        pen.LineTo(Edge(root, 1 - outerY), true, false);
    }

    private static void Draw(StreamGeometryContext pen, Strand strand, double growth, double width)
    {
        if (growth <= 0)
            return;
        const int segments = 13;
        Point Edge(int index, double side)
        {
            double travel = (double)index / segments;
            double t = travel * growth;
            var center = strand.At(t);
            var direction = strand.At(Math.Min(1, t + .007)) - strand.At(Math.Max(0, t - .007));
            if (direction.LengthSquared < .0001)
                return center;
            direction.Normalize();
            var normal = new Vector(-direction.Y, direction.X);
            double taper = .17 + .83 * Math.Pow(1 - travel, .68);
            double swell = 1 + .17 * Math.Sin(11 * t + growth * 1.8);
            return center + normal * (side * width * taper * swell * Math.Min(1, .29 + growth * 3));
        }

        pen.BeginFigure(Edge(0, 1), true, true);
        for (int i = 1; i <= segments; i++)
            pen.LineTo(Edge(i, 1), true, false);
        var front = strand.At(growth);
        Vector forward = front - strand.At(Math.Max(0, growth - .025));
        if (forward.LengthSquared > .0001)
        {
            forward.Normalize();
            pen.QuadraticBezierTo(front + forward * (width * .37), Edge(segments, -1), true, false);
        }
        for (int i = segments - 1; i >= 0; i--)
            pen.LineTo(Edge(i, -1), true, false);
    }
}
