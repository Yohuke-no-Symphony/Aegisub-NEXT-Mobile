using System.Collections.Immutable;
using System.Text.Json;
using AegiNext.Application;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Mobile.Engine;

internal sealed partial class EngineSession
{
    partial void HandleSceneQuery(JsonElement request, string kind, ref byte[]? result)
    {
        if (kind == "sceneDetails")
        {
            var document = editor.Snapshot;
            var layer = SceneLayer(request.RequiredId("layerId"));
            var time = LayerAnimationTiming.ClampTime(layer, SceneContentTime(layer, request.RequiredTime("time")));
            result = EngineSnapshot.SceneDetails(document, layer, time, request.OptionalId("rangeId"),
                SceneEnum<SubtitleAnimationState>(request, "state", SubtitleAnimationState.NORMAL));
        }
        else if (kind == "sceneGeometry")
        {
            result = SceneGeometry(request);
        }
    }

    partial void HandleSceneCommand(JsonElement request, string kind, ref bool handled)
    {
        switch (kind)
        {
            case "sceneAddTransform":
            case "sceneUpdateTransform":
                EditSceneTransform(request, kind == "sceneAddTransform");
                break;
            case "sceneMoveTransform":
                editor.MoveAnimationTransform(request.RequiredId("layerId"), SceneTarget(request),
                    request.RequiredId("operationId"), request.RequiredInt("index"));
                break;
            case "sceneRemoveTransform":
                RemoveSceneTransform(request);
                break;
            case "sceneProperty":
                ApplySceneProperty(request);
                break;
            case "sceneRemoveKey":
            case "sceneMoveKey":
                ChangeSceneKey(request, kind == "sceneMoveKey");
                break;
            case "sceneCreateShape":
                CreateSceneShape(request);
                break;
            case "sceneShapeSize":
                ChangeSceneShape(request);
                break;
            case "sceneShapePath":
                editor.Apply("Convert shape to path", document => ProjectEditingOperations.ConvertShapeToPath(document, request.RequiredId("layerId")));
                break;
            case "sceneRemoveShape":
                var layer = SceneLayer(request.RequiredId("layerId"));
                if (layer.Kind is not LayerKind.SHAPE)
                {
                    throw new InvalidDataException("所选片段不是图形。");
                }
                editor.RemoveClips([layer.Id]);
                break;
            case "sceneCreateMask":
                CreateSceneMask(request);
                break;
            case "sceneDragMaskPoint":
                DragSceneMaskPoint(request);
                break;
            case "sceneMaskPlacement":
                EditSceneMaskPlacement(request);
                break;
            case "sceneInvertMask":
                var maskLayer = SceneLayer(request.RequiredId("layerId"));
                if (maskLayer.Mask is { } mask)
                {
                    editor.SetClipMask(maskLayer.Id, mask with { Inverted = request.OptionalBool("inverted") ?? !mask.Inverted });
                }
                break;
            case "sceneRemoveMask":
                editor.ClearClipMask(request.RequiredId("layerId"));
                break;
            case "sceneClearMaskKeys":
                editor.ClearMaskNodeAnimation(request.RequiredId("layerId"));
                break;
            case "sceneRemoveNode":
                RequireSceneMaskTopologyEditable(request);
                editor.RemoveClipMaskNode(request.RequiredId("layerId"), request.RequiredId("nodeId"));
                break;
            case "sceneRemoveContour":
                RequireSceneMaskTopologyEditable(request);
                editor.RemoveClipMaskContour(request.RequiredId("layerId"), request.RequiredId("contourId"));
                break;
            case "sceneSplitSegment":
                var vectorLayer = RequireSceneMaskTopologyEditable(request);
                editor.SetClipMask(vectorLayer.Id, ClipMaskGeometryOperations.SubdivideSegment(
                    vectorLayer.Mask as VectorClipMask ?? throw new InvalidDataException("请选择贝塞尔蒙版。"),
                    request.RequiredId("contourId"), request.RequiredId("nodeId")));
                break;
            case "sceneSetRange":
                editor.SetSubtitleAnimationRange(request.RequiredId("subtitleId"), new(
                    request.RequiredId("rangeId"), request.RequiredInt("startIndex"), request.RequiredInt("length")));
                break;
            case "sceneRemoveRange":
                editor.RemoveSubtitleAnimationRange(request.RequiredId("subtitleId"), request.RequiredId("rangeId"));
                break;
            case "sceneMoveEffectRow":
                var row = ReadSceneEffectRow(request.GetProperty("row"));
                var before = request.Field("before").ValueKind == JsonValueKind.Object ? ReadSceneEffectRow(request.GetProperty("before")) : null;
                editor.Apply("Reorder effects", document => ProjectEditingOperations.MoveTimelineEffectRow(document,
                    request.RequiredId("layerId"), row, before));
                break;
            default:
                return;
        }
        handled = true;
    }

    private void ApplySceneProperty(JsonElement request)
    {
        var layerId = request.RequiredId("layerId");
        var target = SceneTarget(request);
        var value = ReadSceneValue(request.GetProperty("values"), target.Property);
        if (request.OptionalTime("time") is not { } time)
        {
            editor.Apply("Edit scene property", document => SubtitleAnimationEditing.SetBaseValue(document, layerId, target, value));
            return;
        }

        var curves = request.Field("curves").ValueKind == JsonValueKind.Array
            ? request.GetProperty("curves").EnumerateArray().Select(ReadSceneCurve).ToArray() : null;
        SetSceneKeyframe(layerId, target, value, time, curves);
    }

    private void SetSceneKeyframe(Guid layerId, AnimationTrackTarget target, AnimationValue value, MediaTime time, AnimationCurve[]? curves = null)
    {
        editor.UpdateLayer(layerId, layer => WithSceneKeyframe(layer, target, value, time, curves));
    }

    private static ProjectLayer WithSceneKeyframe(ProjectLayer layer, AnimationTrackTarget target, AnimationValue value,
        MediaTime time, AnimationCurve[]? curves = null)
    {
        var local = LayerAnimationTiming.ClampTime(layer, SceneContentTime(layer, time));
        var track = layer.Tracks.FirstOrDefault(item => item.Target == target);
        if (track?.IsOrdered == true)
        {
            throw new InvalidOperationException("该属性使用有序变换，需要保留原操作顺序。");
        }
        var existing = track?.Keyframes.FirstOrDefault(item => item.Time == local);
        var key = (existing ?? new(local, value)) with { Value = value };
        if (curves is not null)
        {
            if (curves.Length != value.ComponentCount)
            {
                throw new InvalidDataException("关键帧插值分量数错误。");
            }
            key = key with
            {
                Interpolation = curves[0].Interpolation, Exponent = curves[0].Exponent,
                CurveStart = curves[0].CurveStart, CurveEnd = curves[0].CurveEnd, Reverse = curves[0].Reverse,
                ComponentCurves = curves.Skip(1).Select<AnimationCurve, AnimationCurve?>(curve => curve == curves[0] ? null : curve).ToImmutableArray()
            };
        }
        if (existing == key)
        {
            return layer;
        }
        var frames = (track?.Keyframes ?? []).Where(frame => frame.Time != local).Append(key)
            .OrderBy(frame => frame.Time).ToImmutableArray();
        return layer with { Tracks = track is null ? layer.Tracks.Add(new(target, frames)) : layer.Tracks.Replace(track, track with { Keyframes = frames }) };
    }

    private void ChangeSceneKey(JsonElement request, bool move)
    {
        var target = SceneTarget(request);
        editor.UpdateLayer(request.RequiredId("layerId"), layer =>
        {
            var previous = SceneContentTime(layer, request.RequiredTime("time"));
            var track = layer.Tracks.FirstOrDefault(item => item.Target == target);
            if (track?.Keyframes.FirstOrDefault(item => item.Time == previous) is not { } key)
            {
                return layer;
            }
            var frames = track.Keyframes.Remove(key);
            if (move)
            {
                var destination = LayerAnimationTiming.ClampTime(layer, SceneContentTime(layer, request.RequiredTime("newTime")));
                if (destination == previous)
                {
                    return layer;
                }
                if (frames.Any(frame => frame.Time == destination))
                {
                    throw new InvalidOperationException("目标时间已有关键帧。");
                }
                frames = frames.Add(key with { Time = destination }).OrderBy(frame => frame.Time).ToImmutableArray();
            }
            return layer with { Tracks = frames.IsEmpty ? layer.Tracks.Remove(track) : layer.Tracks.Replace(track, track with { Keyframes = frames }) };
        });
    }

    private void CreateSceneShape(JsonElement request)
    {
        var document = editor.Snapshot;
        var kind = SceneEnum<ShapeKind>(request, "shape");
        if (kind == ShapeKind.PATH)
        {
            throw new InvalidDataException("请先创建参数图形再转换为路径。");
        }
        var width = request.OptionalDouble("width") ?? document.Width / 5.0;
        var height = request.OptionalDouble("height") ?? document.Height / 6.0;
        var layer = new ProjectLayer
        {
            Id = request.RequiredId("layerId"), Name = request.RequiredString("name"), Kind = LayerKind.SHAPE,
            Start = request.RequiredTime("start"), End = request.RequiredTime("end"),
            Position = new() { Anchor = new(0.5, 0.5), Pivot = new(0.5, 0.5) },
            Shape = new(kind, width, height) { CornerRadius = Math.Min(width, height) / 8 },
            Fill = new(0.15, 0.62, 0.48, 0.85), Stroke = new(0.15, 0.62, 0.48, 1),
            StrokeWidth = kind == ShapeKind.LINE ? Math.Max(2, document.Height / 180.0) : 0
        };
        editor.Apply("Create graphic clip", current => ProjectEditingOperations.CreateGraphicClip(current, layer, request.OptionalId("trackId")).Document);
    }

    private void ChangeSceneShape(JsonElement request)
    {
        var layerId = request.RequiredId("layerId");
        var shape = SceneLayer(layerId).Shape ?? throw new InvalidDataException("请选择图形片段。");
        var changed = ShapeGeometry.Resize(shape, request.OptionalDouble("width") ?? shape.Width,
            request.OptionalDouble("height") ?? shape.Height);
        if (request.OptionalDouble("cornerRadius") is { } radius)
        {
            changed = changed with { CornerRadius = radius, CornerRadii = null };
        }
        editor.Apply("Edit graphic shape", document => ProjectEditingOperations.UpdateShapeGeometry(document, layerId, changed));
    }

    private ProjectLayer SceneLayer(Guid id) => editor.Snapshot.Layers.FirstOrDefault(layer => layer.Id == id)
        ?? throw new KeyNotFoundException("片段不存在。");

    private static AnimationTrackTarget SceneTarget(JsonElement request)
    {
        return new(SceneEnum<AnimationProperty>(request, "property"), request.OptionalId("nodeId"),
            request.OptionalId("rangeId"), SceneEnum<SubtitleAnimationState>(request, "state", SubtitleAnimationState.NORMAL));
    }

    private static TimelineEffectRowIdentity ReadSceneEffectRow(JsonElement request) => request.OptionalId("instanceId") is { } instance
        ? new(InstanceId: instance) : new(SceneTarget(request));

    private static T SceneEnum<T>(JsonElement request, string name, T? fallback = null) where T : struct, Enum
    {
        var value = request.OptionalString(name);
        if (value is null && fallback is { } supplied)
        {
            return supplied;
        }
        return Enum.TryParse<T>(value, out var parsed) && Enum.IsDefined(parsed) ? parsed
            : throw new InvalidDataException($"Invalid {name}.");
    }

    private static MediaTime SceneContentTime(ProjectLayer layer, MediaTime time) => time - layer.Start + layer.AnimationOffset;

    private static AnimationValue ReadSceneValue(JsonElement array, AnimationProperty property)
    {
        var values = array.EnumerateArray().Select(item => item.GetDouble()).ToArray();
        if (values.Length != AnimationPropertyMetadata.GetComponentCount(property) || values.Any(value => !double.IsFinite(value)))
        {
            throw new InvalidDataException("动画值分量无效。");
        }
        return AnimationPropertyMetadata.GetValueKind(property) switch
        {
            AnimationValueKind.VECTOR => new ScenePoint(values[0], values[1]),
            AnimationValueKind.VECTOR3 => new SceneVector3(values[0], values[1], values[2]),
            AnimationValueKind.COLOR => new SceneColor(values[0], values[1], values[2], values[3]),
            _ => values[0]
        };
    }

    private static AnimationCurve ReadSceneCurve(JsonElement item) => new(SceneEnum<KeyframeInterpolation>(item, "interpolation"),
        item.OptionalDouble("start") ?? 0, item.OptionalDouble("end") ?? 1)
    {
        Exponent = item.OptionalDouble("exponent") ?? 1,
        Reverse = item.OptionalBool("reverse") ?? false
    };
}
