using System.Text.Json;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Mobile.Engine;

internal static partial class EngineSnapshot
{
    static partial void WriteSceneTracks(Utf8JsonWriter writer, ProjectDocument document)
    {
        var layers = document.Layers.OrderBy(layer => layer.Start).ToLookup(layer => layer.TrackId);
        writer.WriteStartArray("sceneTracks");
        foreach (var track in document.Tracks)
        {
            writer.WriteStartObject();
            writer.WriteString("id", track.Id);
            writer.WriteString("name", track.Name);
            writer.WriteStartArray("clips");
            foreach (var layer in layers[track.Id])
            {
                writer.WriteStartObject();
                writer.WriteString("id", layer.Id);
                writer.WriteString("trackId", track.Id);
                if (layer.SubtitleId is { } subtitleId)
                {
                    writer.WriteString("subtitleId", subtitleId);
                }
                writer.WriteString("name", layer.Name);
                writer.WriteString("kind", layer.Kind.ToString());
                WriteTime(writer, "start", layer.Start);
                WriteTime(writer, "end", layer.End);
                WriteTime(writer, "animationOffset", layer.AnimationOffset);
                if (layer.SubtitleId is null && !layer.Effects.IsEmpty)
                {
                    WriteEffects(writer, layer.Effects);
                }
                writer.WriteStartArray("keyframes");
                foreach (var animation in layer.Tracks)
                {
                    foreach (var key in animation.Keyframes)
                    {
                        writer.WriteStartObject();
                        WriteTime(writer, "time", SceneProjectTime(layer, key.Time));
                        WriteSceneTarget(writer, animation.Target);
                        writer.WriteEndObject();
                    }
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    internal static byte[] SceneDetails(ProjectDocument document, ProjectLayer layer, MediaTime time, Guid? rangeId, SubtitleAnimationState state)
    {
        var subtitle = SceneSubtitle(document, layer);
        if (subtitle?.AnimationRanges.Any(range => range.Id == rangeId) != true)
        {
            rangeId = null;
        }
        state = subtitle is null ? SubtitleAnimationState.NORMAL : state;
        var tracks = layer.Tracks.ToDictionary(track => track.Target);
        return Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("layerId", layer.Id);
            writer.WriteStartArray("properties");
            foreach (var target in SceneTargets(layer, subtitle, rangeId, state))
            {
                writer.WriteStartObject();
                WriteSceneTarget(writer, target);
                var track = tracks.GetValueOrDefault(target);
                var basis = SubtitleAnimationEvaluation.GetBaseValue(layer, subtitle, target);
                WriteSceneValue(writer, "baseValues", basis);
                WriteSceneValue(writer, "values", track is null ? basis : SceneEvaluator.EvaluateTrack(track, time));
                writer.WriteBoolean("ordered", track?.IsOrdered == true);
                if (track is { IsOrdered: true })
                {
                    WriteOrderedOperations(writer, layer, track);
                }
                writer.WriteStartArray("keys");
                foreach (var key in track?.Keyframes ?? [])
                {
                    writer.WriteStartObject();
                    WriteTime(writer, "time", SceneProjectTime(layer, key.Time));
                    WriteSceneValue(writer, "values", key.Value);
                    writer.WriteStartArray("curves");
                    for (var index = 0; index < key.Value.ComponentCount; index++)
                    {
                        WriteSceneCurve(writer, key.GetCurve(index));
                    }
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartArray("ranges");
            foreach (var range in subtitle?.AnimationRanges ?? [])
            {
                writer.WriteStartObject();
                writer.WriteString("id", range.Id);
                writer.WriteString("text", subtitle!.Text.Substring(range.Utf16Start, range.Utf16Length));
                writer.WriteNumber("start", range.Utf16Start);
                writer.WriteNumber("length", range.Utf16Length);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartArray("effectRows");
            foreach (var row in TimelineEffectRowOrdering.GetOrder(layer, subtitle))
            {
                writer.WriteStartObject();
                if (row.InstanceId is { } instanceId)
                {
                    writer.WriteString("instanceId", instanceId);
                    writer.WriteString("name", layer.Effects.Single(effect => effect.Id == instanceId).Name);
                }
                else if (row.Target is { } target)
                {
                    WriteSceneTarget(writer, target);
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            if (layer.Shape is { } shape)
            {
                writer.WriteStartObject("shape");
                writer.WriteString("kind", shape.Kind.ToString());
                writer.WriteNumber("width", shape.Width);
                writer.WriteNumber("height", shape.Height);
                writer.WriteNumber("cornerRadius", shape.CornerRadius);
                writer.WriteEndObject();
            }
            if (layer.Mask is { } mask)
            {
                var context = ClipMaskEffectEditContext.Create(layer, subtitle, time);
                WriteSceneMask(writer, context.VisibleMask ?? mask, new(document.Width, document.Height), context.IsTopologyLocked);
            }
            writer.WriteEndObject();
        });
    }

    internal static byte[] SceneGeometry(ProjectDocument document, MediaTime time, Guid? layerId, Guid? hit,
        IEnumerable<ScenePoint> corners, ProjectionMatrix3x3? parent, IEnumerable<ScenePoint>? snapFrame = null)
    {
        return Write(writer =>
        {
            writer.WriteStartObject();
            if (hit is { } hitLayer)
            {
                writer.WriteString("hitLayerId", hitLayer);
            }
            writer.WriteStartArray("outline");
            foreach (var point in corners.Where(point => double.IsFinite(point.X) && double.IsFinite(point.Y)))
            {
                WriteScenePoint(writer, point);
            }
            writer.WriteEndArray();
            if (snapFrame is not null)
            {
                writer.WriteStartArray("snapFrame");
                foreach (var point in snapFrame)
                {
                    WriteScenePoint(writer, point);
                }
                writer.WriteEndArray();
            }
            if (parent is { } matrix)
            {
                WriteSceneMatrix(writer, "parentMatrix", matrix);
            }
            var layer = document.Layers.FirstOrDefault(layer => layer.Id == layerId);
            if (layer?.Mask is not null && layer.Start <= time && time < layer.End &&
                SceneEvaluator.EvaluateMask(layer, time - layer.Start + layer.AnimationOffset, SceneSubtitle(document, layer)) is { } mask)
            {
                WriteSceneMask(writer, mask, new(document.Width, document.Height), ClipMaskAnimation.IsTopologyLocked(layer));
            }
            writer.WriteEndObject();
        });
    }

    private static IEnumerable<AnimationTrackTarget> SceneTargets(ProjectLayer layer, SubtitleLine? subtitle, Guid? rangeId,
        SubtitleAnimationState state)
    {
        foreach (var property in AnimationPropertyMetadata.CurrentProperties.Concat(layer.Tracks.Select(track => track.Property)).Distinct())
        {
            if (AnimationPropertyMetadata.IsMaskProperty(property))
            {
                if (rangeId is not null || state != SubtitleAnimationState.NORMAL || layer.Mask is null)
                {
                    continue;
                }
                if (AnimationPropertyMetadata.IsNodeProperty(property))
                {
                    if (layer.Mask is VectorClipMask mask)
                    {
                        foreach (var node in mask.Contours.SelectMany(contour => contour.Nodes))
                        {
                            yield return new(property, node.Id);
                        }
                    }
                    continue;
                }
                if (property is AnimationProperty.MASK_RECTANGLE_TOP_LEFT or AnimationProperty.MASK_RECTANGLE_BOTTOM_RIGHT &&
                    layer.Mask is not RectangleClipMask)
                {
                    continue;
                }
            }
            if (subtitle is null && AnimationPropertyMetadata.IsSubtitleOnlyProperty(property) ||
                rangeId is not null && !AnimationPropertyMetadata.IsTextRangeProperty(property) ||
                state != SubtitleAnimationState.NORMAL && !AnimationPropertyMetadata.IsSubtitleVisualProperty(property) ||
                property == AnimationProperty.PATH_PROGRESS && layer.MotionPath is null)
            {
                continue;
            }
            yield return new(property, TextRangeId: rangeId, State: state);
        }
    }

    private static SubtitleLine? SceneSubtitle(ProjectDocument document, ProjectLayer layer) =>
        layer.SubtitleId is { } id ? document.Subtitles.FirstOrDefault(subtitle => subtitle.Id == id) : null;

    private static MediaTime SceneProjectTime(ProjectLayer layer, MediaTime contentTime) => layer.Start + contentTime - layer.AnimationOffset;

    private static void WriteOrderedOperations(Utf8JsonWriter writer, ProjectLayer layer, AnimationTrack track)
    {
        writer.WriteString("colorSpace", track.ColorSpace.ToString());
        writer.WriteStartArray("operations");
        foreach (var operation in track.Transforms)
        {
            writer.WriteStartObject();
            writer.WriteString("id", operation.Id);
            WriteTime(writer, "start", SceneProjectTime(layer, operation.Start));
            WriteTime(writer, "end", SceneProjectTime(layer, operation.End));
            WriteSceneValue(writer, "values", operation.Value);
            writer.WriteNumber("componentMask", operation.ComponentMask);
            writer.WriteString("mode", operation.Mode.ToString());
            writer.WriteNumber("acceleration", operation.Acceleration);
            if (operation.Curve is { } curve)
            {
                writer.WritePropertyName("curve");
                WriteSceneCurve(writer, curve);
            }
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static void WriteSceneCurve(Utf8JsonWriter writer, AnimationCurve curve)
    {
        writer.WriteStartObject();
        writer.WriteString("interpolation", curve.Interpolation.ToString());
        writer.WriteNumber("exponent", curve.Exponent);
        writer.WriteNumber("start", curve.CurveStart);
        writer.WriteNumber("end", curve.CurveEnd);
        writer.WriteBoolean("reverse", curve.Reverse);
        writer.WriteEndObject();
    }

    private static void WriteSceneTarget(Utf8JsonWriter writer, AnimationTrackTarget target)
    {
        writer.WriteString("property", target.Property.ToString());
        writer.WriteString("state", target.State.ToString());
        if (target.NodeId is { } nodeId)
        {
            writer.WriteString("nodeId", nodeId);
        }
        if (target.TextRangeId is { } rangeId)
        {
            writer.WriteString("rangeId", rangeId);
        }
    }

    private static void WriteSceneValue(Utf8JsonWriter writer, string name, AnimationValue value)
    {
        writer.WriteStartArray(name);
        for (var index = 0; index < value.ComponentCount; index++)
        {
            writer.WriteNumberValue(value.GetComponent(index));
        }
        writer.WriteEndArray();
    }

    private static void WriteSceneMask(Utf8JsonWriter writer, ClipMask mask, ScenePoint canvas, bool locked)
    {
        writer.WriteStartObject("mask");
        writer.WriteString("kind", mask is RectangleClipMask ? "RECTANGLE" : "VECTOR");
        writer.WriteBoolean("inverted", mask.Inverted);
        writer.WriteBoolean("topologyLocked", locked);
        WriteScenePoint(writer, mask.Placement.Anchor, "anchor");
        WriteScenePoint(writer, mask.Placement.Pivot, "pivot");
        WriteScenePoint(writer, mask.Placement.Offset, "offset");
        WriteScenePoint(writer, mask.ReferenceFrame.Origin, "referenceOrigin");
        WriteScenePoint(writer, mask.ReferenceFrame.Size, "referenceSize");
        WriteSceneMatrix(writer, "matrix", ClipMaskPlacementGeometry.CreateMatrix(mask, canvas));
        if (mask is RectangleClipMask rectangle)
        {
            WriteScenePoint(writer, rectangle.TopLeft, "topLeft");
            WriteScenePoint(writer, rectangle.BottomRight, "bottomRight");
        }
        writer.WriteStartArray("contours");
        if (mask is VectorClipMask vector)
        {
            foreach (var contour in vector.Contours)
            {
                writer.WriteStartObject();
                writer.WriteString("id", contour.Id);
                writer.WriteStartArray("nodes");
                foreach (var node in contour.Nodes)
                {
                    writer.WriteStartObject();
                    writer.WriteString("id", node.Id);
                    WriteScenePoint(writer, node.Position, "position");
                    WriteScenePoint(writer, node.InHandle, "inHandle");
                    WriteScenePoint(writer, node.OutHandle, "outHandle");
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteScenePoint(Utf8JsonWriter writer, ScenePoint point, string? name = null)
    {
        if (name is null)
        {
            writer.WriteStartObject();
        }
        else
        {
            writer.WriteStartObject(name);
        }
        writer.WriteNumber("x", point.X);
        writer.WriteNumber("y", point.Y);
        writer.WriteEndObject();
    }

    private static void WriteSceneMatrix(Utf8JsonWriter writer, string name, ProjectionMatrix3x3 matrix)
    {
        writer.WriteStartArray(name);
        foreach (var value in new[] { matrix.M11, matrix.M12, matrix.M13, matrix.M21, matrix.M22, matrix.M23, matrix.M31, matrix.M32, matrix.M33 })
        {
            writer.WriteNumberValue(value);
        }
        writer.WriteEndArray();
    }
}
