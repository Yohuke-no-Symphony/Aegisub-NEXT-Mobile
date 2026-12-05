using System.Text.Json;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;

namespace AegiNext.Mobile.Engine;

internal sealed partial class EngineSession
{
    private void EditSceneTransform(JsonElement request, bool create)
    {
        var layerId = request.RequiredId("layerId");
        var operationId = request.RequiredId("operationId");
        var target = SceneTarget(request);
        var document = editor.Snapshot;
        editor.UpdateLayer(layerId, layer =>
        {
            var track = layer.Tracks.FirstOrDefault(item => item.Target == target);
            if (track is { IsOrdered: false })
            {
                throw new InvalidOperationException("该属性使用普通关键帧。");
            }
            var operations = track?.Transforms ?? [];
            var previous = operations.FirstOrDefault(item => item.Id == operationId);
            if (create == (previous is not null))
            {
                throw new InvalidOperationException("有序变换列表已改变，请重新选择操作。");
            }

            var start = request.OptionalTime("start") is { } startTime ? SceneContentTime(layer, startTime) : previous?.Start;
            var end = request.OptionalTime("end") is { } endTime ? SceneContentTime(layer, endTime) : previous?.End;
            var values = request.Field("values");
            var value = values.ValueKind == JsonValueKind.Array ? ReadSceneValue(values, target.Property) : previous?.Value;
            if (start is null || end is null || value is null)
            {
                throw new InvalidDataException("有序变换必须包含起点、终点和目标值。");
            }
            var curve = request.Field("curve");
            var operation = new AnimationTransformOperation(operationId, start.Value, end.Value, value.Value,
                request.OptionalDouble("acceleration") ?? previous?.Acceleration ?? 1)
            {
                ComponentMask = request.OptionalInt("componentMask") ?? previous?.ComponentMask ?? 0,
                Mode = SceneEnum<AnimationTransformMode>(request, "mode", previous?.Mode ?? AnimationTransformMode.INTERPOLATE_TO),
                Curve = request.OptionalBool("clearCurve") == true ? null
                    : curve.ValueKind == JsonValueKind.Object ? ReadSceneCurve(curve) : previous?.Curve
            };
            if (operation == previous)
            {
                return layer;
            }
            var updated = previous is null ? operations.Add(operation) : operations.Replace(previous, operation);
            if (track is not null)
            {
                return layer with { Tracks = layer.Tracks.Replace(track, track with { Transforms = updated }) };
            }

            var subtitle = document.Subtitles.FirstOrDefault(item => item.Id == layer.SubtitleId);
            var initial = SubtitleAnimationEvaluation.GetBaseValue(layer, subtitle, target);
            var created = new AnimationTrack(target, []) { InitialValue = initial, Transforms = updated };
            return layer with { Tracks = layer.Tracks.Add(created) };
        });
    }

    private void RemoveSceneTransform(JsonElement request)
    {
        var target = SceneTarget(request);
        var operationId = request.RequiredId("operationId");
        editor.UpdateLayer(request.RequiredId("layerId"), layer =>
        {
            var track = layer.Tracks.FirstOrDefault(item => item.Target == target && item.IsOrdered);
            var operation = track?.Transforms.FirstOrDefault(item => item.Id == operationId);
            if (track is null || operation is null)
            {
                throw new KeyNotFoundException("有序变换操作不存在。");
            }

            var remaining = track.Transforms.Remove(operation);
            if (remaining.IsEmpty)
            {
                return layer with { Tracks = layer.Tracks.Remove(track) };
            }
            return layer with { Tracks = layer.Tracks.Replace(track, track with { Transforms = remaining }) };
        });
    }
}
