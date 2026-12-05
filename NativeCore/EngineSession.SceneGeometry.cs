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
        var target = SceneTarget(request);
        var time = request.RequiredTime("time");
        var context = SceneMaskContext(layer, request);
        if (context.VisibleMask is not { } visible || !context.CanEdit(target))
        {
            throw new InvalidOperationException("当前特效覆盖了蒙版控制点，无法反解画布编辑。");
        }
        var delta = ReadScenePoint(request.GetProperty("point"));
        var position = ClipMaskAnimation.GetBaseValue(visible, target).Vector;
        var draft = ClipMaskAnimation.SetBaseValue(visible, target, new ScenePoint(position.X + delta.X, position.Y + delta.Y));
        if (!context.TryGetNativePose(draft, out var native))
        {
            throw new InvalidDataException("无法将画布变化转换为原生蒙版值。");
        }
        var value = ClipMaskAnimation.GetBaseValue(native, target);
        if (layer.Tracks.Any(track => track.Target == target))
        {
            SetSceneKeyframe(layer.Id, target, value, time);
        }
        else
        {
            editor.Apply("Edit mask control point", document => SubtitleAnimationEditing.SetBaseValue(document, layer.Id, target, value));
        }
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
        var worker = sharedRenderer ??= new();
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
