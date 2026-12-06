using System.Collections.Immutable;
using System.Text.Json;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;

namespace AegiNext.Mobile.Engine;

internal sealed partial class EngineSession
{
    private void CreateSceneMask(JsonElement request)
    {
        var layer = SceneLayer(request.RequiredId("layerId"));
        var canvas = new ScenePoint(editor.Snapshot.Width, editor.Snapshot.Height);
        var corners = request.Field("points").ValueKind == JsonValueKind.Array
            ? request.GetProperty("points").EnumerateArray().Select(ReadScenePoint).ToArray()
            : [new(canvas.X * 0.25, canvas.Y * 0.25), new(canvas.X * 0.75, canvas.Y * 0.75)];
        var append = request.OptionalBool("append") == true;
        var existing = append ? layer.Mask as VectorClipMask : null;
        if (append && existing is null)
        {
            throw new InvalidDataException("只能向贝塞尔蒙版追加轮廓。");
        }
        ClipMask changed;
        if (request.OptionalString("shape") == "VECTOR")
        {
            if (corners.Length < 3)
            {
                throw new InvalidDataException("闭合蒙版轮廓需要至少三个节点。");
            }
            if (existing is not null)
            {
                var context = SceneMaskContext(layer, request);
                if (context.IsTopologyLocked)
                {
                    throw new InvalidOperationException("移除节点形变动画或特效后可修改蒙版拓扑。");
                }
                var matrix = ClipMaskPlacementGeometry.CreateMatrix(context.VisibleMask ?? existing, canvas);
                if (!matrix.TryInvert(out var inverse))
                {
                    throw new InvalidDataException("当前蒙版变换不可逆。");
                }
                corners = corners.Select(inverse.Map).ToArray();
            }
            if (request.OptionalBool("hole") == true && existing is not null &&
                Math.Sign(SceneArea(corners)) == Math.Sign(SceneArea(existing.Contours[0].Nodes.Select(node => node.Position).ToArray())))
            {
                Array.Reverse(corners);
            }
            var contour = new MaskContour { Nodes = corners.Select(point => new MaskNode { Position = point }).ToImmutableArray() };
            changed = existing is null ? new VectorClipMask { Contours = [contour] }
                : existing with { Contours = existing.Contours.Add(contour) };
        }
        else
        {
            if (corners.Length != 2)
            {
                throw new InvalidDataException("矩形蒙版需要两个对角点。");
            }
            changed = new RectangleClipMask
            {
                TopLeft = new(Math.Min(corners[0].X, corners[1].X), Math.Min(corners[0].Y, corners[1].Y)),
                BottomRight = new(Math.Max(corners[0].X, corners[1].X), Math.Max(corners[0].Y, corners[1].Y))
            };
        }
        changed = changed with { Inverted = request.OptionalBool("inverted") ?? layer.Mask?.Inverted ?? false };
        if (existing is not null || layer.Mask is null || layer.Mask.GetType() == changed.GetType())
        {
            editor.SetClipMask(layer.Id, existing is null ? ClipMaskPlacementGeometry.CreatePlacement(changed, canvas) : changed);
            return;
        }

        if (SceneMaskContext(layer, request).IsTopologyLocked)
        {
            throw new InvalidOperationException("移除节点形变动画或特效后可更换蒙版类型。");
        }
        editor.UpdateLayer(layer.Id, source => source with
        {
            Mask = ClipMaskPlacementGeometry.CreatePlacement(changed, canvas),
            Tracks = source.Tracks.Where(track => track.Property is not (AnimationProperty.MASK_RECTANGLE_TOP_LEFT or
                AnimationProperty.MASK_RECTANGLE_BOTTOM_RIGHT) && !AnimationPropertyMetadata.IsNodeProperty(track.Property)).ToImmutableArray()
        });
    }

    private void DragSceneMaskPoint(JsonElement request)
    {
        var layer = SceneLayer(request.RequiredId("layerId"));
        var time = request.RequiredTime("time");
        var context = SceneMaskContext(layer, request);
        var visible = context.VisibleMask ?? throw new InvalidOperationException("请选择蒙版。");
        var point = ReadScenePoint(request.GetProperty("point"));
        var draft = visible;
        var targets = new List<AnimationTrackTarget>(2);
        if (request.OptionalInt("corner") is { } corner && visible is RectangleClipMask rectangle)
        {
            if (corner is < 0 or > 3)
            {
                throw new InvalidDataException("Invalid rectangle corner.");
            }
            var left = rectangle.TopLeft.X;
            var top = rectangle.TopLeft.Y;
            var right = rectangle.BottomRight.X;
            var bottom = rectangle.BottomRight.Y;
            if (corner is 0 or 3)
            {
                left += point.X;
            }
            else
            {
                right += point.X;
            }
            if (corner is 0 or 1)
            {
                top += point.Y;
            }
            else
            {
                bottom += point.Y;
            }
            draft = rectangle with
            {
                TopLeft = new(Math.Min(left, right), Math.Min(top, bottom)),
                BottomRight = new(Math.Max(left, right), Math.Max(top, bottom))
            };
            targets.Add(new(AnimationProperty.MASK_RECTANGLE_TOP_LEFT));
            targets.Add(new(AnimationProperty.MASK_RECTANGLE_BOTTOM_RIGHT));
        }
        else
        {
            var target = SceneTarget(request);
            var position = ClipMaskAnimation.GetBaseValue(visible, target).Vector;
            var absolute = request.OptionalBool("absolute") == true;
            draft = ClipMaskAnimation.SetBaseValue(visible, target,
                absolute ? point : new ScenePoint(position.X + point.X, position.Y + point.Y));
            targets.Add(target);
        }
        if (!context.TryGetNativePose(draft, out var native))
        {
            throw new InvalidOperationException("当前特效覆盖了蒙版控制点，无法反解画布编辑。");
        }
        var source = context.NativeMask!;
        editor.UpdateLayer(layer.Id, current =>
        {
            foreach (var target in targets)
            {
                var before = ClipMaskAnimation.GetBaseValue(source, target);
                var after = ClipMaskAnimation.GetBaseValue(native, target);
                if (before == after)
                {
                    continue;
                }
                current = current.Tracks.Any(track => track.Target == target)
                    ? WithSceneKeyframe(current, target, after, time)
                    : current with { Mask = ClipMaskAnimation.SetBaseValue(current.Mask!, target, after) };
            }
            return current;
        });
    }

    private void EditSceneMaskPlacement(JsonElement request)
    {
        var layer = SceneLayer(request.RequiredId("layerId"));
        var mask = layer.Mask ?? throw new InvalidDataException("请选择蒙版。");
        var placement = mask.Placement;
        var point = ReadScenePoint(request.GetProperty("point"));
        var canvas = new ScenePoint(editor.Snapshot.Width, editor.Snapshot.Height);
        switch (request.RequiredString("property"))
        {
            case "anchorPreset":
                placement = placement with
                {
                    Anchor = point,
                    Offset = new(placement.Offset.X + (placement.Anchor.X - point.X) * canvas.X,
                        placement.Offset.Y + (placement.Anchor.Y - point.Y) * canvas.Y)
                };
                break;
            case "anchor":
                placement = placement with { Anchor = point };
                break;
            case "pivot":
                var transform = (SceneMaskContext(layer, request).VisibleMask ?? mask).Transform;
                var displacement = LayerPositionGeometry.PivotDisplacement(placement.Pivot, point, mask.ReferenceFrame.Size,
                    new() { Scale = transform.Scale, Rotation = transform.Rotation });
                placement = placement with
                {
                    Pivot = point,
                    Offset = new(placement.Offset.X + displacement.X, placement.Offset.Y + displacement.Y)
                };
                break;
            case "offset":
                placement = placement with { Offset = point };
                break;
            default:
                throw new InvalidDataException("Unknown mask placement field.");
        }
        editor.SetClipMask(layer.Id, mask with { Placement = placement });
    }

    private ClipMaskEffectEditContext SceneMaskContext(ProjectLayer layer, JsonElement request)
    {
        var subtitle = editor.Snapshot.Subtitles.FirstOrDefault(subtitle => subtitle.Id == layer.SubtitleId);
        return ClipMaskEffectEditContext.Create(layer, subtitle,
            LayerAnimationTiming.ClampTime(layer, SceneContentTime(layer, request.OptionalTime("time") ?? layer.Start)));
    }

    private ProjectLayer RequireSceneMaskTopologyEditable(JsonElement request)
    {
        var layer = SceneLayer(request.RequiredId("layerId"));
        if (SceneMaskContext(layer, request).IsTopologyLocked)
        {
            throw new InvalidOperationException("移除节点形变动画或特效后可修改蒙版拓扑。");
        }
        return layer;
    }

    private byte[] SceneGeometry(JsonElement request)
    {
        var document = ExportDocument(request);
        var time = request.RequiredTime("time");
        var layerId = request.OptionalId("layerId");
        var hitPoint = request.Field("point").ValueKind == JsonValueKind.Object ? ReadScenePoint(request.GetProperty("point")) : (ScenePoint?)null;
#if AEGINEXT_SHARED_RENDERER
        var directory = request.OptionalString("projectDirectory");
        if (directory is not null && !Path.IsPathFullyQualified(directory))
        {
            throw new InvalidDataException("Project asset directory must be absolute.");
        }
        var worker = sharedRenderer ??= new(beginRenderScope);
        return worker.Use(renderer => renderer.EditGeometry(document, time, directory, rendererLibrary.FontFamilies,
            rendererFontRevision, layerId, request.OptionalId("rangeId"), hitPoint));
#else
        return EngineSnapshot.SceneGeometry(document, time, layerId, null, [], null);
#endif
    }

    private static ScenePoint ReadScenePoint(JsonElement item) => new(item.GetProperty("x").GetDouble(), item.GetProperty("y").GetDouble());

    private static double SceneArea(IReadOnlyList<ScenePoint> points)
    {
        var area = 0.0;
        for (var index = 0; index < points.Count; index++)
        {
            var current = points[index];
            var next = points[(index + 1) % points.Count];
            area += current.X * next.Y - next.X * current.Y;
        }
        return area / 2;
    }
}
