using AegiNext.Koumori;

namespace AegiNext.Mobile.Engine;

public sealed class MobileKoumoriOptions
{
    public MobileKoumoriBackend Backend { get; init; } = MobileKoumoriBackend.Auto;
    public string? CacheDirectory { get; init; }
    public string? DeviceIdentity { get; init; }
    public string? QnnProviderLibraryPath { get; init; }
    public string? QnnBackendLibraryPath { get; init; }
    public string? QnnSkeletonDirectory { get; init; }
    public string? EncoderVariantDirectory { get; init; }
    public Func<string, IKoumoriExternalEncoder>? ExternalEncoderFactory { get; init; }
    public bool Diagnostics { get; init; }
    public bool RequireFullEncoderOffload { get; init; }
}
