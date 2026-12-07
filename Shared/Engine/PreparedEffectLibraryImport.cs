using System.Collections.Immutable;
using AegiNext.Application.Presets;

namespace AegiNext.Mobile.Engine;

internal sealed record PreparedEffectLibraryImport(Guid Id, ImmutableArray<string> Paths, EffectLibraryImportPlan Plan);
