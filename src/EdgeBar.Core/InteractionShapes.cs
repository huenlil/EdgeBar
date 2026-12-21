namespace EdgeBar.Core;

public enum FxNodeKind { Container, Border, Ellipse, Ink }
public enum FxShapeSource { HoverLayer, Ellipse, Face, Ink }

public sealed class FxNode
{
    public string Name { get; init; } = "";
    public FxNodeKind Kind { get; init; }
    public DipRect Box { get; init; }
    public DipRect? Ink { get; init; }
    public double Radius { get; init; }
    public bool Visible { get; init; } = true;
    public bool Paints { get; init; }
    public bool HasBackground { get; init; }
    public object? Element { get; init; }
    public List<FxNode> Children { get; init; } = [];
}

public readonly record struct FxShape(FxShapeSource Source, DipRect Bounds, double Radius, bool Ellipse, object? Element)
{
    public bool IsEmpty => Bounds.Width <= 0 || Bounds.Height <= 0;
}

public static class FxShapes
{
    public const double InkPad = 3, InkRadius = 4;
    public const double FaceCover = .8;
    public const double MaxHeight = 72, MaxShare = .35, MinSide = 4;

    public static FxShape Resolve(FxNode root, DipRect control)
    {
        if (Find(root, n => n.Visible && n.Name == "HoverLayer" && n.Kind == FxNodeKind.Border) is { } layer)
            return new(FxShapeSource.HoverLayer, layer.Box, Math.Min(layer.Radius, Math.Min(layer.Box.Width, layer.Box.Height) / 2), false, layer.Element);
        if (Find(root, n => n.Visible && n.Name == "Hover" && n.Kind == FxNodeKind.Ellipse) is { } round)
        {
            double side = Math.Min(round.Box.Width, round.Box.Height);
            var circle = new DipRect(round.Box.X + (round.Box.Width - side) / 2, round.Box.Y + (round.Box.Height - side) / 2, side, side);
            return new(FxShapeSource.Ellipse, circle, side / 2, true, round.Element);
        }
        double area = Math.Max(1, control.Width * control.Height);
        if (Find(root, n => n.Visible && n.Kind == FxNodeKind.Border && (n.Paints || n.Radius > 0 && n.HasBackground) && n.Box.Width * n.Box.Height >= area * FaceCover) is { } face)
            return new(FxShapeSource.Face, face.Box, Math.Min(face.Radius, Math.Min(face.Box.Width, face.Box.Height) / 2), false, face.Element);
        var ink = InkOf(root);
        if (ink is not { } inked) return new(FxShapeSource.Ink, default, 0, false, null);
        double x = Math.Max(control.X, inked.X - InkPad), y = Math.Max(control.Y, inked.Y - InkPad);
        double right = Math.Min(control.Right, inked.Right + InkPad), bottom = Math.Min(control.Bottom, inked.Bottom + InkPad);
        var box = new DipRect(x, y, Math.Max(0, right - x), Math.Max(0, bottom - y));
        return new(FxShapeSource.Ink, box, Math.Min(InkRadius, Math.Min(box.Width, box.Height) / 2), false, null);
    }

    public static bool Accepts(DipRect shape, DipRect surface)
        => shape.Width >= MinSide && shape.Height >= MinSide && shape.Height <= MaxHeight
           && (surface.Width <= 0 || surface.Height <= 0 || shape.Width * shape.Height <= surface.Width * surface.Height * MaxShare);

    public static DipRect Snap(DipRect rect, double scaleX, double scaleY)
    {
        if (scaleX <= 0 || scaleY <= 0) return rect;
        double left = Pixel(rect.X * scaleX) / scaleX, top = Pixel(rect.Y * scaleY) / scaleY;
        double right = Pixel(rect.Right * scaleX) / scaleX, bottom = Pixel(rect.Bottom * scaleY) / scaleY;
        return new(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    public static double SnapLine(double at, double width, double scale)
    {
        if (scale <= 0) return at;
        int pixels = Math.Max(1, (int)Math.Round(width * scale));
        return pixels % 2 == 0 ? Pixel(at * scale) / scale : (Math.Floor(at * scale) + .5) / scale;
    }

    public static double Pixel(double devicePixels) => Math.Floor(devicePixels + .5);

    public static DipRect Clip(DipRect rect, DipRect viewport)
    {
        double x = Math.Max(rect.X, viewport.X), y = Math.Max(rect.Y, viewport.Y);
        double right = Math.Min(rect.Right, viewport.Right), bottom = Math.Min(rect.Bottom, viewport.Bottom);
        return right <= x || bottom <= y ? default : new(x, y, right - x, bottom - y);
    }

    private static FxNode? Find(FxNode node, Func<FxNode, bool> match)
    {
        var queue = new Queue<FxNode>();
        queue.Enqueue(node);
        while (queue.Count > 0)
        {
            var next = queue.Dequeue();
            if (!next.Visible) continue;
            if (match(next)) return next;
            foreach (var child in next.Children) queue.Enqueue(child);
        }
        return null;
    }

    private static DipRect? InkOf(FxNode node)
    {
        if (!node.Visible) return null;
        DipRect? union = null;
        if (node.Paints && node.Kind != FxNodeKind.Container) union = node.Ink ?? node.Box;
        foreach (var child in node.Children)
            if (InkOf(child) is { } ink) union = union is { } u ? Union(u, ink) : ink;
        return union is { Width: > 0, Height: > 0 } ? union : null;
    }

    private static DipRect Union(DipRect a, DipRect b)
    {
        double x = Math.Min(a.X, b.X), y = Math.Min(a.Y, b.Y);
        return new(x, y, Math.Max(a.Right, b.Right) - x, Math.Max(a.Bottom, b.Bottom) - y);
    }
}
