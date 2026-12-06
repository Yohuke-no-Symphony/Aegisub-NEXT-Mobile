using System.Numerics;

namespace AegiNext.Mobile.AndroidApp;

internal sealed record SceneCanvasDrag(string Property, Vector2 Point, double[] Matrix, string? NodeId = null,
    int? Corner = null, Vector2 DisplayOffset = default, Vector2? Parent = null);
